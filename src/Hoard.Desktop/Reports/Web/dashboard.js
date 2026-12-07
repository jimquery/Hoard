/* Hoard dashboards (ECharts). Hosted by the Dashboard and Reports pages' WebView2; data comes from Hoard over
   chrome.webview messages. Opened in a plain browser, it runs on generated demo data (demo.js) for design work. */
(() => {
  'use strict';

  const host = window.chrome && window.chrome.webview;
  const app = document.getElementById('app');
  const FONT = '"Segoe UI Variable Text", "Segoe UI", system-ui, sans-serif';

  // Saturated palette, ordered so neighbours contrast. Liabilities and "bad" use the warm reds.
  const PAL = ['#00B4FF', '#FF2E88', '#FFB020', '#00E5A0', '#A259FF', '#FF6B2C', '#2BD9FE', '#FFE14D', '#5C7CFF', '#3DDC84', '#E45CFF', '#00C2A8', '#FF8FB1', '#9BE15D'];
  const ASSET_PAL = ['#00B4FF', '#00E5A0', '#A259FF', '#FFB020', '#2BD9FE', '#5C7CFF', '#3DDC84', '#FF6B2C', '#E45CFF', '#00C2A8', '#FFE14D', '#9BE15D'];
  const DEBT_PAL = ['#FF4D5E', '#FF2E88', '#FF8FB1', '#FF6B2C'];
  const POS = '#1FD68F', NEG = '#FF4D6D';
  const STATUS = { ok: '#16C784', risk: '#FFA41B', over: '#FF3B5C', none: '#5C7CFF' };
  const CADENCE = { Monthly: '#00B4FF', Quarterly: '#A259FF', Yearly: '#FFB020' };

  const S = {
    page: null, locale: 'en-US', currency: 'USD', today: isoDate(new Date()), dark: true,
    cache: new Map(), charts: new Map(), observer: null, token: 0,
    args: {
      networth: { months: 12, includeEstimated: true, byType: true, isolated: null },
      cashflow: { months: 12 },
      spending: { preset: '12m', from: null, to: null, f: {} },
      budget: { month: null, sel: null },
      balances: { owner: null, showExcluded: true, type: null },
      college: { typeId: null, ratePercent: 6, contribution: null },
      subscriptions: { activeOnly: true, cadence: 'all', sel: null },
      investments: { tab: 'overview', months: 12, retire: null },
      home: { preset: '12m', from: null, to: null, people: [], banks: [], institutions: [], isolated: null },
    },
  };
  let T = {};

  // ================================================================ host messaging

  let seq = 0;
  const pending = new Map();

  function call(kind, page, args) {
    if (!host) return window.HoardDemo.call(kind, page, args);
    return new Promise((resolve, reject) => {
      const id = ++seq;
      pending.set(id, { resolve, reject });
      host.postMessage({ id, kind, page, args: args || {} });
    });
  }

  function onHostMessage(m) {
    if (m.id != null && pending.has(m.id)) {
      const p = pending.get(m.id);
      pending.delete(m.id);
      m.ok ? p.resolve(m.data) : p.reject(new Error(m.error || 'Request failed'));
      return;
    }
    switch (m.type) {
      case 'init':
        S.locale = m.locale || S.locale;
        S.currency = m.currency || S.currency;
        S.today = m.today || S.today;
        setFormats();
        applyTheme(m.theme);
        show(m.page || 'networth');
        break;
      case 'show': show(m.page); break;
      case 'theme': applyTheme(m.theme); render(); break;
      case 'refresh': S.cache.clear(); if (S.page) render(); break;
    }
  }

  window.addEventListener('error', e => report({ message: e.message, source: e.filename, line: e.lineno, stack: e.error && e.error.stack }));
  window.addEventListener('unhandledrejection', e => report({ message: String(e.reason && e.reason.message || e.reason), stack: e.reason && e.reason.stack }));
  function report(info) { if (host) host.postMessage({ kind: 'error', args: info }); else console.error(info); }

  document.addEventListener('keydown', e => {
    if (e.key === 'F5' || (e.ctrlKey && e.key.toLowerCase() === 'r')) { e.preventDefault(); S.cache.clear(); render(); }
  });

  // ================================================================ formatting

  let nf0, nf2, nfc, pf0, pf1, nfi, WEEKDAYS = [];
  function setFormats() {
    WEEKDAYS = [1, 2, 3, 4, 5, 6, 0].map(i => new Date(2024, 0, 7 + i).toLocaleDateString(S.locale, { weekday: 'short' }));
    const opt = { style: 'currency', currency: S.currency };
    nf0 = new Intl.NumberFormat(S.locale, { ...opt, maximumFractionDigits: 0, minimumFractionDigits: 0 });
    nf2 = new Intl.NumberFormat(S.locale, { ...opt, maximumFractionDigits: 2, minimumFractionDigits: 2 });
    nfc = new Intl.NumberFormat(S.locale, { ...opt, notation: 'compact', maximumFractionDigits: 1 });
    pf0 = new Intl.NumberFormat(S.locale, { style: 'percent', maximumFractionDigits: 0 });
    pf1 = new Intl.NumberFormat(S.locale, { style: 'percent', maximumFractionDigits: 1, minimumFractionDigits: 1 });
    nfi = new Intl.NumberFormat(S.locale, { maximumFractionDigits: 0 });
  }
  setFormats();
  const cur = v => nf0.format(v || 0);
  const cur2 = v => nf2.format(v || 0);
  const compact = v => Math.abs(v || 0) < 1000 ? nf0.format(v || 0) : nfc.format(v);
  const signed = v => (v > 0 ? '+' : '') + cur(v);
  const pct = (v, d1) => v == null || !isFinite(v) ? '—' : (d1 ? pf1 : pf0).format(v);
  const spct = v => v == null || !isFinite(v) ? '' : (v > 0 ? '+' : '') + pf1.format(v);
  const int = v => nfi.format(v || 0);

  function isoDate(d) { return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`; }
  const D = s => new Date(s + 'T00:00:00');
  const monthKey = s => s.slice(0, 7);
  const monthStart = s => s.slice(0, 7) + '-01';
  function addMonths(s, n) { const d = D(monthStart(s)); d.setMonth(d.getMonth() + n); return isoDate(d); }
  function monthEnd(s) { const d = D(monthStart(s)); d.setMonth(d.getMonth() + 1); d.setDate(0); return isoDate(d); }
  function monthsBetween(from, to) { const out = []; for (let m = monthStart(from); m <= to; m = addMonths(m, 1)) out.push(m); return out; }
  const fmtDate = s => s ? D(s.slice(0, 10)).toLocaleDateString(S.locale, { month: 'short', day: 'numeric', year: 'numeric' }) : '—';
  const fmtDay = s => D(s).toLocaleDateString(S.locale, { month: 'short', day: 'numeric' });
  const fmtMon = s => D(monthStart(s)).toLocaleDateString(S.locale, { month: 'short', year: '2-digit' });
  const fmtMonLong = s => D(monthStart(s)).toLocaleDateString(S.locale, { month: 'long', year: 'numeric' });
  const weekday = s => (D(s).getDay() + 6) % 7; // Monday = 0

  const esc = s => String(s == null ? '' : s).replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  const sum = (a, f) => a.reduce((t, x) => t + (f ? f(x) : x), 0);
  function groupSum(rows, key, val) { const m = new Map(); for (const r of rows) { const k = key(r); m.set(k, (m.get(k) || 0) + val(r)); } return m; }
  function rgba(hex, a) { const n = parseInt(hex.slice(1), 16); return `rgba(${n >> 16},${(n >> 8) & 255},${n & 255},${a})`; }
  const vgrad = (c, a0, a1) => new echarts.graphic.LinearGradient(0, 0, 0, 1, [{ offset: 0, color: rgba(c, a0) }, { offset: 1, color: rgba(c, a1) }]);
  const hgrad = (c0, c1) => new echarts.graphic.LinearGradient(0, 0, 1, 0, [{ offset: 0, color: c0 }, { offset: 1, color: c1 }]);
  const vgrad2 = (c0, c1) => new echarts.graphic.LinearGradient(0, 0, 0, 1, [{ offset: 0, color: c0 }, { offset: 1, color: c1 }]);
  function darken(hex, f) { const n = parseInt(hex.slice(1), 16); const c = [n >> 16, (n >> 8) & 255, n & 255].map(v => Math.round(v * (1 - f))); return '#' + c.map(v => v.toString(16).padStart(2, '0')).join(''); }
  /** Shades of one colour for the children of a treemap or sunburst node, so they stay saturated and readable. */
  const shade = (hex, i) => i % 2 ? darken(hex, 0.12 + 0.06 * Math.min(4, i >> 1)) : lighten(hex, 0.1 * Math.min(3, i >> 1));
  function lighten(hex, f) { const n = parseInt(hex.slice(1), 16); const c = [n >> 16, (n >> 8) & 255, n & 255].map(v => Math.round(v + (255 - v) * f)); return '#' + c.map(v => v.toString(16).padStart(2, '0')).join(''); }

  // ================================================================ theme and chart helpers

  function applyTheme(t) {
    S.dark = !t || t.dark !== false;
    document.documentElement.dataset.theme = S.dark ? 'dark' : 'light';
    T = S.dark
      ? { text: '#e3e7f0', muted: '#8a93a8', split: 'rgba(255,255,255,0.06)', axis: 'rgba(255,255,255,0.16)', tip: 'rgba(14,18,26,0.96)', tipBorder: '#2c3445', panel: '#151a23', panel2: '#1b212c', net: '#FFD23F', ink: '#ffffff', track: 'rgba(255,255,255,0.08)', heat: ['#132235', '#0a5fa8', '#00B4FF', '#FF2E88'] }
      : { text: '#1b2130', muted: '#5d6679', split: 'rgba(0,0,0,0.07)', axis: 'rgba(0,0,0,0.18)', tip: 'rgba(255,255,255,0.98)', tipBorder: '#dfe4ee', panel: '#ffffff', panel2: '#f5f7fb', net: '#E09A00', ink: '#1b2130', track: 'rgba(0,0,0,0.07)', heat: ['#e6f0fb', '#7cc8ff', '#00A0F0', '#FF2E88'] };
  }
  applyTheme({ dark: !window.matchMedia || !window.matchMedia('(prefers-color-scheme: light)').matches });

  function tooltip(extra) {
    return Object.assign({
      trigger: 'axis', confine: true, backgroundColor: T.tip, borderColor: T.tipBorder, borderWidth: 1, padding: [8, 11],
      textStyle: { color: T.text, fontSize: 12, fontFamily: FONT },
      extraCssText: 'border-radius:8px;box-shadow:0 10px 28px rgba(0,0,0,.35);',
      axisPointer: { type: 'shadow', shadowStyle: { color: S.dark ? 'rgba(255,255,255,0.04)' : 'rgba(0,0,0,0.04)' }, lineStyle: { color: T.axis } },
      valueFormatter: v => v == null ? '—' : cur(v),
    }, extra);
  }
  function legend(extra) {
    return Object.assign({ type: 'scroll', top: 2, icon: 'roundRect', itemWidth: 10, itemHeight: 10, itemGap: 14, textStyle: { color: T.muted, fontSize: 11 }, pageTextStyle: { color: T.muted }, pageIconColor: T.muted, pageIconInactiveColor: T.split }, extra);
  }
  function base(o) {
    return Object.assign({
      backgroundColor: 'transparent', color: PAL, animationDuration: 700, animationEasing: 'cubicOut', animationDurationUpdate: 450,
      textStyle: { fontFamily: FONT, color: T.text },
      grid: { left: 8, right: 16, top: 34, bottom: 6, containLabel: true },
      tooltip: tooltip(),
    }, o);
  }
  const catAxis = (data, extra) => Object.assign({ type: 'category', data, axisLine: { lineStyle: { color: T.axis } }, axisTick: { show: false }, axisLabel: { color: T.muted, fontSize: 11 } }, extra);
  const valAxis = extra => Object.assign({ type: 'value', splitLine: { lineStyle: { color: T.split } }, axisLabel: { color: T.muted, fontSize: 11, formatter: v => compact(v) } }, extra);
  const dataZoom = color => [
    { type: 'inside', zoomOnMouseWheel: true, moveOnMouseMove: true },
    {
      type: 'slider', height: 16, bottom: 4, borderColor: 'transparent', backgroundColor: T.track, fillerColor: rgba(color, 0.18),
      handleSize: '120%', handleStyle: { color, borderColor: color }, moveHandleSize: 4, moveHandleStyle: { color },
      textStyle: { color: T.muted, fontSize: 10 }, dataBackground: { lineStyle: { color: T.muted, opacity: 0.5 }, areaStyle: { color: T.muted, opacity: 0.12 } },
      selectedDataBackground: { lineStyle: { color }, areaStyle: { color, opacity: 0.25 } }, labelFormatter: (_, v) => v ? fmtMon(v) : '',
    },
  ];
  const donutCenter = (value, label) => ({
    text: value, subtext: label, left: 'center', top: '40%', itemGap: 2,
    textStyle: { color: T.text, fontSize: 18, fontWeight: 800, fontFamily: FONT }, subtextStyle: { color: T.muted, fontSize: 11 },
  });

  /** Creates (or reuses) the chart in the element with this id and applies the option. */
  function chart(id, option, events) {
    const el = document.getElementById(id);
    if (!el) return null;
    let c = S.charts.get(id);
    if (c && c.getDom() !== el) { c.dispose(); c = null; }
    if (!c) {
      c = echarts.init(el, null, { renderer: 'canvas' });
      S.charts.set(id, c);
      S.observer.observe(el);
    }
    c.setOption(option, true);
    c.off('click');
    c.off('dblclick');
    if (events) for (const [name, fn] of Object.entries(events)) c.on(name, fn);
    return c;
  }
  function sparkline(id, values, type) {
    const vals = downsample(values, 90);
    chart(id, {
      animation: false, grid: { left: 0, right: 0, top: 6, bottom: 0 },
      xAxis: { type: 'category', show: false, boundaryGap: type === 'bar', data: vals.map((_, i) => i) },
      yAxis: { type: 'value', show: false, scale: type !== 'bar' },
      series: [type === 'bar'
        ? { type: 'bar', data: vals, barWidth: '55%', itemStyle: { color: 'rgba(255,255,255,0.35)', borderRadius: [2, 2, 0, 0] }, silent: true }
        : { type: 'line', data: vals, smooth: 0.3, symbol: 'none', silent: true, lineStyle: { color: 'rgba(255,255,255,0.9)', width: 1.6 }, areaStyle: { color: vgrad('#ffffff', 0.35, 0) } }],
    });
  }
  function downsample(values, max) {
    if (values.length <= max) return values;
    const step = values.length / max, out = [];
    for (let i = 0; i < max; i++) out.push(values[Math.floor(i * step)]);
    out[out.length - 1] = values[values.length - 1];
    return out;
  }
  function disposeCharts() {
    for (const c of S.charts.values()) c.dispose();
    S.charts.clear();
    if (S.observer) S.observer.disconnect();
    S.observer = new ResizeObserver(entries => {
      for (const e of entries) { const c = echarts.getInstanceByDom(e.target); if (c) c.resize(); }
    });
  }

  // ================================================================ markup helpers

  const kpi = (cls, label, value, sub, sparkId, small) =>
    `<div class="kpi ${cls}"><div class="l">${esc(label)}</div><div class="v${small ? ' sm' : ''}" title="${esc(String(value).replace(/<[^>]+>/g, ''))}">${value}</div><div class="s">${sub || ''}</div>${sparkId ? `<div class="spark" id="${sparkId}"></div>` : ''}</div>`;
  const panel = (span, color, title, body, tools, id) =>
    `<section class="panel ${span} c-${color}"${id ? ` id="${id}"` : ''}><div class="panel-h"><h3>${title}</h3><div class="tools">${tools || ''}</div></div><div class="panel-b">${body}</div></section>`;
  const chartDiv = (id, h) => `<div class="chart ${h || ''}" id="${id}"></div>`;
  const seg = (name, options, current) =>
    `<div class="seg" data-seg="${name}">${options.map(([v, l]) => `<button data-v="${esc(v)}" class="${String(v) === String(current) ? 'on' : ''}">${esc(l)}</button>`).join('')}</div>`;
  const toggle = (name, label, checked) =>
    `<label class="toggle"><input type="checkbox" data-toggle="${name}"${checked ? ' checked' : ''}><span class="sw"></span>${esc(label)}</label>`;
  const empty = msg => `<div class="empty">${esc(msg)}</div>`;

  function wireControls(root, handlers) {
    root.querySelectorAll('[data-seg]').forEach(s => s.addEventListener('click', e => {
      const b = e.target.closest('button'); if (!b) return;
      s.querySelectorAll('button').forEach(x => x.classList.toggle('on', x === b));
      handlers.seg && handlers.seg(s.dataset.seg, b.dataset.v);
    }));
    root.querySelectorAll('[data-toggle]').forEach(t => t.addEventListener('change', () => handlers.toggle && handlers.toggle(t.dataset.toggle, t.checked)));
    root.querySelectorAll('[data-act]').forEach(b => b.addEventListener('click', () => handlers.act && handlers.act(b.dataset.act, b)));
  }

  /** A sortable table. cols: { key, label, num, html(row), sort(row), cls(row) }. */
  function mountTable(el, cols, rows, opt) {
    opt = opt || {};
    let sortKey = opt.sort, desc = opt.desc !== false;
    const draw = () => {
      let list = rows.slice();
      if (sortKey) {
        const c = cols.find(x => x.key === sortKey);
        const val = c.sort || (r => r[c.key]);
        list.sort((a, b) => { const x = val(a), y = val(b); const r = x == null ? -1 : y == null ? 1 : typeof x === 'string' ? x.localeCompare(y) : x - y; return desc ? -r : r; });
      }
      const limit = opt.limit || 1000, more = list.length - limit;
      if (more > 0) list = list.slice(0, limit);
      el.innerHTML = `<div class="tbl-wrap"${opt.maxHeight ? ` style="max-height:${opt.maxHeight}px"` : ''}><table class="tbl"><thead><tr>${cols.map(c =>
        `<th data-k="${c.key}" class="${c.num ? 'n' : ''} ${sortKey === c.key ? 'sorted' + (desc ? '' : ' asc') : ''}">${esc(c.label)}</th>`).join('')}</tr></thead><tbody>${list.map((r, i) =>
        `<tr data-i="${i}" class="${opt.rowCls ? opt.rowCls(r) : ''}">${cols.map(c => `<td class="${c.num ? 'n' : ''} ${c.cls ? c.cls(r) : ''}">${c.html ? c.html(r) : esc(r[c.key])}</td>`).join('')}</tr>`).join('')}</tbody></table>${more > 0 ? `<div class="note" style="padding:6px 10px">…and ${int(more)} more. Narrow the filters to see them.</div>` : ''}</div>`;
      el.querySelectorAll('th').forEach(th => th.addEventListener('click', () => {
        if (opt.unsortable) return;
        const k = th.dataset.k; if (sortKey === k) desc = !desc; else { sortKey = k; desc = true; }
        draw();
      }));
      el.querySelectorAll('tbody tr').forEach(tr => {
        const r = list[+tr.dataset.i];
        if (opt.onClick) tr.addEventListener('click', () => { el.querySelectorAll('tr.sel').forEach(x => x.classList.remove('sel')); tr.classList.add('sel'); opt.onClick(r, tr); });
        if (opt.onDbl) { tr.addEventListener('dblclick', () => opt.onDbl(r)); tr.title = opt.dblTitle || 'Double-click to open the transactions'; }
      });
      if (opt.after) opt.after(el, list);
    };
    draw();
  }

  function toast(msg, info) {
    const t = document.getElementById('toast');
    t.textContent = msg; t.className = 'toast' + (info ? ' info' : ''); t.hidden = false;
    clearTimeout(toast.h); toast.h = setTimeout(() => { t.hidden = true; }, 4500);
  }
  const openTransactions = (categoryId, from, to) => call('openTransactions', null, { categoryId: categoryId == null ? null : categoryId, from, to }).catch(e => toast(e.message));
  function navigate(page) { if (host) call('navigate', null, { page }).catch(e => toast(e.message)); else show(page); }

  // ================================================================ page plumbing

  const PAGES = {};

  function show(page) {
    if (!PAGES[page]) page = 'networth';
    const changed = S.page !== page;
    S.page = page;
    if (changed) window.scrollTo(0, 0);
    render();
  }

  async function render() {
    const page = S.page; if (!page) return;
    const def = PAGES[page], a = S.args[page];
    const token = ++S.token;
    const serverArgs = def.serverArgs ? def.serverArgs(a) : {};
    const key = page + JSON.stringify(serverArgs);
    let data = S.cache.get(key);
    if (!data) {
      document.getElementById('loading').hidden = false;
      try {
        data = await call('get', page, serverArgs);
        S.cache.set(key, data);
      } catch (e) {
        if (token !== S.token) return;
        disposeCharts();
        app.innerHTML = `<div class="empty">Couldn't load this report: ${esc(e.message)}</div>`;
        return;
      } finally {
        if (token === S.token) document.getElementById('loading').hidden = true;
      }
    }
    if (token !== S.token) return;
    disposeCharts();
    const ctx = { data, a, page, rerender: render, update: null };
    app.innerHTML = '';
    const root = document.createElement('div');
    app.appendChild(root);
    ctx.root = root;
    def.build(ctx);
  }

  /** Re-fetches the current page after a control that changes the server query. */
  function reload() { render(); }

  // ================================================================ Net worth

  PAGES.networth = {
    serverArgs: a => ({ months: a.months || null, includeEstimated: a.includeEstimated }),
    build(ctx) {
      const { data: d, a, root } = ctx;
      const toolbar = `<div class="bar">${seg('months', [[3, '3M'], [6, '6M'], [12, '1Y'], [24, '2Y'], [60, '5Y'], [0, 'All']], a.months || 0)}
        ${toggle('est', 'Estimated history', a.includeEstimated)} ${toggle('bytype', 'By account type', a.byType)}<span class="grow"></span></div>`;
      if (d.empty) {
        root.innerHTML = toolbar + panel('c12', 'blue', 'Net worth', empty('No balance data yet. Sync at least once to start the net-worth history.'));
        wire(); return;
      }
      const n = d.dates.length, last = n - 1;
      const nw = d.netWorth, change = nw[last] - nw[0];
      const idx30 = Math.max(0, d.dates.findIndex(x => x >= isoDate(new Date(D(d.dates[last]).getTime() - 30 * 864e5))));
      const ch30 = nw[last] - nw[idx30];
      const assetTypes = d.types.filter(t => t.kind === 'asset'), debtTypes = d.types.filter(t => t.kind === 'liability');
      const colorOf = {};
      assetTypes.forEach((t, i) => colorOf[t.name] = ASSET_PAL[i % ASSET_PAL.length]);
      debtTypes.forEach((t, i) => colorOf[t.name] = DEBT_PAL[i % DEBT_PAL.length]);
      (d.allocation || []).forEach((g, i) => { if (!colorOf[g.name]) colorOf[g.name] = (g.kind === 'asset' ? ASSET_PAL : DEBT_PAL)[(Object.keys(colorOf).length + i) % 4]; });

      root.innerHTML = toolbar + `<div class="kpis">
          ${kpi('k-blue', 'Net worth', cur(nw[last]), `as of ${fmtDate(d.dates[last])}`, 'sp-nw')}
          ${kpi(change >= 0 ? 'k-green' : 'k-red', 'Change over range', signed(change), `${spct(nw[0] ? change / Math.abs(nw[0]) : null)} since ${fmtDate(d.dates[0])}`)}
          ${kpi('k-cyan', 'Assets', cur(d.assets[last]), `${assetTypes.length} account type(s)`, 'sp-as')}
          ${kpi('k-pink', 'Liabilities', cur(d.liabilities[last]), debtTypes.length ? `${debtTypes.length} account type(s)` : 'none', 'sp-li')}
          ${kpi('k-violet', 'Last 30 days', signed(ch30), nw[idx30] ? spct(ch30 / Math.abs(nw[idx30])) : '')}
        </div>
        <div class="g">
          ${panel('c9', 'blue', 'Net worth over time', chartDiv('nw-main', 'h380'), `<button class="btn" data-act="zoom">Reset zoom</button>`)}
          ${panel('c3', 'violet', 'Asset allocation', chartDiv('nw-alloc', 'h380'))}
        </div>
        <div class="g">
          ${panel('c7', 'green', 'Month-end change', chartDiv('nw-delta', 'h260'))}
          ${panel('c5', 'cyan', 'Where it is held', chartDiv('nw-tree', 'h260'))}
        </div>
        <div class="note">${noteText()}</div>`;
      wire();

      sparkline('sp-nw', nw); sparkline('sp-as', d.assets); sparkline('sp-li', d.liabilities);

      const series = [];
      if (a.byType) {
        for (const t of d.types) series.push({
          name: t.name, type: 'line', stack: 'total', stackStrategy: 'samesign', symbol: 'none', smooth: 0.15, data: t.values,
          lineStyle: { width: 1.2, color: colorOf[t.name] }, itemStyle: { color: colorOf[t.name] },
          areaStyle: { color: vgrad(colorOf[t.name], 0.62, 0.12) }, emphasis: { focus: 'series' },
        });
      } else {
        series.push({ name: 'Assets', type: 'line', symbol: 'none', smooth: 0.15, data: d.assets, lineStyle: { width: 1.5, color: '#00B4FF' }, itemStyle: { color: '#00B4FF' }, areaStyle: { color: vgrad('#00B4FF', 0.55, 0.05) } });
        if (debtTypes.length) series.push({ name: 'Liabilities', type: 'line', symbol: 'none', smooth: 0.15, data: d.liabilities, lineStyle: { width: 1.5, color: '#FF2E88' }, itemStyle: { color: '#FF2E88' }, areaStyle: { color: vgrad('#FF2E88', 0.05, 0.55) } });
      }
      const sparse = n < 40;
      series.push({
        name: 'Net worth', type: 'line', data: nw, z: 10, smooth: 0.15, symbol: sparse ? 'circle' : 'none', symbolSize: 7,
        lineStyle: { width: 3, color: T.net, shadowColor: rgba(T.net, 0.55), shadowBlur: 12 }, itemStyle: { color: T.net },
      });
      const main = chart('nw-main', base({
        legend: legend(),
        grid: { left: 8, right: 16, top: 34, bottom: 34, containLabel: true },
        tooltip: tooltip({ axisPointer: { type: 'line', lineStyle: { color: T.axis } }, order: 'seriesDesc' }),
        xAxis: catAxis(d.dates, {
          boundaryGap: false,
          axisLabel: n > 75
            ? { color: T.muted, fontSize: 11, formatter: v => fmtMon(v), interval: (i, v) => v.slice(8) === '01', hideOverlap: true }
            : { color: T.muted, fontSize: 11, formatter: v => fmtDay(v), hideOverlap: true },
        }),
        yAxis: valAxis(),
        dataZoom: dataZoom('#00B4FF'),
        series,
      }));
      if (a.isolated) isolate(main, a.isolated, d.types);

      // Allocation donut (assets): a click isolates that type in the main chart; clicking it again shows all.
      const alloc = (d.allocation || []).filter(g => g.kind === 'asset' && g.total > 0);
      const totalAssets = sum(alloc, g => g.total);
      chart('nw-alloc', base({
        tooltip: tooltip({ trigger: 'item', formatter: p => `<b>${esc(p.name)}</b><br>${cur(p.value)} · ${pct(p.percent / 100, true)}` }),
        title: donutCenter(compact(totalAssets), 'assets'),
        legend: legend({ top: 'auto', bottom: 0 }),
        series: [{
          type: 'pie', radius: ['52%', '76%'], center: ['50%', '45%'], avoidLabelOverlap: true, padAngle: 2,
          itemStyle: { borderRadius: 6, borderColor: T.panel, borderWidth: 2 }, label: { show: false },
          emphasis: { scale: true, scaleSize: 6, label: { show: false } },
          data: alloc.map(g => ({ name: g.name, value: g.total, itemStyle: { color: colorOf[g.name], opacity: a.isolated && a.isolated !== g.name ? 0.3 : 1 } })),
        }],
      }), {
        click: p => {
          if (!a.byType) { a.byType = true; }
          a.isolated = a.isolated === p.name ? null : p.name;
          ctx.rerender();
        },
      });

      // Month-end change: a click zooms the main chart to that month.
      const months = [], ends = [];
      d.dates.forEach((x, i) => { const m = monthKey(x); if (months[months.length - 1] !== m) { months.push(m); ends.push(i); } else ends[ends.length - 1] = i; });
      const deltas = ends.map((e, i) => nw[e] - (i === 0 ? nw[0] : nw[ends[i - 1]]));
      chart('nw-delta', base({
        grid: { left: 8, right: 16, top: 16, bottom: 6, containLabel: true },
        xAxis: catAxis(months.map(m => fmtMon(m))), yAxis: valAxis(),
        series: [{
          type: 'bar', name: 'Change', barMaxWidth: 34,
          data: deltas.map(v => ({ value: v, itemStyle: { color: v >= 0 ? vgrad2(POS, rgba(POS, 0.35)) : vgrad2(rgba(NEG, 0.35), NEG), borderRadius: v >= 0 ? [5, 5, 0, 0] : [0, 0, 5, 5] } })),
        }],
      }), {
        click: p => { const i = p.dataIndex; main.dispatchAction({ type: 'dataZoom', dataZoomIndex: 0, startValue: i === 0 ? 0 : ends[i - 1] + 1, endValue: ends[i] }); },
      });

      // Treemap: asset types, then accounts.
      chart('nw-tree', base({
        tooltip: tooltip({ trigger: 'item', formatter: p => `<b>${esc(p.name)}</b><br>${cur(p.value)}${p.treePathInfo && p.treePathInfo.length > 2 ? `<br><span style="color:${T.muted}">${esc(p.data.institution || '')}</span>` : ''}` }),
        series: [{
          type: 'treemap', name: 'All assets', roam: false, nodeClick: 'zoomToNode', width: '100%', height: '88%', top: 0,
          breadcrumb: { bottom: 0, height: 18, itemStyle: { color: T.panel2, borderColor: T.tipBorder, textStyle: { color: T.text } }, emphasis: { itemStyle: { color: T.track } } },
          label: { fontSize: 11, color: '#fff', formatter: p => `${p.name}\n${compact(p.value)}`, textShadowColor: 'rgba(0,0,0,.35)', textShadowBlur: 3 },
          upperLabel: { show: true, height: 20, color: '#fff', fontWeight: 700, fontSize: 11, formatter: p => `${p.name}  ${compact(p.value)}` },
          levels: [
            { itemStyle: { borderColor: T.panel, borderWidth: 0, gapWidth: 3 }, upperLabel: { show: false } },
            { itemStyle: { borderColor: T.panel, borderWidth: 3, gapWidth: 2 }, upperLabel: { show: true } },
            { itemStyle: { borderColor: T.panel, borderWidth: 1, gapWidth: 1 }, upperLabel: { show: false } },
          ],
          data: alloc.map(g => ({
            name: g.name, value: g.total, itemStyle: { color: colorOf[g.name] },
            children: g.accounts.filter(x => x.balance > 0).sort((x, y) => y.balance - x.balance).map((x, i) => ({ name: x.name, value: x.balance, institution: x.institution, itemStyle: { color: shade(colorOf[g.name], i) } })),
          })),
        }],
      }));

      function noteText() {
        return 'Drag or scroll the chart to zoom; click a month-end bar to zoom to that month, or an allocation slice to isolate that type. ' +
          (d.observedOnlyEmpty ? 'No day has an observed balance for every account yet, so estimated history is shown.'
            : d.estimatedDays === 0 ? `All ${int(n)} days shown were observed from bank balances.`
              : `${int(d.estimatedDays)} of ${int(n)} days are estimated by rolling balances backward from synced balances through transaction history` +
              (d.reliableFrom ? `; every account has data from ${fmtDate(d.reliableFrom)}.` : '.'));
      }
      function wire() {
        wireControls(root, {
          seg: (_, v) => { a.months = +v || 0; reload(); },
          toggle: (k, on) => { if (k === 'est') { a.includeEstimated = on; reload(); } else { a.byType = on; a.isolated = null; ctx.rerender(); } },
          act: k => { if (k === 'zoom') { const c = S.charts.get('nw-main'); c && c.dispatchAction({ type: 'dataZoom', dataZoomIndex: 0, start: 0, end: 100 }); } },
        });
      }
    },
  };

  function isolate(c, name, types) {
    for (const t of types) c.dispatchAction({ type: t.name === name ? 'legendSelect' : 'legendUnSelect', name: t.name });
  }

  // ================================================================ Cash flow

  PAGES.cashflow = {
    serverArgs: a => ({ months: a.months }),
    build(ctx) {
      const { data: d, a, root } = ctx;
      const rows = d.months, complete = rows.filter(r => r.month < d.currentMonth);
      const tIn = sum(complete, r => r.income), tOut = sum(complete, r => r.expense);
      const avgIn = complete.length ? tIn / complete.length : 0, avgOut = complete.length ? tOut / complete.length : 0;
      const rate = tIn > 0 ? (tIn - tOut) / tIn : null;
      const best = complete.slice().sort((x, y) => y.net - x.net)[0];
      const unc = sum(rows, r => r.uncategorized);

      root.innerHTML = `<div class="bar">${seg('months', [[6, '6M'], [12, '12M'], [24, '24M'], [36, '36M'], [60, '5Y']], a.months)}<span class="grow"></span></div>
        <div class="kpis">
          ${kpi('k-green', 'Avg monthly income', cur(avgIn), `${complete.length} complete month(s)`, 'sp-in')}
          ${kpi('k-pink', 'Avg monthly expenses', cur(avgOut), avgIn ? `${pct(avgOut / avgIn)} of income` : '', 'sp-out')}
          ${kpi(rate == null || rate >= 0 ? 'k-violet' : 'k-red', 'Savings rate', pct(rate, true), `${signed(tIn - tOut)} saved`)}
          ${kpi('k-blue', 'Net this month', signed(rows.length ? rows[rows.length - 1].net : 0), rows.length ? `${fmtMonLong(rows[rows.length - 1].month)} so far` : '', 'sp-net', false)}
          ${kpi('k-gold', 'Best month', best ? signed(best.net) : '—', best ? fmtMonLong(best.month) : '')}
        </div>
        <div class="g">
          ${panel('c8', 'green', 'Income vs. expenses — click a month to explore its spending', chartDiv('cf-main', 'h340'))}
          ${panel('c4', 'violet', 'Savings rate', chartDiv('cf-gauge', 'h340'))}
        </div>
        <div class="g">
          ${panel('c7', 'pink', 'Where the money went', chartDiv('cf-sankey', 'h380'))}
          ${panel('c5', 'cyan', 'Cumulative savings', chartDiv('cf-cum', 'h380'))}
        </div>
        <div class="g">${panel('c12', 'blue', 'By month', '<div id="cf-table"></div>')}</div>
        <div class="note">${esc(d.scope)}${unc > 0 ? ` ${cur(unc)} of uncategorized activity is counted by sign — categorize it for accuracy.` : ''}</div>`;
      wireControls(root, { seg: (_, v) => { a.months = +v; reload(); } });

      sparkline('sp-in', rows.map(r => r.income), 'bar'); sparkline('sp-out', rows.map(r => r.expense), 'bar'); sparkline('sp-net', rows.map(r => r.net));
      const labels = rows.map(r => fmtMon(r.month));
      const drill = i => { const m = rows[i].month; Object.assign(S.args.spending, { preset: 'custom', from: m, to: m, f: {} }); navigate('spending'); };

      chart('cf-main', base({
        legend: legend(),
        xAxis: catAxis(labels), yAxis: valAxis(),
        series: [
          { name: 'Income', type: 'bar', barMaxWidth: 22, barGap: '15%', data: rows.map(r => r.income), itemStyle: { color: vgrad2('#2FF0A8', '#0BA56E'), borderRadius: [5, 5, 0, 0] } },
          { name: 'Expenses', type: 'bar', barMaxWidth: 22, data: rows.map(r => r.expense), itemStyle: { color: vgrad2('#FF5FA2', '#C8105C'), borderRadius: [5, 5, 0, 0] } },
          { name: 'Net', type: 'line', data: rows.map(r => r.net), z: 5, symbol: 'circle', symbolSize: 7, smooth: 0.2, lineStyle: { width: 2.5, color: T.net, shadowColor: rgba(T.net, 0.5), shadowBlur: 8 }, itemStyle: { color: T.net, borderColor: T.panel, borderWidth: 2 } },
        ],
      }), { click: p => drill(p.dataIndex) });
      chart.peek('cf-main').getZr().on('click', e => {
        const c = chart.peek('cf-main'); if (!c || e.target) return;
        const pt = [e.offsetX, e.offsetY]; if (!c.containPixel('grid', pt)) return;
        const i = c.convertFromPixel({ seriesIndex: 0 }, pt)[0]; if (i >= 0 && i < rows.length) drill(i);
      });

      const r100 = rate == null ? 0 : Math.round(rate * 1000) / 10;
      chart('cf-gauge', base({
        tooltip: { show: false },
        series: [{
          type: 'gauge', startAngle: 215, endAngle: -35, min: 0, max: 60, radius: '88%', center: ['50%', '55%'],
          progress: { show: true, width: 18, roundCap: true, itemStyle: { color: hgrad('#7B2FF7', '#FF2E88'), shadowColor: 'rgba(162,89,255,.5)', shadowBlur: 12 } },
          axisLine: { roundCap: true, lineStyle: { width: 18, color: [[1, T.track]] } },
          pointer: { show: false }, axisTick: { show: false },
          splitLine: { distance: -26, length: 6, lineStyle: { color: T.axis, width: 1 } },
          axisLabel: { distance: -14, color: T.muted, fontSize: 10, formatter: v => v + '%' },
          anchor: { show: false },
          title: { offsetCenter: [0, '32%'], color: T.muted, fontSize: 12 },
          detail: { valueAnimation: true, offsetCenter: [0, '0%'], fontSize: 34, fontWeight: 800, color: T.text, formatter: () => rate == null ? '—' : pct(rate, true) },
          data: [{ value: Math.max(0, Math.min(60, r100)), name: 'of income saved' }],
        }],
      }));

      // Sankey: income (and any shortfall) into spending and savings, spending into category groups.
      const groupTotals = [...groupSum(d.groups, g => g.group, g => g.amount)].filter(([, v]) => v > 0).sort((x, y) => y[1] - x[1]);
      const tInAll = sum(rows, r => r.income), tOutAll = sum(groupTotals, g => g[1]);
      const sankey = document.getElementById('cf-sankey');
      if (tInAll <= 0 && tOutAll <= 0) sankey.outerHTML = empty('No income or spending in this range.');
      else {
        const top = groupTotals.slice(0, 11), restSum = sum(groupTotals.slice(11), g => g[1]);
        if (restSum > 0) top.push(['All other groups', restSum]);
        const reserved = new Set(['Income', 'Spending', 'Saved', 'From savings']);
        const gname = n => reserved.has(n) ? n + ' ' : n;
        const nodes = [{ name: 'Income', itemStyle: { color: '#1FD68F' } }, { name: 'Spending', itemStyle: { color: '#FF2E88' } }];
        const links = [];
        const spentFromIncome = Math.min(tInAll, tOutAll);
        if (spentFromIncome > 0) links.push({ source: 'Income', target: 'Spending', value: spentFromIncome });
        if (tInAll > tOutAll) { nodes.push({ name: 'Saved', itemStyle: { color: '#00B4FF' } }); links.push({ source: 'Income', target: 'Saved', value: tInAll - tOutAll }); }
        if (tOutAll > tInAll) { nodes.push({ name: 'From savings', itemStyle: { color: '#FF4D5E' } }); links.push({ source: 'From savings', target: 'Spending', value: tOutAll - tInAll }); }
        top.forEach(([g, v], i) => { nodes.push({ name: gname(g), itemStyle: { color: PAL[(i + 2) % PAL.length] } }); links.push({ source: 'Spending', target: gname(g), value: v }); });
        chart('cf-sankey', base({
          tooltip: tooltip({ trigger: 'item', formatter: p => p.dataType === 'edge' ? `${esc(p.data.source)} → ${esc(p.data.target)}<br><b>${cur(p.value)}</b>` : `<b>${esc(p.name)}</b><br>${cur(p.value)}` }),
          series: [{
            type: 'sankey', left: 8, right: 150, top: 10, bottom: 10, nodeWidth: 14, nodeGap: 9, nodeAlign: 'justify', draggable: false,
            emphasis: { focus: 'adjacency' }, data: nodes, links,
            lineStyle: { color: 'gradient', curveness: 0.5, opacity: S.dark ? 0.38 : 0.3 },
            itemStyle: { borderWidth: 0, borderRadius: 3 },
            label: { color: T.text, fontSize: 11, formatter: p => `{n|${p.name}}  {v|${compact(p.value)}}`, rich: { n: { color: T.text, fontWeight: 600 }, v: { color: T.muted } } },
          }],
        }));
      }

      let run = 0;
      const cum = rows.map(r => (run += r.net));
      const cumColor = cum.length && cum[cum.length - 1] < 0 ? NEG : POS;
      chart('cf-cum', base({
        xAxis: catAxis(labels, { boundaryGap: false }), yAxis: valAxis(),
        tooltip: tooltip({ axisPointer: { type: 'line', lineStyle: { color: T.axis } } }),
        series: [{
          name: 'Saved since start', type: 'line', smooth: 0.25, symbol: 'circle', symbolSize: 6,
          data: cum.map(v => ({ value: v, itemStyle: { color: v >= 0 ? POS : NEG } })),
          lineStyle: { width: 3, color: cumColor, shadowColor: rgba(cumColor, 0.5), shadowBlur: 10 },
          areaStyle: { color: vgrad(cumColor, 0.45, 0.02) },
        }],
      }));

      mountTable(document.getElementById('cf-table'), [
        { key: 'month', label: 'Month', html: r => esc(fmtMonLong(r.month)) },
        { key: 'income', label: 'Income', num: true, html: r => cur(r.income) },
        { key: 'expense', label: 'Expenses', num: true, html: r => cur(r.expense) },
        { key: 'net', label: 'Net', num: true, html: r => signed(r.net), cls: r => r.net >= 0 ? 'pos' : 'neg' },
        { key: 'rate', label: 'Saved', num: true, sort: r => r.income > 0 ? r.net / r.income : null, html: r => r.income > 0 ? pct(r.net / r.income) : '—' },
        { key: 'uncategorized', label: 'Uncategorized', num: true, html: r => r.uncategorized ? cur(r.uncategorized) : '' },
      ], rows, { sort: 'month', maxHeight: 360, onDbl: r => drill(rows.indexOf(r)), dblTitle: 'Double-click to explore that month\'s spending' });
    },
  };
  chart.peek = id => S.charts.get(id);

  // ================================================================ Spending explorer

  const SPEND_PRESETS = [['m1', 'This month'], ['3m', '3M'], ['6m', '6M'], ['12m', '12M'], ['ytd', 'YTD'], ['ly', 'Last year'], ['24m', '24M'], ['36m', '36M']];
  function spendingRange(a) {
    const thisMonth = monthStart(S.today);
    switch (a.preset) {
      case 'custom': return { from: a.from || thisMonth, to: a.to || thisMonth };
      case 'm1': return { from: thisMonth, to: thisMonth };
      case 'ytd': return { from: S.today.slice(0, 4) + '-01-01', to: thisMonth };
      case 'ly': { const y = +S.today.slice(0, 4) - 1; return { from: `${y}-01-01`, to: `${y}-12-01` }; }
      default: { const n = parseInt(a.preset, 10) || 12; return { from: addMonths(thisMonth, -(n - 1)), to: thisMonth }; }
    }
  }

  PAGES.spending = {
    serverArgs: a => spendingRange(a),
    build(ctx) {
      const { data: d, a, root } = ctx;
      const f = a.f || (a.f = {});
      const months = monthsBetween(d.from, d.to);
      const tx = d.transactions.map(t => Object.assign(t, { mk: monthKey(t.d), wd: weekday(t.d) }));
      // Stable colours: by each group's share of the whole range.
      const groupRank = [...groupSum(tx, t => t.g, t => t.amt)].sort((x, y) => y[1] - x[1]).map(x => x[0]);
      const gColor = {}; groupRank.forEach((g, i) => gColor[g] = PAL[i % PAL.length]);
      const MAXG = 10;

      const presetLabel = a.preset === 'custom' ? (d.from === d.to ? fmtMonLong(d.from) : `${fmtMon(d.from)} – ${fmtMon(d.to)}`) : null;
      root.innerHTML = `<div class="bar">${seg('preset', SPEND_PRESETS.concat(presetLabel ? [['custom', presetLabel]] : []), a.preset)}
          <span class="grow"></span><button class="btn primary" data-act="open">Open in Transactions</button></div>
        <div class="chips" id="sp-chips"></div>
        <div class="kpis" id="sp-kpis"></div>
        <div class="g">
          ${panel('c8', 'pink', 'Monthly spending by category group', chartDiv('sp-month', 'h340'), `<span class="hint" style="font-size:11px;opacity:.8">click a month to filter</span>`)}
          ${panel('c4', 'violet', 'Groups and categories', chartDiv('sp-sun', 'h340'))}
        </div>
        <div class="g">
          ${panel('c5', 'orange', 'Top merchants', chartDiv('sp-merch', 'h380'))}
          ${panel('c3', 'cyan', 'By account', chartDiv('sp-acct', 'h380'))}
          ${panel('c4', 'gold', 'By day of week', chartDiv('sp-wd', 'h380'))}
        </div>
        <div class="g">${panel('c12', 'blue', 'Daily spending', chartDiv('sp-cal', 'h200'))}</div>
        <div class="g">${panel('c12', 'green', 'Transactions', '<div id="sp-table"></div>', '', 'sp-table-panel')}</div>
        <div class="note">Every chart filters the others: click a month, a group or category, a merchant, an account, a weekday or a day. ${esc(d.scope)}</div>`;

      wireControls(root, {
        seg: (_, v) => { a.preset = v; if (v !== 'custom') { a.from = a.to = null; } delete f.month; delete f.day; reload(); },
        act: k => {
          if (k !== 'open') return;
          const rows = filtered();
          const cat = f.category ? (rows.find(r => r.c === f.category) || {}).cid : null;
          const grp = !f.category && f.group ? (rows.find(r => r.g === f.group) || {}).gid : null;
          const from = f.day || (f.month ? f.month + '-01' : d.from);
          const to = f.day || (f.month ? monthEnd(f.month) : monthEnd(d.to));
          openTransactions(cat != null ? cat : grp != null ? grp : null, from, to);
        },
      });

      const dims = {
        month: r => r.mk === f.month, group: r => r.g === f.group, category: r => r.c === f.category,
        merchant: r => r.m === f.merchant, account: r => r.acct === f.account, weekday: r => r.wd === +f.weekday, day: r => r.d === f.day,
      };
      function filtered(...except) {
        const active = Object.keys(dims).filter(k => f[k] != null && f[k] !== '' && !except.includes(k));
        return active.length ? tx.filter(r => active.every(k => dims[k](r))) : tx;
      }
      const toggleF = (k, v) => { if (f[k] === v) delete f[k]; else f[k] = v; if (k === 'group') delete f.category; update(); };

      function update() {
        renderChips(); renderKpis(); monthly(); sunburst(); merchants(); accounts(); weekdays(); calendar(); table();
      }

      function renderChips() {
        const names = { month: 'Month', group: 'Group', category: 'Category', merchant: 'Merchant', account: 'Account', weekday: 'Weekday', day: 'Day' };
        const show = { month: v => fmtMonLong(v), weekday: v => WEEKDAYS[+v], day: v => fmtDate(v) };
        const keys = Object.keys(names).filter(k => f[k] != null && f[k] !== '');
        const el = document.getElementById('sp-chips');
        el.innerHTML = keys.length
          ? keys.map(k => `<span class="chip" style="--c:${k === 'group' || k === 'category' ? (gColor[f.group] || '#00b4ff') : '#00b4ff'}"><b>${names[k]}</b>${esc(show[k] ? show[k](f[k]) : f[k])}<button data-k="${k}" title="Remove">✕</button></span>`).join('') +
          `<button class="btn" data-clear>Clear all</button>`
          : `<span class="hint">No filters — click any chart to slice the data.</span>`;
        el.querySelectorAll('button[data-k]').forEach(b => b.addEventListener('click', () => { delete f[b.dataset.k]; if (b.dataset.k === 'group') delete f.category; update(); }));
        const c = el.querySelector('[data-clear]'); if (c) c.addEventListener('click', () => { for (const k of Object.keys(f)) delete f[k]; update(); });
      }

      function renderKpis() {
        const rows = filtered(), total = sum(rows, r => r.amt);
        const monthsIn = f.month || f.day ? 1 : months.length;
        // A year earlier, at group granularity: only comparable when no finer filter is active.
        const finer = f.category || f.merchant || f.account || f.weekday != null || f.day;
        const priorRows = d.prior.filter(p => (!f.month || monthKey(p.month) === f.month) && (!f.group || p.group === f.group));
        const prior = finer ? null : sum(priorRows, p => p.amount);
        const delta = prior == null || prior === 0 ? null : total - prior;
        const merch = [...groupSum(rows, r => r.m, r => r.amt)].sort((x, y) => y[1] - x[1])[0];
        const big = rows.reduce((m, r) => (!m || r.amt > m.amt ? r : m), null);
        const byMonth = months.map(m => sum(rows.filter(r => r.mk === m), r => r.amt));
        document.getElementById('sp-kpis').innerHTML =
          kpi('k-pink', 'Spent', cur(total), `${int(rows.length)} transaction(s)`, 'sp-k1') +
          kpi(delta == null ? 'k-slate' : delta <= 0 ? 'k-green' : 'k-red', 'vs. a year earlier', delta == null ? '—' : signed(delta), delta == null ? (finer ? 'not comparable with this filter' : 'nothing recorded a year earlier') : `${spct(delta / prior)} · ${cur(prior)} then`) +
          kpi('k-orange', 'Monthly average', cur(total / Math.max(1, monthsIn)), `over ${monthsIn} month(s)`) +
          kpi('k-blue', 'Average transaction', cur2(rows.length ? total / rows.length : 0), big ? `largest ${cur(big.amt)} · ${esc(big.m)}` : '') +
          kpi('k-violet', 'Top merchant', merch ? esc(merch[0]) : '—', merch ? `${cur(merch[1])} · ${pct(total ? merch[1] / total : 0)} of spending` : '', null, true);
        sparkline('sp-k1', byMonth, 'bar');
      }

      function monthly() {
        const rows = filtered('month');
        const totals = [...groupSum(rows, r => r.g, r => r.amt)].sort((x, y) => y[1] - x[1]);
        const top = totals.slice(0, MAXG).map(x => x[0]), topSet = new Set(top);
        const fold = totals.length > MAXG;
        const names = fold ? top.concat(['All other groups']) : top;
        const cell = new Map();
        for (const r of rows) { const g = topSet.has(r.g) ? r.g : 'All other groups'; const k = r.mk + '|' + g; cell.set(k, (cell.get(k) || 0) + r.amt); }
        const finer = f.category || f.merchant || f.account || f.weekday != null || f.day;
        const prior = finer ? null : months.map(m => sum(d.prior.filter(p => monthKey(p.month) === monthKey(m) && (!f.group || p.group === f.group)), p => p.amount));
        const series = names.map(g => ({
          name: g, type: 'bar', stack: 's', barMaxWidth: 44, emphasis: { focus: 'series' },
          itemStyle: { color: g === 'All other groups' ? '#6B7790' : gColor[g], borderColor: T.panel, borderWidth: 0.5 },
          data: months.map(m => ({ value: Math.round((cell.get(monthKey(m) + '|' + g) || 0) * 100) / 100, itemStyle: f.month && monthKey(m) !== f.month ? { opacity: 0.28 } : undefined })),
        }));
        if (series.length) series[series.length - 1].itemStyle.borderRadius = [4, 4, 0, 0];
        if (prior && prior.some(v => v > 0)) series.push({
          name: 'A year earlier', type: 'line', data: prior, symbol: 'circle', symbolSize: 5, z: 10,
          lineStyle: { type: 'dashed', width: 2, color: T.ink, opacity: 0.75 }, itemStyle: { color: T.ink },
        });
        chart('sp-month', base({
          legend: legend(), xAxis: catAxis(months.map(fmtMon)), yAxis: valAxis(),
          tooltip: tooltip({ order: 'valueDesc', formatter: ps => {
            const items = ps.filter(p => p.value > 0 || p.seriesName === 'A year earlier');
            const tot = sum(ps.filter(p => p.seriesName !== 'A year earlier'), p => p.value || 0);
            return `<b>${esc(ps[0].name)}</b> · ${cur(tot)}<br>` + items.map(p => `${p.marker}${esc(p.seriesName)} <b style="float:right;margin-left:18px">${cur(p.value)}</b>`).join('<br>');
          } }),
          series,
        }), { click: p => toggleF('month', monthKey(months[p.dataIndex])) });
      }

      function sunburst() {
        const rows = filtered('group', 'category');
        const tree = new Map();
        for (const r of rows) {
          if (!tree.has(r.g)) tree.set(r.g, new Map());
          const m = tree.get(r.g); m.set(r.c, (m.get(r.c) || 0) + r.amt);
        }
            const data = [...tree].map(([g, cats]) => {
          const children = [...cats].filter(([, v]) => v > 0).sort((x, y) => y[1] - x[1]).map(([c, v], i) => ({
            name: c, value: v, gname: g, cname: c,
            itemStyle: { color: shade(lighten(gColor[g] || '#6B7790', 0.12), i), opacity: (f.group && f.group !== g) || (f.category && f.category !== c) ? 0.25 : 1 },
          }));
          return { name: g, gname: g, value: sum(children, c => c.value), children, itemStyle: { color: gColor[g] || '#6B7790', opacity: f.group && f.group !== g ? 0.25 : 1 } };
        }).filter(x => x.value > 0).sort((x, y) => y.value - x.value);
        const total = sum(data, x => x.value);
        chart('sp-sun', base({
          tooltip: tooltip({ trigger: 'item', formatter: p => p.data && p.data.gname ? `<b>${esc(p.name)}</b>${p.data.cname ? `<br><span style="color:${T.muted}">${esc(p.data.gname)}</span>` : ''}<br>${cur(p.value)} · ${pct(total ? p.value / total : 0, true)}` : '' }),
          series: [{
            type: 'sunburst', radius: ['16%', '94%'], nodeClick: false, sort: null, data,
            itemStyle: { borderColor: T.panel, borderWidth: 1.5, borderRadius: 3 },
            label: { color: '#fff', fontSize: 10, minAngle: 14, textShadowColor: 'rgba(0,0,0,.4)', textShadowBlur: 3, overflow: 'truncate', width: 70 },
            levels: [{}, { r0: '16%', r: '56%', label: { rotate: 'tangential', fontWeight: 700 } }, { r0: '57%', r: '94%', label: { rotate: 'radial', align: 'center' } }],
            emphasis: { focus: 'ancestor' },
          }],
          graphic: [{ type: 'text', left: 'center', top: 'middle', style: { text: compact(total), fill: T.text, font: `800 13px ${FONT}` }, silent: true }],
        }), {
          click: p => {
            if (!p.data || !p.data.gname) return;
            if (p.data.cname) {
              if (f.category === p.data.cname && f.group === p.data.gname) delete f.category; else { f.group = p.data.gname; f.category = p.data.cname; }
              update();
            } else toggleF('group', p.data.gname);
          },
        });
      }

      function merchants() {
        const rows = filtered('merchant');
        const top = [...groupSum(rows, r => r.m, r => r.amt)].filter(x => x[1] > 0).sort((x, y) => y[1] - x[1]).slice(0, 15).reverse();
        const counts = groupSum(rows, r => r.m, () => 1);
        chart('sp-merch', base({
          grid: { left: 8, right: 56, top: 8, bottom: 6, containLabel: true },
          xAxis: valAxis({ splitNumber: 3 }), yAxis: catAxis(top.map(x => x[0]), { axisLabel: { color: T.text, fontSize: 11, width: 130, overflow: 'truncate' }, axisLine: { show: false } }),
          tooltip: tooltip({ formatter: ps => `<b>${esc(ps[0].name)}</b><br>${cur(ps[0].value)} · ${int(counts.get(ps[0].name))} transaction(s)` }),
          series: [{
            type: 'bar', barMaxWidth: 16, data: top.map(x => ({ value: x[1], itemStyle: { opacity: f.merchant && f.merchant !== x[0] ? 0.3 : 1 } })),
            itemStyle: { color: hgrad('#FF5E1A', '#FFC53D'), borderRadius: [0, 6, 6, 0] },
            label: { show: true, position: 'right', color: T.muted, fontSize: 10, formatter: p => compact(p.value) },
          }],
        }), { click: p => toggleF('merchant', top[p.dataIndex][0]) });
      }

      function accounts() {
        const rows = filtered('account');
        const items = [...groupSum(rows, r => r.acct, r => r.amt)].filter(x => x[1] > 0).sort((x, y) => y[1] - x[1]);
        const total = sum(items, x => x[1]);
        chart('sp-acct', base({
          tooltip: tooltip({ trigger: 'item', formatter: p => `<b>${esc(p.name)}</b><br>${cur(p.value)} · ${pct(p.percent / 100, true)}` }),
          title: donutCenter(compact(total), `${items.length} account(s)`),
          legend: legend({ top: 'auto', bottom: 0 }),
          series: [{
            type: 'pie', radius: ['50%', '74%'], center: ['50%', '44%'], padAngle: 2, label: { show: false },
            itemStyle: { borderRadius: 5, borderColor: T.panel, borderWidth: 2 },
            data: items.map((x, i) => ({ name: x[0], value: x[1], itemStyle: { color: ['#22D3EE', '#5C7CFF', '#A259FF', '#00E5A0', '#FF2E88', '#FFB020', '#FF6B2C'][i % 7], opacity: f.account && f.account !== x[0] ? 0.28 : 1 } })),
          }],
        }), { click: p => toggleF('account', p.name) });
      }

      function weekdays() {
        const rows = filtered('weekday');
        const totals = WEEKDAYS.map((_, i) => sum(rows.filter(r => r.wd === i), r => r.amt));
        const counts = WEEKDAYS.map((_, i) => rows.filter(r => r.wd === i).length);
        const max = Math.max(...totals, 1);
        chart('sp-wd', base({
          grid: { left: 8, right: 12, top: 16, bottom: 6, containLabel: true },
          xAxis: catAxis(WEEKDAYS), yAxis: valAxis(),
          tooltip: tooltip({ formatter: ps => `<b>${esc(ps[0].name)}</b><br>${cur(ps[0].value)} · ${int(counts[ps[0].dataIndex])} transaction(s)` }),
          series: [{
            type: 'bar', barMaxWidth: 34,
            data: totals.map((v, i) => ({
              value: v, itemStyle: {
                color: vgrad2(i >= 5 ? '#FFE14D' : '#FFB020', i >= 5 ? '#FF8A00' : '#E06A00'), borderRadius: [6, 6, 0, 0],
                opacity: f.weekday != null && +f.weekday !== i ? 0.28 : 0.55 + 0.45 * (v / max),
              },
            })),
          }],
        }), { click: p => toggleF('weekday', String(p.dataIndex)) });
      }

      function calendar() {
        const rows = filtered('day');
        const byDay = groupSum(rows, r => r.d, r => r.amt);
        const end = monthEnd(d.to);
        // At least six months, at most twelve, ending with the range: a lone month would stretch the cells.
        const startMonth = addMonths(d.to, -Math.min(11, Math.max(5, months.length - 1)));
        const vals = [...byDay].filter(([day]) => day >= startMonth && day <= end);
        const max = Math.max(1, ...vals.map(v => v[1]));
        chart('sp-cal', base({
          tooltip: tooltip({ trigger: 'item', formatter: p => `<b>${fmtDate(p.value[0])}</b><br>${cur(p.value[1])}` }),
          visualMap: { show: false, min: 0, max: Math.min(max, quantile(vals.map(v => v[1]), 0.95) || max), inRange: { color: T.heat } },
          calendar: {
            range: [startMonth, end], top: 22, left: 40, right: 10, bottom: 4, cellSize: ['auto', 'auto'],
            itemStyle: { color: T.track, borderColor: T.panel, borderWidth: 2 }, splitLine: { show: false },
            dayLabel: { color: T.muted, fontSize: 10, firstDay: 1, nameMap: WEEKDAYS.map(w => w.slice(0, 2)).slice(6).concat(WEEKDAYS.map(w => w.slice(0, 2)).slice(0, 6)) },
            monthLabel: { color: T.muted, fontSize: 10, nameMap: Array.from({ length: 12 }, (_, i) => new Date(2024, i, 1).toLocaleDateString(S.locale, { month: 'short' })) },
            yearLabel: { show: false },
          },
          series: [{
            type: 'heatmap', coordinateSystem: 'calendar', data: vals,
            itemStyle: { borderRadius: 3 }, emphasis: { itemStyle: { borderColor: T.ink, borderWidth: 1 } },
          }, f.day ? { type: 'scatter', coordinateSystem: 'calendar', data: [[f.day, 1]], symbol: 'roundRect', symbolSize: 14, itemStyle: { color: 'transparent', borderColor: T.ink, borderWidth: 2 }, silent: true, tooltip: { show: false } } : null].filter(Boolean),
        }), { click: p => { if (p.seriesType === 'heatmap') toggleF('day', p.value[0]); } });
      }

      function table() {
        const rows = filtered();
        mountTable(document.getElementById('sp-table'), [
          { key: 'd', label: 'Date', html: r => esc(fmtDate(r.d)) },
          { key: 'm', label: 'Merchant', html: r => `<span class="dot" style="background:${gColor[r.g] || '#6B7790'}"></span>${esc(r.m)}` },
          { key: 'desc', label: 'Description', html: r => `<span style="color:var(--muted)">${esc(r.desc)}</span>` },
          { key: 'g', label: 'Group' },
          { key: 'c', label: 'Category' },
          { key: 'acct', label: 'Account' },
          { key: 'amt', label: 'Amount', num: true, html: r => cur2(r.amt), cls: r => r.amt < 0 ? 'pos' : '' },
        ], rows, { sort: 'd', limit: 400, maxHeight: 440, onDbl: r => openTransactions(r.cid, r.d, r.d) });
        document.querySelector('#sp-table-panel h3').textContent = `Transactions · ${int(rows.length)} · ${cur(sum(rows, r => r.amt))}`;
      }

      if (!tx.length) {
        document.getElementById('sp-kpis').innerHTML = '';
        document.querySelectorAll('#sp-month,#sp-sun,#sp-merch,#sp-acct,#sp-wd,#sp-cal').forEach(el => el.outerHTML = empty('No spending in this range.'));
        document.getElementById('sp-chips').innerHTML = '';
        table();
        return;
      }
      update();
    },
  };

  function quantile(values, q) {
    if (!values.length) return 0;
    const s = values.slice().sort((x, y) => x - y);
    return s[Math.min(s.length - 1, Math.floor(q * s.length))];
  }

  // ================================================================ Budget vs. actual

  PAGES.budget = {
    serverArgs: a => ({ month: a.month || monthStart(S.today) }),
    build(ctx) {
      const { data: d, a, root } = ctx;
      const month = d.month, lines = d.lines;
      const targeted = lines.filter(l => l.target != null);
      const over = targeted.filter(l => l.status === 'over').length, risk = targeted.filter(l => l.status === 'risk').length;
      const unbudgeted = d.totalActual - d.targetedActual;
      const usedTotal = d.totalTarget > 0 ? d.targetedActual / d.totalTarget : null;
      const projected = d.isCurrentMonth ? d.targetedProjected : d.targetedActual;
      if (a.sel && !lines.some(l => l.group === a.sel)) a.sel = null;
      const maxMonth = addMonths(monthStart(S.today), 1);

      root.innerHTML = `<div class="bar">
          <div class="month-nav"><button class="btn icon" data-act="prev" title="Previous month">‹</button><span>${esc(fmtMonLong(month))}</span>
          <button class="btn icon" data-act="next" title="Next month"${month >= maxMonth ? ' disabled' : ''}>›</button></div>
          <button class="btn" data-act="now">This month</button><span class="grow"></span></div>
        <div class="kpis">
          ${kpi('k-blue', 'Monthly target', cur(d.totalTarget), `${targeted.length} group(s) with a target`)}
          ${kpi('k-orange', d.isCurrentMonth ? 'Spent so far' : 'Spent', cur(d.targetedActual), usedTotal == null ? 'groups with a target' : `${pct(usedTotal)} of target${d.isCurrentMonth ? ` · day ${d.dayOfMonth} of ${d.daysInMonth}` : ''}`)}
          ${kpi(projected > d.totalTarget && d.totalTarget > 0 ? 'k-red' : 'k-violet', d.isCurrentMonth ? 'Projected month end' : 'Result', cur(projected), d.totalTarget > 0 ? `${signed(d.totalTarget - projected)} vs. target` : '')}
          ${kpi(over ? 'k-red' : 'k-green', 'Groups over target', int(over), `${risk} at risk`)}
          ${kpi('k-slate', 'Spending without a target', cur(unbudgeted), `${lines.filter(l => l.target == null && l.actual > 0).length} group(s)`)}
        </div>
        ${!targeted.length ? `<div class="note">No budget targets for this month yet. Set them on the Budget page — Hoard suggests each from the last 12 months of spending.</div>` : ''}
        <div class="g">
          ${panel('c8', 'orange', 'Target vs. actual by group — click a group for its history', chartDiv('bd-bullet'))}
          ${panel('c4', 'violet', d.isCurrentMonth ? 'Pace this month' : 'Month result', chartDiv('bd-gauge', 'h340'))}
        </div>
        <div class="g">
          ${panel('c6', 'blue', esc(a.sel ? `${a.sel}: last 12 months` : 'Groups with a target: last 12 months'), chartDiv('bd-hist', 'h300'), a.sel ? `<button class="btn" data-act="all">All groups</button>` : '', 'bd-hist-panel')}
          ${panel('c6', 'pink', 'Share of target used, by month', chartDiv('bd-heat', 'h300'))}
        </div>
        <div class="g">${panel('c12', 'green', 'Groups', '<div id="bd-table"></div>')}</div>
        <div class="note">Double-click a group in the table to open its transactions for the month. Targets are set on the Budget page.</div>`;
      wireControls(root, {
        act: k => {
          if (k === 'prev') a.month = addMonths(month, -1);
          else if (k === 'next') a.month = addMonths(month, 1);
          else if (k === 'now') a.month = monthStart(S.today);
          else if (k === 'all') { a.sel = null; ctx.rerender(); return; }
          reload();
        },
      });

      // Bullet chart.
      const shown = lines.filter(l => l.target != null || l.actual > 0).sort((x, y) => (x.target || 0) - (y.target || 0) || x.actual - y.actual);
      const bullet = document.getElementById('bd-bullet');
      bullet.style.height = Math.max(300, 34 * shown.length + 60) + 'px';
      const sel = g => !a.sel || a.sel === g ? 1 : 0.3;
      chart('bd-bullet', base({
        legend: legend({ data: ['Target', d.isCurrentMonth ? 'Spent so far' : 'Actual'].concat(d.isCurrentMonth ? ['Projected'] : []) }),
        grid: { left: 8, right: 60, top: 34, bottom: 6, containLabel: true },
        xAxis: valAxis(), yAxis: catAxis(shown.map(l => l.group), { axisLabel: { color: T.text, fontSize: 11, width: 140, overflow: 'truncate' } }),
        tooltip: tooltip({ formatter: ps => {
          const l = shown[ps[0].dataIndex];
          return `<b>${esc(l.group)}</b><br>Target <b style="float:right;margin-left:20px">${l.target == null ? '—' : cur(l.target)}</b><br>Spent <b style="float:right">${cur(l.actual)}</b>` +
            (d.isCurrentMonth ? `<br>Projected <b style="float:right">${cur(l.projected)}</b>` : '') + (l.used != null ? `<br>Used <b style="float:right">${pct(l.used)}</b>` : '') +
            `<br>Forecast <b style="float:right">${cur(l.forecast)}</b>`;
        } }),
        series: [
          { name: 'Target', type: 'bar', barWidth: 20, barGap: '-100%', z: 1, data: shown.map(l => ({ value: l.target, itemStyle: { opacity: sel(l.group) } })), itemStyle: { color: S.dark ? 'rgba(255,255,255,0.12)' : 'rgba(0,0,0,0.09)', borderRadius: 4 } },
          {
            name: d.isCurrentMonth ? 'Spent so far' : 'Actual', type: 'bar', barWidth: 9, z: 3,
            data: shown.map(l => ({ value: l.actual, itemStyle: { color: hgrad(rgba(STATUS[l.status], 0.65), STATUS[l.status]), borderRadius: 5, opacity: sel(l.group), shadowColor: rgba(STATUS[l.status], 0.5), shadowBlur: 6 } })),
            label: { show: true, position: 'right', distance: 26, color: T.muted, fontSize: 10, formatter: p => { const l = shown[p.dataIndex]; return l.used != null ? pct(l.used) : ''; } },
          },
        ].concat(d.isCurrentMonth ? [{ name: 'Projected', type: 'scatter', z: 4, symbol: 'rect', symbolSize: [3, 22], data: shown.map(l => ({ value: l.projected, itemStyle: { opacity: sel(l.group) } })), itemStyle: { color: T.ink } }] : []),
      }), { click: p => { a.sel = a.sel === shown[p.dataIndex].group ? null : shown[p.dataIndex].group; ctx.rerender(); } });

      // Pace gauge: outer ring = share of target spent, inner ring = share of the month gone.
      const used = Math.round((usedTotal || 0) * 1000) / 10;
      const elapsed = d.isCurrentMonth ? Math.round(d.dayOfMonth / d.daysInMonth * 1000) / 10 : 100;
      const usedColor = used > 100 ? STATUS.over : used > elapsed + 5 ? STATUS.risk : STATUS.ok;
      const ring = (radius, width, value, color, name) => ({
        type: 'gauge', startAngle: 90, endAngle: -270, min: 0, max: 100, radius, center: ['50%', '50%'],
        pointer: { show: false }, axisTick: { show: false }, splitLine: { show: false }, axisLabel: { show: false },
        progress: { show: true, roundCap: true, width, itemStyle: { color, shadowColor: typeof color === 'string' ? rgba(color, 0.5) : undefined, shadowBlur: 10 } },
        axisLine: { lineStyle: { width, color: [[1, T.track]] } }, title: { show: false }, detail: { show: false },
        data: [{ value: Math.min(100, value), name }],
      });
      chart('bd-gauge', base({
        tooltip: { show: false },
        series: [ring('86%', 18, used, usedColor, 'Target used'), ring('62%', 10, elapsed, '#5C7CFF', 'Month gone')],
        graphic: [
          { type: 'text', left: 'center', top: '40%', style: { text: usedTotal == null ? '—' : pct(usedTotal), fill: T.text, font: `800 30px ${FONT}`, align: 'center' } },
          { type: 'text', left: 'center', top: '53%', style: { text: 'of target used', fill: T.muted, font: `12px ${FONT}`, align: 'center' } },
          { type: 'text', left: 'center', bottom: 6, style: { text: d.isCurrentMonth ? `Inner ring: ${pct(elapsed / 100)} of the month gone` : 'Finished month', fill: T.muted, font: `11px ${FONT}`, align: 'center' } },
        ],
      }));

      // History: one group, or every group with a target.
      const histMonths = monthsBetween(addMonths(month, -11), month);
      const hist = d.history.filter(h => a.sel ? h.group === a.sel : h.target != null);
      const act = histMonths.map(m => sum(hist.filter(h => h.month === m), h => h.actual));
      const tgt = histMonths.map(m => { const xs = hist.filter(h => h.month === m && h.target != null); return xs.length ? sum(xs, h => h.target) : null; });
      chart('bd-hist', base({
        legend: legend(), xAxis: catAxis(histMonths.map(fmtMon)), yAxis: valAxis(),
        series: [
          { name: 'Spent', type: 'bar', barMaxWidth: 30, data: act.map((v, i) => ({ value: v, itemStyle: { color: tgt[i] == null ? vgrad2('#2BD9FE', '#0A6CFF') : v > tgt[i] ? vgrad2('#FF6B81', '#D3123A') : vgrad2('#3DF5B0', '#0A9E68'), borderRadius: [5, 5, 0, 0] } })) },
          { name: 'Target', type: 'line', step: 'middle', data: tgt, symbol: 'none', lineStyle: { type: 'dashed', width: 2, color: T.net }, itemStyle: { color: T.net } },
        ],
      }));

      // Heatmap: groups x months, coloured by share of target used.
      const heatGroups = [...new Set(d.history.filter(h => h.target != null || h.actual > 0).map(h => h.group))]
        .sort((x, y) => sum(d.history.filter(h => h.group === y), h => h.actual) - sum(d.history.filter(h => h.group === x), h => h.actual)).slice(0, 14).reverse();
      const cells = [];
      d.history.forEach(h => {
        const yi = heatGroups.indexOf(h.group), xi = histMonths.indexOf(h.month);
        if (yi < 0 || xi < 0) return;
        cells.push({ value: [xi, yi, h.target ? Math.round(h.actual / h.target * 100) : -1], actual: h.actual, target: h.target });
      });
      chart('bd-heat', base({
        grid: { left: 8, right: 12, top: 10, bottom: 40, containLabel: true },
        xAxis: catAxis(histMonths.map(fmtMon), { splitArea: { show: false } }),
        yAxis: catAxis(heatGroups, { axisLabel: { color: T.text, fontSize: 11, width: 120, overflow: 'truncate' } }),
        tooltip: tooltip({ trigger: 'item', formatter: p => `<b>${esc(heatGroups[p.value[1]])}</b> · ${fmtMonLong(histMonths[p.value[0]])}<br>Spent ${cur(p.data.actual)}` + (p.data.target ? `<br>Target ${cur(p.data.target)} · ${p.value[2]}% used` : '<br>No target') }),
        visualMap: {
          type: 'piecewise', orient: 'horizontal', left: 'center', bottom: 0, itemWidth: 12, itemHeight: 10, textStyle: { color: T.muted, fontSize: 10 },
          pieces: [{ lt: 0, label: 'No target', color: S.dark ? '#2a3244' : '#d9dee8' }, { gte: 0, lt: 80, label: '< 80%', color: '#0FBF7A' }, { gte: 80, lt: 100, label: '80–100%', color: '#9BE15D' },
            { gte: 100, lt: 120, label: '100–120%', color: '#FFA41B' }, { gte: 120, label: '> 120%', color: '#FF3B5C' }],
        },
        series: [{
          type: 'heatmap', data: cells, itemStyle: { borderColor: T.panel, borderWidth: 2, borderRadius: 4 },
          label: { show: true, fontSize: 9, color: '#fff', formatter: p => p.value[2] >= 0 ? p.value[2] + '%' : '' },
          emphasis: { itemStyle: { borderColor: T.ink, borderWidth: 1 } },
        }],
      }), { click: p => { a.sel = heatGroups[p.value[1]]; const m = histMonths[p.value[0]]; if (m !== month) { a.month = m; reload(); } else ctx.rerender(); } });

      const STATUS_TEXT = { ok: 'On track', risk: 'At risk', over: 'Over', none: 'No target' };
      mountTable(document.getElementById('bd-table'), [
        { key: 'status', label: 'Status', sort: r => ({ over: 3, risk: 2, ok: 1, none: 0 })[r.status], html: r => `<span class="pill p-${r.status}">${STATUS_TEXT[r.status]}</span>` },
        { key: 'group', label: 'Group' },
        { key: 'target', label: 'Target', num: true, html: r => r.target == null ? '—' : cur(r.target) },
        { key: 'actual', label: 'Spent', num: true, html: r => cur(r.actual) },
        { key: 'projected', label: 'Projected', num: true, html: r => cur(r.projected) },
        { key: 'left', label: 'Left', num: true, sort: r => r.target == null ? null : r.target - r.projected, html: r => r.target == null ? '' : signed(r.target - r.projected), cls: r => r.target == null ? '' : r.target - r.projected >= 0 ? 'pos' : 'neg' },
        { key: 'used', label: 'Used', num: true, html: r => r.used == null ? '' : `<div style="display:flex;gap:8px;align-items:center;justify-content:flex-end"><div class="meter" style="width:90px"><i style="width:${Math.min(100, r.used * 100)}%;background:${STATUS[r.status]}"></i></div>${pct(r.used)}</div>` },
        { key: 'forecast', label: 'Forecast', num: true, html: r => cur(r.forecast) },
      ], lines, {
        sort: 'actual', maxHeight: 420, rowCls: r => a.sel === r.group ? 'sel' : '',
        onClick: r => { a.sel = r.group; ctx.rerender(); },
        onDbl: r => openTransactions(r.groupId, month, monthEnd(month)),
      });
    },
  };

  // ================================================================ Balances

  PAGES.balances = {
    build(ctx) {
      const { data: d, a, root } = ctx;
      const owners = [...new Set(d.groups.flatMap(g => g.accounts.map(x => x.owner)))].sort();
      if (a.owner && !owners.includes(a.owner)) a.owner = null;
      const accts = d.groups.flatMap((g, gi) => g.accounts.map(x => Object.assign({}, x, { type: g.name, kind: g.kind, gi })))
        .filter(x => !a.owner || x.owner === a.owner);
      const counted = accts.filter(x => !x.excluded);
      const assets = sum(counted.filter(x => x.kind === 'asset'), x => x.balance), debts = sum(counted.filter(x => x.kind === 'liability'), x => x.balance);
      const types = d.groups.map(g => g.name);
      const colorOf = {}; let ai = 0, li = 0;
      d.groups.forEach(g => colorOf[g.name] = g.kind === 'asset' ? ASSET_PAL[ai++ % ASSET_PAL.length] : DEBT_PAL[li++ % DEBT_PAL.length]);
      const banks = new Set(accts.map(x => x.institution));

      root.innerHTML = `<div class="bar">${owners.length > 1 ? `<label class="lbl">Owner</label>${seg('owner', [['', 'Everyone']].concat(owners.map(o => [o, o])), a.owner || '')}` : ''}
          ${toggle('excl', 'Show excluded accounts', a.showExcluded)}<span class="grow"></span></div>
        <div class="kpis">
          ${kpi('k-blue', 'Net worth', cur(assets + debts), a.owner ? esc(a.owner) : 'everyone')}
          ${kpi('k-green', 'Assets', cur(assets), `${counted.filter(x => x.kind === 'asset').length} account(s)`)}
          ${kpi('k-pink', 'Liabilities', cur(debts), `${counted.filter(x => x.kind === 'liability').length} account(s)`)}
          ${kpi('k-violet', 'Accounts', int(accts.length), `at ${banks.size} institution(s)${accts.length - counted.length ? ` · ${accts.length - counted.length} excluded` : ''}`)}
          ${kpi('k-slate', 'Latest balance', d.latestBalanceUtc ? fmtDate(d.latestBalanceUtc) : '—', 'most recent sync', null, true)}
        </div>
        <div class="g">
          ${panel('c7', 'green', 'Assets by type and account — click to drill in', chartDiv('bl-tree', 'h380'))}
          ${panel('c5', 'blue', 'Balance by account type — click to filter the list', chartDiv('bl-types', 'h380'))}
        </div>
        <div class="g">
          ${panel('c4', 'violet', 'Assets by institution', chartDiv('bl-bank', 'h380'))}
          ${panel('c8', 'cyan', a.type ? `Accounts · ${esc(a.type)}` : 'Accounts', '<div id="bl-table"></div>', a.type ? `<button class="btn" data-act="all">All types</button>` : '')}
        </div>
        <div class="note">Excluded accounts are listed but never counted in totals. Manage types under Accounts › Account types and owners under Accounts › Household members.</div>`;
      wireControls(root, {
        seg: (_, v) => { a.owner = v || null; ctx.rerender(); },
        toggle: (_, on) => { a.showExcluded = on; ctx.rerender(); },
        act: () => { a.type = null; ctx.rerender(); },
      });

      const assetAccts = counted.filter(x => x.kind === 'asset' && x.balance > 0);
      const byType = [...groupSum(assetAccts, x => x.type, x => x.balance)].sort((x, y) => y[1] - x[1]);
      chart('bl-tree', base({
        tooltip: tooltip({ trigger: 'item', formatter: p => `<b>${esc(p.name)}</b><br>${cur(p.value)} · ${pct(assets ? p.value / assets : 0, true)} of assets${p.data && p.data.inst ? `<br><span style="color:${T.muted}">${esc(p.data.inst)} · ${esc(p.data.owner)}</span>` : ''}` }),
        series: [{
          type: 'treemap', name: 'All assets', roam: false, nodeClick: 'zoomToNode', width: '100%', height: '90%', top: 0,
          breadcrumb: { bottom: 0, height: 18, itemStyle: { color: T.panel2, borderColor: T.tipBorder, textStyle: { color: T.text } } },
          label: { fontSize: 11, color: '#fff', formatter: p => `${p.name}\n{b|${compact(p.value)}}`, rich: { b: { fontSize: 13, fontWeight: 800, color: '#fff', padding: [3, 0, 0, 0] } }, textShadowColor: 'rgba(0,0,0,.35)', textShadowBlur: 3 },
          upperLabel: { show: true, height: 22, color: '#fff', fontWeight: 700, fontSize: 11, formatter: p => `${p.name}  ·  ${compact(p.value)}` },
          levels: [{ itemStyle: { gapWidth: 3, borderWidth: 0 }, upperLabel: { show: false } }, { itemStyle: { borderColor: T.panel, borderWidth: 3, gapWidth: 2 }, upperLabel: { show: true } }, { itemStyle: { borderColor: T.panel, borderWidth: 1, gapWidth: 1 }, upperLabel: { show: false } }],
          data: byType.map(([t, v]) => ({ name: t, value: v, itemStyle: { color: colorOf[t] }, children: assetAccts.filter(x => x.type === t).sort((x, y) => y.balance - x.balance).map((x, i) => ({ name: x.name, value: x.balance, inst: x.institution, owner: x.owner, itemStyle: { color: shade(colorOf[t], i) } })) })),
        }],
      }));

      const typeTotals = types.map(t => ({ t, v: sum(counted.filter(x => x.type === t), x => x.balance) })).filter(x => x.v !== 0).sort((x, y) => x.v - y.v);
      chart('bl-types', base({
        grid: { left: 8, right: 60, top: 10, bottom: 6, containLabel: true },
        xAxis: valAxis(), yAxis: catAxis(typeTotals.map(x => x.t), { axisLabel: { color: T.text, fontSize: 11 }, axisLine: { show: false } }),
        series: [{
          type: 'bar', barMaxWidth: 20,
          data: typeTotals.map(x => ({ value: x.v, itemStyle: { color: hgrad(rgba(colorOf[x.t], 0.55), colorOf[x.t]), borderRadius: x.v >= 0 ? [0, 6, 6, 0] : [6, 0, 0, 6], opacity: a.type && a.type !== x.t ? 0.3 : 1 } })),
          label: { show: true, position: 'right', color: T.muted, fontSize: 10, formatter: p => compact(p.value) },
        }],
      }), { click: p => { const t = typeTotals[p.dataIndex].t; a.type = a.type === t ? null : t; ctx.rerender(); } });

      const banksTotal = [...groupSum(assetAccts, x => x.institution, x => x.balance)].sort((x, y) => y[1] - x[1]);
      chart('bl-bank', base({
        tooltip: tooltip({ trigger: 'item', formatter: p => `<b>${esc(p.name)}</b><br>${cur(p.value)} · ${pct(p.percent / 100, true)}` }),
        legend: legend({ top: 'auto', bottom: 0 }),
        series: [{
          type: 'pie', radius: ['22%', '74%'], center: ['50%', '45%'], roseType: 'radius', label: { show: false },
          itemStyle: { borderRadius: 6, borderColor: T.panel, borderWidth: 2 },
          data: banksTotal.map(([b, v], i) => ({ name: b, value: v, itemStyle: { color: PAL[(i + 4) % PAL.length] } })),
        }],
      }));

      const list = accts.filter(x => (a.showExcluded || !x.excluded) && (!a.type || x.type === a.type));
      mountTable(document.getElementById('bl-table'), [
        { key: 'type', label: 'Type', sort: r => r.gi, html: r => `<span class="dot" style="background:${colorOf[r.type]}"></span>${esc(r.type)}` },
        { key: 'name', label: 'Account' },
        { key: 'institution', label: 'Institution' },
        { key: 'owner', label: 'Owner' },
        { key: 'balance', label: 'Balance', num: true, html: r => cur2(r.balance), cls: r => r.balance < 0 ? 'neg' : '' },
        { key: 'share', label: 'Share of assets', num: true, sort: r => r.kind === 'asset' && !r.excluded ? r.balance : null, html: r => r.kind === 'asset' && !r.excluded && assets > 0 ? `<div style="display:flex;gap:8px;align-items:center;justify-content:flex-end"><div class="meter" style="width:80px"><i style="width:${Math.max(0, r.balance / assets * 100)}%;background:${colorOf[r.type]}"></i></div>${pct(r.balance / assets, true)}</div>` : '' },
        { key: 'asOf', label: 'As of', html: r => r.asOf ? esc(fmtDate(r.asOf)) : '' },
        { key: 'note', label: '', html: r => r.excluded ? 'excluded from net worth' : '' },
      ], list, { sort: 'balance', maxHeight: 380, rowCls: r => r.excluded ? 'dim' : '' });
    },
  };

  // ================================================================ College savings

  PAGES.college = {
    serverArgs: a => ({ typeId: a.typeId, ratePercent: a.ratePercent, contribution: a.contribution }),
    build(ctx) {
      const { data: d, a, root } = ctx;
      if (d.typeId != null) a.typeId = d.typeId;
      const owners = d.owners || [];
      const toolbar = `<div class="bar">
          <label class="lbl">Account type</label><select data-k="type">${(d.types || []).map(t => `<option value="${t.id}"${t.id === d.typeId ? ' selected' : ''}>${esc(t.name)}</option>`).join('')}</select>
          <label class="lbl">Annual growth</label><input type="range" min="0" max="12" step="0.5" value="${a.ratePercent}" data-k="rate"><b id="cl-rate" style="min-width:42px">${a.ratePercent}%</b>
          <label class="lbl">Monthly contribution</label><input type="text" data-k="contrib" placeholder="auto (12-mo avg)" value="${a.contribution == null ? '' : a.contribution}" style="width:130px" title="Applies to accounts with no planned figure of their own. Blank = each account's average deposits over the last 12 months.">
          <button class="btn primary" data-act="apply">Recalculate</button><span class="grow"></span></div>`;
      if (!owners.length) {
        root.innerHTML = toolbar + panel('c12', 'violet', 'College savings', empty('No accounts of this type. Create a "College Savings" account type and assign accounts to it to use this report.'));
        wire(); return;
      }
      const months = owners.map(o => o.monthsTo18).filter(m => m != null && m > 0);
      const contributed = sum(owners, o => o.current + o.monthly * (o.monthsTo18 || 0));
      const growth = d.projectedTotal - contributed;
      const colorOf = {}; owners.forEach((o, i) => colorOf[o.name] = ['#00B4FF', '#FF2E88', '#00E5A0', '#FFB020', '#A259FF', '#2BD9FE'][i % 6]);

      root.innerHTML = toolbar + `<div class="kpis">
          ${kpi('k-blue', 'Saved today', cur(d.currentTotal), `${esc(d.typeName)} · ${owners.length} owner(s)`)}
          ${kpi('k-green', 'Projected at 18', cur(d.projectedTotal), `at ${pct(d.annualRate, true)} a year`)}
          ${kpi('k-orange', 'Monthly contributions', cur(sum(owners, o => o.monthly)), 'planned, page figure or 12-mo average')}
          ${kpi('k-violet', 'Growth', signed(growth), `on ${cur(contributed)} put in`)}
          ${kpi('k-cyan', 'Time to go', months.length ? `${(Math.min(...months) / 12).toFixed(1)} yrs` : '—', months.length > 1 ? `up to ${(Math.max(...months) / 12).toFixed(1)} years` : 'until the next 18th birthday')}
        </div>
        <div class="g">
          ${panel('c8', 'green', 'Projected growth to age 18', chartDiv('cl-path', 'h380'))}
          ${panel('c4', 'blue', 'Today vs. at 18', chartDiv('cl-bars', 'h380'))}
        </div>
        <div class="g">${panel('c12', 'violet', 'Owners and accounts — type a planned monthly figure to override the estimate', '<div id="cl-table"></div>')}</div>
        <div class="note">Assumes ${pct(d.annualRate, true)} annual growth, compounded monthly, with contributions continuing until each owner turns 18. Solid lines include growth; dashed lines are what was put in. ${owners.some(o => !o.hasBirthday && o.name !== 'Unassigned') ? 'Owners without a date of birth have no projection — set it under Accounts › Household members.' : ''}</div>`;
      wire();

      const series = [];
      owners.filter(o => o.path).forEach(o => {
        const c = colorOf[o.name];
        series.push({ name: o.name, type: 'line', smooth: 0.2, symbol: 'none', data: o.path.map(p => [p.date, p.value]), lineStyle: { width: 3, color: c, shadowColor: rgba(c, 0.5), shadowBlur: 10 }, itemStyle: { color: c }, areaStyle: { color: vgrad(c, 0.35, 0.02) } });
        series.push({ name: o.name + ' · put in', type: 'line', symbol: 'none', data: o.path.map(p => [p.date, p.contributed]), lineStyle: { width: 1.5, type: 'dashed', color: c }, itemStyle: { color: c } });
      });
      const pathEl = document.getElementById('cl-path');
      if (!series.length) pathEl.outerHTML = empty('Add owners with dates of birth to see projections.');
      else chart('cl-path', base({
        legend: legend({ data: owners.filter(o => o.path).map(o => o.name) }),
        tooltip: tooltip({ axisPointer: { type: 'line', lineStyle: { color: T.axis } } }),
        xAxis: { type: 'time', axisLine: { lineStyle: { color: T.axis } }, axisLabel: { color: T.muted, fontSize: 11 }, splitLine: { show: false } },
        yAxis: valAxis(), series,
      }));

      chart('cl-bars', base({
        legend: legend(), xAxis: catAxis(owners.map(o => o.name)), yAxis: valAxis(),
        series: [
          { name: 'Today', type: 'bar', barMaxWidth: 30, data: owners.map(o => o.current), itemStyle: { color: vgrad2('#2BD9FE', '#0A6CFF'), borderRadius: [5, 5, 0, 0] } },
          { name: 'At 18', type: 'bar', barMaxWidth: 30, data: owners.map(o => o.projected == null ? o.current : o.projected), itemStyle: { color: vgrad2('#3DF5B0', '#0A9E68'), borderRadius: [5, 5, 0, 0] } },
        ],
      }));

      const rows = [];
      owners.forEach(o => {
        rows.push({ total: true, name: `${o.name} total`, detail: [o.age != null ? `age ${o.age}` : '', o.eighteenth ? `turns 18 on ${fmtDate(o.eighteenth)}` : 'no date of birth'].filter(Boolean).join(' · '), balance: o.current, monthly: o.monthly, projected: o.projected });
        o.accounts.forEach(x => rows.push(Object.assign({ detail: x.bank }, x)));
      });
      mountTable(document.getElementById('cl-table'), [
        { key: 'name', label: 'Owner / account', html: r => r.total ? esc(r.name) : `<span style="padding-left:14px">${esc(r.name)}</span>` },
        { key: 'detail', label: '', html: r => `<span style="color:var(--muted)">${esc(r.detail)}</span>` },
        { key: 'balance', label: 'Today', num: true, html: r => cur(r.balance) },
        { key: 'planned', label: 'Planned / mo', num: true, html: r => r.total ? '' : `<input type="text" data-acct="${r.accountId}" value="${r.planned == null ? '' : r.planned}" placeholder="—">` },
        { key: 'monthly', label: 'Using / mo', num: true, html: r => cur(r.monthly) },
        { key: 'source', label: '', html: r => r.total ? '' : `<span style="color:var(--muted)">${esc(r.source)}</span>` },
        { key: 'projected', label: 'At 18', num: true, html: r => r.projected == null ? '—' : cur(r.projected) },
      ], rows, {
        unsortable: true, maxHeight: 460, rowCls: r => r.total ? 'total' : '',
        after: el => el.querySelectorAll('input[data-acct]').forEach(inp => {
          const commit = async () => {
            const text = inp.value.replace(/[^0-9.,-]/g, '').replace(/,/g, '').trim();
            const orig = inp.defaultValue.trim();
            if (text === orig) return;
            const value = text === '' ? null : Number(text);
            if (text !== '' && !isFinite(value)) { toast(`"${inp.value}" is not a number.`); return; }
            inp.defaultValue = text;
            try { await call('setPlanned', null, { accountId: +inp.dataset.acct, value }); S.cache.clear(); reload(); }
            catch (e) { toast(e.message); }
          };
          inp.addEventListener('change', commit);
          inp.addEventListener('keydown', e => { if (e.key === 'Enter') { e.preventDefault(); inp.blur(); } });
        }),
      });

      function wire() {
        const rate = root.querySelector('[data-k="rate"]');
        rate.addEventListener('input', () => { document.getElementById('cl-rate').textContent = rate.value + '%'; });
        rate.addEventListener('change', () => { a.ratePercent = +rate.value; reload(); });
        root.querySelector('[data-k="type"]').addEventListener('change', e => { a.typeId = +e.target.value; reload(); });
        const contrib = root.querySelector('[data-k="contrib"]');
        const apply = () => { const t = contrib.value.replace(/[^0-9.]/g, ''); a.contribution = t === '' ? null : Number(t); reload(); };
        contrib.addEventListener('keydown', e => { if (e.key === 'Enter') apply(); });
        wireControls(root, { act: k => { if (k === 'apply') apply(); } });
      }
    },
  };

  // ================================================================ Subscriptions

  PAGES.subscriptions = {
    build(ctx) {
      const { data: d, a, root } = ctx;
      const all = d.subscriptions;
      const list = all.filter(s => (!a.activeOnly || s.active) && (a.cadence === 'all' || s.cadence === a.cadence));
      if (a.sel && !list.some(s => s.vendor === a.sel)) a.sel = null;
      const active = all.filter(s => s.active);
      const top = active[0];

      root.innerHTML = `<div class="bar">${seg('cadence', [['all', 'All'], ['Monthly', 'Monthly'], ['Quarterly', 'Quarterly'], ['Yearly', 'Yearly']], a.cadence)}
          ${toggle('active', 'Active only', a.activeOnly)}<span class="grow"></span></div>
        <div class="kpis">
          ${kpi('k-pink', 'Per year', cur(d.activeAnnualCost), `${active.length} active subscription(s)`)}
          ${kpi('k-orange', 'Per month', cur(d.activeAnnualCost / 12), 'monthly equivalent')}
          ${kpi('k-blue', 'Billed monthly', cur(sum(active.filter(s => s.cadence === 'Monthly'), s => s.annual) / 12), `${active.filter(s => s.cadence === 'Monthly').length} billed monthly`)}
          ${kpi('k-violet', 'Biggest', top ? esc(top.vendor) : '—', top ? `${cur(top.annual)} a year` : '', null, true)}
          ${kpi('k-slate', 'Lapsed', int(all.length - active.length), 'charges have stopped')}
        </div>
        <div class="g">
          ${panel('c5', 'pink', 'Annual cost by vendor — click to see its charges', chartDiv('sb-bars'))}
          ${panel('c7', 'blue', 'Charge timeline', chartDiv('sb-time'))}
        </div>
        <div class="g">
          ${panel('c4', 'violet', 'By category', chartDiv('sb-cat', 'h340'))}
          ${panel('c8', 'orange', a.sel ? `Charges · ${esc(a.sel)}` : 'Subscriptions', '<div id="sb-table"></div>', a.sel ? `<button class="btn" data-act="all">All subscriptions</button>` : '')}
        </div>
        <div class="note">Looked at ${int(d.examined)} money-out transactions since ${fmtDate(d.from)} in the account types ticked for spending reports. A subscription is the same vendor charging the same or a similar amount every month, quarter or year.</div>`;
      wireControls(root, {
        seg: (_, v) => { a.cadence = v; ctx.rerender(); },
        toggle: (_, on) => { a.activeOnly = on; ctx.rerender(); },
        act: () => { a.sel = null; ctx.rerender(); },
      });
      if (!list.length) {
        document.querySelectorAll('#sb-bars,#sb-time,#sb-cat').forEach(el => el.outerHTML = empty('No recurring charges found.'));
        document.getElementById('sb-table').innerHTML = '';
        return;
      }

      const byCost = list.slice().sort((x, y) => x.annual - y.annual);
      const h = Math.max(300, 26 * byCost.length + 40) + 'px';
      document.getElementById('sb-bars').style.height = h;
      document.getElementById('sb-time').style.height = h;
      const pick = v => { a.sel = a.sel === v ? null : v; ctx.rerender(); };
      const op = s => (a.sel && a.sel !== s.vendor ? 0.25 : s.active ? 1 : 0.45);
      chart('sb-bars', base({
        grid: { left: 8, right: 60, top: 26, bottom: 6, containLabel: true },
        legend: legend({ data: Object.keys(CADENCE).map(name => ({ name, itemStyle: { color: CADENCE[name] } })), selectedMode: false }),
        xAxis: valAxis(), yAxis: catAxis(byCost.map(s => s.vendor), { axisLabel: { color: T.text, fontSize: 11, width: 130, overflow: 'truncate' }, axisLine: { show: false } }),
        tooltip: tooltip({ formatter: ps => { const s = byCost[ps[0].dataIndex]; return `<b>${esc(s.vendor)}</b><br>${cur(s.annual)} a year<br>${cur2(s.latest)} ${s.cadence.toLowerCase()}${s.active ? '' : ' · lapsed'}`; } }),
        series: Object.keys(CADENCE).map(name => ({ name, type: 'bar', stack: 'c', data: [], itemStyle: { color: CADENCE[name] } })).concat([{
          type: 'bar', stack: 'c', barMaxWidth: 16,
          data: byCost.map(s => ({ value: s.annual, itemStyle: { color: hgrad(rgba(CADENCE[s.cadence] || '#00B4FF', 0.5), CADENCE[s.cadence] || '#00B4FF'), borderRadius: [0, 6, 6, 0], opacity: op(s) } })),
          label: { show: true, position: 'right', color: T.muted, fontSize: 10, formatter: p => compact(p.value) },
        }]),
      }), { click: p => pick(byCost[p.dataIndex].vendor) });

      const maxCharge = Math.max(...byCost.flatMap(s => s.charges.map(c => c.amount)), 1);
      chart('sb-time', base({
        grid: { left: 8, right: 20, top: 26, bottom: 6, containLabel: true },
        tooltip: tooltip({ trigger: 'item', formatter: p => `<b>${esc(p.data.vendor)}</b><br>${fmtDate(p.value[0])} · ${cur2(p.data.amount)}<br><span style="color:${T.muted}">${esc(p.data.desc)}</span>` }),
        xAxis: { type: 'time', axisLine: { lineStyle: { color: T.axis } }, axisLabel: { color: T.muted, fontSize: 11 }, splitLine: { show: true, lineStyle: { color: T.split } } },
        yAxis: catAxis(byCost.map(s => s.vendor), { axisLabel: { show: false }, axisLine: { show: false }, splitLine: { show: true, lineStyle: { color: T.split } } }),
        series: [{
          type: 'scatter',
          data: byCost.flatMap((s, i) => s.charges.map(c => ({
            value: [c.date, i], vendor: s.vendor, amount: c.amount, desc: c.desc, symbolSize: 6 + 16 * Math.sqrt(c.amount / maxCharge),
            itemStyle: { color: CADENCE[s.cadence] || '#00B4FF', opacity: op(s) * 0.9, shadowColor: rgba(CADENCE[s.cadence] || '#00B4FF', 0.6), shadowBlur: 6 },
          }))),
        }],
      }), { click: p => pick(p.data.vendor) });

      const cats = [...groupSum(list, s => s.category || 'Uncategorized', s => s.annual)].sort((x, y) => y[1] - x[1]);
      chart('sb-cat', base({
        tooltip: tooltip({ trigger: 'item', formatter: p => `<b>${esc(p.name)}</b><br>${cur(p.value)} a year · ${pct(p.percent / 100, true)}` }),
        title: donutCenter(compact(sum(cats, c => c[1])), 'a year'),
        legend: legend({ top: 'auto', bottom: 0 }),
        series: [{
          type: 'pie', radius: ['50%', '74%'], center: ['50%', '44%'], padAngle: 2, label: { show: false },
          itemStyle: { borderRadius: 5, borderColor: T.panel, borderWidth: 2 },
          data: cats.map(([c, v], i) => ({ name: c, value: v, itemStyle: { color: PAL[(i + 1) % PAL.length] } })),
        }],
      }));

      const tbl = document.getElementById('sb-table');
      if (a.sel) {
        const s = list.find(x => x.vendor === a.sel);
        mountTable(tbl, [
          { key: 'date', label: 'Date', html: r => esc(fmtDate(r.date)) },
          { key: 'desc', label: 'Description' },
          { key: 'account', label: 'Account' },
          { key: 'amount', label: 'Amount', num: true, html: r => cur2(r.amount) },
        ], s.charges, { sort: 'date', maxHeight: 340 });
      } else {
        mountTable(tbl, [
          { key: 'vendor', label: 'Vendor', html: r => `<span class="dot" style="background:${CADENCE[r.cadence] || '#00B4FF'}"></span>${esc(r.vendor)}` },
          { key: 'cadence', label: 'Every' },
          { key: 'latest', label: 'Latest', num: true, html: r => cur2(r.latest) },
          { key: 'annual', label: 'Per year', num: true, html: r => cur(r.annual) },
          { key: 'last', label: 'Last charge', html: r => esc(fmtDate(r.last)) },
          { key: 'count', label: 'Charges', num: true, sort: r => r.charges.length, html: r => int(r.charges.length) },
          { key: 'category', label: 'Category', html: r => esc(r.category || '') },
          { key: 'active', label: 'Status', sort: r => r.active ? 1 : 0, html: r => r.active ? '<span class="pill p-ok">Active</span>' : '<span class="pill p-none">Lapsed</span>' },
        ], list, { sort: 'annual', maxHeight: 340, onClick: r => pick(r.vendor), rowCls: r => r.active ? '' : 'dim' });
      }
    },
  };

  // ================================================================ Home dashboard

  // The Dashboard page: the most useful charts of the other reports, all following one header of filters
  // (person, bank, institution, months). The filters are remembered between sessions.
  const HOME_KEY = 'hoard.home.v1';
  const HOME_PRESETS = [['1m', 'This month'], ['3m', '3M'], ['6m', '6M'], ['ytd', 'YTD'], ['12m', '1Y'], ['24m', '2Y'], ['all', 'All'], ['custom', 'Custom']];
  const HOME_DIMS = [['people', 'Person', 'owner'], ['banks', 'Bank', 'bank'], ['institutions', 'Institution', 'institution']];
  let homeDirty = false;

  (function loadHome() {
    try {
      const saved = JSON.parse(localStorage.getItem(HOME_KEY) || 'null');
      if (!saved) return;
      const a = S.args.home;
      if (HOME_PRESETS.some(p => p[0] === saved.preset)) a.preset = saved.preset;
      for (const k of ['from', 'to']) if (typeof saved[k] === 'string' && /^\d{4}-\d{2}-01$/.test(saved[k])) a[k] = saved[k];
      for (const [k] of HOME_DIMS) if (Array.isArray(saved[k])) a[k] = saved[k].filter(x => typeof x === 'string');
    } catch { /* a damaged entry just means default filters */ }
  })();
  function saveHome() {
    const a = S.args.home;
    try { localStorage.setItem(HOME_KEY, JSON.stringify({ preset: a.preset, from: a.from, to: a.to, people: a.people, banks: a.banks, institutions: a.institutions })); } catch { /* not fatal */ }
  }

  function homeRange(a) {
    const cur = monthStart(S.today);
    const back = n => ({ from: addMonths(cur, -(n - 1)), to: cur });
    switch (a.preset) {
      case '1m': return back(1);
      case '3m': return back(3);
      case '6m': return back(6);
      case 'ytd': return { from: S.today.slice(0, 4) + '-01-01', to: cur };
      case '24m': return back(24);
      case 'all': return { from: null, to: cur };
      case 'custom': {
        let from = a.from || addMonths(cur, -11), to = a.to || cur;
        if (to > cur) to = cur;
        if (from > to) [from, to] = [to, from];
        return { from, to };
      }
      default: return back(12);
    }
  }
  const selText = list => !list.length ? 'All' : list.length === 1 ? list[0] : `${list.length} selected`;

  /** Closes any open filter list; filters changed while it was open apply now (one reload, not one per tick). */
  function closeFilterLists() {
    document.querySelectorAll('.ms.open').forEach(m => { m.classList.remove('open'); m.querySelector('.ms-pop').hidden = true; });
    if (homeDirty) { homeDirty = false; saveHome(); reload(); }
  }
  document.addEventListener('click', closeFilterLists);
  document.addEventListener('keydown', e => { if (e.key === 'Escape') closeFilterLists(); });

  /** A multi-select filter: a button that shows the choice and a list of checkboxes with how many accounts each has. */
  function msel(name, label, options, chosen) {
    const on = chosen.length > 0;
    return `<div class="ms" data-ms="${name}">
      <button class="ms-btn${on ? ' on' : ''}" title="${esc(on ? chosen.join(', ') : 'Every ' + label.toLowerCase())}"><span class="ms-l">${esc(label)}</span><span class="ms-v">${esc(selText(chosen))}</span><span class="ms-car">▾</span></button>
      <div class="ms-pop" hidden>
        <div class="ms-head"><span>${esc(label)}</span><button class="lnk" data-all>Show all</button></div>
        ${options.length ? options.map(o => `<label class="ms-i${o.count ? '' : ' dim'}"><input type="checkbox" value="${esc(o.v)}"${chosen.includes(o.v) ? ' checked' : ''}><span class="ms-n">${esc(o.v)}</span><span class="ms-c">${o.count}</span></label>`).join('') : '<div class="ms-i dim">None</div>'}
      </div></div>`;
  }

  PAGES.home = {
    serverArgs: a => { const r = homeRange(a); return { from: r.from, to: r.to, people: a.people, banks: a.banks, institutions: a.institutions }; },
    build(ctx) {
      const { data: d, a, root } = ctx;
      const all = d.accounts;
      const matches = (x, skip) => HOME_DIMS.every(([k, , field]) => k === skip || !a[k].length || a[k].includes(x[field]));
      const sel = all.filter(x => matches(x));
      const live = sel.filter(x => !x.excluded);
      const bal = x => x.end != null ? x.end : x.balance;
      const filtered = HOME_DIMS.some(([k]) => a[k].length);

      // Filter lists: every value, counted against the other two filters, so a choice never hides the way back.
      const options = {};
      for (const [k, , field] of HOME_DIMS) {
        const values = [...new Set(all.map(x => x[field]))].sort((x, y) => (x === 'Unassigned') - (y === 'Unassigned') || x.localeCompare(y));
        options[k] = values.map(v => ({ v, count: all.filter(x => x[field] === v && matches(x, k)).length }));
      }

      // ---- figures
      const nw = d.netWorth, n = nw ? nw.dates.length : 0, last = n - 1;
      const nwEnd = nw ? nw.netWorth[last] : sum(live, bal);
      const assetsEnd = nw ? nw.assets[last] : sum(live.filter(x => x.kind === 'asset'), bal);
      const debtsEnd = nw ? nw.liabilities[last] : sum(live.filter(x => x.kind === 'liability'), bal);
      const change = nw ? nw.netWorth[last] - nw.netWorth[0] : null;
      const months = d.months;
      const tIn = sum(months, m => m.income), tOut = sum(months, m => m.expense);
      const rate = tIn > 0 ? (tIn - tOut) / tIn : null;
      const r = homeRange(a);
      const rangeText = a.preset === 'all' ? `All history (since ${fmtMonLong(d.firstMonth)})`
        : r.from === r.to ? fmtMonLong(r.from) : `${fmtMonLong(r.from)} – ${fmtMonLong(r.to)}`;

      // ---- colours: account types in the net-worth order (assets cool, debts warm), spending groups by size
      const colorOf = {};
      let ai = 0, li = 0;
      const typeOrder = nw ? nw.types.map(t => [t.name, t.kind]) : [];
      for (const x of live) if (!typeOrder.some(t => t[0] === x.type)) typeOrder.push([x.type, x.kind]);
      for (const [t, k] of typeOrder) if (!colorOf[t]) colorOf[t] = k === 'liability' ? DEBT_PAL[li++ % DEBT_PAL.length] : ASSET_PAL[ai++ % ASSET_PAL.length];
      const groupTotals = [...groupSum(d.spending, x => x.g, x => x.amt)].filter(g => g[1] > 0).sort((x, y) => y[1] - x[1]);
      const gColor = {}; groupTotals.forEach(([g], i) => gColor[g] = PAL[i % PAL.length]);

      // ---- header and layout
      const when = s => new Date(s).toLocaleString(S.locale, { dateStyle: 'medium', timeStyle: 'short' });
      const asOf = d.latestBalanceUtc ? `Balances as of ${when(d.latestBalanceUtc)}` : 'No balances yet — run a sync';
      const sync = d.lastSyncUtc ? `last sync ${when(d.lastSyncUtc)}` : 'never synced';
      const failing = d.failingInstitutions ? ` · <span class="bad">${int(d.failingInstitutions)} institution(s) failing</span>` : '';
      const openBtn = page => `<button class="btn" data-nav="${page}">Open report ›</button>`;
      const noSpend = empty('No spending in this range.');

      root.innerHTML = `
        <header class="hd">
          <div class="hd-t"><h1>Dashboard</h1><div class="hd-sub">${esc(asOf)} · ${esc(sync)}${failing}</div></div>
          <div class="hd-f">
            ${HOME_DIMS.map(([k, label]) => msel(k, label, options[k], a[k])).join('')}
            <div class="hd-date">
              ${seg('preset', HOME_PRESETS, a.preset)}
              ${a.preset === 'custom' ? `<span class="hd-custom"><input type="month" data-m="from" value="${r.from.slice(0, 7)}" max="${S.today.slice(0, 7)}"><span>to</span><input type="month" data-m="to" value="${r.to.slice(0, 7)}" max="${S.today.slice(0, 7)}"></span>` : ''}
            </div>
            ${filtered || a.preset !== '12m' ? '<button class="btn" data-act="reset" title="Every account, the last 12 months">Reset</button>' : ''}
          </div>
        </header>
        <div class="hd-scope"><b>${esc(rangeText)}</b> · ${filtered ? `${int(sel.length)} of ${int(all.length)} accounts` : `all ${int(all.length)} accounts`}</div>
        ${sel.length === 0 ? `<div class="g">${panel('c12', 'red', 'Nothing to show', empty('No account matches these filters. Choose Show all in a filter, or Reset.'))}</div>` : `
        <div class="kpis">
          ${kpi('k-blue', 'Net worth', cur(nwEnd), nw ? `as of ${fmtDate(nw.dates[last])}` : `${int(live.length)} account(s)`, nw ? 'h-sp-nw' : null)}
          ${kpi(change == null || change >= 0 ? 'k-green' : 'k-red', 'Change', change == null ? '—' : signed(change), change == null ? 'no balance history' : `${spct(nw.netWorth[0] ? change / Math.abs(nw.netWorth[0]) : null)} since ${fmtDate(nw.dates[0])}`)}
          ${kpi('k-cyan', 'Assets', cur(assetsEnd), `${int(live.filter(x => x.kind === 'asset').length)} account(s)`, nw ? 'h-sp-as' : null)}
          ${kpi('k-pink', 'Liabilities', cur(debtsEnd), `${int(live.filter(x => x.kind === 'liability').length)} account(s)`, nw ? 'h-sp-li' : null)}
          ${kpi('k-gold', 'Income', cur(tIn), months.length ? `${cur(tIn / months.length)} a month` : '', 'h-sp-in')}
          ${kpi('k-orange', 'Spending', cur(tOut), months.length ? `${cur(tOut / months.length)} a month` : '', 'h-sp-out')}
          ${kpi(rate == null || rate >= 0 ? 'k-violet' : 'k-red', 'Savings rate', pct(rate, true), tIn > 0 ? `${signed(tIn - tOut)} saved` : 'no income in range')}
        </div>
        <div class="g">
          ${panel('c8', 'blue', 'Net worth over time', nw ? chartDiv('h-nw', 'h340') : empty('No balance history for these accounts yet. Sync to start it.'), openBtn('networth'))}
          ${panel('c4', 'violet', 'Asset allocation', chartDiv('h-alloc', 'h340'))}
        </div>
        <div class="g">
          ${panel('c7', 'green', 'Income vs. expenses', chartDiv('h-cf', 'h300'), openBtn('cashflow'))}
          ${panel('c5', 'pink', 'Spending by category', d.spending.length ? chartDiv('h-sun', 'h300') : noSpend, openBtn('spending'))}
        </div>
        <div class="g">
          ${panel('c4', 'cyan', 'Net worth by person', chartDiv('h-person', 'h260'))}
          ${panel('c4', 'gold', 'Net worth by bank', chartDiv('h-bank', 'h260'))}
          ${panel('c4', 'orange', 'Top merchants', d.spending.length ? chartDiv('h-merch', 'h260') : noSpend)}
        </div>
        ${d.investments ? `<div class="g">
          ${panel('c5', 'violet', 'Investments', `<div class="kpis" style="grid-template-columns:1fr 1fr;margin:0">
              ${kpi('k-blue', 'Portfolio', cur(d.investments.total), `${signed(d.investments.changeMonth)} this month`)}
              ${kpi(d.investments.changeYear >= 0 ? 'k-green' : 'k-red', 'Last 12 months', signed(d.investments.changeYear), d.investments.annualized == null ? '' : `${spct(d.investments.annualized)} a year`)}
              ${kpi('k-cyan', 'Stocks', pct(d.investments.equity), d.investments.alerts ? `${d.investments.alerts} class(es) off target` : 'allocation')}
              ${kpi('k-gold', 'Income', cur(d.investments.income), 'last 12 months')}</div>`, `<button class="btn" data-nav="investments">Open investments ›</button>`)}
          ${panel('c7', 'blue', 'Investment allocation', chartDiv('h-inv', 'h260'))}
        </div>` : ''}
        <div class="g">${panel('c12', 'violet', 'Daily spending', d.spending.length ? chartDiv('h-cal', 'h200') : noSpend)}</div>
        <div class="g">
          ${panel('c7', 'blue', 'Accounts', '<div id="h-accts"></div>', openBtn('balances'))}
          ${panel('c5', 'pink', 'Largest purchases', d.spending.length ? '<div id="h-big"></div>' : noSpend)}
        </div>
        <div class="note">Click an allocation slice to isolate that type; a month, category or calendar day to open its transactions; a person or bank bar to filter by it.
          ${esc(d.scope)} Net worth leaves out accounts excluded from it${nw && nw.estimatedDays ? `; ${int(nw.estimatedDays)} of ${int(nw.days)} days are estimated from transaction history` : ''}.</div>`}`;

      wireHeader();
      if (sel.length === 0) return;

      // ---- sparklines
      if (nw) { sparkline('h-sp-nw', nw.netWorth); sparkline('h-sp-as', nw.assets); sparkline('h-sp-li', nw.liabilities); }
      sparkline('h-sp-in', months.map(m => m.income), 'bar');
      sparkline('h-sp-out', months.map(m => m.expense), 'bar');

      // ---- net worth over time: stacked by account type, net worth on top
      if (nw) {
        const series = nw.types.map(t => ({
          name: t.name, type: 'line', stack: 'total', stackStrategy: 'samesign', symbol: 'none', smooth: 0.15, data: t.values,
          lineStyle: { width: 1.2, color: colorOf[t.name] }, itemStyle: { color: colorOf[t.name] },
          areaStyle: { color: vgrad(colorOf[t.name], 0.62, 0.12) }, emphasis: { focus: 'series' },
        }));
        series.push({
          name: 'Net worth', type: 'line', data: nw.netWorth, z: 10, smooth: 0.15, symbol: n < 40 ? 'circle' : 'none', symbolSize: 7,
          lineStyle: { width: 3, color: T.net, shadowColor: rgba(T.net, 0.55), shadowBlur: 12 }, itemStyle: { color: T.net },
        });
        const spanDays = n > 1 ? (D(nw.dates[last]) - D(nw.dates[0])) / 864e5 : 0;
        const main = chart('h-nw', base({
          legend: legend(),
          grid: { left: 8, right: 16, top: 34, bottom: 34, containLabel: true },
          tooltip: tooltip({ axisPointer: { type: 'line', lineStyle: { color: T.axis } }, order: 'seriesDesc' }),
          xAxis: catAxis(nw.dates, {
            boundaryGap: false,
            // Long ranges label the first point of each month (the points are thinned, so the 1st itself may be missing).
            axisLabel: spanDays > 75
              ? { color: T.muted, fontSize: 11, formatter: v => fmtMon(v), interval: i => i === 0 || monthKey(nw.dates[i - 1]) !== monthKey(nw.dates[i]), hideOverlap: true }
              : { color: T.muted, fontSize: 11, formatter: v => fmtDay(v), hideOverlap: true },
          }),
          yAxis: valAxis(),
          dataZoom: dataZoom('#00B4FF'),
          series,
        }));
        if (a.isolated && nw.types.some(t => t.name === a.isolated)) isolate(main, a.isolated, nw.types);
      }

      // ---- allocation donut (assets by type); a click isolates that type in the net-worth chart
      const alloc = [...groupSum(live.filter(x => x.kind === 'asset'), x => x.type, bal)].filter(x => x[1] > 0).sort((x, y) => y[1] - x[1]);
      chart('h-alloc', base({
        tooltip: tooltip({ trigger: 'item', formatter: p => `<b>${esc(p.name)}</b><br>${cur(p.value)} · ${pct(p.percent / 100, true)}` }),
        title: donutCenter(compact(sum(alloc, x => x[1])), 'assets'),
        legend: legend({ top: 'auto', bottom: 0 }),
        series: [{
          type: 'pie', radius: ['52%', '76%'], center: ['50%', '45%'], padAngle: 2,
          itemStyle: { borderRadius: 6, borderColor: T.panel, borderWidth: 2 }, label: { show: false },
          emphasis: { scale: true, scaleSize: 6, label: { show: false } },
          data: alloc.map(([t, v]) => ({ name: t, value: v, itemStyle: { color: colorOf[t], opacity: a.isolated && a.isolated !== t ? 0.3 : 1 } })),
        }],
      }), { click: p => { a.isolated = a.isolated === p.name ? null : p.name; ctx.rerender(); } });

      // ---- income vs. expenses; a month opens its transactions
      const openMonth = i => { const m = months[i].month, e = monthEnd(m); openTransactions(null, m, e > d.end ? d.end : e); };
      chart('h-cf', base({
        legend: legend(),
        xAxis: catAxis(months.map(m => fmtMon(m.month))), yAxis: valAxis(),
        dataZoom: months.length > 24 ? [{ type: 'inside', startValue: months.length - 24 }] : undefined,
        series: [
          { name: 'Income', type: 'bar', barMaxWidth: 20, barGap: '15%', data: months.map(m => m.income), itemStyle: { color: vgrad2('#2FF0A8', '#0BA56E'), borderRadius: [5, 5, 0, 0] } },
          { name: 'Expenses', type: 'bar', barMaxWidth: 20, data: months.map(m => m.expense), itemStyle: { color: vgrad2('#FF5FA2', '#C8105C'), borderRadius: [5, 5, 0, 0] } },
          { name: 'Net', type: 'line', data: months.map(m => m.income - m.expense), z: 5, symbol: 'circle', symbolSize: 6, smooth: 0.2, lineStyle: { width: 2.5, color: T.net, shadowColor: rgba(T.net, 0.5), shadowBlur: 8 }, itemStyle: { color: T.net, borderColor: T.panel, borderWidth: 2 } },
        ],
      }), { click: p => openMonth(p.dataIndex) });

      // ---- spending sunburst: groups inside, categories outside; a category opens its transactions
      if (d.spending.length) {
        const tree = new Map();
        for (const x of d.spending) {
          if (!tree.has(x.g)) tree.set(x.g, new Map());
          const m = tree.get(x.g), c = m.get(x.c) || { v: 0, cid: x.cid };
          c.v += x.amt; m.set(x.c, c);
        }
        const data = [...tree].map(([g, cats]) => {
          const children = [...cats].filter(([, c]) => c.v > 0).sort((x, y) => y[1].v - x[1].v)
            .map(([c, o], i) => ({ name: c, value: o.v, gname: g, cid: o.cid, leaf: true, itemStyle: { color: shade(lighten(gColor[g] || '#6B7790', 0.12), i) } }));
          return { name: g, gname: g, value: sum(children, c => c.value), children, itemStyle: { color: gColor[g] || '#6B7790' } };
        }).filter(x => x.value > 0).sort((x, y) => y.value - x.value);
        const total = sum(data, x => x.value);
        chart('h-sun', base({
          tooltip: tooltip({ trigger: 'item', formatter: p => p.data && p.data.gname ? `<b>${esc(p.name)}</b>${p.data.leaf ? `<br><span style="color:${T.muted}">${esc(p.data.gname)}</span>` : ''}<br>${cur(p.value)} · ${pct(total ? p.value / total : 0, true)}` : '' }),
          series: [{
            type: 'sunburst', radius: ['16%', '94%'], nodeClick: false, sort: null, data,
            itemStyle: { borderColor: T.panel, borderWidth: 1.5, borderRadius: 3 },
            label: { color: '#fff', fontSize: 10, minAngle: 14, textShadowColor: 'rgba(0,0,0,.4)', textShadowBlur: 3, overflow: 'truncate', width: 70 },
            levels: [{}, { r0: '16%', r: '56%', label: { rotate: 'tangential', fontWeight: 700 } }, { r0: '57%', r: '94%', label: { rotate: 'radial', align: 'center' } }],
            emphasis: { focus: 'ancestor' },
          }],
          graphic: [{ type: 'text', left: 'center', top: 'middle', style: { text: compact(total), fill: T.text, font: `800 13px ${FONT}` }, silent: true }],
        }), { click: p => { if (p.data && p.data.leaf) openTransactions(p.data.cid, d.firstMonth, d.end); } });
      }

      // ---- net worth by person and by bank: counted against the other filters, the chosen ones bright; a click toggles the filter
      const byDim = (dim, field, id, max) => {
        const pool = all.filter(x => !x.excluded && matches(x, dim));
        let rows = [...new Set(pool.map(x => x[field]))].map(k => {
          const xs = pool.filter(x => x[field] === k);
          return { k, assets: sum(xs.filter(x => x.kind === 'asset'), bal), debts: sum(xs.filter(x => x.kind === 'liability'), bal) };
        }).filter(x => x.assets || x.debts).sort((x, y) => (y.assets + y.debts) - (x.assets + x.debts));
        if (rows.length > max) rows = rows.slice(0, max);
        rows.reverse();
        const dimmed = k => a[dim].length && !a[dim].includes(k) ? 0.3 : 1;
        if (!rows.length) { document.getElementById(id).outerHTML = empty('No balances.'); return; }
        const tip = i => { const x = rows[i]; return `<b>${esc(x.k)}</b><br>Assets ${cur(x.assets)}<br>Liabilities ${cur(x.debts)}<br><b>Net ${cur(x.assets + x.debts)}</b><br><span style="color:${T.muted}">Click to ${a[dim].includes(x.k) ? 'remove the filter' : 'filter by it'}</span>`; };
        chart(id, base({
          grid: { left: 8, right: 60, top: 26, bottom: 6, containLabel: true },
          legend: legend({ data: ['Assets', 'Liabilities'] }),
          tooltip: tooltip({ formatter: ps => tip(ps[0].dataIndex) }),
          xAxis: valAxis({ splitNumber: 3 }),
          yAxis: catAxis(rows.map(x => x.k), { axisLabel: { color: T.text, fontSize: 11, width: 110, overflow: 'truncate' }, axisLine: { show: false } }),
          series: [
            {
              name: 'Assets', type: 'bar', stack: 'b', barMaxWidth: 16, data: rows.map(x => ({ value: x.assets, itemStyle: { opacity: dimmed(x.k) } })),
              itemStyle: { color: hgrad('#0A84FF', '#22E0FF'), borderRadius: [0, 6, 6, 0] },
              label: { show: true, position: 'right', color: T.muted, fontSize: 10, formatter: p => compact(rows[p.dataIndex].assets + rows[p.dataIndex].debts) },
            },
            { name: 'Liabilities', type: 'bar', stack: 'b', barMaxWidth: 16, data: rows.map(x => ({ value: x.debts, itemStyle: { opacity: dimmed(x.k) } })), itemStyle: { color: hgrad('#FF4D5E', '#FF2E88'), borderRadius: [6, 0, 0, 6] } },
          ],
        }), {
          click: p => {
            const k = rows[p.dataIndex].k;
            a[dim] = a[dim].includes(k) ? a[dim].filter(x => x !== k) : a[dim].concat(k);
            saveHome(); reload();
          },
        });
      };
      byDim('people', 'owner', 'h-person', 10);
      if (d.investments) {
        const inv = d.investments.byClass.filter(x => x.value > 0);
        chart('h-inv', base({
          tooltip: tooltip({ trigger: 'item', formatter: p => `<b>${esc(p.name)}</b><br>${cur(p.value)} · ${pct(p.percent / 100, true)}` }),
          title: Object.assign(donutCenter(compact(d.investments.total), 'invested'), { left: '35%', textAlign: 'center' }),
          legend: legend({ orient: 'vertical', right: 10, top: 'middle', type: 'plain' }),
          series: [{ type: 'pie', radius: ['52%', '78%'], center: ['35%', '50%'], padAngle: 2, label: { show: false },
            itemStyle: { borderRadius: 6, borderColor: T.panel, borderWidth: 2 },
            data: inv.map((x, i) => ({ name: x.name, value: x.value, itemStyle: { color: classColor(x.key, i) } })) }],
        }), { click: () => navigate('investments') });
      }
      byDim('banks', 'bank', 'h-bank', 12);

      if (d.spending.length) {
        // ---- top merchants
        const top = [...groupSum(d.spending, x => x.m, x => x.amt)].filter(x => x[1] > 0).sort((x, y) => y[1] - x[1]).slice(0, 10).reverse();
        const counts = groupSum(d.spending, x => x.m, () => 1);
        chart('h-merch', base({
          grid: { left: 8, right: 56, top: 8, bottom: 6, containLabel: true },
          xAxis: valAxis({ splitNumber: 3 }), yAxis: catAxis(top.map(x => x[0]), { axisLabel: { color: T.text, fontSize: 11, width: 120, overflow: 'truncate' }, axisLine: { show: false } }),
          tooltip: tooltip({ formatter: ps => `<b>${esc(ps[0].name)}</b><br>${cur(ps[0].value)} · ${int(counts.get(ps[0].name))} transaction(s)` }),
          series: [{
            type: 'bar', barMaxWidth: 16, data: top.map(x => x[1]),
            itemStyle: { color: hgrad('#FF5E1A', '#FFC53D'), borderRadius: [0, 6, 6, 0] },
            label: { show: true, position: 'right', color: T.muted, fontSize: 10, formatter: p => compact(p.value) },
          }],
        }));

        // ---- daily spending calendar: the last six to twelve months of the range
        const byDay = groupSum(d.spending, x => x.d, x => x.amt);
        const startMonth = addMonths(monthStart(d.end), -Math.min(11, Math.max(5, months.length - 1)));
        const vals = [...byDay].filter(([day]) => day >= startMonth && day <= d.end);
        const max = Math.max(1, ...vals.map(v => v[1]));
        chart('h-cal', base({
          tooltip: tooltip({ trigger: 'item', formatter: p => `<b>${fmtDate(p.value[0])}</b><br>${cur(p.value[1])}<br><span style="color:${T.muted}">Click for that day's transactions</span>` }),
          visualMap: { show: false, min: 0, max: Math.min(max, quantile(vals.map(v => v[1]), 0.95) || max), inRange: { color: T.heat } },
          calendar: {
            range: [startMonth, monthEnd(d.end)], top: 22, left: 40, right: 10, bottom: 4, cellSize: ['auto', 'auto'],
            itemStyle: { color: T.track, borderColor: T.panel, borderWidth: 2 }, splitLine: { show: false },
            dayLabel: { color: T.muted, fontSize: 10, firstDay: 1, nameMap: WEEKDAYS.map(w => w.slice(0, 2)).slice(6).concat(WEEKDAYS.map(w => w.slice(0, 2)).slice(0, 6)) },
            monthLabel: { color: T.muted, fontSize: 10, nameMap: Array.from({ length: 12 }, (_, i) => new Date(2024, i, 1).toLocaleDateString(S.locale, { month: 'short' })) },
            yearLabel: { show: false },
          },
          series: [{ type: 'heatmap', coordinateSystem: 'calendar', data: vals, itemStyle: { borderRadius: 3 }, emphasis: { itemStyle: { borderColor: T.ink, borderWidth: 1 } } }],
        }), { click: p => openTransactions(null, p.value[0], p.value[0]) });

        // ---- largest purchases
        const big = d.spending.filter(x => x.amt > 0).sort((x, y) => y.amt - x.amt).slice(0, 50);
        mountTable(document.getElementById('h-big'), [
          { key: 'd', label: 'Date', html: x => esc(fmtDate(x.d)) },
          { key: 'm', label: 'Merchant', html: x => `<span class="dot" style="background:${gColor[x.g] || '#6B7790'}"></span>${esc(x.m)}` },
          { key: 'c', label: 'Category' },
          { key: 'amt', label: 'Amount', num: true, html: x => cur2(x.amt) },
        ], big, { sort: 'amt', maxHeight: 330, onDbl: x => openTransactions(x.cid, x.d, x.d), dblTitle: 'Double-click to open this day\'s transactions in the category' });
      }

      // ---- accounts
      const ranked = sel.slice().sort((x, y) => (x.excluded - y.excluded) || Math.abs(bal(y)) - Math.abs(bal(x)));
      const delta = x => x.start != null && x.end != null ? x.end - x.start : null;
      mountTable(document.getElementById('h-accts'), [
        { key: 'name', label: 'Account', html: x => `<span class="dot" style="background:${colorOf[x.type] || '#6B7790'}"></span>${esc(x.name)}` },
        { key: 'owner', label: 'Person' },
        { key: 'bank', label: 'Bank' },
        { key: 'type', label: 'Type' },
        { key: 'balance', label: 'Balance', num: true, sort: bal, html: x => cur(bal(x)), cls: x => bal(x) < 0 ? 'neg' : '' },
        { key: 'change', label: 'Change', num: true, sort: delta, html: x => delta(x) == null ? '—' : signed(delta(x)), cls: x => delta(x) == null ? '' : delta(x) >= 0 ? 'pos' : 'neg' },
      ], ranked, { maxHeight: 330, rowCls: x => x.excluded ? 'dim' : '' });

      function wireHeader() {
        wireControls(root, {
          seg: (_, v) => {
            if (v === 'custom') { const cr = homeRange(a); a.from = cr.from || addMonths(monthStart(S.today), -11); a.to = cr.to; }
            a.preset = v; saveHome(); reload();
          },
          act: k => {
            if (k === 'reset') { a.preset = '12m'; a.from = a.to = null; a.isolated = null; for (const [dim] of HOME_DIMS) a[dim] = []; saveHome(); reload(); }
          },
        });
        root.querySelectorAll('[data-nav]').forEach(b => b.addEventListener('click', () => navigate(b.dataset.nav)));
        root.querySelectorAll('input[data-m]').forEach(inp => inp.addEventListener('change', () => {
          if (!/^\d{4}-\d{2}$/.test(inp.value)) return;
          a[inp.dataset.m] = inp.value + '-01'; saveHome(); reload();
        }));
        root.querySelectorAll('[data-ms]').forEach(ms => {
          const dim = ms.dataset.ms, pop = ms.querySelector('.ms-pop'), btn = ms.querySelector('.ms-btn');
          btn.addEventListener('click', e => {
            e.stopPropagation();
            const open = pop.hidden;
            closeFilterLists();
            if (open && document.body.contains(pop)) { pop.hidden = false; ms.classList.add('open'); }
          });
          pop.addEventListener('click', e => e.stopPropagation());
          pop.querySelectorAll('input').forEach(i => i.addEventListener('change', () => {
            a[dim] = [...pop.querySelectorAll('input:checked')].map(x => x.value);
            homeDirty = true;
            btn.querySelector('.ms-v').textContent = selText(a[dim]);
            btn.classList.toggle('on', a[dim].length > 0);
          }));
          pop.querySelector('[data-all]').addEventListener('click', () => { a[dim] = []; homeDirty = true; closeFilterLists(); });
        });
      }
    },
  };

  // ================================================================ Investments (v5)

  const CLASS_COLORS = { UsStocks: '#00B4FF', InternationalStocks: '#A259FF', Bonds: '#00E5A0', Cash: '#FFB020', RealEstate: '#FF6B2C', Balanced: '#5C7CFF', Crypto: '#FF2E88', Other: '#8a93a8' };
  const classColor = (key, i) => CLASS_COLORS[key] || PAL[i % PAL.length];

  /** The small Markdown subset Claude uses in plans: headings, lists, tables, bold/italic, rules, paragraphs. */
  function mdToHtml(md) {
    const inline = s => esc(s).replace(/\*\*(.+?)\*\*/g, '<b>$1</b>').replace(/(^|[^*])\*([^*]+)\*/g, '$1<i>$2</i>').replace(/`([^`]+)`/g, '<code>$1</code>');
    const lines = String(md || '').replace(/\r\n/g, '\n').split('\n');
    let out = '', list = null, i = 0;
    const close = () => { if (list) { out += `</${list}>`; list = null; } };
    while (i < lines.length) {
      const l = lines[i];
      if (/^\s*\|.*\|\s*$/.test(l) && i + 1 < lines.length && /^\s*\|[\s:|-]+\|\s*$/.test(lines[i + 1])) {
        close();
        const cells = r => r.trim().replace(/^\||\|$/g, '').split('|').map(c => c.trim());
        out += `<table class="tbl md-t"><thead><tr>${cells(l).map(c => `<th>${inline(c)}</th>`).join('')}</tr></thead><tbody>`;
        i += 2;
        while (i < lines.length && /^\s*\|.*\|\s*$/.test(lines[i])) { out += `<tr>${cells(lines[i]).map(c => `<td>${inline(c)}</td>`).join('')}</tr>`; i++; }
        out += '</tbody></table>';
        continue;
      }
      let m;
      if ((m = /^(#{1,4})\s+(.*)$/.exec(l))) { close(); const h = Math.min(4, m[1].length + 1); out += `<h${h}>${inline(m[2])}</h${h}>`; }
      else if (/^\s*(---|\*\*\*)\s*$/.test(l)) { close(); out += '<hr>'; }
      else if ((m = /^\s*[-*]\s+(.*)$/.exec(l))) { if (list !== 'ul') { close(); out += '<ul>'; list = 'ul'; } out += `<li>${inline(m[1])}</li>`; }
      else if ((m = /^\s*\d+[.)]\s+(.*)$/.exec(l))) { if (list !== 'ol') { close(); out += '<ol>'; list = 'ol'; } out += `<li>${inline(m[1])}</li>`; }
      else if (!l.trim()) close();
      else { close(); out += `<p>${inline(l)}</p>`; }
      i++;
    }
    close();
    return `<div class="md">${out}</div>`;
  }

  PAGES.investments = {
    serverArgs: a => ({ months: a.months || null }),
    build(ctx) {
      const { data: d, a, root } = ctx;
      const tabs = [['overview', 'Overview'], ['holdings', 'Holdings'], ['performance', 'Performance'], ['income', 'Income & fees'], ['allocation', 'Allocation & targets'], ['retirement', 'Retirement'], ['plans', 'Plans']];
      const ranges = [[3, '3M'], [12, '1Y'], [36, '3Y'], [60, '5Y'], [0, 'All']];
      const bar = `<div class="bar">${seg('tab', tabs, a.tab)}<span class="grow"></span>${['performance', 'income', 'overview'].includes(a.tab) ? seg('months', ranges, a.months || 0) : ''}</div>`;
      if (d.empty) {
        root.innerHTML = bar + panel('c12', 'blue', 'Investments', `<div class="empty">No investment holdings yet.<br><br>
          Link a brokerage or retirement account through Plaid with investment data (Settings › Investments adds it to banks you already linked),
          add a manual account for a 401(k) or HSA Plaid can't reach, or import a positions file from your brokerage.<br><br>
          <button class="btn primary" data-act="manual">Add a manual account</button> <button class="btn" data-act="import">Import a file</button> <button class="btn" data-act="settings">Settings</button></div>`);
        wire(); return;
      }
      const notice = d.needsConsent > 0
        ? `<div class="note" style="margin-bottom:10px">${d.needsConsent} Plaid institution(s) can share investment holdings but haven't been asked yet. <a class="lnk" data-act="settings">Settings › Investments</a> adds them.</div>` : '';
      const view = { overview, holdings, performance, income, allocation, retirement, plans }[a.tab] || overview;
      root.innerHTML = bar + notice + '<div id="inv-body"></div>';
      wire();
      view(document.getElementById('inv-body'));

      function kpis() {
        const t = d.perf.total;
        return `<div class="kpis">
          ${kpi('k-blue', 'Portfolio value', cur(d.total), `as of ${fmtDate(d.asOf)}`, 'sp-inv')}
          ${kpi(d.gain == null || d.gain >= 0 ? 'k-green' : 'k-red', 'Unrealized gain', d.gain == null ? '—' : signed(d.gain), d.gain != null && d.cost ? spct(d.gain / d.cost) + ' on cost' : 'cost basis unknown')}
          ${kpi(t.growth >= 0 ? 'k-green' : 'k-red', 'Growth over range', signed(t.growth), `${signed(t.contributions)} net contributions`)}
          ${kpi('k-violet', 'Return (annualized)', t.annualized == null ? '—' : spct(t.annualized), `cumulative ${t.cumulative == null ? '—' : spct(t.cumulative)}`)}
          ${kpi('k-cyan', 'Stocks', pct(d.equity), `cash ${cur(d.cash)}`)}
          ${kpi('k-gold', 'Income, last 12 months', cur(d.trailingIncome), 'dividends and interest')}
        </div>`;
      }

      function overview(el) {
        el.innerHTML = kpis() + `<div class="g">
            ${panel('c8', 'blue', 'Portfolio value', chartDiv('inv-value', 'h340'))}
            ${panel('c4', 'violet', 'Asset allocation', chartDiv('inv-class', 'h340'))}
          </div>
          <div class="g">
            ${panel('c4', 'cyan', 'By account', chartDiv('inv-acct', 'h260'))}
            ${panel('c4', 'green', 'By tax treatment', chartDiv('inv-tax', 'h260'))}
            ${panel('c4', 'orange', 'Top holdings', chartDiv('inv-top', 'h260'))}
          </div>
          ${d.concentration.length ? panel('c12', 'pink', 'Concentration', '<ul class="md">' + d.concentration.map(c => `<li><b>${esc(c.ticker || c.name)}</b> — ${esc(c.reason)}</li>`).join('') + '</ul>') : ''}
          <div class="note">${d.history.estimatedDays ? `${int(d.history.estimatedDays)} of ${int(d.history.days)} days of value history are rebuilt from transactions and prices. ` : ''}
            ${d.prices.enabled ? (d.prices.last ? `Prices from ${esc(d.prices.provider)}, last updated ${fmtDate(d.prices.last)}.` : 'Prices have not been downloaded yet; use Refresh prices.') : 'Price history is off; values use the prices your institutions report.'}</div>`;
        sparkline('sp-inv', d.history.values);
        valueChart('inv-value');
        donut('inv-class', d.byClass.map(s => ({ ...s, key: (d.classes.find(c => c.name === s.name) || {}).key })), compact(d.total), 'invested');
        donut('inv-acct', d.byAccount, null, null);
        donut('inv-tax', d.byTax, null, null);
        hbar('inv-top', d.top.slice(0, 10));
      }

      function valueChart(id) {
        const h = d.history, n = h.dates.length;
        chart(id, base({
          legend: legend(),
          grid: { left: 8, right: 16, top: 34, bottom: 34, containLabel: true },
          tooltip: tooltip({ axisPointer: { type: 'line', lineStyle: { color: T.axis } } }),
          xAxis: catAxis(h.dates, { boundaryGap: false, axisLabel: n > 75
            ? { color: T.muted, fontSize: 11, formatter: v => fmtMon(v), interval: i => i === 0 || monthKey(h.dates[i - 1]) !== monthKey(h.dates[i]), hideOverlap: true }
            : { color: T.muted, fontSize: 11, formatter: v => fmtDay(v), hideOverlap: true } }),
          yAxis: valAxis({ scale: true }),
          dataZoom: dataZoom('#00B4FF'),
          series: [
            { name: 'Value', type: 'line', data: h.values, symbol: 'none', smooth: 0.15, lineStyle: { width: 2.4, color: '#00B4FF' }, itemStyle: { color: '#00B4FF' }, areaStyle: { color: vgrad('#00B4FF', 0.5, 0.03) } },
            { name: 'Net contributions', type: 'line', data: h.contributions.map((c, i) => h.values[0] + c), symbol: 'none', step: 'end', lineStyle: { width: 1.4, type: 'dashed', color: T.net }, itemStyle: { color: T.net } },
          ],
        }));
      }

      function donut(id, slices, center, label) {
        const data = slices.filter(s => s.value > 0);
        chart(id, base({
          tooltip: tooltip({ trigger: 'item', formatter: p => `<b>${esc(p.name)}</b><br>${cur(p.value)} · ${pct(p.percent / 100, true)}` }),
          title: center ? donutCenter(center, label) : undefined,
          legend: legend({ top: 'auto', bottom: 0 }),
          series: [{
            type: 'pie', radius: ['50%', '74%'], center: ['50%', '44%'], padAngle: 2, label: { show: false },
            itemStyle: { borderRadius: 6, borderColor: T.panel, borderWidth: 2 },
            data: data.map((s, i) => ({ name: s.name, value: s.value, itemStyle: { color: s.key ? classColor(s.key, i) : ASSET_PAL[i % ASSET_PAL.length] } })),
          }],
        }));
      }

      function hbar(id, slices) {
        const list = slices.slice().reverse();
        chart(id, base({
          grid: { left: 8, right: 54, top: 6, bottom: 6, containLabel: true },
          tooltip: tooltip({ trigger: 'item', formatter: p => `<b>${esc(p.name)}</b><br>${cur(p.value)} · ${pct(list[p.dataIndex].weight, true)}` }),
          xAxis: valAxis({ splitNumber: 3 }), yAxis: catAxis(list.map(s => s.name.length > 22 ? s.name.slice(0, 21) + '…' : s.name)),
          series: [{ type: 'bar', data: list.map(s => s.value), barMaxWidth: 16, itemStyle: { color: vgrad2('#FF6B2C', '#FFB020'), borderRadius: [0, 4, 4, 0] },
            label: { show: true, position: 'right', color: T.muted, fontSize: 10, formatter: p => pct(list[p.dataIndex].weight, true) } }],
        }));
      }

      function holdings(el) {
        const total = d.holdings.length;
        el.innerHTML = panel('c12', 'blue', `Holdings <span class="note">${int(total)} position(s) · ${cur(d.total)}</span>`, '<div id="inv-hold"></div>') +
          `<div class="note">Click a row to set the asset class or expense ratio of that security (Hoard guesses the class from the fund's name). The expense ratio is used to estimate yearly fund costs.</div>
          <div id="inv-edit"></div>`;
        mountTable(document.getElementById('inv-hold'), [
          { key: 'ticker', label: 'Ticker', html: r => `<b>${esc(r.ticker || '')}</b>` },
          { key: 'name', label: 'Security', html: r => esc(r.name) },
          { key: 'account', label: 'Account', html: r => `${esc(r.account)}<br><span class="note">${esc(r.tax)}</span>` },
          { key: 'cls', label: 'Class', html: r => `<span class="pill" style="background:${classColor(r.clsKey, 0)}">${esc(r.cls)}</span>${r.overridden ? ' ✎' : ''}` },
          { key: 'qty', label: 'Shares', num: true, html: r => r.qty ? (+r.qty).toLocaleString(S.locale, { maximumFractionDigits: 4 }) : '' },
          { key: 'price', label: 'Price', num: true, html: r => r.price == null ? '' : cur2(r.price) },
          { key: 'value', label: 'Value', num: true, html: r => cur(r.value) },
          { key: 'weight', label: 'Weight', num: true, html: r => pct(r.weight, true) },
          { key: 'cost', label: 'Cost basis', num: true, html: r => r.cost == null ? '—' : cur(r.cost) },
          { key: 'gain', label: 'Gain', num: true, cls: r => r.gain == null ? '' : r.gain >= 0 ? 'pos' : 'neg', html: r => r.gain == null ? '—' : `${signed(r.gain)}<br><span class="note">${spct(r.gainPct)}</span>` },
          { key: 'er', label: 'Exp. ratio', num: true, html: r => r.er == null ? '—' : (+r.er).toFixed(2) + '%' },
        ], d.holdings, { sort: 'value', maxHeight: 620, onClick: r => editSecurity(r) });
      }

      function editSecurity(r) {
        const box = document.getElementById('inv-edit');
        box.innerHTML = panel('c12', 'violet', `Edit ${esc(r.ticker || r.name)}`, `<div class="bar">
            <span>Asset class</span> <select id="ed-cls">${d.classes.map(c => `<option value="${c.key}"${c.key === r.clsKey ? ' selected' : ''}>${esc(c.name)}</option>`).join('')}</select>
            <span style="margin-left:14px">Expense ratio %</span> <input type="text" id="ed-er" value="${r.er == null ? '' : (+r.er).toFixed(3)}" style="width:80px">
            <button class="btn primary" id="ed-save">Save</button> <button class="btn" id="ed-cancel">Cancel</button></div>`);
        box.scrollIntoView({ behavior: 'smooth', block: 'nearest' });
        document.getElementById('ed-cancel').onclick = () => { box.innerHTML = ''; };
        document.getElementById('ed-save').onclick = async () => {
          const er = document.getElementById('ed-er').value.trim();
          try {
            await call('setSecurity', 'investments', { securityId: r.securityId, assetClass: document.getElementById('ed-cls').value, expenseRatioPercent: er === '' ? null : +er });
            S.cache.clear(); toast('Saved.', true); render();
          } catch (e) { toast(e.message); }
        };
      }

      function performance(el) {
        const g = d.growth, hasBench = g.benchmark.some(v => v != null);
        el.innerHTML = kpis() + `<div class="g">
            ${panel('c12', 'violet', `Growth of 100${hasBench ? ' vs. ' + esc(g.name) : ''}`, chartDiv('inv-growth', 'h340'))}
          </div>
          <div class="g">${panel('c12', 'blue', 'By account', '<div id="inv-perf"></div>')}</div>
          ${d.realized.length ? `<div class="g">${panel('c6', 'green', 'Realized gains by year', '<div id="inv-real"></div>')}</div>` : ''}
          <div class="note">Growth of 100 is time-weighted (contributions and withdrawals don't move it), so it compares fairly with the index. The annualized return is money-weighted (XIRR): what your contributions actually earned.
            ${hasBench ? '' : ' The S&amp;P 500 comparison appears once prices are downloaded.'} Realized gains use average cost and may differ from your brokerage's tax lots.</div>`;
        chart('inv-growth', base({
          legend: legend(),
          grid: { left: 8, right: 16, top: 34, bottom: 34, containLabel: true },
          tooltip: tooltip({ axisPointer: { type: 'line', lineStyle: { color: T.axis } }, valueFormatter: v => v == null ? '—' : (+v).toFixed(1) }),
          xAxis: catAxis(g.dates, { boundaryGap: false, axisLabel: { color: T.muted, fontSize: 11, formatter: v => fmtMon(v), interval: i => i === 0 || monthKey(g.dates[i - 1]) !== monthKey(g.dates[i]), hideOverlap: true } }),
          yAxis: { type: 'value', scale: true, splitLine: { lineStyle: { color: T.split } }, axisLabel: { color: T.muted, fontSize: 11 } },
          dataZoom: dataZoom('#A259FF'),
          series: [
            { name: 'Your portfolio', type: 'line', data: g.portfolio, symbol: 'none', lineStyle: { width: 2.4, color: '#A259FF' }, itemStyle: { color: '#A259FF' }, areaStyle: { color: vgrad('#A259FF', 0.3, 0) } },
            ...(hasBench ? [{ name: g.name, type: 'line', data: g.benchmark, symbol: 'none', connectNulls: true, lineStyle: { width: 1.6, color: T.net }, itemStyle: { color: T.net } }] : []),
          ],
        }));
        mountTable(document.getElementById('inv-perf'), [
          { key: 'account', label: 'Account' },
          { key: 'start', label: 'Start', num: true, html: r => cur(r.start) },
          { key: 'contributions', label: 'Net contributions', num: true, html: r => signed(r.contributions) },
          { key: 'income', label: 'Income', num: true, html: r => cur(r.income) },
          { key: 'fees', label: 'Fees', num: true, html: r => r.fees ? cur(r.fees) : '—' },
          { key: 'growth', label: 'Growth', num: true, cls: r => r.growth >= 0 ? 'pos' : 'neg', html: r => signed(r.growth) },
          { key: 'end', label: 'End', num: true, html: r => cur(r.end) },
          { key: 'cumulative', label: 'Return', num: true, html: r => spct(r.cumulative) },
          { key: 'annualized', label: 'Annualized', num: true, html: r => r.annualized == null ? '—' : spct(r.annualized) },
        ], [...d.perf.accounts, { ...d.perf.total, account: 'All accounts' }], { sort: 'end', rowCls: r => r.account === 'All accounts' ? 'total' : '' });
        if (d.realized.length) mountTable(document.getElementById('inv-real'), [
          { key: 'year', label: 'Year' },
          { key: 'proceeds', label: 'Proceeds', num: true, html: r => cur(r.proceeds) },
          { key: 'cost', label: 'Cost', num: true, html: r => cur(r.cost) },
          { key: 'gain', label: 'Gain', num: true, cls: r => r.gain >= 0 ? 'pos' : 'neg', html: r => signed(r.gain) },
        ], d.realized, { sort: 'year' });
      }

      function income(el) {
        const inc = d.income, totalInc = sum(inc, x => x.div + x.intr + x.cg);
        el.innerHTML = `<div class="kpis">
            ${kpi('k-gold', 'Income over range', cur(totalInc), `${cur(d.trailingIncome)} in the last 12 months`)}
            ${kpi('k-green', 'Yield on value', d.total ? pct(d.trailingIncome / d.total, true) : '—', 'trailing 12 months')}
            ${kpi('k-red', 'Trading & account fees', cur(d.tradingFees), 'over range')}
            ${kpi('k-orange', 'Fund expenses (est.)', cur(d.fundExpenses) + '/yr', `weighted ${(+d.weightedEr).toFixed(2)}% · known for ${pct(d.erCoverage)} of funds`)}
          </div>
          <div class="g">
            ${panel('c8', 'green', 'Dividends and interest by month', chartDiv('inv-inc', 'h300'))}
            ${panel('c4', 'cyan', 'Top income sources', chartDiv('inv-incsec', 'h300'))}
          </div>
          ${d.fees.length ? `<div class="g">${panel('c12', 'pink', 'Fees by month', chartDiv('inv-fees', 'h200'))}</div>` : ''}
          <div class="note">Fund expenses are taken out of a fund's returns, so they never appear as transactions; the estimate is each fund's value times its expense ratio. Set missing expense ratios on the Holdings tab.</div>`;
        chart('inv-inc', base({
          legend: legend(),
          xAxis: catAxis(inc.map(x => fmtMon(x.m))), yAxis: valAxis(),
          series: [
            { name: 'Dividends', type: 'bar', stack: 'i', data: inc.map(x => x.div), itemStyle: { color: '#00E5A0' }, barMaxWidth: 28 },
            { name: 'Interest', type: 'bar', stack: 'i', data: inc.map(x => x.intr), itemStyle: { color: '#00B4FF' } },
            { name: 'Capital gain distributions', type: 'bar', stack: 'i', data: inc.map(x => x.cg), itemStyle: { color: '#A259FF', borderRadius: [4, 4, 0, 0] } },
          ],
        }));
        hbar('inv-incsec', d.incomeBySec.slice(0, 10).map(x => ({ name: x.ticker || x.name, value: x.amt, weight: totalInc ? x.amt / totalInc : 0 })));
        if (d.fees.length) chart('inv-fees', base({
          xAxis: catAxis(d.fees.map(x => fmtMon(x.m))), yAxis: valAxis(),
          series: [{ name: 'Fees', type: 'bar', data: d.fees.map(x => x.fees), itemStyle: { color: '#FF4D6D', borderRadius: [4, 4, 0, 0] }, barMaxWidth: 24 }],
        }));
      }

      function allocation(el) {
        const targets = Object.assign({}, d.targets);
        const hasTargets = Object.keys(targets).length > 0;
        el.innerHTML = `<div class="g">
            ${panel('c6', 'violet', 'Current vs. target', chartDiv('inv-drift', 'h300'))}
            ${panel('c6', 'blue', 'Target allocation', `<div id="inv-tgt"></div><div class="bar" style="margin-top:10px">
               <span>Alert when a class drifts more than</span> <input type="text" id="tg-th" value="${d.driftThreshold}" style="width:50px"> <span>points</span>
               <span class="grow"></span><span id="tg-sum" class="note"></span> <button class="btn primary" id="tg-save">Save targets</button></div>`)}
          </div>
          <div class="g">
            ${panel('c4', 'cyan', 'By owner', chartDiv('inv-owner', 'h240'))}
            ${panel('c4', 'green', 'By sector', chartDiv('inv-sector', 'h240'))}
            ${panel('c4', 'orange', 'Account tax treatment', '<div id="inv-acct-tax"></div>')}
          </div>
          <div class="note">${hasTargets ? 'Positive "to target" means buy that much of the class; negative means it is over target. Directing new contributions to the classes under target rebalances without selling.' :
            'Set targets here, or run the Investment advisor to get suggested targets for your goals and risk tolerance.'}</div>`;
        const rows = d.classes.map(c => {
          const cur0 = d.byClass.find(s => s.name === c.name);
          return { key: c.key, name: c.name, cur: cur0 ? cur0.weight * 100 : 0, value: cur0 ? cur0.value : 0, tgt: targets[c.key] || 0 };
        });
        const drawSum = () => { const t = sum(rows, r => +r.tgt || 0); const s = document.getElementById('tg-sum'); s.textContent = `Total ${t.toFixed(1)}%`; s.style.color = Math.abs(t - 100) > 0.5 && t > 0 ? '#ff5470' : ''; };
        mountTable(document.getElementById('inv-tgt'), [
          { key: 'name', label: 'Asset class', html: r => `<span class="dot" style="background:${classColor(r.key, 0)}"></span> ${esc(r.name)}` },
          { key: 'cur', label: 'Now', num: true, html: r => r.cur.toFixed(1) + '%' },
          { key: 'tgt', label: 'Target %', num: true, html: r => `<input type="text" data-cls="${r.key}" value="${r.tgt || ''}">` },
          { key: 'drift', label: 'To target', num: true, html: r => { const dr = d.drift.find(x => x.clsKey === r.key); return dr ? `<span class="${dr.alert ? 'neg' : ''}">${signed(dr.toTarget)}</span>` : '—'; } },
        ], rows, { unsortable: true, after: tEl => tEl.querySelectorAll('input[data-cls]').forEach(inp => inp.addEventListener('input', () => { rows.find(r => r.key === inp.dataset.cls).tgt = +inp.value || 0; drawSum(); })) });
        drawSum();
        document.getElementById('tg-save').onclick = async () => {
          const t = {}; rows.filter(r => +r.tgt > 0).forEach(r => t[r.key] = +r.tgt);
          try { await call('saveTargets', 'investments', { targets: t, threshold: +document.getElementById('tg-th').value || null }); S.cache.clear(); toast('Targets saved.', true); render(); }
          catch (e) { toast(e.message); }
        };
        const shown = rows.filter(r => r.cur > 0 || r.tgt > 0);
        chart('inv-drift', base({
          legend: legend(),
          tooltip: tooltip({ valueFormatter: v => v == null ? '—' : (+v).toFixed(1) + '%' }),
          xAxis: catAxis(shown.map(r => r.name)), yAxis: { type: 'value', splitLine: { lineStyle: { color: T.split } }, axisLabel: { color: T.muted, fontSize: 11, formatter: v => v + '%' } },
          series: [
            { name: 'Now', type: 'bar', data: shown.map((r, i) => ({ value: +r.cur.toFixed(2), itemStyle: { color: classColor(r.key, i), borderRadius: [4, 4, 0, 0] } })), barMaxWidth: 26 },
            { name: 'Target', type: 'bar', data: shown.map(r => +r.tgt || null), barMaxWidth: 26, itemStyle: { color: 'transparent', borderColor: T.text, borderWidth: 1.5, borderType: 'dashed', borderRadius: [4, 4, 0, 0] } },
          ],
        }));
        donut('inv-owner', d.byOwner, null, null);
        hbar('inv-sector', d.bySector.slice(0, 10));
        mountTable(document.getElementById('inv-acct-tax'), [
          { key: 'name', label: 'Account', html: r => `${esc(r.name)}<br><span class="note">${esc(r.institution)}</span>` },
          { key: 'tax', label: 'Treatment', html: r => `<select data-acct="${r.id}">${d.taxOptions.map(o => `<option value="${o.key}"${o.key === r.tax ? ' selected' : ''}>${esc(o.name)}</option>`).join('')}</select>` },
        ], d.accounts, { unsortable: true, maxHeight: 240, after: tEl => tEl.querySelectorAll('select[data-acct]').forEach(s => s.addEventListener('change', async () => {
          try { await call('setTaxTreatment', 'investments', { accountId: +s.dataset.acct, treatment: s.value }); S.cache.clear(); toast('Saved.', true); }
          catch (e) { toast(e.message); }
        })) });
      }

      function retirement(el) {
        const r = a.retire || {};
        el.innerHTML = `<div class="g">${panel('c12', 'green', 'Retirement projection', `<div class="bar" id="rt-form">
              <span>Age</span> <input type="text" id="rt-age" style="width:50px">
              <span>Retire at</span> <input type="text" id="rt-ret" style="width:50px">
              <span>Plan to</span> <input type="text" id="rt-end" style="width:50px">
              <span>Invest monthly</span> <input type="text" id="rt-mon" style="width:80px">
              <span>Spend yearly</span> <input type="text" id="rt-spend" style="width:90px">
              <span>Stocks %</span> <input type="text" id="rt-eq" style="width:50px">
              <button class="btn primary" id="rt-run">Project</button></div>
              <div id="rt-kpis"></div>${chartDiv('inv-retire', 'h380')}`)}</div>
          <div class="note">2,000 simulated markets in today's dollars (after inflation), using long-run real returns of about 5% for stocks, 2% for bonds and 0.5% for cash, with typical volatility. Spending is what you'll need from investments after Social Security and pensions.
            It's a planning aid, not a promise: real markets can do better or worse than any simulation.</div>`;
        const run = async args => {
          try {
            const p = await call('retirement', 'investments', args || {});
            a.retire = p.inputs;
            const i = p.inputs;
            for (const [id, v] of [['rt-age', i.currentAge], ['rt-ret', i.retirementAge], ['rt-end', i.endAge], ['rt-mon', i.monthly], ['rt-spend', i.spending], ['rt-eq', i.stockPercent]]) document.getElementById(id).value = Math.round(v);
            const ok = p.success >= 0.85 ? 'k-green' : p.success >= 0.7 ? 'k-gold' : 'k-red';
            document.getElementById('rt-kpis').innerHTML = `<div class="kpis">
              ${kpi(ok, 'Chance the money lasts', pct(p.success), `to age ${i.endAge}`)}
              ${kpi('k-blue', `Median at ${i.retirementAge}`, cur(p.median), `10th–90th: ${compact(p.p10)} – ${compact(p.p90)}`)}
              ${kpi('k-violet', 'First-year withdrawal', p.withdrawal == null ? '—' : pct(p.withdrawal, true), 'of the median balance; ~4% is a common guide')}
              ${kpi('k-cyan', 'Expected real return', pct(p.expected, true), `volatility ${pct(p.vol)}`)}</div>`;
            const ys = p.years;
            chart('inv-retire', base({
              legend: legend({ data: ['Median', '90th percentile'] }),
              tooltip: tooltip({ axisPointer: { type: 'line', lineStyle: { color: T.axis } } }),
              xAxis: catAxis(ys.map(y => y.age), { boundaryGap: false, name: 'Age', nameLocation: 'middle', nameGap: 24, nameTextStyle: { color: T.muted } }),
              yAxis: valAxis(),
              grid: { left: 8, right: 16, top: 40, bottom: 28, containLabel: true },
              series: [
                { name: '10th percentile', type: 'line', data: ys.map(y => y.p10), symbol: 'none', lineStyle: { width: 0 }, stack: 'band', areaStyle: { color: 'transparent' } },
                { name: '10th–90th range', type: 'line', data: ys.map(y => y.p90 - y.p10), symbol: 'none', lineStyle: { width: 0 }, stack: 'band', areaStyle: { color: rgba('#00E5A0', 0.18) }, tooltip: { show: false } },
                { name: 'Median', type: 'line', data: ys.map(y => y.p50), symbol: 'none', lineStyle: { width: 2.6, color: '#00E5A0' }, itemStyle: { color: '#00E5A0' },
                  markLine: { silent: true, symbol: 'none', lineStyle: { color: T.muted, type: 'dashed' }, label: { color: T.muted, formatter: 'Retire', position: 'insideEndTop' }, data: [{ xAxis: String(i.retirementAge) }] } },
                { name: '90th percentile', type: 'line', data: ys.map(y => y.p90), symbol: 'none', lineStyle: { width: 1, type: 'dotted', color: T.muted }, itemStyle: { color: T.muted } },
              ],
            }));
          } catch (e) { toast(e.message); }
        };
        document.getElementById('rt-run').onclick = () => {
          const v = id => { const x = document.getElementById(id).value.trim().replace(/[$,]/g, ''); return x === '' ? null : +x; };
          run({ currentAge: v('rt-age'), retirementAge: v('rt-ret'), endAge: v('rt-end'), monthly: v('rt-mon'), spending: v('rt-spend'), stockPercent: v('rt-eq') });
        };
        run(r.currentAge ? { currentAge: r.currentAge, retirementAge: r.retirementAge, endAge: r.endAge, monthly: r.monthly, spending: r.spending, stockPercent: r.stockPercent } : {});
      }

      function plans(el) {
        el.innerHTML = `<div class="g">
            ${panel('c4', 'violet', 'Saved plans', d.plans.length ? '<div id="pl-list"></div>' : empty('No plans yet.'), `<button class="btn primary" data-act="advisor">New plan…</button>`)}
            ${panel('c8', 'blue', 'Plan', `<div id="pl-body">${d.plans.length ? empty('Choose a plan.') : `<div class="empty">The Investment advisor asks about your goals and risk tolerance, reviews your holdings and writes a plan with a target allocation.<br><br><button class="btn primary" data-act="advisor">Start the Investment advisor</button></div>`}</div>`)}
          </div>`;
        el.querySelectorAll('[data-act]').forEach(b => b.addEventListener('click', () => act(b.dataset.act)));
        if (!d.plans.length) return;
        const open = async p => {
          const body = document.getElementById('pl-body');
          try {
            const plan = await call('plan', 'investments', { id: p.id });
            if (!plan) { body.innerHTML = empty('That plan no longer exists.'); return; }
            body.innerHTML = `<div class="bar">${p.hasTargets ? '<button class="btn primary" id="pl-apply">Use these targets</button>' : ''}<span class="grow"></span><button class="btn" id="pl-del">Delete</button></div>${mdToHtml(plan.markdown)}`;
            const ap = document.getElementById('pl-apply');
            if (ap) ap.onclick = async () => { try { await call('applyPlanTargets', 'investments', { id: p.id }); S.cache.clear(); toast('Targets saved from the plan.', true); } catch (e) { toast(e.message); } };
            document.getElementById('pl-del').onclick = async () => {
              if (!confirm('Delete this plan?')) return;
              try { await call('deletePlan', 'investments', { id: p.id }); S.cache.clear(); render(); } catch (e) { toast(e.message); }
            };
          } catch (e) { toast(e.message); }
        };
        mountTable(document.getElementById('pl-list'), [
          { key: 'title', label: 'Plan', html: r => `${esc(r.title)}<br><span class="note">${fmtDate(r.created)}</span>` },
        ], d.plans, { unsortable: true, onClick: open });
        open(d.plans[0]);
      }

      function act(k) {
        if (k === 'manual' || k === 'import' || k === 'settings' || k === 'advisor' || k === 'holdings' || k === 'prices') {
          if (host) call('action', 'investments', { name: k }).catch(e => toast(e.message));
          else toast('Opens a Hoard window (demo mode).', true);
        }
      }
      function wire() {
        wireControls(root, {
          seg: (name, v) => { if (name === 'tab') { a.tab = v; ctx.rerender(); } else { a.months = +v || 0; reload(); } },
          act,
        });
      }
    },
  };

  // ================================================================ start

  disposeCharts();
  if (host) {
    host.addEventListener('message', e => onHostMessage(e.data));
    host.postMessage({ kind: 'ready' });
  } else {
    // Design mode in a normal browser: generated data, page from the URL hash (#spending).
    const s = document.createElement('script');
    s.src = 'demo.js';
    s.onload = () => {
      S.today = window.HoardDemo.today;
      const page = (location.hash || '#networth').slice(1);
      if (location.search.includes('light')) applyTheme({ dark: false });
      const tab = new URLSearchParams(location.search).get('tab');
      if (tab && S.args[page]) S.args[page].tab = tab;
      show(page);
    };
    document.body.appendChild(s);
    window.addEventListener('hashchange', () => show(location.hash.slice(1)));
  }
})();
