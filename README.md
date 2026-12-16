<div align="center">

# 🛡️ Vaultline

**Monthly IT and data-protection care for small clinics, dental practices and pharmacies.**

A chat-style AI agent with *real* tools: it measures your internet, works out what connection and cloud bundle you actually need, and checks your website and email security, then hands you a plain-English report with the fix steps.

[![CI](https://github.com/LibertyMrape/ai-it-department/actions/workflows/ci.yml/badge.svg)](https://github.com/LibertyMrape/ai-it-department/actions/workflows/ci.yml)
![.NET 9](https://img.shields.io/badge/.NET-9.0-512BD4?logo=dotnet&logoColor=white)
![C#](https://img.shields.io/badge/C%23-13-239120?logo=csharp&logoColor=white)
![Tests](https://img.shields.io/badge/tests-xUnit-5c2d91)
![Works offline](https://img.shields.io/badge/LLM-optional-10b981)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)

<img src="docs/screenshots/chat-sizing.png" alt="Vaultline chat UI sizing a connection for a 15-person business" width="900">

</div>

---

## The problem

Most small businesses (shops, clinics, accounting firms, schools, guest houses) don't have anyone in IT. When the internet "feels slow", the usual fixes are to restart the router, upgrade to a bigger package that doesn't help, or put up with it. Meanwhile:

- They **overpay for bandwidth** (or underbuy and the card machines time out at lunch).
- Their website's **certificate quietly expires**, and nobody has set up **SPF/DMARC**, so anyone can send email that looks like it came from them.
- Basic hygiene like **MFA, tested backups and a guest Wi-Fi** never gets done, because nobody owns it.

**Vaultline** acts as that missing IT person. You ask it a question in plain English, it runs real measurements, and it explains what is wrong and what to do about it. Every answer comes with a downloadable report you can forward to your ISP or web developer.

> Built as an independent concept for small and medium businesses across Africa, where connectivity options (fibre, LTE, satellite) and prices vary a lot and IT support is expensive. The plan catalogue is a plain JSON file, so it can be adapted to any market.

## ✨ Features

| | Capability | What it actually does |
|---|---|---|
| 🩺 | **Network diagnostics** | Pings configurable hosts *and your router* using `System.Net.NetworkInformation.Ping` (latency, jitter, packet loss), times DNS lookups, runs an HTTP download throughput test and reads local interface info (Wi-Fi or wired, link speed, gateway, DNS servers). Router health tells it whether the problem is **inside the office or at the ISP**. |
| 📶 | **Connectivity & cloud sizing** | A short questionnaire (staff, devices, video calls, cloud apps, POS, CCTV, backup GB) feeds a **transparent bandwidth formula**. It then picks the **cheapest plan that fits** from a JSON catalogue (fibre, LTE and satellite tiers plus cloud bundles), adds failover where card payments depend on the link, and shows its reasoning, including the cheaper plans it rejected and why. |
| 🔐 | **Security check** | TLS certificate expiry, trust and protocol version (via `SslStream`), HTTP→HTTPS redirect, graded **security headers** (HSTS, CSP, X-Frame-Options, X-Content-Type-Options, Referrer-Policy, Permissions-Policy) and **SPF/DMARC** TXT records via [DnsClient.NET](https://dnsclient.michaco.net/). Optional **common open ports** check, only after you confirm you own the host. Overall grade from A to F. |
| 🛡️ | **Security checklist** | 10 weighted controls that matter most for a small business (MFA, 3-2-1 backups, restore tests, patching, password manager, etc.), scored with the highest-impact fixes listed first. Works from tick-boxes or free text ("we have MFA but no backups"). |
| 🤖 | **Agent layer** | An **offline rule-based planner** (weighted intent scoring and regex argument extraction) routes every message to a tool, with **no API key required**. If `OPENAI_API_KEY` is set, an **OpenAI-compatible LLM uses function calling** to choose tools and summarise results, and it falls back to the rule-based planner automatically if the LLM fails. |
| 📄 | **Reports** | Every tool produces a renderer-agnostic report, downloadable as **Markdown** or standalone **HTML** (print it to PDF from the browser). |
| 🖥️ | **Three front-ends** | A single-page chat web UI (ASP.NET Core minimal API, vanilla JS and Tailwind), a polished **Spectre.Console CLI** (`aiit`), and a JSON API. |

## 🏥 The Vaultline portal

A multi-tenant service a practice signs up to. Everything below is in `src/AiItDepartment.Api/Platform` (API) and `web/` (React + shadcn/ui portal at `/app/`). Set `Platform:DemoEnabled` to show a **View the live demo** button that opens a read-only sample practice.

| | What end users get |
|---|---|
| 👤 | **Accounts and roles**: owner, IT approver and staff; sign-up with a free trial, lockout after 5 failed sign-ins, password change, staff accounts with temporary passwords. |
| 🏢 | **Premises-only sign-in**: staff (and optionally approvers) can only use the portal from the practice's own internet address. Owners can always sign in, so nobody is locked out. |
| 🌐 | **Scheduled website checks** with history, trend chart and instant alerts when the grade drops or a certificate is near expiry. |
| 🖥️ | **Office agent** (`aiit agent`): reports network health every 15 minutes, raises an alert when an office goes offline. |
| 🧹 | **One-click fixes** for non-technical staff (clear the DNS cache, reconnect to the router, unstick the printer queue, correct the clock, quick virus scan, switch to reliable DNS, free up temp space). Fixes that need admin rights go to the practice's IT approver first. **No admin password is ever asked for, shown or stored**: the agent runs elevated fixes under its own service identity, every action is audited, and most can be undone. |
| 🤖 | **AI assistant**: everyone signed in can ask the AI about the network, a website's security, email safety or what IT they need, and get a plain-language answer and a report. |
| 💬 | **Ask IT**: staff ask questions in plain language and get an instant AI-written answer (or the standard answer when AI is off) plus a suggested fix. The same question **3 times in an hour is flagged as suspicious** and alerts the approvers. |
| 🚨 | **Alerts by email and WhatsApp**, with a **Send test alert** button. See [WhatsApp testing](docs/WHATSAPP-TESTING.md). |
| 📋 | **Audit log** of every sign-in, fix, approval and setting change, visible to approvers. |
| ✅ | **Data-protection readiness checklist** (Cyber and Data Protection Act) and security checklist, plus a **quarterly report** in HTML or Markdown. |
| 💳 | **Plans** (Starter, Practice, Group) with limits enforced. Billing is a stub: no payments are taken. |
| 🔐 | **Security**: Secure SameSite cookies, CSRF tokens, strict CSP, rate limits, SSRF guard on checks, contact details encrypted at rest, agent tokens stored only as hashes, tenant isolation on every query. See [Security](docs/SECURITY.md). |

The full requirement list and status is in [docs/REQUIREMENTS.md](docs/REQUIREMENTS.md). The corporate colour scheme and UI rules are in [docs/DESIGN.md](docs/DESIGN.md).

<!-- status:start -->
**Status** (updated automatically on 2026-12-16): 21 of 21 requirements done, 192 automated tests passing.

Still to come: Taking payments; Windows service installer for the agent; Real WhatsApp alert template; Sending real email.
<!-- status:end -->

## 📸 Screenshots

All screenshots are real captures from the running app (`scripts/capture-screenshots.cjs` uses Playwright; the CLI output is recorded with Spectre's `AnsiConsole.Record()`). The network results are live measurements from the development laptop.

| Network diagnosis (live) | Website security check |
|---|---|
| <img src="docs/screenshots/chat-network.png" alt="Network diagnosis in chat"> | <img src="docs/screenshots/chat-security.png" alt="Security check in chat"> |

| Downloadable HTML report | Mobile + checklist from free text |
|---|---|
| <img src="docs/screenshots/report-html.png" alt="HTML report"> | <img src="docs/screenshots/mobile-checklist.png" alt="Mobile layout" width="300"> |

<details>
<summary><b>CLI screenshots</b> (<code>aiit diagnose</code>, <code>aiit size</code>, <code>aiit secure</code>)</summary>

<img src="docs/screenshots/cli-diagnose.png" alt="aiit diagnose" width="700">

<img src="docs/screenshots/cli-size.png" alt="aiit size" width="700">

<img src="docs/screenshots/cli-secure.png" alt="aiit secure github.com" width="700">

</details>

## 🏗️ Architecture

```mermaid
flowchart LR
    subgraph Clients
        UI["Chat web UI<br/>(vanilla JS + Tailwind)"]
        CLI["aiit CLI<br/>(Spectre.Console)"]
    end

    subgraph Api["AiItDepartment.Api (ASP.NET Core minimal API)"]
        EP["/api/chat · /api/diagnose · /api/size<br/>/api/secure · /api/checklist · /api/reports/{id}"]
        RS[(In-memory<br/>ReportStore)]
    end

    subgraph Core["AiItDepartment.Core"]
        AG["ItAgent"]
        PL["RuleBasedPlanner<br/>(offline, deterministic)"]
        LLM["ILlmClient<br/>(OpenAI-compatible,<br/>tool calling, optional)"]
        TB["AgentToolbox"]
        NET["NetworkDiagnosticsService<br/>+ NetworkAnalyzer"]
        SIZE["BandwidthCalculator<br/>+ PlanSelector"]
        SEC["SecurityScanService<br/>+ SecurityAnalyzer<br/>+ SecurityChecklist"]
        REP["ReportRenderer<br/>(Markdown / HTML)"]
        CAT[("plans.json<br/>catalogue")]
    end

    subgraph Probes["I/O behind interfaces (mocked in tests)"]
        NP["INetworkProbe<br/>Ping · DNS · HttpClient · NICs"]
        SP["ISecurityProbe<br/>SslStream · HttpClient · DnsClient.NET · TCP"]
    end

    UI --> EP
    CLI --> AG
    CLI --> NET & SIZE & SEC
    EP --> AG
    EP --> RS
    AG -->|no key / fallback| PL
    AG -->|OPENAI_API_KEY set| LLM
    PL --> TB
    LLM --> TB
    TB --> NET & SIZE & SEC
    NET --> NP
    SEC --> SP
    SIZE --> CAT
    NET & SIZE & SEC --> REP
```

**Design choices**

- **All I/O sits behind `INetworkProbe` and `ISecurityProbe`.** The analysers are pure functions over measurements, so the diagnosis logic is unit-tested and CI never sends a real ping.
- **One toolbox, two planners.** The rule-based planner and the LLM call exactly the same tool methods, so the offline mode is a complete product in its own right.
- **Reports are data.** `AgentReport` → Markdown, HTML, terminal (Spectre) or chat summary.
- **It practises what it preaches.** The API sends the same security headers its checker grades (strict CSP with no inline scripts, `X-Frame-Options: DENY`, and so on) and rate-limits the outbound probe endpoints.

## 📐 The sizing formula

Every constant lives in [`BandwidthCalculator`](src/AiItDepartment.Core/Sizing/BandwidthCalculator.cs). The UI, CLI and reports print the per-component breakdown, so the recommendation is never a black box.

| Component | Download (Mbps) | Upload (Mbps) |
|---|---|---|
| General use | `staff × 1.5 × 0.6` | `staff × 0.5 × 0.6` |
| Extra devices (beyond one per staff) | `extra × 0.5 × 0.6` | `extra × 0.1 × 0.6` |
| Video calls (HD, symmetric) | `peakCalls × 3.0` | `peakCalls × 3.0` |
| Cloud apps | `staff × apps × 0.25` | half of download |
| POS terminals | `pos × 0.1` | `pos × 0.1` |
| CCTV | – | `cameras × 0.5` (remote view) or `× 2.0` (cloud recording) |
| Off-site backup | – | `GB/day × 8000 ÷ (8 h × 3600 s)` |

```
peakCalls = clamp( ceil(callsPerDay × 45 min / 480 min × 2.0 peak factor), 1, staff )
Required  = Σ components × 1.3 headroom
```

**Plan selection:** sort the catalogue by price and pick the first plan where `down ≥ required down`, `up ≥ required up` and `data cap ≥ estimated monthly GB` (respecting the technologies available at the premises). If the business has POS terminals or more than 10 staff, it adds the cheapest failover link on a *different* technology. The cloud bundle is the cheapest one that covers every user and 30 days of backup changes.

*Worked example:* 15 staff, 30 devices, 12 calls/day, 3 cloud apps, 2 POS, 6 cameras and 20 GB/day backup needs **50 Mbps down / 37.4 Mbps up**. The cheapest plan that fits is Fibre 50/50, plus LTE failover because of the card machines (see the CLI screenshot above).

## 🚀 Quickstart

**Requirements:** [.NET 9 SDK](https://dotnet.microsoft.com/download). No API keys are needed.

```bash
git clone https://github.com/LibertyMrape/ai-it-department.git
cd ai-it-department

dotnet build
dotnet test

# Build the portal (Node 22)
cd web && npm ci && npm run build && cd ..

# Chat + portal → https://localhost:7080 (portal at /app/)
dotnet dev-certs https --trust
dotnet run --project src/AiItDepartment.Api --launch-profile https
```

The portal's sign-in cookie is HTTPS-only, so use the https address when you sign in locally. Settings that are secrets (SMTP password, WhatsApp token) go in `dotnet user-secrets` or environment variables, never in `appsettings.json`. See [.env.example](.env.example).

### Docker

```bash
docker build -t vaultline .
docker run --rm -p 8080:8080 -v vaultline-data:/app/data vaultline
# → http://localhost:8080
```

### Optional: LLM mode

```bash
export OPENAI_API_KEY=sk-...                     # enables tool-calling mode
export OPENAI_MODEL=gpt-4o-mini                  # optional (default)
export OPENAI_BASE_URL=https://api.openai.com/v1 # optional: any OpenAI-compatible server (Ollama, LM Studio, OpenRouter…)
```

The same key also powers the portal: an **AI assistant** page for every signed-in person, and **AI-written answers in Ask IT** (password and sign-in questions always keep the fixed, reviewed answer, and fixes, alerts and suspicious-repeat checks stay rule-based, so a crafted message can't change them). Answers that ask for a secret or give raw admin commands are rejected and replaced with the standard answer. See [docs/DEPLOY-RENDER.md](docs/DEPLOY-RENDER.md#turning-the-ai-on) for hosted setup.

The header badge in the UI shows which mode is active. If the LLM errors or times out, the agent answers with the rule-based planner and records why in `plannerReason`.

## 💻 CLI

```bash
dotnet run --project src/AiItDepartment.Cli -- <command>
# or install it as a global tool:
dotnet pack src/AiItDepartment.Cli -o ./nupkg && dotnet tool install -g AiItDepartment.Cli --add-source ./nupkg
```

```bash
aiit diagnose                                   # ping, loss, jitter, DNS timing, download speed
aiit diagnose --expected 50 --report net.html   # compare with the speed you pay for, save HTML report
aiit diagnose --host 10.0.0.5 --no-speed        # custom hosts, skip the throughput test

aiit size                                       # interactive questionnaire
aiit size --staff 15 --devices 30 --calls 12 --cctv 6 --pos 2 --backup-gb 20 --report sizing.md
aiit size --staff 6 --no-fibre --plans my-isp-plans.json

aiit secure example.com                         # TLS, headers, SPF, DMARC
aiit secure mybusiness.co.za --ports --i-own-this

aiit checklist                                  # interactive 10-point security score
aiit plans                                      # show the catalogue
aiit ask "why do our Teams calls keep dropping?"
aiit chat                                       # interactive agent REPL
```

`aiit diagnose` exits with code `2` when the verdict is *Poor*, so it can run as a scheduled health check.

## 🔌 API

| Method | Endpoint | Body / query | Notes |
|---|---|---|---|
| `POST` | `/api/chat` | `{ "message": "..." }` | Agent entry point: returns `reply` (Markdown), `intent`, `mode`, `toolsUsed`, `reportId` |
| `POST` | `/api/diagnose` | `{ "expectedDownMbps": 50 }` | Live network diagnosis from the server's vantage point |
| `POST` | `/api/size` | `SizingQuestionnaire` JSON | Bandwidth estimate + recommendation |
| `POST` | `/api/secure` | `{ "domain", "scanPorts", "ownershipConfirmed" }` | `400` if ports are requested without ownership confirmation |
| `GET/POST` | `/api/checklist` | `{ "answers": { "mfa": true } }` | Items / score |
| `GET` | `/api/plans` | – | Catalogue |
| `GET` | `/api/route?message=` | – | Shows how the offline planner routes a message (useful for debugging) |
| `GET` | `/api/reports/{id}` | `?format=md\|html[&download=true]` | Report download |
| `GET` | `/api/health` | – | `offline-rules` or `llm` |

`POST /api/chat`, `/api/diagnose` and `/api/secure` are rate-limited to 20 requests per minute per IP.

## ⚙️ Configuration

`src/AiItDepartment.Api/appsettings.json`:

```jsonc
{
  "PlansFile": "",                       // path to your own catalogue; empty = embedded default
  "Diagnostics": {
    "PingHosts": ["1.1.1.1", "8.8.8.8", "www.google.com"],
    "DnsHosts":  ["www.google.com", "www.microsoft.com", "www.wikipedia.org"],
    "ThroughputUrl": "https://speed.cloudflare.com/__down?bytes=10000000",
    "PingCount": 5,
    "ThroughputTimeoutSeconds": 20
  }
}
```

Portal settings (all optional, secrets from the environment only):

| Section | Keys |
|---|---|
| `DataDirectory` | Where the SQLite database and encryption keys live (default `data`) |
| `DATABASE_URL` | Optional PostgreSQL address; when set, data and sign-in keys are stored there instead of SQLite |
| `Platform` | `AdminEmails` (provider console), `PublicUrl`, `AllowSignup`, `TrialDays` |
| `Smtp` | `Host`, `Port`, `User`, `From`, `EnableSsl`; password via `Smtp__Password` |
| `WhatsApp` | `PhoneNumberId`, `TemplateName`, `TemplateLanguage`, `TemplateHasBodyParameter`; `WhatsApp__AccessToken`, `WhatsApp__AppSecret`, `WhatsApp__VerifyToken` from the environment |
| `ForwardedHeaders` | `KnownProxies`, `KnownNetworks` when running behind a reverse proxy, so premises-only sign-in sees the real address |

The plans catalogue ([`plans.json`](src/AiItDepartment.Core/Data/plans.json)) uses **illustrative USD prices**. Swap in your local ISP's real tiers and the recommendations adapt automatically.

## 🧪 Testing

```bash
dotnet test
```

The xUnit suite covers the sizing maths and plan selection, header/TLS/SPF/DMARC grading, network diagnosis rules, planner intent routing and argument extraction, the checklist parser, report rendering (including HTML encoding), the LLM tool-calling loop (with a scripted fake LLM) and its fallback, and API integration tests via `WebApplicationFactory`. Network and DNS I/O is replaced with fakes, so the tests are **deterministic and run offline** in CI on Ubuntu and Windows. The build treats warnings as errors with the `latest-recommended` .NET analyzers.

## 🗺️ Roadmap

- [x] Scheduled monitoring with history and alerts (office agent + website checks)
- [x] Multi-site view for businesses with branches
- [ ] Real billing (currently a stub)
- [ ] Windows service installer for the office agent
- [ ] Wi-Fi survey helper (signal strength and channel congestion via `netsh wlan` / `nmcli`)
- [x] Certificate-expiry alerts by email and WhatsApp
- [ ] Local-language replies (isiZulu, Shona, Swahili, French, Portuguese) via the LLM mode
- [ ] Pluggable plan catalogues per country, with community-maintained price lists
- [ ] PDF export using a headless renderer

## ⚖️ Ethics & responsible use

- **Only scan systems you own or have written permission to test.** Unauthorised port scanning may be illegal where you live. Port checks are **off by default**, and the API, CLI and chat all **refuse to run them without explicit ownership confirmation**.
- The passive checks (certificate, public HTTP headers, public DNS TXT records) only read information that every browser and mail server already sees.
- Network diagnostics measure *your own* connection, from the machine running the app.
- No telemetry. Chat reports are kept in memory (the last 200). Portal data is stored in the practice's own database with contact details encrypted, and an owner can export or delete everything from Settings. In LLM mode, your message and the tool results are sent to the LLM provider you configure. Offline mode sends nothing anywhere.
- The plan prices are illustrative and not tied to any real provider.

## 👤 Author

**Liberty Murape**: software developer who builds practical tools for real businesses.

- GitHub: [@LibertyMrape](https://github.com/LibertyMrape)

If this project is useful to you or your business, a ⭐ is appreciated. Issues and PRs are welcome.

## 📄 License

[MIT](LICENSE) © 2026 Liberty Murape
