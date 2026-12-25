# StoryPoster

Batch short-video creation, approval, and multi-platform scheduling studio built on **.NET 10 LTS**, **ASP.NET Core Blazor**, **EF Core + SQL Server**, **Hangfire**, and **FFmpeg**.

## Current Status
**Phase 1 — Foundation & Database** is complete and verified.

### What's included in Phase 1
- Clean modular solution pinned to **.NET 10 LTS** (`global.json`, central versions in `Directory.Packages.props`).
- **Domain model & content guardrails** (`StoryPoster.Domain`):
  - `Series`, `Episode`, `EpisodeScene`, `EpisodeAsset`, `EpisodeSource`, `EpisodeApproval`, `MusicTrack`, `SocialAccount`, `PublishTarget`, `PublishAttempt`, `GenerationJobLog`, `AppNotification`.
  - `ScheduleSlotCalculator` (`Asia/Kolkata` local slots → UTC).
  - `ContentHashCalculator` + automatic approval revocation when approved content changes.
  - Content rules enforced in `Episode.CanApprove`: Mythology requires source note + tradition type; Cricket & India News require verified source links; final video required.
- **Provider & publisher abstractions** (`StoryPoster.Application`, `StoryPoster.Publishing.Abstractions`):
  - `IScriptGenerator`, `IVoiceGenerator`, `IImageGenerator`, `ISourceResearcher`, `IMediaStorage`, `ITokenProtector`, `INotificationService`, `ISocialPublisher`.
  - `EpisodeApprovalService` and `PublishGuard` (blocks unapproved, disabled, already-published, or ambiguous `NeedsManualCheck` targets).
- **Persistence & security** (`StoryPoster.Infrastructure`):
  - EF Core 10 + SQL Server (`InitialCreate` migration applied to `MSSQLLocalDB`).
  - Unique constraints enforcing *never post twice* (`(EpisodeId, SocialAccountId)` and `IdempotencyKey`).
  - ASP.NET Core **Data Protection** keys persisted to SQL Server (`DataProtectionKeys`) + `DataProtectionTokenProtector` for encrypting OAuth tokens at rest.
  - `LocalMediaStorage` with path-traversal protection.
- **Web app shell** (`StoryPoster.Web`):
  - Single-owner locked setup (`/setup`), cookie sign-in (`/login`), explicit antiforgery validation on `/auth/*` endpoints.
  - Hangfire SQL Server storage + server + authenticated `/hangfire` dashboard.
  - Live SQL-backed Dashboard (`/`) and navigation shell for Phases 2–8.

## Run Locally (Windows)

```powershell
# 1. Start LocalDB (if not already running)
sqllocaldb start MSSQLLocalDB

# 2. Run unit tests
dotnet test StoryPoster.sln

# 3. Apply migrations (Development mode also runs migrations automatically on startup)
dotnet tool restore
dotnet ef database update --project src/StoryPoster.Infrastructure --startup-project src/StoryPoster.Web

# 4. Run the web app
dotnet run --project src/StoryPoster.Web
```

Then open the URL printed by Kestrel (e.g., `https://localhost:7xxx`):
1. First visit redirects to **`/setup`** to create your single owner account. Once created, `/setup` is permanently locked.
2. You'll land on the **Dashboard** (`/`).
3. Background job dashboard is at **`/hangfire`** (requires sign-in).
4. Health check is at **`/health`**.

## Secrets Policy
Never store API keys, OAuth client secrets, or connection strings with passwords in `appsettings.json` or Git. Use .NET User Secrets locally:

```powershell
dotnet user-secrets set "KeyName" "Value" --project src/StoryPoster.Web
```

## Next Phase
**Phase 2 — Series Planner & Script Workflow**: `IScriptGenerator` (+ deterministic Mock provider & chosen live LLM provider), Series creation wizard (topic, content type, EN/HI, part count, start date, 10:00 & 20:00 IST), mythology source-note guardrails, and script editor/regeneration.
