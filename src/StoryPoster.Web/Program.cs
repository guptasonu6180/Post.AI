using Hangfire;
using Hangfire.SqlServer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using StoryPoster.Agent;
using StoryPoster.Application;
using StoryPoster.Infrastructure;
using StoryPoster.Infrastructure.Persistence;
using StoryPoster.Infrastructure.Services;
using StoryPoster.Media;
using StoryPoster.Providers.AI;
using StoryPoster.Publishing.Meta;
using StoryPoster.Publishing.YouTube;
using StoryPoster.Web.Components;
using StoryPoster.Web.Endpoints;
using StoryPoster.Web.Jobs;
using StoryPoster.Web.Security;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString(StoryPoster.Infrastructure.DependencyInjection.DefaultConnectionName)
    ?? throw new InvalidOperationException($"Connection string '{StoryPoster.Infrastructure.DependencyInjection.DefaultConnectionName}' is not configured.");

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddMediaPipeline(builder.Configuration);
builder.Services.AddAgent();
builder.Services.AddAiProviders();
builder.Services.AddYouTubePublisher();
builder.Services.AddMetaPublishers();
builder.Services.AddScoped<PublishWorkerJob>();
builder.Services.AddScoped<ActionLinkProcessor>();

builder.Services.AddIdentityCore<ApplicationUser>(options =>
    {
        options.Password.RequireDigit = true;
        options.Password.RequireLowercase = true;
        options.Password.RequireUppercase = true;
        options.Password.RequireNonAlphanumeric = true;
        options.Password.RequiredLength = 10;
        options.User.RequireUniqueEmail = true;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    })
    .AddEntityFrameworkStores<StoryPosterDbContext>()
    .AddSignInManager()
    .AddDefaultTokenProviders();

builder.Services.AddHangfire(config => config
    .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
    .UseSimpleAssemblyNameTypeSerializer()
    .UseRecommendedSerializerSettings()
    .UseSqlServerStorage(connectionString, new SqlServerStorageOptions
    {
        CommandBatchMaxTimeout = TimeSpan.FromMinutes(5),
        SlidingInvisibilityTimeout = TimeSpan.FromMinutes(5),
        QueuePollInterval = TimeSpan.FromSeconds(15),
        UseRecommendedIsolationLevel = true,
        DisableGlobalLocks = true,
        SchemaName = "hangfire",
        PrepareSchemaIfNecessary = true
    }));

builder.Services.AddAuthentication(IdentityConstants.ApplicationScheme)
    .AddIdentityCookies();

builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/login";
    options.AccessDeniedPath = "/login";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.ExpireTimeSpan = TimeSpan.FromDays(14);
    options.SlidingExpiration = true;
});

builder.Services.AddAuthorization();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddAntiforgery();

builder.Services.AddHangfireServer(options =>
{
    options.WorkerCount = Math.Max(2, Environment.ProcessorCount / 2);
    options.Queues = ["default", "generation", "publishing"];
});

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

builder.Services.AddHealthChecks();

var app = builder.Build();

// Apply pending EF Core migrations and seed default channel/languages/settings.
if (app.Environment.IsDevelopment())
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<StoryPosterDbContext>();
    await db.Database.MigrateAsync();
    await StoryPosterSeed.SeedDefaultsAsync(db);
}
else
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}

// Schedule daily digest job in Asia/Kolkata (respects the global Kill Switch at runtime).
using (var jobScope = app.Services.CreateScope())
{
    var recurringJobs = jobScope.ServiceProvider.GetRequiredService<IRecurringJobManager>();
    var digestBaseUrl = app.Configuration["StoryPoster:PublicBaseUrl"] ?? "https://localhost:7106";
    var istZone = StoryPoster.Domain.Services.ScheduleSlotCalculator.ResolveTimeZone("Asia/Kolkata");
    recurringJobs.AddOrUpdate<DailyDigestService>(
        "daily-digest",
        svc => svc.SendDailyDigestAsync(digestBaseUrl, false, CancellationToken.None),
        "0 21 * * *",
        new RecurringJobOptions { TimeZone = istZone });

    recurringJobs.AddOrUpdate<PublishWorkerJob>(
        "publish-due-targets",
        job => job.ProcessDueTargetsAsync(CancellationToken.None),
        "* * * * *",
        new RecurringJobOptions { TimeZone = istZone });

    recurringJobs.AddOrUpdate<WeeklyStrategyService>(
        "weekly-strategy",
        svc => svc.GenerateWeeklyRecommendationsAsync(null, false, CancellationToken.None),
        "0 8 * * 1",
        new RecurringJobOptions { TimeZone = istZone });
}

app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

app.MapHealthChecks("/health");
app.MapAuthEndpoints();
app.MapActionLinkEndpoints();
app.MapMediaEndpoints();
app.MapYouTubeOAuthEndpoints();
app.MapMetaOAuthEndpoints();

app.UseHangfireDashboard("/hangfire", new DashboardOptions
{
    Authorization = [new AuthenticatedDashboardAuthorizationFilter()],
    DashboardTitle = "StoryPoster Background Jobs"
});

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
