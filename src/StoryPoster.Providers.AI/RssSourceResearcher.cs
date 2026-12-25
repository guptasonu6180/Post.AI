using System.Xml;
using System.Xml.Linq;
using Microsoft.Extensions.Configuration;
using StoryPoster.Application.Abstractions;
using StoryPoster.Domain.Enums;

namespace StoryPoster.Providers.AI;

/// <summary>
/// Reads reputable RSS/Atom feeds to gather current Cricket &amp; India News source links.
/// Never invents scores, quotes, or facts; returns strictly feed-provided headlines, links, and dates.
/// Feeds can be customized via appsettings keys "Research:CricketFeeds" and "Research:IndiaNewsFeeds".
/// </summary>
public sealed class RssSourceResearcher(HttpClient httpClient, IConfiguration configuration) : ISourceResearcher
{
    public string ProviderName => "RssFeeds";

    private static readonly string[] DefaultCricketFeeds =
    [
        "https://www.espncricinfo.com/rss/content/story/feeds/0.xml"
    ];

    private static readonly string[] DefaultIndiaNewsFeeds =
    [
        "https://feeds.bbci.co.uk/news/world/asia/india/rss.xml",
        "https://www.thehindu.com/news/national/feeder/default.rss"
    ];

    public async Task<IReadOnlyList<SourceCitation>> SearchAsync(
        string query,
        ContentType contentType,
        int maxResults = 5,
        CancellationToken cancellationToken = default)
    {
        maxResults = Math.Clamp(maxResults, 1, 15);
        var feeds = GetConfiguredFeeds(contentType);
        var keywords = query
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(w => w.Length >= 3)
            .Select(w => w.ToLowerInvariant())
            .ToArray();

        var results = new List<SourceCitation>();
        foreach (var feedUrl in feeds)
        {
            if (results.Count >= maxResults)
                break;

            try
            {
                using var resp = await httpClient.GetAsync(feedUrl, cancellationToken);
                if (!resp.IsSuccessStatusCode)
                    continue;

                var xml = await resp.Content.ReadAsStringAsync(cancellationToken);
                var parsed = ParseFeedXml(xml, feedUrl, keywords, maxResults - results.Count);
                results.AddRange(parsed);
            }
            catch
            {
                // Feed unreachable or malformed: skip gracefully without inventing anything.
            }
        }

        return results.Take(maxResults).ToList();
    }

    public static IReadOnlyList<SourceCitation> ParseFeedXml(
        string xml,
        string feedUrl,
        IReadOnlyList<string> keywords,
        int maxResults)
    {
        var items = new List<SourceCitation>();
        using var sr = new StringReader(xml);
        using var xr = XmlReader.Create(sr, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        var doc = new System.Xml.Linq.XDocument();
        doc = System.Xml.Linq.XDocument.Load(xr);

        var feedTitle = doc.Descendants("channel").Elements("title").FirstOrDefault()?.Value
                        ?? new Uri(feedUrl).Host;

        foreach (var item in doc.Descendants("item"))
        {
            var title = item.Element("title")?.Value?.Trim();
            var link = item.Element("link")?.Value?.Trim();
            if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(link))
                continue;

            var desc = item.Element("description")?.Value?.Trim();
            var pubDateRaw = item.Element("pubDate")?.Value?.Trim();
            DateTimeOffset? pubDate = DateTimeOffset.TryParse(pubDateRaw, out var parsedDate)
                ? parsedDate.ToUniversalTime()
                : null;

            if (keywords.Count > 0)
            {
                var haystack = $"{title} {desc}".ToLowerInvariant();
                if (!keywords.Any(haystack.Contains))
                    continue;
            }

            if (!Uri.TryCreate(link, UriKind.Absolute, out var uri) ||
                uri.Scheme is not ("http" or "https"))
                continue;

            items.Add(new SourceCitation(
                title,
                uri.ToString(),
                feedTitle,
                pubDate,
                Truncate(StripHtml(desc), 280)));

            if (items.Count >= maxResults)
                break;
        }

        return items;
    }

    private string[] GetConfiguredFeeds(ContentType contentType)
    {
        var sectionKey = contentType == ContentType.Cricket
            ? "Research:CricketFeeds"
            : "Research:IndiaNewsFeeds";

        var configured = configuration.GetSection(sectionKey).GetChildren()
            .Select(c => c.Value)
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Select(v => v!)
            .ToArray();

        if (configured.Length > 0)
            return configured;

        return contentType == ContentType.Cricket ? DefaultCricketFeeds : DefaultIndiaNewsFeeds;
    }

    private static string? StripHtml(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        return System.Text.RegularExpressions.Regex.Replace(input, "<.*?>", string.Empty).Trim();
    }

    private static string? Truncate(string? text, int max) =>
        string.IsNullOrEmpty(text) ? text : (text.Length > max ? text[..max] + "…" : text);
}
