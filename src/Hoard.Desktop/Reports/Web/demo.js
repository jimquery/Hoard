/* Generated sample data for designing the dashboards in a normal browser (no Hoard host). Never used inside Hoard. */
(() => {
  'use strict';
  let seed = 7;
  const rnd = () => (seed = (seed * 16807) % 2147483647) / 2147483647;
  const pick = a => a[Math.floor(rnd() * a.length)];
  const iso = d => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
  const today = new Date(); today.setHours(0, 0, 0, 0);
  const todayIso = iso(today);
  const ms = s => s.slice(0, 7) + '-01';
  const addM = (s, n) => { const d = new Date(ms(s) + 'T00:00:00'); d.setMonth(d.getMonth() + n); return iso(d); };

  const groups = {
    Housing: { cats: ['Mortgage', 'Utilities', 'Home Improvement'], base: 2600, merchants: ['Rocket Mortgage', 'Duke Energy', 'Home Depot', 'Lowe\'s'] },
    Food: { cats: ['Groceries', 'Restaurants', 'Coffee Shops'], base: 1250, merchants: ['Kroger', 'Costco', 'Whole Foods', 'Chipotle', 'Starbucks', 'Blue Bottle Coffee', 'Panera'] },
    Transportation: { cats: ['Gas', 'Auto Insurance', 'Parking'], base: 520, merchants: ['Shell', 'BP', 'Geico', 'ParkMobile'] },
    Shopping: { cats: ['Clothing', 'Electronics', 'General Merchandise'], base: 640, merchants: ['Amazon', 'Target', 'Best Buy', 'Old Navy', 'Walmart'] },
    Entertainment: { cats: ['Streaming', 'Events', 'Games'], base: 210, merchants: ['Netflix', 'Spotify', 'Ticketmaster', 'Steam'] },
    Health: { cats: ['Pharmacy', 'Doctor', 'Fitness'], base: 260, merchants: ['CVS', 'Walgreens', 'Planet Fitness', 'Kaiser'] },
    Travel: { cats: ['Flights', 'Hotels'], base: 300, merchants: ['Delta', 'Marriott', 'Airbnb'] },
    Kids: { cats: ['Childcare', 'School', 'Activities'], base: 700, merchants: ['Bright Horizons', 'Scholastic', 'YMCA'] },
    Personal: { cats: ['Hair', 'Gifts'], base: 140, merchants: ['Great Clips', 'Etsy'] },
    Utilities: { cats: ['Internet', 'Mobile Phone'], base: 190, merchants: ['Comcast', 'Verizon'] },
  };
  const accounts = ['Chase Sapphire', 'Amex Gold', 'Checking', 'Costco Visa'];
  const gid = {}; let n = 1; for (const g of Object.keys(groups)) gid[g] = n++;

  function transactions(from, toExcl) {
    const out = []; let id = 1;
    for (let d = new Date(from + 'T00:00:00'); iso(d) < toExcl && d <= today; d.setDate(d.getDate() + 1)) {
      const season = 1 + 0.12 * Math.sin((d.getMonth() + 1) / 12 * Math.PI * 2);
      for (const [g, spec] of Object.entries(groups)) {
        const perDay = spec.base / 30 * season;
        const count = rnd() < 0.5 ? 0 : rnd() < 0.7 ? 1 : 2;
        for (let i = 0; i < count; i++) {
          const ci = Math.floor(rnd() * spec.cats.length);
          const amt = Math.round(perDay * (0.4 + rnd() * 2.2) * (d.getDay() === 6 || d.getDay() === 0 ? 1.3 : 1) * 100) / 100;
          out.push({ id: id++, d: iso(d), amt, m: pick(spec.merchants), desc: `POS ${pick(spec.merchants).toUpperCase()} #${Math.floor(rnd() * 9000 + 1000)}`, acct: pick(accounts), g, gid: gid[g], c: spec.cats[ci], cid: gid[g] * 100 + ci });
        }
      }
    }
    return out;
  }

  function netWorth(months, includeEstimated) {
    const start = months ? new Date(today.getFullYear(), today.getMonth() - months, today.getDate()) : new Date(today.getFullYear() - 6, today.getMonth(), 1);
    const dates = [], types = { Cash: [], Brokerage: [], Retirement: [], 'Real Estate': [], 'College Savings': [], 'Credit Card': [], Mortgage: [] };
    let cash = 28000, brk = 90000, ret = 260000, re = 480000, col = 30000, cc = -3200, mort = -310000;
    const total = Math.round((today - start) / 864e5);
    for (let i = 0; i <= total; i++) {
      const d = new Date(start); d.setDate(d.getDate() + i);
      cash += (rnd() - 0.47) * 900; brk *= 1 + (rnd() - 0.47) * 0.012; ret *= 1 + (rnd() - 0.46) * 0.009; re *= 1.00012; col *= 1 + (rnd() - 0.45) * 0.006; col += 14;
      cc = -2000 - rnd() * 3000; mort += 26;
      dates.push(iso(d));
      types.Cash.push(cash); types.Brokerage.push(brk); types.Retirement.push(ret); types['Real Estate'].push(re); types['College Savings'].push(col); types['Credit Card'].push(cc); types.Mortgage.push(mort);
    }
    const kinds = { 'Credit Card': 'liability', Mortgage: 'liability' };
    const tl = Object.entries(types).map(([name, values]) => ({ name, kind: kinds[name] || 'asset', values: values.map(v => Math.round(v)) }));
    const assets = dates.map((_, i) => tl.filter(t => t.kind === 'asset').reduce((s, t) => s + t.values[i], 0));
    const liabilities = dates.map((_, i) => tl.filter(t => t.kind === 'liability').reduce((s, t) => s + t.values[i], 0));
    const alloc = tl.map(t => ({ name: t.name, kind: t.kind, total: t.values[t.values.length - 1], accounts: [{ name: t.name + ' account', institution: 'Bank', balance: t.values[t.values.length - 1] * 0.6 }, { name: t.name + ' 2', institution: 'Other bank', balance: t.values[t.values.length - 1] * 0.4 }] }));
    return { empty: false, dates, assets, liabilities, netWorth: assets.map((a, i) => a + liabilities[i]), estimated: dates.map((_, i) => i % 7 !== 0), types: tl, reliableFrom: dates[0], observedOnlyEmpty: false, estimatedDays: Math.round(dates.length * 6 / 7), allocation: alloc };
  }

  function cashflow(months) {
    const cur = ms(todayIso), from = addM(cur, -(months - 1));
    const tx = transactions(from, addM(cur, 1));
    const rows = [], gs = [];
    for (let m = from; m <= cur; m = addM(m, 1)) {
      const mt = tx.filter(t => t.d.startsWith(m.slice(0, 7)));
      const expense = mt.reduce((s, t) => s + t.amt, 0);
      const income = m === cur ? 5200 + rnd() * 2000 : 10400 + rnd() * 2200;
      rows.push({ month: m, income, expense, net: income - expense, uncategorized: rnd() * 120 });
      for (const g of Object.keys(groups)) gs.push({ month: m, groupId: gid[g], group: g, amount: mt.filter(t => t.g === g).reduce((s, t) => s + t.amt, 0) });
    }
    return { currentMonth: cur, months: rows, groups: gs, scope: 'Counts transactions in Cash, Credit Card accounts only (Accounts › Account types › Spending reports). Transfers are excluded.' };
  }

  function spending(from, to) {
    const tx = transactions(from, addM(to, 1));
    const prior = [];
    for (let m = from; m <= to; m = addM(m, 1)) for (const g of Object.keys(groups)) prior.push({ month: m, group: g, amount: groups[g].base * (0.8 + rnd() * 0.4) });
    return { from, to, transactions: tx, prior, scope: 'Counts transactions in Cash, Credit Card accounts only. Transfers are excluded.' };
  }

  function budget(month) {
    const cur = ms(todayIso);
    const isCur = month === cur, day = isCur ? today.getDate() : 30, days = 30;
    const lines = Object.entries(groups).map(([g, spec], i) => {
      const target = i < 8 ? Math.round(spec.base * 1.05 / 10) * 10 : null;
      const full = spec.base * (0.75 + rnd() * 0.5);
      const actual = isCur ? full * day / days : full;
      const projected = isCur ? full : actual;
      const status = target == null ? 'none' : actual > target ? 'over' : projected > target ? 'risk' : 'ok';
      return { groupId: gid[g], group: g, target, actual, projected, forecast: spec.base, used: target ? actual / target : null, status };
    });
    const history = [];
    for (let m = addM(month, -11); m <= month; m = addM(m, 1))
      for (const l of lines) history.push({ month: m, groupId: l.groupId, group: l.group, target: l.target, actual: m === month ? l.actual : groups[l.group].base * (0.7 + rnd() * 0.6) });
    const t = lines.filter(l => l.target != null);
    return {
      month, isCurrentMonth: isCur, dayOfMonth: day, daysInMonth: days, lines, history,
      totalTarget: t.reduce((s, l) => s + l.target, 0), targetedActual: t.reduce((s, l) => s + l.actual, 0), targetedProjected: t.reduce((s, l) => s + l.projected, 0),
      totalActual: lines.reduce((s, l) => s + l.actual, 0),
    };
  }

  function balances() {
    const mk = (name, kind, accts) => ({ typeId: name.length, name, kind, color: null, total: accts.filter(a => !a.excluded).reduce((s, a) => s + a.balance, 0), excludedTotal: 0, accounts: accts });
    const a = (name, institution, owner, balance, excluded) => ({ id: Math.floor(rnd() * 1e6), name, institution, owner, balance, excluded: !!excluded, asOf: todayIso });
    const groupsB = [
      mk('Cash', 'asset', [a('Joint Checking', 'Chase', 'Alex', 12400), a('High-Yield Savings', 'Ally', 'Alex', 31000), a('Sam Checking', 'Capital One', 'Sam', 4200)]),
      mk('Brokerage', 'asset', [a('Individual', 'Fidelity', 'Alex', 88000), a('Joint Taxable', 'Vanguard', 'Sam', 41000)]),
      mk('Retirement', 'asset', [a('401(k)', 'Fidelity', 'Alex', 212000), a('Roth IRA', 'Vanguard', 'Sam', 64000), a('403(b)', 'TIAA', 'Sam', 58000)]),
      mk('Real Estate', 'asset', [a('123 Main St', 'RentCast', 'Alex', 505000)]),
      mk('College Savings', 'asset', [a('529 — Mia', 'Ohio 529', 'Mia', 21000), a('529 — Leo', 'Ohio 529', 'Leo', 9800)]),
      mk('Credit Card', 'liability', [a('Sapphire', 'Chase', 'Alex', -2400), a('Amex Gold', 'American Express', 'Sam', -1300)]),
      mk('Mortgage', 'liability', [a('Mortgage', 'Rocket', 'Alex', -298000)]),
      mk('Old accounts', 'asset', [a('Closed Savings', 'Imported', 'Unassigned', 0, true)]),
    ];
    const assets = groupsB.filter(g => g.kind === 'asset').reduce((s, g) => s + g.total, 0), liabilities = groupsB.filter(g => g.kind === 'liability').reduce((s, g) => s + g.total, 0);
    return { netWorth: assets + liabilities, assets, liabilities, latestBalanceUtc: todayIso + 'T06:00:00Z', groups: groupsB };
  }

  function college(args) {
    const rate = (args.ratePercent ?? 6) / 100;
    const kid = (name, age, months, accts) => {
      const fv = (b, m, k) => { const r = rate / 12; const g = Math.pow(1 + r, k); return b * g + m * (r ? (g - 1) / r : k); };
      const monthly = accts.reduce((s, x) => s + x.monthly, 0), current = accts.reduce((s, x) => s + x.balance, 0);
      const path = Array.from({ length: months + 1 }, (_, m) => ({ date: iso(new Date(today.getFullYear(), today.getMonth() + m, 1)), value: accts.reduce((s, x) => s + fv(x.balance, x.monthly, m), 0), contributed: current + monthly * m }));
      accts.forEach(x => x.projected = fv(x.balance, x.monthly, months));
      return { name, age, hasBirthday: true, eighteenth: iso(new Date(today.getFullYear(), today.getMonth() + months, 1)), monthsTo18: months, current, monthly, projected: path[path.length - 1].value, accounts: accts, path };
    };
    const owners = [
      kid('Mia', 9, 108, [{ accountId: 1, name: '529 — Mia', bank: 'Ohio 529', balance: 21000, monthly: args.contribution ?? 250, source: '12-mo avg', planned: null }]),
      kid('Leo', 4, 168, [{ accountId: 2, name: '529 — Leo', bank: 'Ohio 529', balance: 9800, monthly: 200, source: 'planned', planned: 200 }]),
    ];
    return { types: [{ id: 5, name: 'College Savings' }, { id: 1, name: 'Cash' }], typeId: 5, typeName: 'College Savings', annualRate: rate, currentTotal: 30800, projectedTotal: owners.reduce((s, o) => s + o.projected, 0), owners };
  }

  function subscriptions() {
    const sub = (vendor, cadence, amount, category, active, count) => {
      const step = { Monthly: 1, Quarterly: 3, Yearly: 12 }[cadence];
      const charges = Array.from({ length: count }, (_, i) => ({ date: iso(new Date(today.getFullYear(), today.getMonth() - (active ? 0 : 5) - i * step, 3 + (vendor.length % 20))), amount: amount * (i > count / 2 ? 0.9 : 1), desc: vendor.toUpperCase() + ' RECURRING', account: 'Chase Sapphire' }));
      return { vendor, cadence, typical: amount, latest: amount, annual: amount * 12 / step, first: charges[charges.length - 1].date, last: charges[0].date, active, accounts: 'Chase Sapphire', category, charges: charges.reverse() };
    };
    const list = [sub('Netflix', 'Monthly', 22.99, 'Streaming', true, 24), sub('Spotify', 'Monthly', 16.99, 'Streaming', true, 30), sub('iCloud', 'Monthly', 9.99, 'Software', true, 30),
      sub('Amazon Prime', 'Yearly', 139, 'Shopping', true, 3), sub('Planet Fitness', 'Monthly', 24.99, 'Fitness', true, 18), sub('NYTimes', 'Monthly', 17, 'News', true, 20),
      sub('Adobe', 'Monthly', 59.99, 'Software', true, 26), sub('Geico', 'Quarterly', 412, 'Insurance', true, 8), sub('Disney+', 'Monthly', 13.99, 'Streaming', false, 9),
      sub('Peloton', 'Monthly', 44, 'Fitness', false, 12), sub('Costco', 'Yearly', 130, 'Shopping', true, 3), sub('Xbox Game Pass', 'Monthly', 19.99, 'Games', true, 14)];
    list.sort((a, b) => b.annual - a.annual);
    return { from: addM(todayIso, -36), asOf: todayIso, examined: 4211, activeAnnualCost: list.filter(s => s.active).reduce((s, x) => s + x.annual, 0), subscriptions: list };
  }


  // Home dashboard: accounts with people, banks and institutions; each account gets its own balance path so the filters change the charts.
  const homeAccounts = [
    ['Joint Checking', 'Alex', 'Chase', 'SimpleFIN', 'Cash', 'asset', 12400, true],
    ['High-Yield Savings', 'Alex', 'Ally Bank', 'SimpleFIN', 'Cash', 'asset', 31000, true],
    ['Checking', 'Sam', 'Capital One', 'Plaid', 'Cash', 'asset', 4200, true],
    ['Individual Brokerage', 'Alex', 'Fidelity', 'SimpleFIN', 'Brokerage', 'asset', 88000, false],
    ['Joint Taxable', 'Sam', 'Vanguard', 'Plaid', 'Brokerage', 'asset', 41000, false],
    ['401(k)', 'Alex', 'Fidelity', 'SimpleFIN', 'Retirement', 'asset', 212000, false],
    ['Roth IRA', 'Sam', 'Vanguard', 'Plaid', 'Retirement', 'asset', 64000, false],
    ['403(b)', 'Sam', 'TIAA', 'Manual', 'Retirement', 'asset', 58000, false],
    ['123 Main St', 'Alex', 'RentCast', 'Property values', 'Real Estate', 'asset', 505000, false],
    ['529 — Mia', 'Mia', 'Ohio 529', 'Manual', 'College Savings', 'asset', 21000, false],
    ['529 — Leo', 'Leo', 'Ohio 529', 'Manual', 'College Savings', 'asset', 9800, false],
    ['Sapphire Preferred', 'Alex', 'Chase', 'SimpleFIN', 'Credit Card', 'liability', -2400, true],
    ['Amex Gold', 'Sam', 'American Express', 'Plaid', 'Credit Card', 'liability', -1300, true],
    ['Mortgage', 'Alex', 'Rocket Mortgage', 'SimpleFIN', 'Mortgage', 'liability', -298000, false],
    ['Old Savings', 'Unassigned', 'Imported', 'Imported files', 'Cash', 'asset', 0, false, true],
  ].map(([name, owner, bank, institution, type, kind, balance, spending, excluded], i) => ({ id: i + 1, name, owner, bank, institution, type, kind, balance, spending, excluded: !!excluded }));

  function home(args) {
    const has = (list, v) => !list || !list.length || list.includes(v);
    const sel = homeAccounts.filter(a => has(args.people, a.owner) && has(args.banks, a.bank) && has(args.institutions, a.institution));
    const ids = new Set(sel.map(a => a.id));
    const cur = ms(todayIso), to = args.to || cur, from = args.from || addM(cur, -71);
    const endD = addM(to, 1) > todayIso ? todayIso : iso(new Date(new Date(addM(to, 1) + 'T00:00:00') - 864e5));
    seed = 11;
    // Daily balance of each account, walked backwards from today.
    const start = new Date(from + 'T00:00:00'), days = Math.round((new Date(endD + 'T00:00:00') - start) / 864e5) + 1;
    const back = Math.round((today - new Date(endD + 'T00:00:00')) / 864e5);
    const path = {};
    for (const a of homeAccounts) {
      if (a.excluded) continue;
      const vals = new Array(days + back); let v = a.balance;
      const drift = { Cash: 0.0002, Brokerage: 0.00035, Retirement: 0.0003, 'Real Estate': 0.00012, 'College Savings': 0.0003, 'Credit Card': 0, Mortgage: -0.0001 }[a.type] || 0;
      for (let i = vals.length - 1; i >= 0; i--) {
        vals[i] = Math.round(v);
        v = a.type === 'Credit Card' ? a.balance * (0.5 + rnd()) : v / (1 + drift + (rnd() - 0.5) * (a.type === 'Brokerage' ? 0.016 : a.type === 'Cash' ? 0.02 : 0.006));
      }
      path[a.id] = vals.slice(0, days);
    }
    const live = sel.filter(a => !a.excluded);
    const step = Math.max(1, Math.ceil(days / 400));
    const idx = []; for (let i = 0; i < days; i += step) idx.push(i); if (idx[idx.length - 1] !== days - 1) idx.push(days - 1);
    const dates = idx.map(i => { const d = new Date(start); d.setDate(d.getDate() + i); return iso(d); });
    const typeNames = [...new Set(homeAccounts.filter(a => !a.excluded && ids.has(a.id)).map(a => a.type))];
    const types = typeNames.map(t => ({ name: t, kind: homeAccounts.find(a => a.type === t).kind, values: idx.map(i => live.filter(a => a.type === t).reduce((s, a) => s + path[a.id][i], 0)) }));
    const assets = idx.map((_, j) => types.filter(t => t.kind === 'asset').reduce((s, t) => s + t.values[j], 0));
    const liabilities = idx.map((_, j) => types.filter(t => t.kind === 'liability').reduce((s, t) => s + t.values[j], 0));
    const share = live.filter(a => a.spending).length / homeAccounts.filter(a => a.spending).length;
    const tx = share ? transactions(ms(from), addM(to, 1)).filter((_, i) => i % Math.round(1 / share) === 0) : [];
    const monthsOut = [];
    for (let m = ms(from); m <= to; m = addM(m, 1)) {
      const expense = tx.filter(t => t.d.startsWith(m.slice(0, 7))).reduce((s, t) => s + t.amt, 0);
      monthsOut.push({ month: m, income: share ? (m === cur ? 6200 : 11800 + rnd() * 1800) * share : 0, expense });
    }
    return {
      from: args.from || null, to, end: endD, firstMonth: ms(from), latestBalanceUtc: todayIso + 'T06:00:00Z', lastSyncUtc: todayIso + 'T06:05:00Z', failingInstitutions: 1,
      accounts: homeAccounts.map(a => ({ ...a, start: ids.has(a.id) && path[a.id] ? path[a.id][0] : null, end: ids.has(a.id) && path[a.id] ? path[a.id][days - 1] : null })),
      netWorth: live.length && dates.length ? { dates, netWorth: assets.map((v, i) => v + liabilities[i]), assets, liabilities, types, estimatedDays: Math.round(days * 0.8), days } : null,
      months: monthsOut, spending: tx,
      scope: 'Counts transactions in Cash, Credit Card accounts only (Accounts › Account types › Spending reports). Transfers are excluded.',
    };
  }


  function investments(months) {
    const classes = [['UsStocks', 'US stocks'], ['InternationalStocks', 'International stocks'], ['Bonds', 'Bonds'], ['Cash', 'Cash'], ['RealEstate', 'Real estate'], ['Balanced', 'Balanced / target-date'], ['Crypto', 'Crypto'], ['Other', 'Other']];
    const label = Object.fromEntries(classes);
    const accts = [
      { id: 1, name: 'Fidelity 401(k)', institution: 'Fidelity', tax: 'TaxDeferred', taxName: 'Tax-deferred', owner: 'Alex' },
      { id: 2, name: 'Roth IRA', institution: 'Vanguard', tax: 'TaxFree', taxName: 'Tax-free (Roth)', owner: 'Alex' },
      { id: 3, name: 'Brokerage', institution: 'Schwab', tax: 'Taxable', taxName: 'Taxable', owner: 'Joint' },
      { id: 4, name: 'HSA', institution: 'Manual investments', tax: 'TaxFree', taxName: 'Tax-free (Roth)', owner: 'Sam' },
    ];
    const pos = [
      [1, 'FXAIX', 'Fidelity 500 Index Fund', 'UsStocks', 820, 196.4, 0.015], [1, 'FTIHX', 'Fidelity Total International Index', 'InternationalStocks', 2400, 15.2, 0.06],
      [1, 'FXNAX', 'Fidelity U.S. Bond Index Fund', 'Bonds', 3100, 10.4, 0.025], [2, 'VTI', 'Vanguard Total Stock Market ETF', 'UsStocks', 160, 296.1, 0.03],
      [2, 'VXUS', 'Vanguard Total International Stock ETF', 'InternationalStocks', 210, 66.3, 0.05], [3, 'AAPL', 'Apple Inc.', 'UsStocks', 140, 238.5, null],
      [3, 'SCHD', 'Schwab US Dividend Equity ETF', 'UsStocks', 400, 28.9, 0.06], [3, 'VNQ', 'Vanguard Real Estate ETF', 'RealEstate', 60, 92.7, 0.13],
      [3, 'CASH', 'Cash & sweep', 'Cash', 0, null, null], [4, 'VFIAX', 'Vanguard 500 Index Admiral', 'UsStocks', 38, 541.2, 0.04],
    ];
    const holdings = pos.map(([aid, t, name, cls, qty, price, er], i) => {
      const a = accts.find(x => x.id === aid); const value = t === 'CASH' ? 8400 : qty * price; const cost = t === 'CASH' ? value : value * (0.62 + rnd() * 0.3);
      return { accountId: aid, account: a.name, institution: a.institution, owner: a.owner, tax: a.taxName, securityId: i + 1, ticker: t === 'CASH' ? null : t, name, type: t === 'CASH' ? 'cash' : 'etf',
        cls: label[cls], clsKey: cls, overridden: false, qty, price, priceAsOf: todayIso, value, cost, gain: value - cost, gainPct: (value - cost) / cost, weight: 0, er, source: 'Plaid' };
    });
    const total = holdings.reduce((t, h) => t + h.value, 0);
    holdings.forEach(h => h.weight = h.value / total);
    const slices = key => { const m = new Map(); holdings.forEach(h => m.set(key(h), (m.get(key(h)) || 0) + h.value)); return [...m].map(([name, value]) => ({ name, value, weight: value / total })).sort((a, b) => b.value - a.value); };
    const days = months ? Math.round(months * 30.4) : 1460, dates = [], values = [], contributions = [], bench = [], port = [];
    let v = total * 0.62, c = 0, b = 100, p = 100;
    for (let i = days; i >= 0; i--) {
      const d = new Date(today); d.setDate(d.getDate() - i); dates.push(iso(d));
      const r = (rnd() - 0.47) * 0.018; v *= 1 + r; p *= 1 + r; b *= 1 + (rnd() - 0.47) * 0.016;
      if (d.getDate() === 15) { v += 1500; c += 1500; }
      values.push(Math.round(v)); contributions.push(c); port.push(+p.toFixed(2)); bench.push(+b.toFixed(2));
    }
    const scale = total / values[values.length - 1]; for (let i = 0; i < values.length; i++) values[i] = Math.round(values[i] * scale);
    const inc = []; for (let m = 11; m >= 0; m--) { const mm = addM(todayIso, -m); inc.push({ m: mm, div: [2, 5, 8, 11].includes(+mm.slice(5, 7) - 1) ? 900 + rnd() * 500 : 60 + rnd() * 80, intr: 25 + rnd() * 15, cg: +mm.slice(5, 7) === 12 ? 640 : 0 }); }
    const targets = { UsStocks: 55, InternationalStocks: 25, Bonds: 15, Cash: 5 };
    const byClass = slices(h => h.cls);
    const drift = Object.entries(targets).map(([k, t]) => { const s = byClass.find(x => x.name === label[k]); const curPct = s ? s.weight * 100 : 0; return { clsKey: k, name: label[k], cur: curPct, tgt: t, drift: curPct - t, toTarget: (t - curPct) / 100 * total, alert: Math.abs(curPct - t) > 5 }; });
    const perf = (name, start, end, contrib) => ({ account: name, start, end, contributions: contrib, growth: end - start - contrib, income: 800, fees: 12, cumulative: (end - start - contrib) / start, annualized: 0.084 });
    return {
      empty: false, asOf: todayIso, from: dates[0], total, cost: holdings.reduce((t, h) => t + h.cost, 0), gain: holdings.reduce((t, h) => t + h.gain, 0), cash: 8400, equity: 0.78,
      changeDay: 812, changeMonth: 6400, changeYear: 51200, holdings,
      byClass, byAccount: slices(h => h.account), byTax: slices(h => h.tax), byOwner: slices(h => h.owner),
      bySector: [['Technology', 0.31], ['Health Care', 0.12], ['Financials', 0.11], ['Consumer', 0.1], ['Industrials', 0.08], ['Real Estate', 0.05]].map(([name, w]) => ({ name, value: w * total, weight: w })),
      top: slices(h => h.ticker || h.name).slice(0, 10), top10: 0.97,
      history: { dates, values, contributions, estimatedDays: Math.round(days * 0.7), days: dates.length },
      growth: { dates, portfolio: port, benchmark: bench, name: 'S&P 500 (SPY)' },
      perf: { total: perf('All', values[0], total, c), accounts: accts.map(a => { const e = holdings.filter(h => h.accountId === a.id).reduce((t, h) => t + h.value, 0); return { ...perf(a.name, e * 0.7, e, e * 0.15), accountId: a.id }; }) },
      income: inc, incomeBySec: [['SCHD', 1900], ['FXAIX', 1400], ['VTI', 700], ['FXNAX', 650], ['VXUS', 520]].map(([t, amt]) => ({ name: t, ticker: t, amt })),
      trailingIncome: inc.reduce((t, x) => t + x.div + x.intr, 0), fees: [{ m: addM(todayIso, -6), fees: 45 }, { m: addM(todayIso, -1), fees: 45 }],
      tradingFees: 90, fundExpenses: total * 0.0004, weightedEr: 0.04, erCoverage: 0.9,
      realized: [{ year: today.getFullYear() - 1, proceeds: 12000, cost: 9100, gain: 2900 }, { year: today.getFullYear(), proceeds: 4000, cost: 4300, gain: -300 }],
      drift, targets, driftThreshold: 5,
      // The app's rule for funds (PortfolioAnalytics): one fund at 40% or more of the portfolio.
      concentration: slices(h => h.ticker || h.name).filter(s => s.weight >= 0.40).map(s => ({ name: s.name, ticker: s.name, weight: s.weight,
        reason: `One fund is ${Math.round(s.weight * 100)}% of the portfolio. Fine for a broad index fund; worth checking for a narrow or sector fund.` })),
      classes: classes.map(([key, name]) => ({ key, name })),
      taxOptions: [['Taxable', 'Taxable'], ['TaxDeferred', 'Tax-deferred'], ['TaxFree', 'Tax-free (Roth)']].map(([key, name]) => ({ key, name })),
      accounts: accts.map(a => ({ ...a, value: holdings.filter(h => h.accountId === a.id).reduce((t, h) => t + h.value, 0), taxOverridden: false, manual: a.id === 4, subtype: '' })),
      plans: [{ id: 1, title: 'Growth plan, ' + today.toLocaleDateString(), created: todayIso, hasTargets: true }],
      needsConsent: 1, prices: { enabled: true, provider: 'Yahoo Finance', last: todayIso },
    };
  }
  function retirementDemo(args) {
    const age = args.currentAge || 41, ret = args.retirementAge || 65, end = args.endAge || 95, years = [];
    let p50 = 412000;
    for (let a = age; a <= end; a++) { p50 = a < ret ? p50 * 1.05 + 18000 : p50 * 1.035 - 52000; years.push({ age: a, year: today.getFullYear() + a - age, p10: Math.max(0, p50 * 0.55 - (a - age) * 3000), p50: Math.max(0, p50), p90: p50 * 1.6 + (a - age) * 4000 }); }
    return { inputs: { currentAge: age, retirementAge: ret, endAge: end, monthly: args.monthly ?? 1500, spending: args.spending ?? 52000, stockPercent: args.stockPercent ?? 78, value: 412000 },
      years, success: 0.86, median: 1480000, p10: 820000, p90: 2600000, expected: 0.043, vol: 0.132, withdrawal: 0.035 };
  }
  const demoPlan = '## Summary\nYou are on track for retirement at 65 with an 86% chance your money lasts to 95. Move a little more abroad and keep new money flowing to bonds.\n\n## Recommended allocation\n| Asset class | Now | Target |\n|---|---|---|\n| US stocks | 66% | 55% |\n| International stocks | 12% | 25% |\n| Bonds | 10% | 15% |\n| Cash | 4% | 5% |\n\n## Steps to get there\n1. Direct new 401(k) contributions to **FTIHX** (0.06%) until international reaches 25%.\n2. In the Roth IRA, sell $8,000 of VTI and buy VXUS.\n3. Trim AAPL below 5% over time in the taxable account.\n\n*Hoard’s advisor is not a licensed financial adviser.*';

  window.HoardDemo = {
    today: todayIso,
    call(kind, page, args) {
      args = args || {};
      if (kind === 'retirement') return Promise.resolve(retirementDemo(args));
      if (kind === 'plan') return Promise.resolve({ id: 1, title: 'Growth plan', markdown: demoPlan, targets: { UsStocks: 55, InternationalStocks: 25, Bonds: 15, Cash: 5 } });
      if (kind !== 'get') { console.log('demo action', kind, args); return Promise.resolve(null); }
      const cur = ms(todayIso);
      const data = {
        networth: () => netWorth(args.months, args.includeEstimated),
        cashflow: () => cashflow(args.months || 12),
        spending: () => spending(args.from || addM(cur, -11), args.to || cur),
        budget: () => budget(args.month || cur),
        balances: () => balances(),
        college: () => college(args),
        subscriptions: () => subscriptions(),
        home: () => { const h = home(args); const i = investments(12); h.investments = { total: i.total, gain: i.gain, changeMonth: i.changeMonth, changeYear: i.changeYear, equity: i.equity, annualized: 0.084, income: i.trailingIncome, byClass: i.byClass.map(x => ({ ...x, key: (i.classes.find(c => c.name === x.name) || {}).key })), alerts: 2, concentration: 1 }; return h; },
        investments: () => investments(args.months),
      }[page]();
      return new Promise(r => setTimeout(() => r(JSON.parse(JSON.stringify(data))), 30));
    },
  };
})();
