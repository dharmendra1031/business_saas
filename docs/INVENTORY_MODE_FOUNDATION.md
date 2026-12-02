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

## INV-02 — staged API contracts

Owner billing settings now expose the persisted default and use the existing revision/audit transaction for updates. Product options and details expose their stored mode. Manual and global catalogue creation inherit the business default; bulk adoption reads it once per transaction, and existing linked products retain their mode. Legacy clients may omit the new fields. Only StockManaged is released; explicit Untracked requests fail closed, unknown modes fail validation, and product policy overrides require Owner authorization. Mode transitions remain blocked until stock, purchasing, transfers and historical return safeguards are implemented. No new customer-facing controls are enabled yet.

## INV-03 — isolated cash checkout acceptance

Cash sale lines copy the server-owned product inventory mode into the posted snapshot. Stock posting applies only to StockManaged lines inside the same serializable financial transaction. Untracked lines may be exercised only on isolated Development or RetailAcceptance hosts using RetailInventory:UntrackedCheckoutTestEnabled=true and directly seeded test data. Other hosts reject that setting at startup. The public configuration gate remains closed. Cost-dependent pricing fails closed until a verified untracked cost source exists. Credit, held bills, return and exchange workflows involving untracked lines remain blocked; historical tracked workflows and receipt replay are unchanged. Catalogue responses expose the mode without fabricating available quantities. No new UI or production activation in this batch.

## INV-05 — configured cost and pricing integration

Untracked products may have a nullable owner-configured cost per base unit, distinct from stock valuation. The posted line preserves that cost privately. Missing cost is never assumed zero; a genuinely configured zero is allowed. Gross-profit discount and below-cost protection use the existing pricing engine and alternate-unit conversion, while stock-managed lines continue to use branch stock valuation. Product APIs accept optional cost and an explicit clear flag, with Owner authorization; cashier catalogue/receipt responses never include the raw cost. Untracked configuration/checkout release restrictions remain in place; no historical cost is invented. This batch does not add a UI control or activate untracked products.

## INV-06 — isolated reversals, credit and held bills

The existing test-only checkout switch now permits credit, draft and reversal acceptance. Return estimates expose whether the historical sale line can restock. Explicit restock of an Untracked line is rejected, not silently rewritten; financial refunds and credit adjustments without restocking use the existing transactional path. Exchange replacement availability and stock deduction apply only to StockManaged replacement lines. Tracked returns still allocate original ledger cost. Held bills reuse the common pricing and product validation, remain drafts, and return current catalogue data on resume. Product mode transitions remain blocked. Existing idempotency checks and tenant permissions are retained. Public activation and UI remain disabled; SQL Server and browser acceptance are still required.

## INV-07A — stock operation safeguards

Stock lists (including opening selection and low stock alerts) contain only StockManaged products. Single/bulk opening stock rejects untracked products atomically. Purchase order, receiving, adjustment and transfer creation/posting validate stock policy; shared StockPosting also refuses non-stock product movements, covering purchase returns and other callers. Historical movement reads are not filtered. Public activation and mode transitions remain blocked; the common stock guard assumes this invariant and must be reviewed before permitting transitions of products with historical or pending stock documents. These protections do not replace full mixed inventory SQL and browser acceptance.

## INV-07B — conservative mode transition

Only the existing isolated checkout acceptance switch permits product mode changes. The existing Owner-only product write transaction requires the expected original mode and a 10–200 character change reason, then records an audit event atomically. Any balance (even zero), stock movement, adjustment, purchase order line, transfer line, posted invoice line or related non-cancelled held bill blocks transition. Unreadable held history fails closed. Returning to StockManaged clears configured non-stock cost; converting to Untracked requires removing reorder level. This deliberately does not migrate used products or permit a zero-balance history exception. Production activation remains blocked; stale unsaved POS cart validation and final SQL/browser acceptance are still required.

## INV-07C1 — mode-aware checkout and stale basket protection

POS catalogue and basket identify non-stock products without inventing available quantity. Stock limits apply to tracked lines, while normal quantity/unit/money limits apply to both. Checkout, pricing quotes, held bills and replacement requests validate the expected inventory mode against the server product; omitted expectations mean StockManaged for legacy clients. Replay comparison includes the normalized historical mode. Held-bill recovery compares the stored expectation to current catalogue data. Non-stock catalogue visibility remains restricted to the isolated test switch. Owner settings and product write controls, exchange/return UI and real browser acceptance remain separate release prerequisites.

## INV-07C2 — isolated inventory settings and product UI

The existing isolated acceptance switch now allows default selection and product creation/adoption under either inventory mode. Settings and product options advertise the capability; normal hosts still reject non-stock activation. The Owner can override the default, configure nullable base-unit cost and request a guarded transition using the original mode and reason. Managers inherit the default and cannot change cost or policy. Embedded purchase creation requires a stock-managed product. Non-stock reorder levels are rejected and location stock values are not fabricated. Existing product cost visibility is limited to authorized master readers. Full multilingual UI and mixed inventory browser/SQL acceptance remain pending.

## INV-07C3 — inventory-aware return and exchange UI

Historical receipt lines and return estimates determine whether stock disposition is available. Non-stock returns and credit adjustments send restock=false, without requiring a physical condition. Exchange replacements send the expected inventory mode through preview and posting, including recovery storage; catalogue display distinguishes non-stock items from zero stock. Existing tracked disposition selectors and settlement confirmation remain unchanged. New labels have English, Hindi and Arabic translations. Regression assertions cover rejected non-stock restock and stale replacement mode. Full isolated mixed-inventory SQL/browser acceptance remains a release prerequisite.

## INV-07D1 — real SQL Server acceptance coverage

The SQL Server suite now includes a 100-line mixed invoice (50 tracked and 50 non-stock), with opening stock, cash register, cross-tenant rejection, oversized basket, atomic insufficient-stock rollback, receipt replay, concurrent sale competition, mixed refund and duplicate refund reconciliation. Products are isolated test fixtures, not production data. Assertions verify cash totals, stock balances/valuation and zero non-stock ledger entries. The mocked browser exchange assertion now explicitly expects the new inventory-mode request field. These tests must pass on CI before acceptance; they do not replace the remaining real mixed-inventory browser, localization and Windows printing checks.

## INV-07D2 — real mixed inventory browser acceptance

The CI browser workflow retains its existing Production-mode suite and persistent encrypted-session restart check, then starts an explicitly isolated RetailAcceptance host using the existing non-stock test switch. A dedicated local-only browser script uses the SQL mixed-inventory fixture and verifies inherited non-stock product creation through the real UI, standalone and mixed cash checkout, mixed refund dispositions, actual stock and cash-register reconciliation, and absence of non-stock inventory rows. No API interception is used. This is test coverage, not a production release. Full exchange, credit/held, multilingual and Windows RDLC mixed-mode acceptance remain required.

## INV-07D3 — acceptance corrections

The INV-07D1 commit used an earlier base tree and inadvertently reverted five INV-07C3 files. Restore their exact reviewed versions (receipt UI, regression tests and three locale packs) without undoing subsequent SQL or browser coverage. The SQL mixed-inventory fixture now confirms its dedicated test owner's email through Identity, because the subsequent RetailAcceptance HTTPS host requires confirmed email. No application login policy, production activation setting or test assertion is relaxed. The SQL Server run on 133f473 passed 11/11 tests; full corrected browser acceptance remains pending.

## INV-07D5 — single-branch browser acceptance correction

The corrected 3eae545 run passed SQL Server 11/11, Auth Browser QA, the existing production-mode browser scenarios and encrypted session restart. The mixed browser fixture passed authentication and product creation but timed out on the branch picker: a single-location tenant intentionally renders the branch name rather than a dropdown. The test now verifies automatic selection for one location, retains the existing multi-location selection path and asserts both outgoing and posted checkout location IDs. Runtime POS behavior is unchanged. The full mixed browser result remains pending.

## INV-07D6 — mixed checkout baseline and held-bill browser coverage

Build 46836478004 on 91dada1 passed all four jobs, including 11/11 SQL tests, the real mixed inventory browser and backup/restore rehearsal. Add held-bill creation, both inventory-mode expectations, resume and reload recovery to the existing mixed checkout browser scenario. Assert no cash or stock posting before checkout and preserve the existing posted invoice and refund assertions. The added hold/resume coverage requires a new successful CI run. No runtime logic or production gate is changed.

## INV-07D7 — inventory language pack completion

Move the inventory settings, product mode and configured-cost controls, mode-change guidance, and non-stock POS labels into the existing English, Hindi and Arabic localization packs. Keep the same English wording for controls and the existing inventory modes and API contract. Validate matching translation keys across packs. Real multilingual browser and RTL acceptance still required; the Hold Bill browser CI is independently pending.

## INV-07D8 — real multilingual inventory settings acceptance

Extend the isolated mixed browser scenario to switch the actual Owner language selector between English, Hindi and Arabic. Verify translated inventory default labels, selected persisted non-stock mode, document direction, no horizontal overflow at 360/768/1366 pixels, and screenshots. Restore English and verify settings were not changed by localization. This adds coverage, not a runtime feature. Product Master, POS and reversal screens still need dedicated multilingual acceptance; CI must validate the new assertions.

## Consolidated financial acceptance

The hold/resume baseline on 79ede4e passed all four CI jobs. Extend the existing real mixed browser scenario with non-stock original to mixed replacement exchange, credit sale of 30, partial credit return of 20 (both modes), and collection of the remaining 10. Assert posted mode snapshots, return disposition, credit outstanding, branch, cash-register balance and tracked quantity at each stage. No mocks, runtime changes, or release flag changes. New tests require successful CI before marking financial browser acceptance complete.

## Consolidated financial and RDLC acceptance follow-up

Build 46838776302 recorded successful mixed held bill, exchange, credit checkout, partial credit return and collection. The subsequent localization test failed because two Language selectors are present (banner and settings tab panel). Scope the existing test to the settings panel; no UI is removed. Add dedicated two-line and 100-line mixed-mode Windows RDLC cases on A4 and Thermal80 with PDF text, geometry, total and line-count assertions. Existing all-stock sample cases remain; concurrent 1/10/25 receipt fixtures now exercise both modes. New CI must pass before mixed printing acceptance; no physical printer verification is claimed.
