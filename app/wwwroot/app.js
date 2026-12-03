'use strict';
// The UI only collects input and shows results. All calculations happen in C#.

const $ = (id) => document.getElementById(id);
const DAYS = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'];
let rows = [];            // [{date:'2026-11-10', type:'Full'}]
let settings = null;
let pendingPayload = null; // the request that was opened in Outlook, waiting for "I sent it"
let previewTimer = null;

async function api(method, url, body) {
  const res = await fetch('/api' + url, {
    method,
    headers: { 'Content-Type': 'application/json', 'X-Requested-With': 'VacationApp' },
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  if (res.status === 204) return null;
  const data = await res.json().catch(() => ({}));
  if (!res.ok) throw new Error(data.error || 'Request failed');
  return data;
}

function toast(msg, isErr) {
  const t = $('toast');
  t.textContent = msg; t.className = isErr ? 'err' : ''; t.hidden = false;
  clearTimeout(toast.t); toast.t = setTimeout(() => (t.hidden = true), isErr ? 8000 : 4000);
}

const num = (n) => (Math.round(n * 100) / 100).toString();
const dmy = (iso) => iso.split('-').reverse().join('/');

// ---------- current balance + reserved end-of-year vacation ----------
async function loadSummary() {
  try {
    const s = await api('GET', '/summary');
    $('sum-main').textContent = `${s.year}: ${num(s.remaining)} days remaining of ${num(s.total)} (${num(s.consumed)} already counted as taken)`;
    $('sum-reserved').textContent = s.reserved > 0
      ? `Your end-of-year vacation (${s.reservedLabel}) is reserved: ${num(s.reserved)} working days are already deducted from your balance, so you do not need to request them.`
      : 'No fixed end-of-year vacation is set (you can add it in Settings).';
    $('summary').hidden = false;
  } catch { $('summary').hidden = true; }
}

// ---------- tabs ----------
document.querySelectorAll('nav button').forEach((b) =>
  b.addEventListener('click', () => {
    document.querySelectorAll('nav button').forEach((x) => x.classList.toggle('active', x === b));
    for (const s of ['request', 'history', 'settings']) $('tab-' + s).hidden = s !== b.dataset.tab;
    if (b.dataset.tab === 'history') loadHistory();
    if (b.dataset.tab === 'request') { schedulePreview(); loadSummary(); }
  }));

// ---------- settings ----------
function fillSettings(s) {
  settings = s;
  $('s-name').value = s.fullName;
  $('s-total').value = s.annualTotal; $('s-open').value = s.openingConsumed; $('s-year').value = s.openingYear;
  $('s-fixed').checked = s.fixedEnabled;
  $('s-fsd').value = s.fixedStartDay; $('s-fsm').value = s.fixedStartMonth;
  $('s-fed').value = s.fixedEndDay; $('s-fem').value = s.fixedEndMonth;
  const wk = s.weekend.split(',');
  $('weekend').innerHTML = DAYS.map((d) => `<label><input type="checkbox" value="${d}" ${wk.includes(d) ? 'checked' : ''}>${d}</label>`).join('');
}

function readSettings() {
  return {
    fullName: $('s-name').value,
    annualTotal: Number($('s-total').value), openingConsumed: Number($('s-open').value), openingYear: Number($('s-year').value),
    weekend: [...document.querySelectorAll('#weekend input:checked')].map((c) => c.value).join(','),
    fixedEnabled: $('s-fixed').checked,
    fixedStartDay: Number($('s-fsd').value), fixedStartMonth: Number($('s-fsm').value),
    fixedEndDay: Number($('s-fed').value), fixedEndMonth: Number($('s-fem').value),
  };
}

$('settings-form').addEventListener('submit', async (e) => {
  e.preventDefault();
  try { fillSettings(await api('PUT', '/settings', readSettings())); toast('Settings saved'); schedulePreview(); loadSummary(); }
  catch (err) { toast(err.message, true); }
});

// ---------- dates ----------
async function expand() {
  if (!$('start').value || !$('end').value) return;
  try {
    rows = await api('POST', '/expand', { start: $('start').value, end: $('end').value });
    renderRows(); schedulePreview();
  } catch (err) { toast(err.message, true); }
}
$('start').addEventListener('change', () => { if (!$('end').value || $('end').value < $('start').value) $('end').value = $('start').value; expand(); });
$('end').addEventListener('change', expand);

function renderRows() {
  const tb = document.querySelector('#rows tbody'); tb.innerHTML = '';
  rows.forEach((r, i) => {
    const tr = document.createElement('tr');
    const d = document.createElement('td'); d.textContent = `${dmy(r.date)} (${DAYS[new Date(r.date + 'T00:00:00Z').getUTCDay()].slice(0, 3)})`;
    const t = document.createElement('td'); const sel = document.createElement('select');
    for (const v of ['Full', 'Half']) { const o = new Option(v + ' Day', v); o.selected = r.type === v; sel.add(o); }
    sel.addEventListener('change', () => { r.type = sel.value; days.textContent = r.type === 'Half' ? '0.5' : '1'; schedulePreview(); });
    t.append(sel);
    const days = document.createElement('td'); days.textContent = r.type === 'Half' ? '0.5' : '1';
    const x = document.createElement('td'); const del = document.createElement('button');
    del.type = 'button'; del.className = 'link'; del.textContent = '✕'; del.title = 'Remove this day';
    del.addEventListener('click', () => { rows.splice(i, 1); renderRows(); schedulePreview(); });
    x.append(del);
    tr.append(d, t, days, x); tb.append(tr);
  });
}

// ---------- preview / balance (calculated by C#) ----------
const payload = (allowOverdraw = false) => ({
  greeting: $('greeting').value,
  rows: rows.map((r) => ({ date: r.date, type: r.type })), allowOverdraw,
});

function schedulePreview() { clearTimeout(previewTimer); previewTimer = setTimeout(preview, 250); }
$('greeting').addEventListener('input', schedulePreview);

function showBalance(b) {
  $('b-total').textContent = num(b.total); $('b-consumed').textContent = num(b.consumed);
  $('b-before').textContent = num(b.before); $('b-req').textContent = num(b.requested);
  $('b-rem').textContent = num(b.remaining); $('b-rem').classList.toggle('neg', b.remaining < 0);
}

let lastHtml = '';
async function preview() {
  if (!rows.length) { $('subject').textContent = '-'; $('preview').srcdoc = ''; lastHtml = ''; return; }
  try {
    const p = await api('POST', '/preview', payload());
    $('subject').textContent = p.subject; $('preview').srcdoc = p.html; lastHtml = p.html; showBalance(p.balance);
  } catch (err) { $('subject').textContent = '-'; lastHtml = ''; toast(err.message, true); }
}

// ---------- copy email (works with any mail app) ----------
$('copy').addEventListener('click', async () => {
  try {
    const r = await api('POST', '/copy', payload());   // C# puts HTML + text on the clipboard
    toast('Body copied. Paste it into your email (Ctrl+V). Subject: ' + r.subject);
  } catch (err) { toast(err.message, true); }
});

// ---------- open draft, then confirm ----------
async function openDraft(p) {
  const r = await api('POST', '/open-draft', p);
  $('pending-app').textContent = r.openedIn;
  $('paste-note').hidden = !r.pasteBody;
  $('pending').hidden = false;
  window.scrollTo({ top: 0, behavior: 'smooth' });
  return r;
}

$('open').addEventListener('click', async () => {
  const b = $('open'); b.disabled = true;
  try {
    const p = await api('POST', '/preview', payload());
    let overdraw = false;
    if (p.balance.remaining < 0) {
      if (!confirm(`This request exceeds your balance (remaining ${num(p.balance.remaining)} days). Continue anyway?`)) return;
      overdraw = true;
    }
    pendingPayload = payload(overdraw);
    await openDraft(pendingPayload);
  } catch (err) { toast(err.message, true); }
  finally { b.disabled = false; }
});

$('reopen').addEventListener('click', async () => {
  try { if (pendingPayload) await openDraft(pendingPayload); } catch (err) { toast(err.message, true); }
});

$('discard').addEventListener('click', () => { pendingPayload = null; $('pending').hidden = true; toast('Nothing was recorded.'); });

$('confirm').addEventListener('click', async () => {
  if (!pendingPayload) return;
  try {
    const r = await api('POST', '/confirm', pendingPayload);
    toast(`Recorded. Remaining balance: ${num(r.balance.remaining)} days`);
    pendingPayload = null; $('pending').hidden = true;
    rows = []; renderRows(); $('start').value = ''; $('end').value = '';
    $('subject').textContent = '-'; $('preview').srcdoc = ''; lastHtml = '';
    showBalance(r.balance); loadSummary();
  } catch (err) { toast(err.message, true); }
});

// ---------- history ----------
async function loadHistory() {
  const items = await api('GET', '/history').catch((e) => { toast(e.message, true); return []; });
  const tb = document.querySelector('#history tbody'); tb.innerHTML = '';
  if (!items.length) { tb.innerHTML = '<tr><td colspan="5">Nothing recorded yet.</td></tr>'; return; }
  for (const h of items) {
    const tr = document.createElement('tr');
    const cells = [new Date(h.sentAt).toLocaleString(), `${dmy(h.startDate)} → ${dmy(h.endDate)}`, num(h.days), num(h.remaining)];
    for (const c of cells) { const td = document.createElement('td'); td.textContent = c; tr.append(td); }
    const td = document.createElement('td'); const del = document.createElement('button');
    del.className = 'link'; del.textContent = 'Delete';
    del.addEventListener('click', async () => {
      if (!confirm('Delete this entry? Its days will return to your balance.')) return;
      try { await api('DELETE', '/history/' + h.id); loadHistory(); loadSummary(); } catch (e) { toast(e.message, true); }
    });
    td.append(del); tr.append(td); tb.append(tr);
  }
}

// ---------- start ----------
(async () => {
  try {
    fillSettings(await api('GET', '/settings'));
    loadSummary();
    if (!settings.fullName) document.querySelector('[data-tab=settings]').click();
  } catch (e) { toast(e.message, true); }
})();
