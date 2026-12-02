# Inventory mode foundation — INV-01

Scope: additive database foundation for stock-managed and untracked billing. This batch does not enable untracked billing, change any endpoint contract or release other business types.

- Business default: StockManaged. Existing and new products continue to use StockManaged until the complete policy integration is released.
- Product mode: persisted independently of business default. Changing the business default must never rewrite existing products.
- Sale line mode: historical snapshot, backfilled as StockManaged because the previous checkout always posted stock. Never derive historical returns from today's product settings.
- Only StockManaged and Untracked are valid stored values. Recipe/BOM is deferred.
- No public write API or UI enables Untracked in this batch. Do not modify these columns manually.
- Before activation: owner authorization, stale-policy protection, adoption/import defaults, cost source and discount enforcement, atomic mixed checkout, held bill recovery, return/exchange handling, stock operation restrictions and SQL/browser regression.
- Keep one POS, one stock ledger and the existing receipt renderer. Never fabricate stock balances or costs.
- Existing balances, documents and financial history are untouched. Back up before an approved deployment; migration downgrade is deliberately blocked.
