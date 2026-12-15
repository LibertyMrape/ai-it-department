# Notes for AI coding agents

Read these before changing Vaultline.

- **Colours and UI:** follow [docs/DESIGN.md](docs/DESIGN.md). Use the theme tokens in `web/src/index.css`; don't hard-code colours. Keep the corporate scheme: navy, cool greys, one teal accent, and green, amber and red for status only.
- **Security:** follow [docs/SECURITY.md](docs/SECURITY.md). Fixes must never ask for, show or store a password.
- **Build:** `dotnet build -c Release` (warnings are errors) and `dotnet test -c Release`. For the portal, `cd web && npm ci && npm run build`, which writes to `src/AiItDepartment.Api/wwwroot/app`.
- **Name:** the product is called Vaultline. Read it from `Brand.Name` (C#) or `BRAND` (portal), never type it out.
