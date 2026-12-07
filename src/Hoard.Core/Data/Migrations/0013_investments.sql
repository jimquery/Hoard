-- Hoard migration 0013: investment data (v5).
--
-- securities             one row per instrument. Plaid securities are keyed by Plaid's security_id; manual and imported
--                        ones by ticker (or name when there is no ticker). asset_class_override and expense_ratio are the
--                        user's; sync never touches them.
-- holdings               the current position of each security in each account (Plaid's /investments/holdings/get, a
--                        manual entry or the latest CSV import). Replaced wholesale by each sync of that account.
-- holding_snapshots      the positions as they were on a day, written by every sync. Earlier days are estimated at report
--                        time from the transactions; nothing estimated is stored.
-- investment_transactions buys, sells, dividends, contributions, fees... in Plaid's conventions: amount > 0 is cash
--                        leaving the account (a buy, a fee), quantity > 0 is shares added.
-- security_prices        daily closing prices from the price-history service (tickers only ever leave the PC).
-- investment_targets     the household's target allocation by asset class (percent of the portfolio).
-- investment_plans       plans written by the Investment advisor wizard: the answers, the plan text, its targets.
-- Provider ids are case-sensitive (Plaid's differ only by case at times), so their columns compare in binary.
-- institutions.investments_status: 0 off, 1 on, 2 needs consent, 3 not available at this institution.
-- accounts.account_subtype: the provider's subtype (401k, roth, 529, brokerage…), which decides the tax treatment;
-- accounts.tax_treatment is the user's override (1 taxable, 2 tax-deferred, 3 Roth / tax-free).

ALTER TABLE institutions
    ADD COLUMN investments_status INT          NOT NULL DEFAULT 0,
    ADD COLUMN investments_error  VARCHAR(500) NULL,
    ADD COLUMN investments_synced_at_utc DATETIME(6) NULL;

ALTER TABLE accounts
    ADD COLUMN account_subtype VARCHAR(60) NULL,
    ADD COLUMN tax_treatment   INT         NULL,
    MODIFY external_id VARCHAR(200) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL;

-- The same fix for the existing provider-id columns: two ids that differ only by letter case were treated as one,
-- so a download could overwrite one transaction with another instead of storing both.
ALTER TABLE transactions
    MODIFY external_id VARCHAR(200) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NULL;

CREATE TABLE IF NOT EXISTS securities (
    id                    BIGINT        NOT NULL AUTO_INCREMENT,
    source_key            VARCHAR(220)  CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
    ticker                VARCHAR(40)   NULL,
    name                  VARCHAR(300)  NOT NULL,
    security_type         VARCHAR(40)   NULL,
    security_subtype      VARCHAR(60)   NULL,
    cusip                 VARCHAR(12)   NULL,
    isin                  VARCHAR(12)   NULL,
    sector                VARCHAR(120)  NULL,
    industry              VARCHAR(120)  NULL,
    is_cash_equivalent    TINYINT(1)    NOT NULL DEFAULT 0,
    close_price           DECIMAL(19,6) NULL,
    close_price_as_of     DATE          NULL,
    currency              VARCHAR(10)   NOT NULL DEFAULT 'USD',
    asset_class_override  INT           NULL,
    expense_ratio         DECIMAL(9,6)  NULL,
    price_lookup_failed_at_utc DATETIME(6) NULL,
    created_at_utc        DATETIME(6)   NOT NULL,
    updated_at_utc        DATETIME(6)   NOT NULL,
    PRIMARY KEY (id),
    UNIQUE KEY uq_securities_source_key (source_key),
    KEY ix_securities_ticker (ticker)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

CREATE TABLE IF NOT EXISTS holdings (
    account_id      BIGINT        NOT NULL,
    security_id     BIGINT        NOT NULL,
    quantity        DECIMAL(24,8) NOT NULL,
    price           DECIMAL(19,6) NULL,
    price_as_of     DATE          NULL,
    value           DECIMAL(19,4) NULL,
    cost_basis      DECIMAL(19,4) NULL,
    currency        VARCHAR(10)   NOT NULL DEFAULT 'USD',
    source          INT           NOT NULL DEFAULT 1,
    updated_at_utc  DATETIME(6)   NOT NULL,
    PRIMARY KEY (account_id, security_id),
    KEY ix_holdings_security (security_id),
    CONSTRAINT fk_holdings_account FOREIGN KEY (account_id) REFERENCES accounts (id) ON DELETE CASCADE,
    CONSTRAINT fk_holdings_security FOREIGN KEY (security_id) REFERENCES securities (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

CREATE TABLE IF NOT EXISTS holding_snapshots (
    account_id   BIGINT        NOT NULL,
    security_id  BIGINT        NOT NULL,
    as_of        DATE          NOT NULL,
    quantity     DECIMAL(24,8) NOT NULL,
    price        DECIMAL(19,6) NULL,
    value        DECIMAL(19,4) NULL,
    cost_basis   DECIMAL(19,4) NULL,
    PRIMARY KEY (account_id, security_id, as_of),
    KEY ix_holding_snapshots_asof (as_of),
    CONSTRAINT fk_holding_snapshots_account FOREIGN KEY (account_id) REFERENCES accounts (id) ON DELETE CASCADE,
    CONSTRAINT fk_holding_snapshots_security FOREIGN KEY (security_id) REFERENCES securities (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

CREATE TABLE IF NOT EXISTS investment_transactions (
    id              BIGINT        NOT NULL AUTO_INCREMENT,
    account_id      BIGINT        NOT NULL,
    external_id     VARCHAR(200)  CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NULL,
    security_id     BIGINT        NULL,
    trade_date      DATE          NOT NULL,
    type            VARCHAR(30)   NOT NULL,
    subtype         VARCHAR(60)   NULL,
    name            VARCHAR(500)  NOT NULL,
    quantity        DECIMAL(24,8) NOT NULL DEFAULT 0,
    price           DECIMAL(19,6) NULL,
    amount          DECIMAL(19,4) NOT NULL,
    fees            DECIMAL(19,4) NULL,
    currency        VARCHAR(10)   NOT NULL DEFAULT 'USD',
    source          INT           NOT NULL DEFAULT 1,
    fingerprint     CHAR(64)      NOT NULL,
    created_at_utc  DATETIME(6)   NOT NULL,
    updated_at_utc  DATETIME(6)   NOT NULL,
    PRIMARY KEY (id),
    UNIQUE KEY uq_investment_tx_account_external (account_id, external_id),
    KEY ix_investment_tx_account_fingerprint (account_id, fingerprint),
    KEY ix_investment_tx_date (trade_date),
    CONSTRAINT fk_investment_tx_account FOREIGN KEY (account_id) REFERENCES accounts (id) ON DELETE CASCADE,
    CONSTRAINT fk_investment_tx_security FOREIGN KEY (security_id) REFERENCES securities (id) ON DELETE SET NULL
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

CREATE TABLE IF NOT EXISTS security_prices (
    security_id  BIGINT        NOT NULL,
    as_of        DATE          NOT NULL,
    close        DECIMAL(19,6) NOT NULL,
    adj_close    DECIMAL(19,6) NULL,
    PRIMARY KEY (security_id, as_of),
    CONSTRAINT fk_security_prices_security FOREIGN KEY (security_id) REFERENCES securities (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

CREATE TABLE IF NOT EXISTS investment_targets (
    asset_class  INT           NOT NULL,
    target_pct   DECIMAL(7,3)  NOT NULL,
    PRIMARY KEY (asset_class)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

CREATE TABLE IF NOT EXISTS investment_plans (
    id              BIGINT       NOT NULL AUTO_INCREMENT,
    created_at_utc  DATETIME(6)  NOT NULL,
    title           VARCHAR(200) NOT NULL,
    answers_json    TEXT         NOT NULL,
    plan_markdown   MEDIUMTEXT   NOT NULL,
    targets_json    TEXT         NULL,
    PRIMARY KEY (id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;
