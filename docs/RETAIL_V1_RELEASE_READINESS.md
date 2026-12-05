# General Retail V1 — release readiness checkpoint

**Decision: NO-GO for live merchants.** Source reviewed at `f2ebc02003437f63b14a91d22c193ff3edc2ec4f` on 2026-11-28. This is a separate audit, not a change to the approved SRS.

## Evidence

- [Build 46153163281](https://github.com/dharmendra1031/business_saas/actions/runs/46153163281): frontend, backend, SQL Server and Windows renderer jobs passed.
- [Browser QA 46152976539](https://github.com/dharmendra1031/business_saas/actions/runs/46152976539): passed on the preceding frontend commit `f20a9bf`. Browser mocks are not a live multi-user SQL acceptance run.
- Existing production defaults deliberately disable live payment and do not expose the development-only POS, cash-register and global catalogue routes. Do not set a live environment to Development as a workaround.
- No merchant deployment, live payment, real backup restore, hardware acceptance, or full bilingual/responsive audit is certified by these runs.

## 29 November 2026 — current acceptance update

Baseline: [`1479a1c`](https://github.com/dharmendra1031/business_saas/commit/1479a1c0d59a5b34898fada4c82b234751985c84). [Financial Build](https://github.com/dharmendra1031/business_saas/actions/runs/46167509697) and [Auth QA](https://github.com/dharmendra1031/business_saas/actions/runs/46167509823) passed on `ae3e57b`; [backup/restore CI](https://github.com/dharmendra1031/business_saas/actions/runs/46166804525) passed on `7f3bdb2`. [Latest failing run](https://github.com/dharmendra1031/business_saas/actions/runs/46168069604) passed frontend/backend/Windows RDLC jobs and logged real HTTPS browser transfer, cashier billing/shortage closing, purchase receiving and unpaid-credit return/collection before the Manager assertion failed. The `ACC2` fixture omitted `IsPrimary=false` although the entity defaults to true. [`a35d6d8`](https://github.com/dharmendra1031/business_saas/commit/a35d6d89c57add962c6e275a32a053809f4e50a6) corrects the fixture and adds SQL role/location assertions without changing authorization or browser expectations; [new Build CI](https://github.com/dharmendra1031/business_saas/actions/runs/46235371896) is not yet certified green in this checkpoint. Arbitrary staff-to-location assignment remains pending.

Earlier CI backup/restore evidence is for an isolated SQL database, not independent production/off-host restoration. Subsequent Manager purchase, master creation, refund and exchange browser scenarios are not certified by the failed run. The new test-only fix does not change production routes. **NO-GO remains**; no live merchant deployment or physical hardware acceptance has been demonstrated.

## 29 November 2026 — green integrated baseline

[Build 46239511152](https://github.com/dharmendra1031/business_saas/actions/runs/46239511152) passed all four jobs on `bcaaee6` including 10/10 SQL integration tests and the complete existing real HTTPS browser scenario: transfer, cashier/register, purchase/receiving, unpaid-credit return/collection, Manager role/location restrictions, supplier and product master creation/duplicate rejection, cash partial refund, linked exchange and register settlement, non-member access rejection. [Auth Browser QA 46239511149](https://github.com/dharmendra1031/business_saas/actions/runs/46239511149) passed on the same commit, including English/Hindi/Arabic login switching, browser preference persistence and document direction. This supersedes the earlier failed-run status, not the remaining release blockers. Full Retail translations, server-owned preferences/pack publishing, RTL and multilingual RDLC output remain incomplete.

## 29 November 2026 — supplier financial acceptance

[Build 46243777439](https://github.com/dharmendra1031/business_saas/actions/runs/46243777439) passed all four jobs on `3b26c5f`, including 10/10 SQL integration tests and the extended real HTTPS browser scenario. Purchase return reduced stock without rewriting the posted receipt or supplier balance; the separate supplier invoice INR 8, linked credit INR 2 and recorded external payment INR 6 reconciled to zero outstanding. Supplier ledger totals, unchanged POS drawer, and non-member rejection of known return/account/ledger paths passed. The previous cash refund/exchange and other integrated scenarios also passed. This is an isolated per-receipt financial workflow, not a real bank payment, supplier reversal, multi-receipt invoice or multi-invoice settlement. Production route gates, staging and remaining financial policies are not certified. No item is promoted to Complete solely from this scenario.

Release decision remains NO-GO.

## Release blockers and required evidence

| Priority | Blocker | Acceptance before release |
| --- | --- | --- |
| P0 | Production route and capability policy | Explicitly approved release configuration, non-development staging startup and fail-closed role/module/subscription tests. No Development bypass. |
| P0 | Financial closure and concurrent posting | Prove register closing versus sale/return/collection race on SQL Server; recover stale totals and uncertain responses; reconcile open shifts and closed snapshots. |
| P0 | Credit returns and supplier accounts | Approve or explicitly exclude paid-credit refunds, credit exchanges, supplier reversals, invoices spanning multiple receipts and multi-invoice settlement. Never silently create negative liabilities or cash refunds. |
| P0 | Real payment and identity | Test Razorpay in isolated staging, payment/renewal/webhook/refund reconciliation; verified owner onboarding, protected secrets and durable encrypted Data Protection keys. No live payment keys in Git. |
| P0 | Database and recovery | Rehearse reviewed migrations on a restored staging database, verify tenant counts and stock/financial balances, test off-host backup restoration and rollback. |
| P1 | Business-wide daily report | Define business-date and currency boundaries, distinguish shift snapshots from daily transactions and test consolidated totals, without double-counting opening float. |
| P1 | User acceptance | Real integrated browser/API/SQL workflows for owner, manager and cashier; English/Hindi/Arabic, RTL and phone/tablet/desktop; scanner and printer acceptance without changing RDLC. |
| P1 | Operational reliability | Staging preflight, representative POS/database performance, monitoring/alerting, support and recovery runbook with actual evidence. |
| P1 | Catalogue identity | Manual ambiguous product review, pack-size distinction, private/linked barcode alias conflict acceptance. |

Use [Production database safety](PRODUCTION_DATABASE_SAFETY.md) for operational procedures. Keep test evidence linked to exact commits, and verify any newly added code separately. This checkpoint does not imply that all source files or all requirements have been audited.

Do not change main, approved SRS or RDLC templates for this checkpoint.


## 29 November 2026 — held bill acceptance

[Build 46246442083](https://github.com/dharmendra1031/business_saas/actions/runs/46246442083) and [Auth Browser QA 46246442199](https://github.com/dharmendra1031/business_saas/actions/runs/46246442199) passed on `c97ac28`. The real HTTPS POS hold/resume scenario preserved stock/register, restored the basket and completed the existing cash sale/refund/exchange scenario. The separate SQL-backed API lifecycle passed cancellation, replay and location/tenant isolation. BS-109 and POS-12 are Partial; new browser cancellation/reload regression coverage is not yet verified. No production deployment or cross-device recovery is certified. Held bills are not reservations or payment requests. Payment choice/due date must be selected again. Release remains NO-GO.


## 29 November 2026 — held bill hardening verification and daily report scope

[Build 46247297494](https://github.com/dharmendra1031/business_saas/actions/runs/46247297494) and [Auth Browser QA 46247297472](https://github.com/dharmendra1031/business_saas/actions/runs/46247297472) passed on `3eac554`, including real held bill reload, cancellation and list reopening. Cross-device recovery remains outside verified scope. The following report batch extends the existing owner-only daily cash report with an explicit all-location selection and currency-separated totals; new acceptance remains pending. Cash report excludes credit sales, credit collections, opening floats and other register adjustments. It is not a profit-and-loss or consolidated cash-flow statement. No costing policy is inferred. Release remains NO-GO.


## 29 November 2026 — consolidated daily cash report verification

[Build 46247837107](https://github.com/dharmendra1031/business_saas/actions/runs/46247837107) and [Auth Browser QA 46247837058](https://github.com/dharmendra1031/business_saas/actions/runs/46247837058) passed on `4ec145d`, including 10/10 SQL integration tests and actual browser all-location cash report equality to branch totals by currency. This batch extends the same daily report with opt-in cash + credit scope, separates unpaid credit returns from cash refunds and treats collections as cash receipts rather than additional sales. Current batch acceptance remains pending. Register opening balances, supplier payments and other drawer movements remain excluded; not a cash-flow or P&L report. NO-GO remains.

## 2 December — customer-to-first-sale lifecycle audit

Baseline a95b7d0 is green in Build 46848575118. Source shows the platform can create an approved Owner account and provision a Retail business, but tenant billing/receipt configuration remains Owner-only. FOOD-01 Samosa & Snacks Shop belongs to unsupported RESTAURANT; provisioning intentionally rejects it. The non-stock switch is isolated-test-only, and recipe consumption is not released. Added SQL API lifecycle coverage for admin-created customers, Kirana provisioning, owner login/settings, product/supplier/PO/receiving, first sale and closing; assert the real Food provisioning rejection and independently test a clearly labeled Retail non-stock control with ingredient purchase, no automatic ingredient depletion, zero non-stock ledger and cash closing. These are test-only changes, not a Food release or full browser acceptance. New CI pending.

### Lifecycle acceptance correction and permission decision

Build 46854355054 passed backend, frontend and Windows RDLC; SQL Server passed 11 of 12 tests. The new lifecycle stopped at supplier creation because its fixture omitted the required phone or email. Supply a synthetic email without changing supplier validation. Owner-only operational settings are the approved policy; platform configuration permissions must not be expanded. Food and non-stock release boundaries remain unchanged. Rerun required.

### Verified baseline and shop-specific browser coverage

Build 46855366041 passed all four jobs on 43c09e7 (SQL 12/12, existing real HTTPS browser and separate checksum restore). Owner-only settings remain approved. The next browser script uses the two actual admin-provisioned SQL fixture accounts and adds real Owner UI settings save, new product, inline supplier creation, purchase, receiving, sale, cash closing and tenant isolation. It runs only after the existing mixed-inventory suite on isolated RetailAcceptance. This is not a fresh platform browser provisioning test, a Food release, physical printing or a production activation. The Food parent has additional Retail-only checks in provisioning, master access, POS and settings; do not bypass them. New CI pending.

## 2 December 2026 — FOOD-01 advanced acceptance and deployment decision

Verified implementation baseline: [92ec5a1](https://github.com/dharmendra1031/business_saas/commit/92ec5a1714d4d9eddf4271ef57a9884ba8a96556).
[Build 46872100355](https://github.com/dharmendra1031/business_saas/actions/runs/46872100355) passed all four jobs: backend 101/101 (including OS-conditional tests), SQL Server 12/12, Windows RDLC 33/33 across the renderer steps, and frontend build/tests. [Auth Browser QA 46868184500](https://github.com/dharmendra1031/business_saas/actions/runs/46868184500) passed on the preceding activation baseline 1ea3188; the advanced batch changed only tests and their workflow, not runtime application code.

The real HTTPS Production-mode isolated SQL browser run passed both Kirana and admin-provisioned RESTAURANT/FOOD-01 owner lifecycles. The dedicated FOOD-01 advanced suite passed mixed checkout, hold/resume/reload, refund, exchange, credit sale/return/collection, English/Hindi/Arabic settings and responsive widths, stock/cash reconciliation and shift closing. The asserted closing cash was INR 130, tracked quantity four, unpaid outstanding zero, and the separately purchased raw material quantity remained ten. Non-stock goods do not create inventory movements; recipe-based consumption is outside scope. A4 and Thermal80 posted FOOD-01 cash invoice endpoint tests passed on Windows using SQLite fixtures; Linux SQL browser verifies safe 503 renderer unavailability for authorized invoice routes, not real printing. Isolated full checksum backup, separate restore, CHECKDB and exact table comparison passed. Production-mode authenticated restart with persisted encrypted keys passed.

FOOD-01 alone is eligible under Food & Restaurant with the Retail and Untracked release settings and explicit platform approval; FOOD-02 through FOOD-06 and missing subtype are rejected by the provisioning acceptance. No migration is needed for activation beyond applying the existing reviewed migration history, including the prior FOOD-01 rename migration.

**Decision: CI acceptance for the defined Retail/FOOD-01 transaction scope is PASS; live merchant deployment remains NO-GO until operator evidence is recorded.** Do not treat this update as a certification of every historical blocker in this document, live payment, actual hardware, full application localization or production load. See [Production database safety](PRODUCTION_DATABASE_SAFETY.md) for the exact release switches and deployment checklist. Preserve feature freeze and keep main unchanged.
