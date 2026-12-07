-- Hoard migration 0014: AI categorization and Plaid's categories (v5.1).
--
-- transactions.provider_category  the category the provider itself assigned, when it sends one: Plaid's
--                                 personal_finance_category ("FOOD_AND_DRINK_RESTAURANT"). Used as a free, local
--                                 fallback for transactions no rule matches. SimpleFIN sends none.
-- transactions.category_source    gains 4 = Provider (filled from provider_category) and 5 = AI (a one-off
--                                 category Claude suggested and the user accepted). Both behave like an imported
--                                 category: the post-sync pass leaves them alone, an explicit "Run rules" or a new
--                                 rule may replace them.
-- category_rules.origin           0 = the user (or a built-in rule), 1 = created from an accepted AI suggestion.

ALTER TABLE transactions
    ADD COLUMN provider_category VARCHAR(120) NULL;

ALTER TABLE category_rules
    ADD COLUMN origin TINYINT NOT NULL DEFAULT 0;
