// Renders recorded CLI output (AIIT_RECORD_HTML) into PNG screenshots for the README.
// Usage: node scripts/capture-cli.cjs <recorded.html> <out.png> "<command line shown in title>"
const { chromium } = require('playwright');
const fs = require('fs');

const [, , input, output, title] = process.argv;
const body = fs.readFileSync(input, 'utf8');
const html = `<!DOCTYPE html><html><head><meta charset="utf-8"><style>
  body { margin: 0; background: #0b1020; font-family: 'Cascadia Mono', Consolas, monospace; }
  .win { margin: 24px; border-radius: 12px; overflow: hidden; box-shadow: 0 20px 50px rgba(0,0,0,.5); border: 1px solid #1f2937; display: inline-block; }
  .bar { background: #1f2937; color: #9ca3af; font-size: 13px; padding: 8px 14px; display: flex; gap: 8px; align-items: center; }
  .dot { width: 12px; height: 12px; border-radius: 50%; display: inline-block; }
  .term { background: #0c0c0c; color: #e5e7eb; padding: 14px 18px; font-size: 14px; line-height: 1.18; }
  .term pre { margin: 0; font-family: inherit; }
  .prompt { color: #34d399; }
</style></head><body><div class="win"><div class="bar"><span class="dot" style="background:#ef4444"></span><span class="dot" style="background:#f59e0b"></span><span class="dot" style="background:#22c55e"></span>&nbsp;aiit — Windows Terminal</div>
<div class="term"><div class="prompt">PS&gt; ${title.replace(/</g, '&lt;')}</div>${body}</div></div></body></html>`;

(async () => {
  const browser = await chromium.launch();
  const page = await browser.newPage({ viewport: { width: 1000, height: 600 }, deviceScaleFactor: 1 });
  await page.setContent(html);
  const el = await page.$('.win');
  await el.screenshot({ path: output });
  await browser.close();
  console.log('saved', output);
})().catch((e) => { console.error(e); process.exit(1); });
