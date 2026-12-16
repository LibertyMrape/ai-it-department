# Testing WhatsApp on your own phone, safely

You can see alerts arrive on your own WhatsApp, and message the bot back, without
touching your WhatsApp account.

**How it stays safe.** Meta gives every developer app a free **test business number**.
That number does the sending. Your personal number is only added as a *recipient*,
so it stays registered to your normal WhatsApp app and nothing is moved, linked or
re-registered. Never register your personal number with the WhatsApp Business API:
doing that would take it off your phone. For real customers later, use a separate
SIM or business number.

The test number can only message up to 5 numbers you add yourself, so it cannot
reach anyone by accident.

## 1. Get the test number (on Meta's site, done by you)

1. Go to <https://developers.facebook.com>, sign in, and create an app of type **Business**.
2. Add the **WhatsApp** product. Meta shows **API Setup** with:
   - a test phone number and its **Phone number ID**
   - a **temporary access token** (it lasts about 24 hours)
3. In API Setup, under **To**, choose **Manage phone number list** and add your own
   number. WhatsApp sends a code to your phone; type it into Meta's page.
   This only allows the test number to message you.

## 2. Give the app the settings (never commit them)

From `src/AiItDepartment.Api`, keep the values in .NET user secrets, which live
outside the repo:

```bash
dotnet user-secrets set "WhatsApp:PhoneNumberId" "<Phone number ID from Meta>"
dotnet user-secrets set "WhatsApp:AccessToken" "<temporary access token>"
dotnet user-secrets set "WhatsApp:TemplateName" "hello_world"
dotnet user-secrets set "WhatsApp:TemplateLanguage" "en_US"
dotnet user-secrets set "WhatsApp:TemplateHasBodyParameter" "false"
```

On a server, use environment variables instead, for example `WhatsApp__AccessToken`.

## 3. Send yourself a test alert

```bash
dotnet run --launch-profile https
```

1. Open <https://localhost:7080/app/> and sign up or sign in as the owner.
2. In **Settings > Alerts**, enter your number in international format
   (for example +263 77 123 4567) and save.
3. Press **Send test alert**. Meta's "Hello World" message arrives on your phone
   from the test number.

If it fails, the page shows Meta's reason. The common ones:

| Meta says | What to do |
|---|---|
| Recipient phone number not in allowed list (131030) | Add your number in step 1.3 |
| Error validating access token (190) | The 24-hour token expired; copy a new one |
| Template name does not exist (132001) | Use `hello_world` with `en_US` on the test number |

## 4. Message the bot back (optional)

Meta has to reach your computer over the internet, so this needs a tunnel such as
Cloudflare Tunnel or ngrok (installed by you).

1. In Meta's app, **App settings > Basic**, copy the **App secret**. Pick any long
   random phrase as a verify token. Then:

   ```bash
   dotnet user-secrets set "WhatsApp:AppSecret" "<app secret>"
   dotnet user-secrets set "WhatsApp:VerifyToken" "<your random phrase>"
   ```

2. Start a tunnel to the app, for example `cloudflared tunnel --url http://localhost:5080`.
   While the tunnel runs, anyone with its address can reach your local app, so stop it when you finish testing.
3. In Meta's **WhatsApp > Configuration**, set the callback URL to
   `https://<your tunnel address>/api/whatsapp/webhook`, paste the same verify token,
   and subscribe to the **messages** field.
4. From your phone, send `status` to the test number. You get the practice's open
   alerts and fixes waiting for approval. Any other text gets a short help reply.

The webhook only answers the WhatsApp number saved in a practice's Settings, checks
Meta's signature on every call, answers each message once even when Meta retries,
and never asks for passwords. WhatsApp only allows free-text replies within 24 hours
of your last message to the business number.

## 5. Real alert text

The test template says only "Hello World". To get the alert itself in the message,
create a template in Meta's WhatsApp Manager named `it_alert`, category Utility,
with one body variable `{{1}}`. Once Meta approves it:

```bash
dotnet user-secrets set "WhatsApp:TemplateName" "it_alert"
dotnet user-secrets set "WhatsApp:TemplateLanguage" "en"
dotnet user-secrets set "WhatsApp:TemplateHasBodyParameter" "true"
```

## Going live later

Move to a separate business number (a spare SIM), verify the business in Meta
Business Manager, and use a permanent system-user token kept in the server's secret
store. Your personal number stays out of it throughout.
