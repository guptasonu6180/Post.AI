using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using StoryPoster.Infrastructure.Persistence;

namespace StoryPoster.Web.Endpoints;

public static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/auth/setup", async (
            HttpContext http,
            IAntiforgery antiforgery,
            UserManager<ApplicationUser> userManager,
            SignInManager<ApplicationUser> signInManager) =>
        {
            await antiforgery.ValidateRequestAsync(http);

            // Single-owner app: permanently disable setup once an account exists.
            if (await userManager.Users.AnyAsync())
                return Results.Redirect("/login?error=setup_closed");

            var form = await http.Request.ReadFormAsync();
            var email = form["email"].ToString().Trim();
            var displayName = form["displayName"].ToString().Trim();
            var password = form["password"].ToString();
            var confirmPassword = form["confirmPassword"].ToString();

            if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
                return Results.Redirect("/setup?error=missing_fields");

            if (!string.Equals(password, confirmPassword, StringComparison.Ordinal))
                return Results.Redirect("/setup?error=password_mismatch");

            var user = new ApplicationUser
            {
                UserName = email,
                Email = email,
                EmailConfirmed = true,
                DisplayName = string.IsNullOrWhiteSpace(displayName) ? "Owner" : displayName
            };

            var result = await userManager.CreateAsync(user, password);
            if (!result.Succeeded)
            {
                var err = Uri.EscapeDataString(string.Join(" ", result.Errors.Select(e => e.Description)));
                return Results.Redirect($"/setup?error={err}");
            }

            await signInManager.SignInAsync(user, isPersistent: true);
            return Results.Redirect("/");
        });

        app.MapPost("/auth/login", async (
            HttpContext http,
            IAntiforgery antiforgery,
            SignInManager<ApplicationUser> signInManager) =>
        {
            await antiforgery.ValidateRequestAsync(http);

            var form = await http.Request.ReadFormAsync();
            var email = form["email"].ToString().Trim();
            var password = form["password"].ToString();
            var rememberMe = form["rememberMe"].ToString().Equals("on", StringComparison.OrdinalIgnoreCase)
                             || form["rememberMe"].ToString().Equals("true", StringComparison.OrdinalIgnoreCase);

            if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
                return Results.Redirect("/login?error=missing_credentials");

            var result = await signInManager.PasswordSignInAsync(
                email,
                password,
                isPersistent: rememberMe,
                lockoutOnFailure: true);

            if (result.Succeeded)
                return Results.Redirect("/");

            if (result.IsLockedOut)
                return Results.Redirect("/login?error=locked_out");

            return Results.Redirect("/login?error=invalid_credentials");
        });

        app.MapPost("/auth/logout", async (
            HttpContext http,
            IAntiforgery antiforgery,
            SignInManager<ApplicationUser> signInManager) =>
        {
            await antiforgery.ValidateRequestAsync(http);
            await signInManager.SignOutAsync();
            return Results.Redirect("/login");
        });

        return app;
    }
}
