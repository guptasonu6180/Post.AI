using System.Text;
using StoryPoster.Application.Abstractions;
using StoryPoster.Domain.Entities;
using StoryPoster.Domain.Enums;

namespace StoryPoster.Agent;

public sealed record DigestMessage(
    string Subject,
    string PlainTextBody,
    string HtmlBody);

public sealed record DigestSendResult(
    bool Succeeded,
    string ChannelName,
    string? ErrorMessage = null);

public interface IDigestSender
{
    string ChannelName { get; }
    bool IsConfigured { get; }
    Task<DigestSendResult> SendAsync(DigestMessage message, CancellationToken cancellationToken = default);
}

public sealed record DigestDispatchSummary(
    bool Succeeded,
    int ActionLinksCreated,
    IReadOnlyList<DigestSendResult> Results,
    string? SkippedReason = null);

public sealed record ActionLinkInsert(ActionLinkToken Token);

public interface IActionLinkStore
{
    Task AddTokensAsync(IReadOnlyList<ActionLinkToken> tokens, CancellationToken cancellationToken = default);
}

public sealed class DailyDigestService(
    IAgentRepository agentRepo,
    IActionLinkStore actionLinkStore,
    IAiBudgetGuard budgetGuard,
    IKillSwitchGuard killSwitch,
    IEnumerable<IDigestSender> senders,
    IClock clock)
{
    private readonly IReadOnlyList<IDigestSender> _senders = senders.ToList();

    public async Task<DigestDispatchSummary> SendDailyDigestAsync(
        string publicBaseUrl,
        bool ignoreKillSwitch = false,
        CancellationToken cancellationToken = default)
    {
        if (!ignoreKillSwitch && await killSwitch.IsPausedAsync(cancellationToken))
            return new(false, 0, [], "Skipped because automation is paused.");

        var settings = await agentRepo.GetSettingsAsync(cancellationToken);
        if (settings.DigestChannel == DigestChannel.None)
            return new(false, 0, [], "Digest channel is set to None in Settings.");

        var baseUrl = publicBaseUrl.TrimEnd('/');
        var now = clock.UtcNow;

        var ready = await agentRepo.GetEpisodesByStatusAsync(EpisodeApprovalStatus.ReadyForReview, 10, cancellationToken);
        var approved = await agentRepo.GetEpisodesByStatusAsync(EpisodeApprovalStatus.Approved, 10, cancellationToken);
        var scheduled = await agentRepo.GetEpisodesByStatusAsync(EpisodeApprovalStatus.Scheduled, 20, cancellationToken);
        var targets = await agentRepo.GetPublishTargetsAsync(null, 200, cancellationToken);
        var failedCount = targets.Count(t => t.Status is PublishStatus.Failed or PublishStatus.NeedsManualCheck);
        var publishedCount = targets.Count(t => t.Status == PublishStatus.Published);
        var budget = await budgetGuard.GetStatusAsync(cancellationToken);

        var tokensToSave = new List<ActionLinkToken>();
        var linkItems = new List<(Episode Ep, string ApproveUrl, string RejectUrl)>();

        foreach (var ep in ready)
        {
            var (approveRaw, approveHash) = ActionLinkTokenHelper.CreateTokenPair();
            var (rejectRaw, rejectHash) = ActionLinkTokenHelper.CreateTokenPair();

            tokensToSave.Add(new ActionLinkToken
            {
                TokenHash = approveHash,
                EpisodeId = ep.Id,
                IntendedAction = ActionLinkIntent.Approve,
                ExpiresAtUtc = now.AddHours(24),
                CreatedAtUtc = now
            });
            tokensToSave.Add(new ActionLinkToken
            {
                TokenHash = rejectHash,
                EpisodeId = ep.Id,
                IntendedAction = ActionLinkIntent.Reject,
                ExpiresAtUtc = now.AddHours(24),
                CreatedAtUtc = now
            });

            linkItems.Add((ep, $"{baseUrl}/action/{approveRaw}", $"{baseUrl}/action/{rejectRaw}"));
        }

        if (tokensToSave.Count > 0)
            await actionLinkStore.AddTokensAsync(tokensToSave, cancellationToken);

        var subject = $"StoryPoster Daily Summary — {ready.Count} awaiting review";
        var plain = BuildPlainText(ready.Count, approved.Count, scheduled.Count, publishedCount, failedCount, budget, linkItems, baseUrl);
        var html = BuildHtml(ready.Count, approved.Count, scheduled.Count, publishedCount, failedCount, budget, linkItems, baseUrl);
        var msg = new DigestMessage(subject, plain, html);

        var wantedChannels = settings.DigestChannel switch
        {
            DigestChannel.Email => ["Email"],
            DigestChannel.Telegram => ["Telegram"],
            DigestChannel.Both => ["Email", "Telegram"],
            _ => Array.Empty<string>()
        };

        var results = new List<DigestSendResult>();
        foreach (var ch in wantedChannels)
        {
            var sender = _senders.FirstOrDefault(s => string.Equals(s.ChannelName, ch, StringComparison.OrdinalIgnoreCase));
            if (sender is null || !sender.IsConfigured)
            {
                results.Add(new(false, ch, $"{ch} sender is not configured (add credentials via User Secrets)."));
                continue;
            }

            results.Add(await sender.SendAsync(msg, cancellationToken));
        }

        return new(results.Any(r => r.Succeeded), tokensToSave.Count, results);
    }

    private static string BuildPlainText(
        int readyCount,
        int approvedCount,
        int scheduledCount,
        int publishedCount,
        int failedCount,
        AiBudgetStatus budget,
        List<(Episode Ep, string ApproveUrl, string RejectUrl)> items,
        string baseUrl)
    {
        var sb = new StringBuilder();
        sb.AppendLine("StoryPoster Daily Summary");
        sb.AppendLine($"Ready for review: {readyCount} | Approved: {approvedCount} | Scheduled: {scheduledCount}");
        sb.AppendLine($"Published targets: {publishedCount} | Failed/Needs check: {failedCount}");
        sb.AppendLine($"AI spend today: ${budget.TodaySpendUsd:F4} / ${budget.DailyLimitUsd:F2}");
        sb.AppendLine($"AI spend this month: ${budget.MonthSpendUsd:F4} / ${budget.MonthlyLimitUsd:F2}");
        sb.AppendLine();

        if (items.Count > 0)
        {
            sb.AppendLine("Pending Approvals (links expire in 24h, single-use):");
            foreach (var (ep, approveUrl, rejectUrl) in items)
            {
                sb.AppendLine($"- {ep.CaptionTitle} (Part {ep.PartNumber}, {ep.ScheduledLocalDateTime:yyyy-MM-dd HH:mm} IST)");
                sb.AppendLine($"  Approve: {approveUrl}");
                sb.AppendLine($"  Reject:  {rejectUrl}");
            }
        }
        else
        {
            sb.AppendLine("No videos waiting for approval right now.");
        }

        sb.AppendLine();
        sb.AppendLine($"Open Review Queue: {baseUrl}/review");
        return sb.ToString();
    }

    private static string BuildHtml(
        int readyCount,
        int approvedCount,
        int scheduledCount,
        int publishedCount,
        int failedCount,
        AiBudgetStatus budget,
        List<(Episode Ep, string ApproveUrl, string RejectUrl)> items,
        string baseUrl)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<div style='font-family:Segoe UI,Arial,sans-serif;max-width:600px;color:#111;'>");
        sb.AppendLine("<h2>StoryPoster Daily Summary</h2>");
        sb.AppendLine($"<p><strong>Ready for review:</strong> {readyCount} &nbsp;|&nbsp; <strong>Approved:</strong> {approvedCount} &nbsp;|&nbsp; <strong>Scheduled:</strong> {scheduledCount}<br/>");
        sb.AppendLine($"<strong>Published:</strong> {publishedCount} &nbsp;|&nbsp; <strong>Failed/Needs check:</strong> {failedCount}<br/>");
        sb.AppendLine($"<strong>AI spend today:</strong> ${budget.TodaySpendUsd:F4} / ${budget.DailyLimitUsd:F2} &nbsp;|&nbsp; <strong>Month:</strong> ${budget.MonthSpendUsd:F4} / ${budget.MonthlyLimitUsd:F2}</p>");

        if (items.Count > 0)
        {
            sb.AppendLine("<h3>Pending Approvals (single-use, 24h expiry)</h3><ul>");
            foreach (var (ep, approveUrl, rejectUrl) in items)
            {
                var title = System.Net.WebUtility.HtmlEncode(ep.CaptionTitle);
                sb.AppendLine($"<li style='margin-bottom:10px;'><strong>{title}</strong> (Part {ep.PartNumber}, {ep.ScheduledLocalDateTime:yyyy-MM-dd HH:mm} IST)<br/>");
                sb.AppendLine($"<a href='{approveUrl}' style='color:#15803d;font-weight:600;'>Approve</a> &nbsp;|&nbsp; ");
                sb.AppendLine($"<a href='{rejectUrl}' style='color:#b91c1c;font-weight:600;'>Reject</a></li>");
            }
            sb.AppendLine("</ul>");
        }
        else
        {
            sb.AppendLine("<p>No videos waiting for approval right now.</p>");
        }

        sb.AppendLine($"<p><a href='{baseUrl}/review'>Open Review Queue →</a></p>");
        sb.AppendLine("</div>");
        return sb.ToString();
    }
}
