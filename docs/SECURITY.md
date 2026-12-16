# Security in Vaultline

## Accounts and sessions
- ASP.NET Core Identity with strong password rules; 5 failed sign-ins lock the account for 15 minutes and alert the practice's approvers.
- Sign-in cookie `__Host-aiit`: HTTPS only, SameSite Strict, 8-hour sliding expiry. Sessions are re-checked every 5 minutes, so a password change or removal signs people out.
- Every change needs an anti-forgery token (`X-CSRF-TOKEN`).
- Sign-in failures always give the same message, so they don't reveal which emails exist.

## Who can do what
- Staff: ask for help, run safe fixes, see their own requests.
- IT approver: approve fixes, see alerts, audit log, sites, offices and reports.
- Owner: everything, plus team, billing, settings, export and delete. Owners are never locked out by the premises rule.
- Every query is filtered by the signed-in person's organisation.

## Premises-only sign-in
- When switched on, staff (and optionally approvers) are refused unless their address is in the practice's allowed networks.
- Behind a proxy, only proxies listed in `ForwardedHeaders` are trusted for the real address.

## Fixes without passwords
- Staff never see, type or receive an admin password. Fixes that need admin rights are approved by the practice's IT approver and run by the office agent under its own service identity.
- The agent only runs fixes from a fixed list, runs programs directly (never through a shell), validates parameters, and refuses elevated fixes unless the customer's admin started it with `--allow-elevated-fixes`.
- Every request, approval, result and undo is in the audit log.

## Data
- SQLite database in `DataDirectory`. Alert email and WhatsApp numbers are encrypted with ASP.NET Data Protection; keys are stored in `DataDirectory/keys` (or the `data_protection_keys` table when `DATABASE_URL` is set), so back them up and protect them.
- Office agent tokens are shown once and stored only as SHA-256 hashes; they can be rotated or revoked.
- Owners can export all data or delete the practice.

## Web
- Strict Content-Security-Policy (`script-src 'self'`), X-Frame-Options DENY, nosniff, Referrer-Policy, Permissions-Policy, HSTS outside development.
- Rate limits on sign-in, the portal, help requests, checks, the agent and the WhatsApp webhook.
- Website checks refuse private, loopback and link-local addresses (SSRF guard).

## WhatsApp
- Only Meta's test number or a separate business number sends messages; never a personal number.
- The webhook checks Meta's `X-Hub-Signature-256` signature, ignores messages for other numbers, only answers the number saved in a practice's Settings, and answers each message once.
- Access token, app secret and verify token come from the environment or user secrets only.

## Secrets
- None are committed. Use `dotnet user-secrets` locally and environment variables on servers. See `.env.example`.

## Reporting a problem
Contact the repository owner privately rather than opening a public issue.
