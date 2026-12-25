# StoryPoster — Always-On Deployment Guide

Running StoryPoster on your Windows PC is ideal during batch creation & testing. To guarantee **10:00 & 20:00 Asia/Kolkata** publishing even when your PC is asleep or you're at work, deploy to a small always-on server.

## Recommended Low-Cost Production Setup (~\$6–\$18 / mo)
- **Host:** Small Linux VPS (2 vCPU, 4 GB RAM, Ubuntu 24.04 LTS)
- **Database:** SQL Server Express 2025 container (free up to 50 GB/DB) or Azure SQL Serverless
- **Reverse Proxy + HTTPS:** Caddy (automatic Let's Encrypt TLS for OAuth callbacks & `/action/{token}` links)
- **Media Storage:** Cloudflare R2 free tier (10 GB, \$0 egress) with a 7-day lifecycle delete rule on `publish-temp/`
- **Fonts & Video:** `ffmpeg` (with `libass` + `harfbuzz`) + `fonts-noto-core` (`Noto Sans Devanagari`)

## Required Server Packages (Ubuntu)
```bash
sudo apt-get update && sudo apt-get install -y ffmpeg fonts-noto-core caddy
```

## Required Production Environment Variables
Never commit secrets to `appsettings.json` or Git. Configure via systemd environment file, Docker `.env` (gitignored), or a secret vault:

```env
ASPNETCORE_ENVIRONMENT=Production
ConnectionStrings__DefaultConnection=Server=sql,1433;Database=StoryPosterDb;User Id=sa;Password=<STRONG_PASSWORD>;TrustServerCertificate=True;
StoryPoster__PublicBaseUrl=https://studio.yourdomain.com

# AI Manager / Script / Voice / Image (configure whichever you use)
AiProviders__Anthropic__ApiKey=sk-ant-...
AiProviders__Gemini__ApiKey=AIza...
AiProviders__AzureSpeech__Key=...
AiProviders__AzureSpeech__Region=centralindia
AiProviders__OpenAI__ApiKey=sk-...

# Daily Digest (Email and/or Telegram)
Notifications__Telegram__BotToken=...
Notifications__Telegram__ChatId=...
Notifications__Smtp__Host=smtp.gmail.com
Notifications__Smtp__Port=587
Notifications__Smtp__Username=...
Notifications__Smtp__Password=...
Notifications__Smtp__FromAddress=...
Notifications__Smtp__ToAddress=...

# Official Social OAuth & Cloudflare R2
OAuth__YouTube__ClientId=...
OAuth__YouTube__ClientSecret=...
OAuth__Meta__AppId=...
OAuth__Meta__AppSecret=...
OAuth__Meta__GraphVersion=v27.0
Storage__R2__AccountId=...
Storage__R2__BucketName=storyposter-media
Storage__R2__AccessKeyId=...
Storage__R2__SecretAccessKey=...
```

## OAuth Production Redirect URIs
Update these once your domain is live:
- **Google Cloud Console:** `https://studio.yourdomain.com/oauth/youtube/callback`
  *(Remember: set OAuth Publishing Status to **In Production** to prevent 7-day refresh token expiration!)*
- **Meta Developer App:** `https://studio.yourdomain.com/oauth/meta/callback`
  *(Remember: Development Mode covers your own role-assigned accounts; serving external users requires Business Verification + App Review.)*

## Production Database Migrations
In Production mode, migrations do not run automatically on boot. Apply explicitly during deploy:
```bash
dotnet ef database update --project src/StoryPoster.Infrastructure --startup-project src/StoryPoster.Web
```

## Operational Checklist
- Verify `/health` returns `200 Healthy`.
- Confirm Hangfire recurring jobs exist at `/hangfire`:
  - `publish-due-targets` (`* * * * *`, `Asia/Kolkata`)
  - `daily-digest` (`0 21 * * *`, `Asia/Kolkata`)
  - `weekly-strategy` (`0 8 * * 1`, `Asia/Kolkata`)
- Test the top-bar **Pause All Automation** toggle once after deploy.
- Confirm daily & monthly AI spend limits are configured in `/settings`.
- Enable automated daily backups of SQL Server + `App_Data/media`.
