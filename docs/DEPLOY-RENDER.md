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
| `Platform__DemoEnabled` | `true` (shows "View the live demo" on the sign-in page: a read-only sample practice) |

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

- Move to a paid plan with a persistent disk mounted at `/app/data`, so accounts and encryption keys survive restarts.
- Set `Smtp__*` for real email and the WhatsApp settings from [WHATSAPP-TESTING.md](WHATSAPP-TESTING.md) as secret environment variables in Render, never in the repo.
- On the portal's Network page, check that "your address" shows your real internet address, not a 10.x address, before you turn on the office network rule.
