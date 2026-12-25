using System.Net;
using System.Net.Http.Json;
using System.Net.Mail;
using Microsoft.Extensions.Configuration;
using StoryPoster.Agent;
using StoryPoster.Domain.Entities;
using StoryPoster.Infrastructure.Persistence;

namespace StoryPoster.Infrastructure.Services;

public sealed class ActionLinkStore(StoryPosterDbContext dbContext) : IActionLinkStore
{
    public async Task AddTokensAsync(IReadOnlyList<ActionLinkToken> tokens, CancellationToken cancellationToken = default)
    {
        await dbContext.ActionLinkTokens.AddRangeAsync(tokens, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
    }
}

public sealed class SmtpEmailDigestSender(IConfiguration configuration) : IDigestSender
{
    public string ChannelName => "Email";
    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(Host) &&
        !string.IsNullOrWhiteSpace(FromAddress) &&
        !string.IsNullOrWhiteSpace(ToAddress);

    private string? Host => configuration["Notifications:Smtp:Host"];
    private int Port => int.TryParse(configuration["Notifications:Smtp:Port"], out var p) ? p : 587;
    private string? Username => configuration["Notifications:Smtp:Username"];
    private string? Password => configuration["Notifications:Smtp:Password"];
    private string? FromAddress => configuration["Notifications:Smtp:FromAddress"];
    private string? ToAddress => configuration["Notifications:Smtp:ToAddress"];
    private bool UseSsl => !bool.TryParse(configuration["Notifications:Smtp:UseSsl"], out var ssl) || ssl;

    public async Task<DigestSendResult> SendAsync(DigestMessage message, CancellationToken cancellationToken = default)
    {
        if (!IsConfigured)
            return new(false, ChannelName, "SMTP settings are missing (Notifications:Smtp:Host/FromAddress/ToAddress).");

        try
        {
            using var client = new SmtpClient(Host!, Port)
            {
                EnableSsl = UseSsl,
                Credentials = !string.IsNullOrWhiteSpace(Username)
                    ? new NetworkCredential(Username, Password ?? "")
                    : CredentialCache.DefaultNetworkCredentials
            };

            using var mail = new MailMessage(FromAddress!, ToAddress!, message.Subject, message.HtmlBody)
            {
                IsBodyHtml = true
            };
            mail.AlternateViews.Add(AlternateView.CreateAlternateViewFromString(message.PlainTextBody, null, "text/plain"));

            await client.SendMailAsync(mail, cancellationToken);
            return new(true, ChannelName);
        }
        catch (Exception ex)
        {
            return new(false, ChannelName, ex.Message);
        }
    }
}

public sealed class TelegramDigestSender(HttpClient httpClient, IConfiguration configuration) : IDigestSender
{
    public string ChannelName => "Telegram";
    public bool IsConfigured => !string.IsNullOrWhiteSpace(BotToken) && !string.IsNullOrWhiteSpace(ChatId);

    private string? BotToken => configuration["Notifications:Telegram:BotToken"];
    private string? ChatId => configuration["Notifications:Telegram:ChatId"];

    public async Task<DigestSendResult> SendAsync(DigestMessage message, CancellationToken cancellationToken = default)
    {
        if (!IsConfigured)
            return new(false, ChannelName, "Telegram settings missing (Notifications:Telegram:BotToken/ChatId).");

        try
        {
            var url = $"https://api.telegram.org/bot{BotToken}/sendMessage";
            var payload = new
            {
                chat_id = ChatId,
                text = message.PlainTextBody,
                disable_web_page_preview = true
            };

            using var resp = await httpClient.PostAsJsonAsync(url, payload, cancellationToken);
            if (!resp.IsSuccessStatusCode)
            {
                var err = await resp.Content.ReadAsStringAsync(cancellationToken);
                return new(false, ChannelName, $"Telegram API {(int)resp.StatusCode}: {err}");
            }

            return new(true, ChannelName);
        }
        catch (Exception ex)
        {
            return new(false, ChannelName, ex.Message);
        }
    }
}
