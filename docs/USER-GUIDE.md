# Hoard user guide

Hoard is a personal financial aggregator: it downloads your accounts and transactions into a database on your own
PC, categorizes them, and turns them into net-worth, spending and subscription reports. Nothing is sent anywhere
except the requests Hoard makes to your data providers. This guide walks through every page and window.

For installation and connecting providers see [INSTALL.md](INSTALL.md).

## The window

The Hoard logo heads the navigation rail on the left, which switches between nine pages: **Dashboard**,
**Institutions**, **Accounts**, **Transactions**, **Budget**, **Investments**, **Reports**, **AI Advisor** and **Settings**. The selected
page's button is lit in the accent colour. The status bar at the bottom shows the result of the last action
and your current assets, liabilities and net worth; a spinner appears while Hoard is busy.

Keyboard shortcuts: **F5** syncs every institution, **Ctrl+R** refreshes the current data.

Hoard follows the Windows light/dark theme by default and uses its own blue accent; both can be changed on the Settings page. The dark theme matches the dashboards: a deep navy background, slate panels and bright highlights. The logo, the
rail's icons and the window icon have light and dark versions and switch with the theme.

## Dashboard

A one-page summary built from the most useful report charts, in the same bright dashboard style as Reports.

**Header filters** — everything on the page follows them, and Hoard remembers them next time:
- **Person**, **Bank** and **Institution**: tick one or more (each list shows how many accounts match the other two
  filters). Changes apply when the list closes; **Show all** clears one filter.
- **Date**: This month, 3M, 6M, YTD, 1Y, 2Y, All, or Custom (a from and to month). **Reset** returns to every account and
  the last 12 months.

**What it shows**
- Tiles: net worth, its change over the range, assets, liabilities, income, spending and savings rate.
- **Net worth over time**, stacked by account type, and **asset allocation** (click a slice to isolate that type).
- **Income vs. expenses** by month and **spending by category** (click a month, a category, or a day in **Daily
  spending** to open those transactions).
- **Net worth by person** and **by bank** — click a bar to add or remove it as a filter.
- **Top merchants**, **accounts** (balance and change over the range) and **largest purchases** (double-click to open).
- **Investments** (when you have holdings): portfolio value, its change this month and over 12 months, the stock share,
  investment income and the allocation by asset class; click it to open the Investments page.
- **Open report ›** on a panel opens the full report it comes from.
- The header shows as of when the balances are, the last sync, and any institution whose sync is failing.

The dashboard reloads itself after a sync, an import, or any change on another page.

## Institutions

An institution is one connection: a SimpleFIN access token (covering every bank you linked at the Bridge), one
Plaid bank login, the built-in **Real estate** institution that holds your properties, or **Imported**, which holds
history-only accounts created by a CSV import.

- **Add SimpleFIN** — paste a SimpleFIN setup token (see INSTALL.md step 3).
- **Add Plaid** — connect one bank through [Plaid](https://plaid.com/). Enter your Plaid app's client id and secret
  (dashboard.plaid.com › Developers › Keys; a Trial plan uses the *Production* environment) — they are remembered
  for the next Plaid bank. *Connect a bank…* opens Plaid Link in your browser; choose the bank and sign in there.
  Back in Hoard, each account Plaid found is listed with a **Hoard account** choice:
  - *Create a new account*, or
  - an account Hoard already has (for example from SimpleFIN or a CSV import). Hoard pre-selects the likely match
    from the account number's last digits, the bank, the name and the balance; check every row before saving.
    A linked account is **taken over** by Plaid: it keeps its id, name, type, owner, categories, rules and full
    history, the old connection stops updating it (and does not re-create it), and Plaid's first download is
    matched against the history it already has — same amount within three days — so the overlap is not duplicated
    and your categories on those rows are kept.

  Closing the window before *Save* deletes the just-linked bank at Plaid again, so it does not use up one of your
  plan's connections.
- **Reconnect Plaid login…** (right-click a Plaid institution) — when its sync fails with ITEM_LOGIN_REQUIRED,
  sign in to the bank again through Plaid Link; accounts and history are untouched.
- **Rename** / double-click — the name is yours; the bank's own name is shown on each account.
- **Remove** — deletes the connection, its stored credential, its accounts and every transaction. You are asked to
  confirm. Removing a Plaid institution first hands any accounts it took over back to the connection they came from,
  with their history, and removes the bank login at Plaid.
- **Sync all** (F5) and **Sync selected** — fetch now rather than waiting for the background service. The grid
  shows each institution's last sync time and any error (for example a bank that needs re-authentication at the
  Bridge).

## Accounts

Every account each institution reports, with its bank, type, owner, balance, available balance and as-of time.

- **Type** — pick one from the drop-down in the row. Types drive the dashboard, the net-worth reports and which
  accounts count as spending. The built-in types are Cash, Credit Card, Investment, Retirement, College Savings,
  Loan, Mortgage, Real Estate and Other; Credit Card, Loan and Mortgage are liabilities.
- **Owner** — a household member; used for the owner filter and the College savings report.
- **Exclude** — tick to keep an account in the lists but out of every net-worth figure (an old account, or one
  that is already counted elsewhere).
- **Rename account…** (right-click or double-click) gives an account your own display name; the bank's name is
  kept and shown in grey. **Use bank's name** clears it.

The buttons at the top open the related windows:

### Account types

Add, rename, reorder and colour-code types; tick **Liability** for types that subtract from net worth and
**Spending reports** for the types whose transactions should count in the Income vs. expenses, Spending by category
and Subscriptions reports (Cash and Credit Card by default — brokerage trades and loan payments are not spending).
Deleting a type leaves its accounts untyped.

### Household

The people in your household: name, date of birth, relationship. Assign them as account owners; dates of birth
drive the College savings projection (how long until each child turns 18).

### Real estate

Properties appear as accounts under the Real estate institution and count toward net worth. **Add property** takes
an address, a nickname, the purchase price and date, and optionally bedrooms, bathrooms and square footage (they
improve the estimate). Choose **Look up the value online (RentCast)** with a re-valuation interval — each lookup
uses one request of the free plan's 50 a month, so every 30 days is a sensible default — or enter **Current value**
yourself and update it whenever you like; every change is kept as history. **Refresh due values** re-queries only
properties whose interval has passed; **Refresh all now** ignores the interval. The grid shows the value, the
estimate's range, the gain over the purchase price and when it was last valued.

### Merge duplicates

When a bank is removed and reconnected at SimpleFIN it hands out new account ids, and the next sync creates a
second copy of each account. Hoard spots this: the new rows are highlighted on the Accounts page, a notice offers
**Review and merge…**, and a sync you start from the desktop opens the review window immediately.

Each flagged pair is shown side by side with institution, balance, as-of date, transaction count and the date it
was added. The older row is kept by default; tick **Keep newer** to swap. **Merge** keeps the surviving account's
name, type, owner and settings, moves over the transactions it does not already have (charges the two copies both
reported are recognised and not duplicated), moves its balance history, and hands it the live bank connection so
future syncs update it instead of creating another copy. The other row is then deleted. This cannot be undone.
**Not a duplicate** clears the flag and is remembered. **Scan all accounts** looks through everything already in
the database for pairs that match by bank, name and currency, and the picker at the bottom merges any two accounts
by hand.

## Transactions

Every downloaded or imported transaction, newest first, 500 per page.

**Filtering.** Narrow by account type, by account, by free text (description, payee, memo and notes), by date
range and by category — type part of a category name to filter the picker; a group matches all of its
sub-categories, and *(uncategorized)* shows only transactions without one. **Apply** runs the filter, **Clear**
resets it.

**Categories.** Change a transaction's category with the drop-down in its row (type part of a name to filter). A
glyph after the category shows where it came from: ✎ you set it, ⚙ a rule, ⇲ a CSV import, ◇ your bank's own
category (Plaid connections), ✦ an AI suggestion you accepted without making a rule. Categories you set by hand are
never changed by rules.

**Your bank's category (since 5.1).** Plaid sends its own category with each transaction. When no rule matches,
Hoard uses it if it maps clearly onto one of your categories (coffee shops, groceries, fuel, credit-card payments and
about 70 others; vague ones such as "superstores" are skipped) and Plaid is confident about it. Your rules always win;
**Run rules** replaces a bank category whenever a rule matches. Transactions downloaded before 5.1 do not have one.

**Categorize with AI (since 5.1).** For whatever is still uncategorized, the **Categorize with AI** button asks
Claude to suggest one of your categories for each merchant. It uses the AI Advisor's Anthropic key, so turn the
Advisor on first and allow transaction detail. At the top, choose which **banks** and **account types** to look at
and whether to include only **purchases** (money going out). By default that's every bank, the account types counted as
spending (Cash and Credit Card unless you changed them under Account types), and purchases only. The filters are
remembered, and automatic categorization after sync uses them too. The window shows how many transactions and merchants are uncategorized
and an estimated cost, usually a few cents. After **Suggest categories** it lists one row per merchant with Claude's
category, its confidence and a short reason. High-confidence rows are ticked. Change any category, untick what you
don't want, and choose whether each merchant becomes a rule (ticked when Claude says the merchant always means the
same category). **Apply** categorizes those transactions. Rules made this way are marked *AI* in Categories & rules,
run after your own and the built-in rules (priority 500), and work on your PC with no AI afterwards.

After your first review the window offers to **apply high-confidence suggestions automatically after each sync**.
When that is on, the merchants that are new in each sync are sent to Claude and only the high-confidence,
always-the-same-category suggestions are applied, as AI rules; everything else waits for you in the window. Untick it
there (and **Save**) to stop. Only merchant descriptions (long numbers masked), counts, a typical amount, the
direction of the money, the account type and the bank's category are sent, never account names, numbers, balances or
dates. After each manual change Hoard offers to turn it into a rule, pre-filled with the
merchant name it extracted from the description ("KROGER #0412 CINCINNATI OH" → "KROGER"), so the next charge from
that merchant is categorized automatically.

**Notes.** The Notes cell is editable; notes are searched by the text filter.

**Pending** transactions are shown flagged and are replaced when they post.

### Categories & rules

Opens the manager for both.

*Rules* run in priority order, lowest first, and the first match wins. Each rule has a field (description, payee or
either), a match type (contains, starts with, exact or regular expression — all case-insensitive), a pattern, a
category, and optionally an amount range and an account it is limited to. Hoard ships with about 200 built-in rules
at priority 400–500; your own default to 100, so they win. The Hits column counts how often each rule has fired.
**New rule…** and **Edit…** open the rule editor, which shows a sample transaction and whether the pattern matches
it as you type. **Save rule & apply** applies a new rule to every matching transaction you have not categorized by
hand. **Run all rules now** re-evaluates everything (also on the Transactions page as **Run rules**).

*Categories* are a two-level tree of groups and sub-categories, each of kind Expense, Income or Transfer —
transfers between your own accounts never count as income or spending. Add your own, rename by editing the Name
cell, or hide ones you do not use (hidden categories stay on existing transactions but are not offered in pickers).

### Import CSV

Imports transaction history exported from Empower (formerly Personal Capital) — useful for years of history from
before you connected a bank, or for accounts that are closed. Choose the file; Hoard shows what it found and
suggests how each exported account maps to a Hoard account (or creates a history-only account under the Imported
institution) and how each exported category maps to a Hoard category, creating missing ones on import. Mappings are
remembered for the next file. **Preview** shows exactly what would happen; **Import** does it.

Imports never create duplicates: a row already in Hoard from the bank feed (same account and amount within a few
days) is skipped, and re-importing the same file refreshes rather than duplicates. Your categorization rules run
first on every imported row and win over the file's category; rows no rule matches keep the file's category.
Imported history-only accounts are excluded from net worth automatically, so they feed the spending reports without
distorting balances.

## Budget

A monthly budget by **category group** (the top-level expense categories). For the month you pick, each group shows:

- **Last 12 months**: a sparkline of the group's spending in the 12 complete months before (hover a bar for the figure).
- **Typical** and **Forecast**: the typical month is the 12-month average with the highest and lowest months left
  out, so one annual bill or a holiday does not set the baseline. The forecast starts there and moves toward the trend
  line only as far as the trend is consistent (a steady rise or fall moves it up to halfway; noisy months barely move
  it). Hover the forecast for its likely range (about eight months in ten fall inside it).
- **Trend**: how much the group's spending has been rising or falling per month; hover for how reliable that is.
- **Target / month**: type an amount and press Enter. A target applies from the month shown onward, so changing it
  never rewrites how earlier months compare with the target that applied to them; clear it to remove it.
  **Use suggested targets** gives every group without a target its forecast rounded up; **Reset all...** replaces every
  target with the suggestion.
- **Spent**, **Projected** (for the current month: spent so far plus the forecast for the days left), a **Used** bar,
  what is **Left**, and a **Status**: on track, at risk (under target now but projected over), or over.

Spending is measured exactly as the Spending report measures it (spending account types only, transfers and income
excluded). Uncategorized spending appears as its own line; categorize it to budget it. Next month is in the list for
planning ahead.

## Investments

The piggy-bank page (new in Hoard 5) shows what your brokerage, retirement, HSA and 529 accounts hold and how they are
doing. Holdings come from three places:

- **Plaid**: brokerages and retirement plans linked through Plaid share their holdings, securities and up to 24 months
  of investment activity (buys, sells, dividends, contributions, fees) on every sync. Institutions linked before
  Hoard 5 shared transactions only; *Settings › Investments* has an **Add investment data** button for each one, which
  opens Plaid Link in your browser so you can allow it once.
- **Manual accounts**: **Manual account** adds an account Plaid cannot reach (some 401(k) plans, an HSA, a pension) and
  lets you type its holdings: ticker, name, shares, and optionally price, value and cost basis. Leave the price empty to
  use the latest downloaded price; for cash, enter the value only. **Edit holdings** changes them later. The account's
  balance becomes the total and follows the prices.
- **File import**: **Import file** reads a positions or activity CSV exported from Fidelity, Schwab, Vanguard, Empower
  and most other brokerages. Activity files add history older than Plaid's 24 months (rows already in Hoard are
  skipped); a positions file replaces an account's holdings.

When an institution's investment data does not arrive, the sync's status line says why, beginning with *Investments:*.
The accounts, balances and other transactions are still saved. Hoard retries a failing Plaid request twice and then
tries again at every sync, so a temporary problem clears up on its own. Investment data is often slow to arrive in the
first hours after you allow it. If Plaid itself keeps failing (for example `INTERNAL_SERVER_ERROR` on
`investments/holdings/get`), the message ends with Plaid's request id. Look it up in the Plaid Dashboard's activity log
or quote it in a Plaid support ticket. Until it is fixed, a positions file from the brokerage (**Import file**) gives
you the holdings. A brokerage-only login whose regular transaction download fails still syncs its accounts and
balances, and if the holdings download but the activity does not, the holdings are kept.

**Refresh prices** downloads daily closing prices for the tickers you hold from Yahoo Finance's free chart service
(no account or key; only the ticker symbols are sent). Prices also refresh automatically after each full sync. They
value manual holdings, rebuild past portfolio values, and draw the S&P 500 comparison. Turn them off in *Settings ›
Investments* and Hoard uses only the prices your institutions report.

The dashboard has seven tabs:

- **Overview**: portfolio value, unrealized gain, growth over the range (separate from what you contributed), the
  annualized return, the stock share and the last year's income; the value over time against net contributions; and
  the allocation by asset class, account, tax treatment and top holdings. A concentration warning appears when one
  stock or fund is a large share of the portfolio.
- **Holdings**: every position with shares, price, value, weight, cost basis, gain and expense ratio. Click a row to
  set its asset class (Hoard guesses it from the fund's name) or its expense ratio.
- **Performance**: growth of 100 against the S&P 500 (time-weighted, so contributions do not move it), and each
  account's start and end value, contributions, income, fees, growth, return and annualized (money-weighted) return.
  Realized gains by year use average cost and may differ from your brokerage's tax lots.
- **Income & fees**: dividends, interest and capital-gain distributions by month and by security, trading and account
  fees, and the estimated yearly cost of your funds' expense ratios (which never appear as transactions).
- **Allocation & targets**: your current mix against a target allocation you set (or take from an Investment
  advisor plan), what to buy or trim in dollars to get back on target, an alert when a class drifts more than the
  threshold, allocation by owner and sector, and each account's tax treatment (taxable, tax-deferred, Roth), which you
  can correct.
- **Retirement**: a Monte Carlo projection (2,000 simulated markets, in today's dollars) from your age, retirement age,
  monthly contribution, yearly spending in retirement and stock share: the chance the money lasts, the range of
  balances by age and the first-year withdrawal rate. It is a planning aid, not a promise.
- **Plans**: plans written by the Investment advisor, with **Use these targets** and **Delete**.

### Investment advisor

**Investment advisor** is a three-step wizard. Tell it your goals and ages, answer five risk questions, and choose
preferences: whether to suggest specific funds, to prefer funds you already hold, low-cost index funds, ESG options,
and (optionally) the fund list from your workplace plan. Claude then reviews your actual holdings, cash, debt and
retirement outlook and writes a plan: a summary, your profile, where you are now, a recommended allocation with
reasons, numbered steps in dollars (often just where to direct new contributions), fund choices with tickers and
expense ratios, asset location by account type, and a review schedule. **Use these targets** saves its allocation;
follow-up questions continue the conversation; **Save as...** writes it to a file. Plans are kept under the Plans tab.

It uses the AI Advisor's settings and API key, so it is off until the advisor is turned on. Hoard's advisor is not a
licensed financial adviser: it names broad, low-cost funds when you ask and works with what your plan offers, but it
does not pick individual stocks or time the market unless you ask, and it says so.

## Reports

Seven interactive dashboards (Net worth, Cash flow, Spending, Budget vs. actual, Balances, College savings,
Subscriptions) plus the **Possible duplicates** and **Weekly spending** tabs. The dashboards are drawn with ECharts
inside the app; nothing is fetched from the internet. They reload after a sync, an import or a budget change (or
press **Refresh**, or F5 while a dashboard has focus) and follow the light/dark theme. Every dashboard opens with a row
of headline tiles; hover any chart for its figures, and click a legend entry to hide or show that series.

### Net worth

Tiles for net worth, the change over the range, assets, liabilities and the last 30 days. The main chart stacks every
account type (assets above zero, liabilities below) with net worth as a line; turn off **By account type** for plain
assets, liabilities and net worth. Drag or scroll to zoom, or use the slider beneath; **Reset zoom** returns to the
whole range. **Click an allocation slice** to show only that type, and **click a month-end bar** to zoom to that month.
The treemap shows where the assets are held; click a type to see its accounts. Hoard records each account's balance
every day it syncs; **Estimated history** fills the days in between by walking the balance backwards through the
transactions. With it off only observed days are shown.

### Cash flow

Average monthly income, expenses and savings rate (complete months only), income against expenses with the net per
month, a savings-rate gauge, a flow diagram from income into spending groups and savings, and cumulative savings.
**Click a month** (or double-click a row) to open that month on the Spending dashboard. Only accounts whose type is
ticked for *Spending reports* count.

### Spending

An explorer for any range (this month to three years). Every chart filters all the others: click a **month**, a
**group or category** in the sunburst, a **merchant**, an **account**, a **day of the week** or a **day** in the
calendar. The filters show as chips above the tiles; click ✕ on one, or **Clear all**. The tiles compare the
selection with the same months a year earlier (when the filter allows a fair comparison). The transaction list
follows the filters; double-click a transaction, or use **Open in Transactions**, to open the matching transactions
on the Transactions page (by category and dates).

### Budget vs. actual

For a month (use ‹ › to move): tiles for the total target, spending so far, the projected month end, groups over
target and spending without a target. Each group's bar shows spending against its target (the grey bar) coloured by
status, with a white mark at the projected month end. The rings show how much of the target is used against how much
of the month has gone. **Click a group** for its last 12 months against target; the heatmap shows the share of target
used per group and month (click a cell to open that month). Double-click a row for its transactions.

### Balances

Current balances by owner (**Everyone** or one person): a treemap of assets by type and account, the balance of each
account type (click one to filter the list), assets by institution, and every account with its share of assets.
Excluded accounts are listed but never totalled; **Show excluded accounts** hides them.

### College savings

For an account type (College Savings by default), the balance per owner and its projected value when that person
turns 18, compounded monthly. Drag the **Annual growth** slider to try other rates. The growth chart shows the total
with growth (solid) against what was put in (dashed). The monthly contribution comes from, in order: the
**Planned / mo** figure you type per account in the table, the page's **Monthly contribution**, or the account's
average deposits over the last twelve months; the table says which it used.

### Subscriptions

Recurring charges found in the last three years: the same vendor charging the same (or a similar) amount every
month, quarter or year. A price rise stays one subscription at its new price; a skipped month does not break a run.
Tiles total the active subscriptions per year and per month. The bar chart ranks vendors by annual cost and the
timeline plots every charge (bigger dots for bigger charges), both coloured by cadence. **Click a vendor** to list its
charges. **Active only** hides subscriptions whose charges have stopped. Rent, utilities and insurance recur just as
regularly, so they appear too; the category tells them apart.

## AI Advisor

Ask Claude about your finances: a full check-up, where to cut spending, how the budget is going, which subscriptions
to drop, how to grow your net worth, whether your emergency fund is big enough, or anything else. Claude reads your
figures through Hoard's own tools (balances, cash flow, spending by category, trends, budget, net-worth history and,
if you allow it, merchants, subscriptions and individual transactions) and answers with specific recommendations and
their dollar impact. Since Hoard 5 it can also read your investment portfolio, holdings and activity and run the
retirement projection, and it may name specific low-cost funds when that helps. While it works, the page lists what it is looking at; follow-up questions keep the context.
**Save...** writes the conversation to a Markdown file.

**This and Categorize with AI are the only features that send data off your PC.** It is off until you turn it on under *Settings* on the
page: read what is shared, choose whether to allow transaction detail and how deeply Claude should think, paste an
Anthropic API key (console.anthropic.com), and confirm. The key is stored encrypted like your bank keys; the
questions and the figures Claude looks up go to Anthropic's API, billed to your Anthropic account (each answer shows
an estimate, typically cents). Account numbers and bank logins are never sent. **Turn off and delete key** removes
it. The answers are general information about your own numbers, not regulated financial advice.

## Settings

- **Appearance** — theme (follow Windows, light, dark), accent colour (Hoard blue by default, Windows accent, or a dashboard colour), and window backdrop for the light theme (Mica and Acrylic need
  Windows 11).
- **Sync** — how often the background service refreshes (minimum 15 minutes, default 240), how many days of
  history a new institution's first sync requests, and whether pending transactions are downloaded (off by default).
- **Investments** — for each Plaid institution, whether investment data is downloaded, with **Add investment data**
  (asks your permission in Plaid Link), **Try again** and **Turn off**; the price-history download; the allocation
  drift alert threshold; and whether the weekly email includes an investments section.
- **Database** — the MySQL connection Hoard uses. Change it to point at another server or database, **Test
  connection**, **Save**, and restart. The password is stored protected by Windows DPAPI.
- **Create demo database…** — builds a separate `HoardDemo` database on the same server with a sample household
  (four people, eight institutions, fifteen accounts, two years of categorized transactions, balance history, a
  home, and investment portfolios with holdings, prices and activity) so you can explore or demonstrate Hoard without your own data. It needs a MySQL administrator login once;
  when installed from the MSI, `HoardSetup.exe show-admin-password` prints it from an elevated prompt. Switch
  between databases on this page.
- **About** — the running version and the shortcuts.

## The background service

The **Hoard** Windows service syncs every institution on the interval set in Settings, so balances and
transactions stay current even when the desktop app is closed. It writes to the Windows Application event log under
the source *Hoard*. New transactions it downloads are categorized by your rules automatically; it never changes a
category you set by hand, and it only *flags* possible duplicate accounts — merging is always your decision.

## Security in brief

Your bank passwords live at SimpleFIN Bridge, never in Hoard. The access key SimpleFIN gives Hoard, and the RentCast
key, are encrypted in the database with AES-256-GCM under a data key that is itself protected by Windows DPAPI.
Transactions are protected by MySQL's own access control (the `hoard` user and password the installer generated).
Installing from the MSI uses the DPAPI *machine* scope so the service can run without your Windows password; the
trade-off is that any program on this PC that gets administrator rights could decrypt Hoard's keys. A source build
that you set up by hand uses the *user* scope instead, tied to your Windows account.
