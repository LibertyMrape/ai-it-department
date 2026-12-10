// Captures real screenshots of the running app for the README.
// Usage: start the API (dotnet run --project src/AiItDepartment.Api --urls http://localhost:5080), then:
//   npm i -D playwright && node scripts/capture-screenshots.cjs [baseUrl]
const { chromium } = require('playwright');
const path = require('path');

const base = process.argv[2] || 'http://localhost:5080';
const out = path.join(__dirname, '..', 'docs', 'screenshots');

async function waitForAnswer(page) {
  await page.waitForSelector('.typing', { state: 'attached', timeout: 5000 }).catch(() => {});
  await page.waitForFunction(() => !document.querySelector('.typing'), null, { timeout: 120000 });
  await page.waitForTimeout(400);
}

(async () => {
  const browser = await chromium.launch();
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: 1, colorScheme: 'dark' });

  const shot = async (page, name) => {
    await page.screenshot({ path: path.join(out, name) });
    console.log('saved', name);
  };

  // 1. Welcome
  let page = await ctx.newPage();
  await page.goto(base, { waitUntil: 'networkidle' });
  await page.waitForFunction(() => document.querySelector('#checklist-items')?.children.length > 0);
  await page.waitForTimeout(500);
  await shot(page, 'chat-welcome.png');

  // 2. Sizing via natural language
  await page.click('button.chip:has-text("Size our connection")');
  await waitForAnswer(page);
  await shot(page, 'chat-sizing.png');

  // 3. Security check of a public domain
  page = await ctx.newPage();
  await page.goto(base, { waitUntil: 'networkidle' });
  await page.click('.tab[data-tab="secure"]');
  await page.fill('#secure-form input[name="domain"]', 'github.com');
  await page.click('#secure-form button');
  await waitForAnswer(page);
  await shot(page, 'chat-security.png');

  // 4. Downloadable HTML report from that check
  const href = await page.getAttribute('a.dl[href*="format=html"]', 'href');
  const report = await ctx.newPage();
  await report.setViewportSize({ width: 1100, height: 1200 });
  await report.goto(base + href, { waitUntil: 'networkidle' });
  await shot(report, 'report-html.png');

  // 5. Live network diagnosis of the machine running the API
  page = await ctx.newPage();
  await page.goto(base, { waitUntil: 'networkidle' });
  await page.fill('#chat-input', 'Our video calls keep freezing — why is the internet so slow?');
  await page.click('#send');
  await waitForAnswer(page);
  await shot(page, 'chat-network.png');

  // 6. Mobile layout
  const mobile = await browser.newContext({ viewport: { width: 390, height: 844 }, deviceScaleFactor: 2, isMobile: true, colorScheme: 'dark' });
  page = await mobile.newPage();
  await page.goto(base, { waitUntil: 'networkidle' });
  await page.fill('#chat-input', 'we have MFA and antivirus but no backups and no password manager');
  await page.click('#send');
  await waitForAnswer(page);
  await shot(page, 'mobile-checklist.png');

  await browser.close();
})().catch((e) => { console.error(e); process.exit(1); });
