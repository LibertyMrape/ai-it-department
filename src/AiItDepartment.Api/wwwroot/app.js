// Vanilla JS chat client (no build step).
(() => {
  'use strict';
  const $ = (s, el = document) => el.querySelector(s);
  const messages = $('#messages');
  const input = $('#chat-input');
  const sendBtn = $('#send');

  // ---------- tiny, safe Markdown renderer (escape first, then format) ----------
  const esc = (s) => s.replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  const inline = (s) => esc(s)
    .replace(/`([^`]+)`/g, '<code>$1</code>')
    .replace(/\*\*([^*]+)\*\*/g, '<strong>$1</strong>')
    .replace(/(^|[\s(])_([^_]+)_(?=$|[\s.,)!?])/g, '$1<em>$2</em>');

  function markdown(md) {
    const lines = md.replace(/\r/g, '').split('\n');
    let html = '';
    let i = 0;
    while (i < lines.length) {
      const line = lines[i];
      if (/^\s*\|/.test(line)) {                       // table
        const rows = [];
        while (i < lines.length && /^\s*\|/.test(lines[i])) rows.push(lines[i++]);
        const cells = (r) => r.trim().replace(/^\||\|$/g, '').split('|').map((c) => c.trim());
        const body = rows.filter((r) => !/^\s*\|[\s|:-]+\|\s*$/.test(r));
        html += '<table><thead><tr>' + cells(body[0]).map((c) => `<th>${inline(c)}</th>`).join('') + '</tr></thead><tbody>' +
          body.slice(1).map((r) => '<tr>' + cells(r).map((c) => `<td>${inline(c)}</td>`).join('') + '</tr>').join('') + '</tbody></table>';
        continue;
      }
      if (/^\s*- /.test(line)) {                       // (nested) list
        html += '<ul>';
        let liOpen = false;
        let subOpen = false;
        while (i < lines.length && /^\s*- /.test(lines[i])) {
          const nested = /^\s{2,}- /.test(lines[i]);
          const text = inline(lines[i].replace(/^\s*- /, ''));
          if (nested) {
            if (!subOpen) { html += '<ul>'; subOpen = true; }
            html += `<li>${text}</li>`;
          } else {
            if (subOpen) { html += '</ul>'; subOpen = false; }
            if (liOpen) html += '</li>';
            html += `<li>${text}`;
            liOpen = true;
          }
          i++;
        }
        if (subOpen) html += '</ul>';
        if (liOpen) html += '</li>';
        html += '</ul>';
        continue;
      }
      if (/^#{1,3} /.test(line)) { html += `<p><strong>${inline(line.replace(/^#+ /, ''))}</strong></p>`; i++; continue; }
      if (line.trim() === '') { i++; continue; }
      html += `<p>${inline(line)}</p>`;
      i++;
    }
    return html;
  }

  // ---------- chat rendering ----------
  function addUser(text) {
    const el = document.createElement('div');
    el.className = 'bubble user';
    el.textContent = text;
    messages.appendChild(el);
    scroll();
  }

  function addBot(res) {
    const wrap = document.createElement('div');
    wrap.className = 'flex gap-3 items-start';
    wrap.innerHTML = `<div class="h-8 w-8 shrink-0 rounded-lg bg-gradient-to-br from-indigo-500 to-emerald-400 grid place-items-center text-[11px] font-black text-slate-950">IT</div>`;
    const bubble = document.createElement('div');
    bubble.className = 'bubble bot';
    bubble.innerHTML = markdown(res.reply || res.error || '…');
    const meta = document.createElement('div');
    meta.className = 'meta';
    const tags = [];
    if (res.intent) tags.push(`intent: ${res.intent}`);
    if (res.toolsUsed?.length || res.tool) tags.push(`tool: ${(res.toolsUsed || [res.tool]).join(', ')}`);
    if (res.mode) tags.push(res.mode);
    meta.innerHTML = tags.map((t) => `<span>${esc(t)}</span>`).join('<span>·</span>');
    if (res.reportId) {
      meta.insertAdjacentHTML('beforeend',
        `<a class="dl" href="/api/reports/${res.reportId}?format=md" download>Download .md</a>` +
        `<a class="dl" href="/api/reports/${res.reportId}?format=html" target="_blank" rel="noopener">Open report .html</a>`);
    }
    bubble.appendChild(meta);
    wrap.appendChild(bubble);
    messages.appendChild(wrap);
    // Show the *start* of long answers (verdict first), not the bottom.
    messages.scrollTop = Math.max(0, wrap.offsetTop - 64);
  }

  function typing(label) {
    const el = document.createElement('div');
    el.className = 'bubble bot typing text-slate-400 text-sm';
    el.innerHTML = `<span></span><span></span><span></span> ${esc(label)}`;
    messages.appendChild(el);
    scroll();
    return () => el.remove();
  }

  const scroll = () => { messages.scrollTop = messages.scrollHeight; };

  async function call(url, body, label) {
    sendBtn.disabled = true;
    const done = typing(label);
    try {
      const r = await fetch(url, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) });
      const data = await r.json().catch(() => ({ error: `HTTP ${r.status}` }));
      if (!r.ok) data.reply = `⚠️ ${data.error || data.title || 'Request failed (' + r.status + ')'}`;
      done();
      addBot(data);
    } catch (e) {
      done();
      addBot({ reply: `⚠️ Could not reach the server: ${e.message}` });
    } finally {
      sendBtn.disabled = false;
    }
  }

  const labelFor = (msg) => /slow|lag|drop|ping|wifi|wi-fi|internet|dns|speed/i.test(msg) && !/staff|camera|plan/i.test(msg)
    ? 'Running live network tests (ping, DNS, download)…'
    : /\.[a-z]{2,}/i.test(msg) ? 'Checking certificate, headers and DNS records…' : 'Thinking…';

  function sendChat(text) {
    if (!text.trim()) return;
    addUser(text);
    input.value = '';
    call('/api/chat', { message: text }, labelFor(text));
  }

  $('#chat-form').addEventListener('submit', (e) => { e.preventDefault(); sendChat(input.value); });
  document.querySelectorAll('.chip').forEach((b) => b.addEventListener('click', () => sendChat(b.dataset.msg)));

  // ---------- side panel ----------
  document.querySelectorAll('.tab').forEach((t) => t.addEventListener('click', () => {
    document.querySelectorAll('.tab').forEach((x) => x.classList.toggle('active', x === t));
    document.querySelectorAll('.panel').forEach((p) => p.classList.toggle('hidden', p.dataset.panel !== t.dataset.tab));
  }));

  $('#size-form').addEventListener('submit', (e) => {
    e.preventDefault();
    const f = new FormData(e.target);
    const num = (k) => Number(f.get(k) || 0);
    const body = {
      staff: num('staff'), devices: num('devices'), videoCallsPerDay: num('videoCallsPerDay'), cloudApps: num('cloudApps'),
      posTerminals: num('posTerminals'), cctvCameras: num('cctvCameras'), backupGbPerDay: num('backupGbPerDay'),
      cctvCloudRecording: f.get('cctvCloudRecording') === 'on',
      availableTechnologies: f.get('noFibre') === 'on' ? ['LTE', 'Satellite'] : [],
    };
    addUser(`Size connectivity for ${body.staff} staff, ${body.devices} devices, ${body.videoCallsPerDay} calls/day, ${body.cctvCameras} cameras, ${body.posTerminals} POS, ${body.backupGbPerDay} GB backup/day`);
    call('/api/size', body, 'Calculating bandwidth…');
  });

  $('#secure-form').addEventListener('submit', (e) => {
    e.preventDefault();
    const f = new FormData(e.target);
    const body = { domain: String(f.get('domain')).trim(), scanPorts: f.get('scanPorts') === 'on', ownershipConfirmed: f.get('ownershipConfirmed') === 'on' };
    addUser(`Security check for ${body.domain}${body.scanPorts ? ' (including ports)' : ''}`);
    call('/api/secure', body, 'Checking certificate, headers and DNS records…');
  });

  $('#checklist-form').addEventListener('submit', (e) => {
    e.preventDefault();
    const answers = {};
    e.target.querySelectorAll('input[type=checkbox]').forEach((c) => { answers[c.name] = c.checked; });
    addUser('Score our security checklist');
    call('/api/checklist', { answers }, 'Scoring…');
  });

  $('#diagnose-btn').addEventListener('click', () => {
    addUser('Run a network diagnosis');
    call('/api/diagnose', {}, 'Running live network tests (ping, DNS, download)…');
  });

  // ---------- boot ----------
  fetch('/api/checklist').then((r) => r.json()).then((items) => {
    $('#checklist-items').innerHTML = items.map((i) =>
      `<label class="check"><input type="checkbox" name="${esc(i.id)}"><span>${esc(i.question)} <span class="text-slate-500">(${i.weight})</span></span></label>`).join('');
  });

  fetch('/api/health').then((r) => r.json()).then((h) => {
    if (h.brand) { $('#brand').textContent = h.brand; document.title = h.brand; }
    const llm = h.mode === 'llm';
    $('#mode-dot').className = `h-2 w-2 rounded-full ${llm ? 'bg-indigo-400' : 'bg-emerald-400'}`;
    $('#mode-text').textContent = llm ? `LLM tool-calling · ${h.model}` : 'Offline mode · rule-based planner';
  }).catch(() => { $('#mode-text').textContent = 'server offline'; });

  addBot({
    reply: "👋 Hi! I'm your IT helper, the IT person your business doesn't have.\n\n" +
      "- 🩺 **Diagnose slow internet** with real ping, packet-loss, DNS and speed tests\n" +
      "- 📶 **Size your connectivity & cloud** and pick the cheapest plan that fits\n" +
      "- 🔐 **Check your website's security** — HTTPS, headers, SPF/DMARC\n" +
      "- 🛡️ **Score your security habits** with a 10-point checklist\n\n" +
      "Ask in plain English, tap a suggestion below, or use the forms on the right.",
  });
})();
