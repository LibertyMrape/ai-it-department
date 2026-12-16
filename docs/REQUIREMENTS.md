# Vaultline requirements and status

Status as of the `feature/pitch-ready-platform` branch. **Done** means built and covered by automated tests.

## What practices asked for

| # | Requirement | Status | Where |
|---|---|---|---|
| 1 | Sign up, sign in, sign out, change password, lockout after repeated failures | Done | `Platform/AuthEndpoints.cs` |
| 2 | Roles: owner, IT approver, staff; staff can't reach admin pages or APIs | Done | `Platform/Access.cs` |
| 3 | Each practice sees only its own data | Done | every query filters on the organisation; tested |
| 4 | Staff can only sign in from the practice's own network | Done | `PremisesNetwork`, checked on every request |
| 5 | Staff can ask IT questions in plain language and get answers or a suggested fix | Done | `Platform/Helpdesk.cs`, Help page |
| 6 | The same question repeated within a period is flagged as suspicious and alerts admins at once | Done | default 3 in 60 minutes, adjustable in Settings |
| 7 | Admins see an audit log of sign-ins, fixes, approvals and settings | Done | Audit page, `AuditLog` |
| 8 | Safe one-click fixes for non-technical staff, without giving them IT powers | Done | `Core/Fixes`, Fixes page |
| 9 | Fixes needing admin rights are handled professionally, with no admin password shared | Done | approver sign-off; the agent's own service identity does the work; undo where possible |
| 10 | Professional admin dashboard | Done | React + shadcn/ui portal, 13 pages |
| 11 | Scheduled website security checks with history | Done | `MonitoringScheduler` |
| 12 | Office network monitoring with offline alerts | Done | `aiit agent` + `Platform/Monitoring.cs` |
| 13 | Alerts by email and WhatsApp, with a test button | Done | `Platform/Alerts.cs`; needs SMTP / Meta settings to send for real |
| 14 | Reply to the business WhatsApp number with STATUS | Done | `Platform/WhatsAppWebhook.cs`; see WHATSAPP-TESTING.md |
| 15 | Data-protection (CDPA) readiness and security checklists | Done | Compliance page |
| 16 | Quarterly report | Done | Reports page, HTML and Markdown |
| 17 | Plans with limits (sites, offices, staff, WhatsApp) | Done | `SubscriptionPlans` |
| 18 | Export all data and delete the practice | Done | Settings |
| 19 | Provider console for Vaultline staff | Done | `/provider`, `Platform:AdminEmails` |
| 20 | AI at the centre: an AI assistant for everyone signed in, and AI-written answers in Ask IT with a safe fallback | Done | `Platform/HelpdeskAi.cs`, AI assistant page; needs an AI provider key (`OPENAI_API_KEY`) |
| 21 | Read-only live demo for pitches | Done | `Platform/Demo.cs`, `Platform:DemoEnabled` |

## Not built yet

| Item | Why |
|---|---|
| Taking payments | Billing is a stub on purpose; plans change without charging |
| Windows service installer for the agent | Today the customer's admin installs it with the commands in AGENT-INSTALL.md |
| Real WhatsApp alert template | Needs Meta to approve an `it_alert` template on a business number |
| Sending real email | Needs an SMTP account in configuration |
