# Test deployment on Render

Vaultline runs on Render from the repo's `Dockerfile`. Vercel can't host it, because the backend is a .NET server with a database file.

## Settings used

| Setting | Value |
|---|---|
| Runtime | Docker, `./Dockerfile` |
| Plan | Free (sleeps after a quiet spell; data resets on restart) |
| Region | Frankfurt (closest to Zimbabwe) |
| Health check | `/api/health` |
| `PORT` | `8080` |
| `ForwardedHeaders__KnownNetworks__0` | `10.0.0.0/8` (trusts Render's proxy so Vaultline sees each visitor's real address) |
| `Platform__PublicUrl` | the service's onrender.com address |

## Before a real customer uses it

- Move to a paid plan with a persistent disk mounted at `/app/data`, so accounts and encryption keys survive restarts.
- Set `Smtp__*` for real email and the WhatsApp settings from [WHATSAPP-TESTING.md](WHATSAPP-TESTING.md) as secret environment variables in Render, never in the repo.
- On the portal's Network page, check that "your address" shows your real internet address, not a 10.x address, before you turn on the office network rule.
