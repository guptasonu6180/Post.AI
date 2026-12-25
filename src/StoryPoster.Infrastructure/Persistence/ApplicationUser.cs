using Microsoft.AspNetCore.Identity;

namespace StoryPoster.Infrastructure.Persistence;

public class ApplicationUser : IdentityUser
{
    public string? DisplayName { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
