using Microsoft.AspNetCore.DataProtection;
using StoryPoster.Application.Abstractions;

namespace StoryPoster.Infrastructure.Security;

public sealed class DataProtectionTokenProtector(IDataProtectionProvider provider) : ITokenProtector
{
    private const string Purpose = "StoryPoster.SocialTokens.v1";
    private readonly IDataProtector _protector = provider.CreateProtector(Purpose);

    public string Protect(string plaintext)
    {
        ArgumentException.ThrowIfNullOrEmpty(plaintext);
        return _protector.Protect(plaintext);
    }

    public string Unprotect(string protectedText)
    {
        ArgumentException.ThrowIfNullOrEmpty(protectedText);
        return _protector.Unprotect(protectedText);
    }
}
