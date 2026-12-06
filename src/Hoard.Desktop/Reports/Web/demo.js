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

  window.HoardDemo = {
    today: todayIso,
    call(kind, page, args) {
      args = args || {};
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
        home: () => home(args),
      }[page]();
      return new Promise(r => setTimeout(() => r(JSON.parse(JSON.stringify(data))), 30));
    },
  };
})();
