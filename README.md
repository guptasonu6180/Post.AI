# StoryPoster

Batch short-video creation, approval, AI management, and multi-platform scheduling studio built on **.NET 10 LTS**, **ASP.NET Core Blazor**, **EF Core + SQL Server**, **Hangfire**, and **FFmpeg**.

## All 8 Phases Complete
1. **Foundation & DB** — `.NET 10 LTS`, EF Core 10 + SQL Server, single-owner locked `/setup` & `/login`, ASP.NET Core Data Protection token encryption, Hangfire `/hangfire` dashboard, hard *never post twice* unique constraints.
2. **AI Manager & Series/Script Workflow** — `Channel` & BCP-47 `LanguageProfile` (`en-IN`, `hi-IN`), global **Pause All Automation** kill switch, IST daily/monthly AI budget guard (`AiSpendLedger`), 8 allow-listed tool handlers, swappable **Mock / Claude / Gemini** providers, `/series` wizard, `/series/{id}` script editor, `/agent` audit center, `/settings`.
3. **Voice, Images & Asset Pipeline** — `Mock` + **Azure AI Speech** (`en-IN` / `hi-IN`) TTS, `Mock` + **OpenAI** vertical image generation, versioned assets with SHA-256 hashing, per-scene regeneration, `/media/{assetId}` authenticated preview.
4. **FFmpeg 1080×1920 MP4 + Captions** — `libass` + HarfBuzz Devanagari-safe `.ass` captions, Ken Burns motion presets, licensed background music library (`/music`) with ducking, H.264 `yuv420p` 30 fps AAC 48 kHz `+faststart`.
5. **Review Studio, IST Calendar & Daily Digest** — `/review` batch approval queue with `ApprovedContentHash` locking & audit trail, `/calendar` grouped by `Asia/Kolkata`, `/jobs` spend/alert monitor, Email (SMTP) & Telegram daily digest (21:00 IST) with single-use 24h approve/reject links (`/action/{token}`).
6. **YouTube Shorts & Analytics Plug-in** — Official OAuth 2.0 (`/oauth/youtube/*`), resumable `videos.insert` with `status.containsSyntheticMedia = true`, YouTube Analytics API v2, `PublishWorkerJob` (every minute, atomic SQL claim, exponential backoff, `NeedsManualCheck` safety).
7. **Instagram & Facebook Reels Plug-ins + Cloudflare R2** — Official Meta Graph API `v27.0` (`/oauth/meta/*`), async Reels container polling, 3-phase Facebook Page Reels upload, `is_ai_generated = true`, pure-managed AWS SigV4 presigned URLs for Cloudflare R2.
8. **Weekly AI Strategy + Cricket & India News Mode** — `RssSourceResearcher` (mandatory source link verification before approval; never invents scores/quotes), `WeeklyStrategyService` (Mondays 08:00 IST), and [DEPLOYMENT.md](DEPLOYMENT.md).

## Run Locally (Windows)

```powershell
sqllocaldb start MSSQLLocalDB
dotnet test StoryPoster.sln
dotnet run --project src/StoryPoster.Web --launch-profile https
```

Open **`https://localhost:7106`** (first visit creates your one-time owner account at `/setup`).

## Secrets Policy
All keys live in **.NET User Secrets** (dev) or **environment variables** (prod) — never in Git or `appsettings.json`. See [DEPLOYMENT.md](DEPLOYMENT.md) for the complete environment variable reference and always-on Linux VPS guide.
