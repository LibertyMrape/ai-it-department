# Test deployment on Render

Vaultline runs on Render from the repo's `Dockerfile`. Vercel can't host it, because the backend is a .NET server with a database file.

## Settings used

| Setting | Value |
|---|---|
| Runtime | Docker, `./Dockerfile` |
| Plan | Free (sleeps after a quiet spell) |
| `DATABASE_URL` | a PostgreSQL address (see below), so accounts and sign-ins survive restarts |
| Region | Frankfurt (closest to Zimbabwe) |
| Health check | `/api/health` |
| `PORT` | `8080` |
| `ForwardedHeaders__KnownNetworks__0` | `10.0.0.0/8` (trusts Render's proxy so Vaultline sees each visitor's real address) |
| `Platform__PublicUrl` | the service's onrender.com address |
| `Platform__DemoEnabled` | `true` (shows "View the live demo" on the sign-in page: a read-only sample practice) |

## Keeping accounts across restarts

Render's free web services have no lasting disk, so with the default SQLite file every restart or deploy wipes accounts and signs everyone out. Set `DATABASE_URL` to a PostgreSQL address (`postgres://user:password@host:5432/database`) and Vaultline keeps its data and its sign-in encryption keys in that database instead. The tables are created on first start.

- Render allows one free PostgreSQL database per workspace, and it expires 30 days after creation (14 more days to upgrade before it is deleted).
- Supabase's free PostgreSQL has no expiry date but pauses after a week without use; add `?sslmode=require` to its address.
- On PostgreSQL, Vaultline keeps all its tables in its own `vaultline` schema, never in `public`, so Supabase's web API does not publish them.
- Add `DATABASE_URL` as a secret environment variable in Render. Never commit it.

## Turning the AI on

Vaultline's AI (the AI assistant page, AI answers in Ask IT and the public chat) needs an AI provider key. Without one it still works, using its built-in rules, and the portal shows "AI off".

1. Create an API key with any OpenAI-compatible provider (OpenAI, Google Gemini, Groq, OpenRouter and others).
2. In Render, open the service, then **Environment**, and add these as environment variables. Never paste the key into a chat, an issue or the repo.

| Variable | Value |
|---|---|
| `OPENAI_API_KEY` | your provider's key |
| `OPENAI_BASE_URL` | only if not OpenAI, for example `https://generativelanguage.googleapis.com/v1beta/openai` for Gemini or `https://api.groq.com/openai/v1` for Groq |
| `OPENAI_MODEL` | only if not `gpt-4o-mini`, for example `gemini-2.0-flash` or `llama-3.3-70b-versatile` |

3. Save. Render restarts the service, and the portal's top bar then shows "AI on".

Password and sign-in questions always get Vaultline's fixed, reviewed answer and never go to the AI model. The AI also never chooses which fixes are offered or whether a request is flagged as suspicious: those stay rule-based.

## Before a real customer uses it

- Use a paid PostgreSQL plan (or a paid plan with a persistent disk mounted at `/app/data`), with backups.
- Set `Smtp__*` for real email and the WhatsApp settings from [WHATSAPP-TESTING.md](WHATSAPP-TESTING.md) as secret environment variables in Render, never in the repo.
- On the portal's Network page, check that "your address" shows your real internet address, not a 10.x address, before you turn on the office network rule.
