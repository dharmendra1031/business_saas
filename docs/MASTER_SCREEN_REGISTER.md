# Business SaaS — MASTER SCREEN REGISTER & ONE-SCREEN-AT-A-TIME TRACKER

> **Canonical screen inventory v1.0 — 21 November 2026.**
> Target: `dharmendra1031/business_saas`, **`development` branch only**.
> This is a **planning, UX-acceptance and traceability register**. No entry marked **DONE**; source components, API handlers and passing CI alone do not prove real browser/production acceptance.
> This document is the single reference for **which screen belongs to which workspace, its purpose, its flow, current observed implementation and the required quality gate**. Keep screen IDs stable while development progresses.

## 25 November 2026 — Baseline audit refresh

Source baseline: [`fff47ff`](https://github.com/dharmendra1031/business_saas/commit/fff47ffa124c936ebd7b06ec084f302a1e2ace8a). Build and Auth Browser QA passed. This is a register reconciliation and targeted source review, not individual acceptance of every row. Existing statuses are carried forward where no new evidence was inspected. Complete requires frontend, backend, database, integration, security, responsive UX, code quality, measured performance and tests; no item is certified Complete in this pass. Pending means implementation or decision outstanding; Partial means existing code/docs or incomplete acceptance; Deferred means intentionally postponed. SMTP configuration and tax are deferred; physical silent printing remains pending. CI is shared baseline evidence, not proof for every row.

Counts: {"Partial":89,"Pending":42,"Deferred":14}.

## 29 November 2026 — targeted source / CI reconciliation

Baseline: [`1479a1c`](https://github.com/dharmendra1031/business_saas/commit/1479a1c0d59a5b34898fada4c82b234751985c84). [Financial Build](https://github.com/dharmendra1031/business_saas/actions/runs/46167509697) and [Auth QA](https://github.com/dharmendra1031/business_saas/actions/runs/46167509823) passed on `ae3e57b`; [backup/restore CI](https://github.com/dharmendra1031/business_saas/actions/runs/46166804525) passed on `7f3bdb2`. [Latest failing run](https://github.com/dharmendra1031/business_saas/actions/runs/46168069604) passed frontend/backend/Windows RDLC jobs and logged real HTTPS browser transfer, cashier billing/shortage closing, purchase receiving and unpaid-credit return/collection before the Manager assertion failed. The `ACC2` fixture omitted `IsPrimary=false` although the entity defaults to true. [`a35d6d8`](https://github.com/dharmendra1031/business_saas/commit/a35d6d89c57add962c6e275a32a053809f4e50a6) corrects the fixture and adds SQL role/location assertions without changing authorization or browser expectations; [new Build CI](https://github.com/dharmendra1031/business_saas/actions/runs/46235371896) is not yet certified green in this checkpoint. Arbitrary staff-to-location assignment remains pending.

Current row counts: {"Partial":95,"Pending":37,"Deferred":13}, Complete: 0. All rows were enumerated; only the following statuses were changed on specific implementation evidence. Other classifications carry forward, not individually re-certified. No item is Complete without all applicable acceptance evidence. Production and full visual/hardware/merchant acceptance remain pending.

- BUS-26: PurchaseReturn.tsx / RetailPurchaseReturns.cs implement controlled receiving return, not every reversal policy.
- BUS-34: RetailStockTransfers.tsx / RetailStockTransfers.cs; real dispatch and receipt logged PASS.
- BUS-41: BusinessRegisterClosing.tsx / RetailCashRegister.cs; Owner session listing and expected cash summary exist.
- BUS-42: Owner count/close with reason and shortage passed in isolated browser; approval policy and production sign-off pending.
- BUS-47: Day Closing session list and variance implemented; consolidated report pending.
- POS-14: CashRegisterOpening.tsx; real cashier opening logged PASS.


## Frontend-first design phase (owner update: 22 Nov 2026)

The owner approved designing and visually accepting all released screens **before building their missing backend features**. The per-screen source of truth is still this stable 145-item register; the separate [Frontend-First Design & Visual QA Tracker](./FRONTEND_FIRST_DESIGN_TRACKER.md) tracks frontend-only visual implementation versus API-integrated readiness.

**Iteration 1 committed on `development`:** `SA-01` Dashboard visual hierarchy, `SA-03` Businesses directory and fully navigable eight-module platform shell. Existing backend APIs supply actual dashboard/business records; no backend changes were made. `SA-29..32` Licenses remain frontend-only previews. Global `SA-34` Business Type and `SA-35` Module Release controls now have MFA-authorized persistence, server enforcement and audit; maintenance and announcements have active global controls. Other Platform Settings (Languages, Branding, advanced policy) remain previews. These screens remain **Partial/Missing for full product release**, not `DONE`.

**Visual QA remaining:** Compare real authenticated browser captures at 1536×864, 1366×768, 768px and 360px to approved reference images. A matching CSS source and green CI build do **not** certify pixel-level fidelity or owner approval.

### Iteration 3 — Business Owner/Admin frontend batch (22 November 2026)

- `BUS-01` Dashboard: `BusinessOverview.tsx` now separates first-run setup from a three-section operational dashboard (Business Overview, Attention Needed, Recent Activity). Draft PO counts and subscription status come from the existing API; no duplicate module cards or fabricated sales/stock metrics.
- `AUTH-11` / `BUS-03` business selection: enhanced assigned-business cards with role/market identity; only Super Admin may create a tenant.
- `BUS-06..08`, `BUS-10..15`, `BUS-17..18`, `BUS-20..25`, `BUS-27..32`: products, categories/units, contacts, purchases and inventory received shared enterprise headers, data tables and responsive styling. Existing real APIs, stock posting and approvals remain unchanged.
- `BUS-35..47`, `BUS-55`: **design-preview UI only**. `BUS-53` has Owner-controlled print preference API/UI and reviewed static RDLC assets, but legal store identity and actual print renderer remain missing. `BusinessPreview.tsx` labels unavailable modules explicitly and does not fake payments or totals.
- Business Owner/Admin and Cashier navigation are separated further: with checkout enabled a Cashier no longer sees Business Dashboard in the sidebar. The full-width approved POS shell is still a separate unfinished frontend milestone.
- **No screen becomes DONE** from this source implementation or passing build alone. Exact image comparison requires authenticated browser screenshots at 1536×864, 1366×768, 768px and 360px and owner sign-off. See [Frontend Design Tracker](./FRONTEND_FIRST_DESIGN_TRACKER.md).

### Decision DR-002 — Platform availability and maintenance (22 November 2026)

Platform Super Admin needs central controls for registered **Business Type creation availability**, independently released modules, **Maintenance** schedules/modes and targeted **Announcements** (“Under Construction”, “Site is being updated”, “Coming Soon”). This is an extension of the existing **Platform Settings** tab; **no ninth top-level sidebar item**.

- `SA-34/35` Global business-type and module releases now use actual authenticated APIs, tenant write/provisioning gates, and audited revision checks. Maintenance windows and public announcements use UTC-controlled persistence and public status; scoped policies and other Platform Settings remain deferred. Keep all items Partial/Missing until final acceptance.
- Every new business provisioning path, module write and public notice will ultimately use the same server-owned policy and audited versions; frontend-only status choices cannot authorize or block actions. Existing tenants must not lose data/access because new type creation is paused.
- Backend model, statuses, safe maintenance modes, notices, precedence and tests are specified in [Platform Release & Maintenance SRS](./PLATFORM_RELEASE_AND_MAINTENANCE_SRS.md). All related screens remain **Partial/Missing** until browser visual acceptance and full backend tests.

### Iteration 4 — approved POS frontend (22 November 2026)

- `POS-01`: dedicated full-width workspace with navy header; admin sidebar absent when the checkout page is open. The actual product API provides name, SKU, barcode, price and branch stock; the catalogue now renders selectable product cards with honest image placeholders and a live search/scan entry. Responsive desktop split is 61/39, stacking for smaller screens. Category and product photo APIs **do not exist yet**, so no invented category or garment images.
- `POS-05`: basket has quantity stepper, editable quantity, individual removal, guarded Clear confirmation, actual subtotals and one primary Pay/Checkout CTA.
- `POS-06`: centered, keyboard-accessible cash-only payment dialog. Tender, validation, change, Cancel/Escape/focus containment and confirmation are in source. The dialog **does not post until confirmation**.
- `POS-07 / POS-09 / POS-10 / POS-18`: existing idempotent original cash request, pending receipt lookup, committed receipt printing and unknown-outcome recovery were **retained**, not rewritten. Browser/E2E tests and full release acceptance remain pending.
- **Backend:** unchanged; cash sales remain Development-only and tax/discount/customer/hold/return/register/UPI/Card remain outside supported runtime. Do not mark any POS screen DONE before real browser screenshots and end-to-end tests.
- Source: `frontend/web/src/CashCheckout.tsx`, `PosCashPaymentDialog.tsx`, `App.tsx`, `styles.pos.css`; approved target: [APPROVED POS UI/UX](./APPROVED_POS_UI_UX.md).

## 0. Non-negotiable product decision and conflict resolution

**Decision DR-001 (latest owner direction, 21 Nov 2026):** Only **Platform Super Admin** creates/provisions a new business and assigns its Business Owner; the Business Owner/Admin logs into a separate business workspace and manages only authorized business operations. A POS/Cashier uses the shared sign-in and a dedicated checkout workspace.

- This supersedes the **earlier revisions** of `BUSINESS_SAAS_MASTER_SRS.md` §4 and `APPROVED_UI_UX.md` §5 that allowed owner self-service creation. Those documents have now been textually aligned with this decision; **application code and access-control tests are still pending**. Do not reinstate the superseded self-service path.
- **Current implementation:** Owner-facing creation is retired and `POST /api/businesses` returns Forbidden for authenticated callers in every environment. Platform MFA-only `POST /api/platform/businesses` creates a Starter trial business with an existing verified Owner, first location, audit and idempotency. **P0 gaps** now include SMTP deployment configuration/verification, wider plan/entitlement selection and hosted browser acceptance. Expiring Owner invitation and email-link acceptance are implemented in code.
- Super Admin manages SaaS-level businesses, customer accounts, plans/billing, licensing, settings, security and operations **but never edits a tenant's stock, retail sales or POS transactions**. "Only Super Admin creates business" means **exclusive business creation permission**, not removal of all other platform-management functions.
- **One shared sign-in screen** for Super Admin, Owner/Admin and Cashier. The server verifies identity, MFA and role/tenant membership; the user never selects an authorization role before login. Super Admin proceeds to MFA/platform, a single assigned business opens automatically, and multiple assigned businesses require selection after login. One ASP.NET API and React frontend; no duplicated role-specific login pages.
- **Super Admin has exactly eight canonical main sidebar modules**: **Dashboard, Customers, Businesses, Plans & Billing, Licenses, Platform Settings, Security & Audit, Operations**. The mockups' standalone Users, Subscriptions, Payments, Invoices, Reports, Announcements and System Health are **sub-screens/tabs within these modules**, NOT extra top-level navigation. `Customers` refers to SaaS account owners, while `Business Customers` are that shop's retail customers.
- Supported Retail V1 first. **Salon, Repair, custom branding, dedicated DB and offline licensing are deferred** until separately scoped and verifiable; do not expose their placeholder controls as working.
- No invented prices, metrics, customers, stock, tax, payment methods or receipt numbers. Development-only POS endpoints are **not production-ready**.

## 1. Approved visual source-of-truth

| Workspace | Approved/reference treatment | Actual source |
| --- | --- | --- |
| **Super Admin** | Dark-navy/royal-blue/white enterprise interface; approved screen designs from the conversation, clean sidebar + dense real-data tables; use eight-module IA | `docs/APPROVED_UI_UX.md`; final Super Admin concept montage in the project conversation is **visual reference**, not implemented UI or a verified GitHub image artifact |
| **Business Owner/Admin** | Separate premium business-management dashboard, current business/location identity, operations/stock/purchases/staff; no platform menus | Project's business dashboard concept as directional reference; detailed UX sign-off per screen |
| **POS/Cashier** | **Explicitly approved** Ibdaa-inspired navy/indigo POS, **full width, no permanent sidebar**, **61% catalogue / 39% basket**, **Payment Popup** | `docs/APPROVED_POS_UI_UX.md`; original approved image in project conversation; `ibdaa-atelier-pos` development reference is read-only |
| **Auth & shared** | Distinct role entry/login look; consistent design tokens/validation and role-aware navigation | `docs/UX_STANDARDS.md`, `docs/BUSINESS_SAAS_MASTER_SRS.md` |

The mockup pictures display illustrative controls (Card, UPI, Split, Services, discount, coupons, reports, screenshots of sample paid invoices). **Only expose them when corresponding real APIs, permissions and transaction rules exist.**

### Owner invitation implementation — 23 Nov 2026

- Platform Super Admin with MFA can request one email invitation for a new Owner; existing accounts cannot be overwritten. A 10–200-character reason is audited, and duplicate requests to the same email are throttled for 10 minutes.
- The 256-bit random invitation secret is SHA-256 hashed in the database, never returned via a platform API or audit log, and expires in 48 hours. A public acceptance page removes the token from browser history, requires a new Identity password, and marks email verified on a single successful redemption.
- Invitation acceptance **does not** create a tenant, location, subscription or membership. The Super Admin explicitly verifies the account again and completes the existing idempotent provisioning wizard.
- TLS SMTP and a public HTTPS origin are required; without them, issue fails with 503 and no invite is sent. Production email delivery is not claimed verified until the relay is configured and exercised. See [Owner Invitation Delivery](./OWNER_INVITATION_DELIVERY.md).
- No completion status is upgraded to DONE until real-domain delivery, role-based browser acceptance, mobile UX and operations sign-off are verified.

## 2. Status / priority definitions

- **Partial** = some matching current UI/backend code exists, but UX, role separation, complete flow or screen acceptance is **not verified**. It does **not** mean functional completion.
- **Missing** = no independently usable end-to-end screen/feature verified in the inspected `development` source.
- **Deferred** = documented potential or approved future area, **not in current Retail V1 delivery**.
- **DONE** = only after UI fidelity, correct API/business behavior, role & tenant authorization, automated tests, real browser states, mobile layouts, and owner sign-off all pass; **currently zero screens are certified DONE in this register**.
- **P0** = fix before the next credible user journey; **P1** = finish Retail V1; **P2** = later platform/retail enhancement; **P3** = deferred future scope.
- **Page / Form / Tab / Modal / Wizard step / Panel / State / Flow / Family** describe UI work items. **These IDs do not require one React file or route per row**. Prefer inline forms/panels where usable; no code duplication.
- Per-screen status reflects **source-code review on 21 Nov 2026**, not browser screenshots, staging QA or a feature-complete claim.

## 3. Complete screen inventory (145 tracked screens, sub-screens, states, dialogs, and future families)

| Group | Count |
| --- | ---: |
| Entry, authentication and cross-workspace navigation | 13 |
| Platform Super Admin | 47 |
| Business Owner / Admin / Location Manager | 55 |
| Cashier / POS | 18 |
| Deferred product families | 12 |
| **TOTAL** | **145** |

| Current evidence status | Count |
| --- | ---: |
| Pending | 36 |
| Partial | 96 |
| Deferred | 13 |
| Complete | 0 |

### A. Entry, authentication and cross-workspace navigation

**Who sees this:** Public / authenticated role-aware.

| ID | Screen / interaction | Type | Current | Priority | Required outcome / guardrail |
| --- | --- | --- | --- | --- | --- |
| AUTH-01 | Shared sign-in / session bootstrap / unavailable state | Page/state | Partial | P0 | One login entry; 401 prompts login, transient errors offer Retry. Chromium fixture-based responsive/keyboard/role-flow tests passed (22 Nov 2026); authenticated production E2E and owner visual approval pending. |
| AUTH-02 | Super Admin sign-in branch | Flow | Partial | P0 | Shared login to configured platform owner + MFA then platform shell. Chromium QA passed for password errors/lockout, invalid MFA/retry, recovery code/back navigation and mobile width. Production account E2E and visual owner approval still pending. |
| AUTH-03 | Business Owner / Manager sign-in branch | Flow | Partial | P0 | Shared login; server memberships determine authorized business dashboard or business picker. |
| AUTH-04 | Cashier sign-in branch | Flow | Partial | P0 | Shared login; server-assigned Cashier role leads to available POS; no business-management sidebar. |
| AUTH-05 | Platform MFA setup and recovery codes | Page | Partial | P0 | MFA enrolment verified against server; securely handle recovery codes. |
| AUTH-06 | MFA verification challenge | State | Partial | P0 | Recoverable invalid/expired code and attempt limits; no bypass. |
| AUTH-07 | Business Owner invitation / activation | Flow | Partial | P0 | Single-use 48-hour verified-email invitation API, Super Admin MFA, audit, rate limiting and secure accept implemented; actual SMTP delivery and hosted approval pending. |
| AUTH-08 | Invitation acceptance / join business | Page | Partial | P1 | Secure password setup and email ownership verification implemented; business/role assignment remains separate Super Admin action, hosted acceptance pending. |
| AUTH-09 | Password recovery / secure reset | Page | Pending | P1 | Generic response to prevent enumeration, expiring token, existing-session safety. |
| AUTH-10 | Email/phone verification | Page | Pending | P1 | Verified contact before privileged activation; no fake verified flag. |
| AUTH-11 | My Businesses / secure switcher | Page | Partial | P0 | Only authorized memberships; switching clears old tenant context; NO Create Business for owners. |
| AUTH-12 | Session expired / forbidden / unavailable | State | Partial | P0 | Separate expiry, permission denial and outage actions; no cross-role menu leakage. |
| AUTH-13 | My Profile / credential settings | Page | Pending | P2 | Account preferences and password changes, never global role editing. |

### B. Platform Super Admin — exactly eight TOP-LEVEL modules

**Who sees this:** Platform Super Admin only, separate platform shell.

| ID | Screen / interaction | Type | Current | Priority | Required outcome / guardrail |
| --- | --- | --- | --- | --- | --- |
| SA-01 | Dashboard — Platform Overview | Page | Partial | P0 | Live KPIs, business growth, plans, expiring trials, recent audited activity; no fake revenue. |
| SA-02 | Dashboard — report drill-down | Panel | Pending | P2 | Date filters and verified platform aggregate detail, NOT another top-level Reports menu. |
| SA-03 | Businesses — directory | Page | Partial | P0 | Search/filter/paginate by name, owner, type, status and plan; one Create Business action. |
| SA-04 | Businesses — Create Business: identity | Wizard step | Partial | P0 | Enter name, business type, country, timezone, currency; supported market only. |
| SA-05 | Businesses — Create Business: owner assignment | Wizard step | Partial | P0 | Find verified user or issue owner invite; business creator is platform, owner is assigned account. |
| SA-06 | Businesses — Create Business: plan and starting location | Wizard step | Partial | P0 | Select published compatible plan/trial and first location; visible entitlements and expiry. |
| SA-07 | Businesses — Create Business: review / provision | Wizard step | Partial | P0 | Validate everything, confirm once, idempotent business/location/membership/subscription creation. |
| SA-08 | Businesses — creation result / provisioning retry | State | Partial | P0 | Show numeric BusinessId, owner invite outcome, retry unknown outcomes without duplicate tenant. |
| SA-09 | Businesses — business details | Page | Partial | P0 | Owner, country, locations summary, trial/subscription, status and audited platform actions; no stock editing. |
| SA-10 | Businesses — extend trial | Modal | Partial | P1 | Expiry before/after, reason, MFA/server permission, confirmed audit ID. |
| SA-11 | Businesses — suspend/reactivate | Modal | Partial | P1 | Scope and impact explained; reason, confirmation and audit; no silent rollback. |
| SA-12 | Businesses — owner reassignment | Modal | Pending | P2 | Explicit ownership proof, safe permission handoff, prior-owner handling and audit. |
| SA-13 | Businesses — subscription status detail | Tab | Partial | P1 | Trial/active/expired state, period, plan version and permitted platform actions; not POS payments. |
| SA-14 | Customers — account directory | Page | Partial | P1 | Read-only user/customer directory with verified filters and owned-business counts. |
| SA-15 | Customers — customer detail | Page | Partial | P1 | Identity/verification and owned businesses; no shop records. |
| SA-16 | Customers — account restriction review | Modal | Pending | P2 | If approved: explicit account-wide impact, reason, audited permission checks. |
| SA-17 | Plans & Billing — plans catalogue | Tab | Partial | P1 | Published plan details, monthly/yearly pricing and compatible module/limit rules from real data. |
| SA-18 | Plans & Billing — plan details/versions | Page | Partial | P1 | Compare draft and published immutable versions; historical subscription terms unchanged. |
| SA-19 | Plans & Billing — edit plan draft | Form | Partial | P1 | Validated plan limits/prices/module compatibility, staged changes only. |
| SA-20 | Plans & Billing — publish plan | Modal | Partial | P1 | Preview old/new terms and confirm atomic publish with auditing. |
| SA-21 | Plans & Billing — subscription directory | Tab | Pending | P2 | Subscription records per business; not a new top-level navigation module. |
| SA-22 | Plans & Billing — billing draft list | Tab | Partial | P1 | Server-paginated drafts now include linked payment request ID/live status; no duplicate prepare action across pages; production acceptance pending. |
| SA-23 | Plans & Billing — billing preview/create | Form | Partial | P1 | Business, cycle, period, tax/currency precision, preview before draft. |
| SA-24 | Plans & Billing — payment request preparation | Form | Partial | P1 | Attach draft, authorized reason, audit trail; never imply payment captured by preparation. |
| SA-25 | Plans & Billing — reconciliation queue | Tab | Partial | P1 | Unknown provider outcomes checked with verified provider/order reference; no double billing. |
| SA-26 | Plans & Billing — reconciliation confirmation | Form | Partial | P1 | Reasoned verified reconciliation; idempotent and audited backend. |
| SA-27 | Plans & Billing — issued invoice history/detail | Tab | Pending | P2 | Only legally issued real documents; separate draft from final invoice. |
| SA-28 | Plans & Billing — refund review | Modal | Pending | P2 | Provider settlement verification, eligible amount, reason and second-charge safeguards. |
| SA-29 | Licenses — license list | Page | Pending | P2 | Hosted platform's offline/on-prem licenses with search/status; do not mix with subscriptions. |
| SA-30 | Licenses — issue / activation import | Wizard | Pending | P2 | Signed license issuance or activation, machine/contract checks and audit. |
| SA-31 | Licenses — renew / transfer / revoke | Modal | Pending | P2 | Lifecycle transitions and historical license validity, permissions and audit. |
| SA-32 | Licenses — license history | Tab | Pending | P2 | Issuer, machine, version, event trail from real data. |
| SA-33 | Platform Settings — landing / policy summary | Page | Pending | P2 | Distinct global settings hub; never tenant retail settings. |
| SA-34 | Platform Settings — supported business types | Tab | Partial | P2 | Live global availability policy, revision/audit, server-checked new provisioning; market-specific policy and UX sign-off pending. |
| SA-35 | Platform Settings — entitlements / modules | Tab | Partial | P2 | Live compiled-module availability and tenant write enforcement; plan-specific entitlements and full release acceptance pending. |
| SA-36 | Platform Settings — countries, currency, timezones | Tab | Pending | P2 | Approved market configuration; avoid changing legal financial rules silently. |
| SA-37 | Platform Settings — trial and grace policy | Tab | Pending | P2 | Global policy versions and effective dates, not retroactive silent edits. |
| SA-38 | Platform Settings — languages / translations | Tab | Pending | P2 | Upload, preview, validate and publish permitted language packs; RTL tests. |
| SA-39 | Platform Settings — branding / platform identity | Tab | Pending | P2 | Approved global logo/theme and communication templates; no unverified logos. |
| SA-40 | Security & Audit — overview | Page | Partial | P1 | Platform MFA status and safe overview; no blanket tenant access. |
| SA-41 | Security & Audit — admin actions history | Tab | Partial | P1 | Time/actor/entity/action and old/new values from real audited operations. |
| SA-42 | Security & Audit — sign-in/access history | Tab | Pending | P2 | Login failures and elevated access signals with PII-minimized logs. |
| SA-43 | Operations — API & database readiness | Page | Partial | P1 | Only actual readiness endpoint evidence; no invented uptime. |
| SA-44 | Operations — monitoring / incidents | Tab | Pending | P2 | Genuine health signals, retry and responsible follow-up. |
| SA-45 | Operations — backup and restore verification | Tab | Pending | P2 | Last verified restoration, recovery evidence and protected operator actions. |
| SA-46 | Operations — support and announcements | Tab | Partial | P2 |Support issues and platform messages when backend exists; not standalone top-level menus. **25 Nov audit:** PlatformStatusEndpoints.cs + PlatformNoticeBanner.tsx; announcements implemented; support workflow pending. |
| SA-47 | Operations — tenant infrastructure / data moves | Tab | Pending | P3 | Approved dedicated SQL provisioning/migration and source/destination verification for Enterprise. |

### C. Business Owner / Admin / Location Manager — Retail V1

**Who sees this:** Business-specific shell; Owner/Manager scope and location policy.

| ID | Screen / interaction | Type | Current | Priority | Required outcome / guardrail |
| --- | --- | --- | --- | --- | --- |
| BUS-01 | Business Dashboard | Page | Partial | P0 | Real cash totals, Draft POs and configured stock alerts; Stock Alerts action now opens Inventory at the first affected location with server-filtered Alerts Only. Total counts remain business-wide; Inventory is explicitly location-scoped. Release acceptance pending. |
| BUS-02 | First-run business setup checklist | Page | Partial | P0 | Dashboard shows location and catalog readiness. Chromium fixtures at 1366px and 360px verified that Owners can open Inventory from the checklist and that it clears after the dashboard sees the first stock balance. Receipt settings and hosted acceptance remain pending. |
| BUS-03 | Business selector / context switch | Page | Partial | P0 | Compact membership-only rows with business name/type/role; no owner tenant creation. Repeated clicks guarded and prior context cleared; Chromium fixture QA passed. Real tenant-revocation/authorization E2E and visual owner sign-off pending. |
| BUS-04 | Locations — list and active location | Page | Partial | P1 | Authorized stock location selection and one-location label verified in Chromium; sidebar uses count for multi-branch rather than assuming first is active. Separate location management/list and authoritative primary/active scope still missing. |
| BUS-05 | Locations — add / edit | Form | Pending | P1 | Permission and entitlement limits; no unauthorized branch access. |
| BUS-06 | Products — list / search | Page | Partial | P0 | Existing paging/search/status plus optional Reorder Level (decimal 18,3) in create/edit, null disables alerts. API validation and tenant isolation retained. Browser acceptance pending. |
| BUS-07 | Products — create | Form | Partial | P0 | Name, SKU/barcode, category, unit, sale price, tax classification, validation. |
| BUS-08 | Products — edit | Form | Partial | P1 | Prefill, meaningful update, no stock reset; protected duplicate-SKU checks. |
| BUS-09 | Products — detail | Panel | Pending | P2 | Product identity, current status and inventory links; no fabricated movement history. |
| BUS-10 | Categories — list | Tab | Partial | P1 | Real business-scoped categories and search. |
| BUS-11 | Categories — create/edit | Form | Partial | P1 | Prevent duplicates and invalid reassignment; preserve product relationships. |
| BUS-12 | Units — list | Tab | Partial | P1 | Real business-scoped stock units. |
| BUS-13 | Units — create/edit | Form | Partial | P1 | Stable unit identity; conversions only after separate approved rule. |
| BUS-14 | Customers — list | Page | Partial | P1 | Business retail customers (not platform customer accounts); search and pagination. |
| BUS-15 | Customers — create/edit | Form | Partial | P1 | Tenant scope, identity dedupe and validation. |
| BUS-16 | Customers — detail / purchase history | Panel | Pending | P2 | Only authorized customer sales/returns. |
| BUS-17 | Suppliers — list | Page | Partial | P1 | Supplier contact/search/pagination for this business. |
| BUS-18 | Suppliers — create/edit | Form | Partial | P1 | Business-scoped data, duplicate handling. |
| BUS-19 | Suppliers — details and purchase history | Panel | Pending | P2 | Only related purchase documents; no imaginary account balance. |
| BUS-20 | Purchases — purchase order list | Page | Partial | P1 | Draft/pending/approved/partially received/closed states, filters and totals. |
| BUS-21 | Purchases — create purchase order | Form | Partial | P1 | Supplier, location, products, unit costs and quantities; save does not post stock. |
| BUS-22 | Purchases — PO details / approval | Page | Partial | P1 | Ordered vs received vs remaining; role-checked approval with reason where required. |
| BUS-23 | Purchases — goods receipt draft | Form | Partial | P1 | Receive against remaining quantities; reject over-receive. |
| BUS-24 | Purchases — receipt review/post | State | Partial | P1 | Explicit post action updates stock exactly once, retry-safe. |
| BUS-25 | Purchases — receiving history | Tab | Partial | P1 | Real posted/pending receipts and outstanding balance. |
| BUS-26 | Purchases — reversal / correction | Form | Partial | P2 | Compensating transaction with actor/reason; no silent stock overwrite. **29 Nov checkpoint:** PurchaseReturn.tsx / RetailPurchaseReturns.cs implement controlled receiving return, not every reversal policy. |
| BUS-27 | Inventory — stock by location | Page | Partial | P1 | Server-paged Alerts Only filter for the selected authorized location; product needs an explicit reorder threshold and initialized balance. Dashboard deep-link selects the first alert location and enables filter. Switching locations preserves filter, normal Inventory remains one-click accessible. Real hosted acceptance pending. |
| BUS-28 | Inventory — stock movement ledger | Tab | Partial | P1 | Origin, actor, time and quantity delta; correct tenant/branch filter. |
| BUS-29 | Inventory — opening stock | Form | Partial | P1 | Authorized one-time posting and duplicate prevention. |
| BUS-30 | Inventory — adjustment request | Form | Partial | P1 | Reason, current balance, proposed variance and negative-stock safeguards. |
| BUS-31 | Inventory — approval queue | Tab | Partial | P1 | Location/role-specific approvals, no unauthorized posting. |
| BUS-32 | Inventory — adjustment detail/history | Panel | Partial | P1 | Full before/after and posting outcome with audit. |
| BUS-33 | Inventory — low stock / reorder | Page | Pending | P2 | Configured reorder points and real counts, no invented thresholds. |
| BUS-34 | Inventory — branch transfer | Flow | Partial | P3 | Optional V1: source issue, in-transit, destination receive and audit. **29 Nov checkpoint:** RetailStockTransfers.tsx / RetailStockTransfers.cs; real dispatch and receipt logged PASS. |
| BUS-35 | Sales — posted invoice list | Page | Partial | P1 |Owners can browse posted cash receipts by location and filter by receipt number and date in the business timezone. Backend and Chromium fixtures verified access and filtering. Hosted acceptance remains pending. **25 Nov audit:** BusinessPostedSales.tsx + RetailCashSales; cash/credit register; reconciliation and load test pending. |
| BUS-36 | Sales — invoice detail / reprint | Page | Partial | P1 |Owner can open and print a committed receipt from the location-scoped sales list. Integration tests verified access boundaries, and Chromium verified receipt details, print and returning to the same filter. Hosted and printer acceptance remain pending. **25 Nov audit:** CashReceipt.tsx + cash/credit PDF endpoints; physical print pending. |
| BUS-37 | Sales — return / refund list | Page | Partial | P1 |Search original sale and return status without over-refund. **25 Nov audit:** BusinessReturns.tsx + RetailCashSales.BusinessReturnRegister; return register browser regression. |
| BUS-38 | Sales — return eligibility and lines | Form | Partial | P1 |Original quantities, already returned, reason and allowed amount; immutable history. **25 Nov audit:** RetailCashSales.EstimateReturn + CashReceipt.tsx; quantity and eligibility review. |
| BUS-39 | Sales — return/refund confirmation | Modal | Partial | P1 |Role, stock reversal and settlement verification, idempotency. **25 Nov audit:** RetailCashSales.PostReturn + CashReceipt.tsx; refund recovery browser regression. |
| BUS-40 | Sales — exchange | Flow | Partial | P2 |Linked return + new sale; difference explicit, no editing posted invoice. **25 Nov audit:** RetailCashSales exchange estimate exists; linked posting and UI not certified. |
| BUS-41 | Cash Register — sessions and drawer summary | Page | Partial | P1 | Cashier/location sessions, posted movements and opening float. **29 Nov checkpoint:** BusinessRegisterClosing.tsx / RetailCashRegister.cs; Owner session listing and expected cash summary exist. |
| BUS-42 | Cash Register — variance approval | Modal | Partial | P1 | Counted vs expected, approval threshold, reason and immutable close. **29 Nov checkpoint:** Owner count/close with reason and shortage passed in isolated browser; approval policy and production sign-off pending. |
| BUS-43 | Reports — reports hub | Page | Partial | P1 | Owner can open a daily cash sales report by business date and location. Inventory, purchasing and register reports remain pending. |
| BUS-44 | Reports — daily sales | Page | Partial | P1 |Posted cash receipt count and total by currency. Backend and Chromium fixtures verified the cash report. Discounts, tax, refunds, other tenders and hosted acceptance remain pending. **25 Nov audit:** BusinessDailySales.tsx + daily-report endpoint; ledger reconciliation pending. |
| BUS-45 | Reports — stock balances/movements | Page | Pending | P1 | Current balances from movement ledger, valuation only when approved. |
| BUS-46 | Reports — purchase/receiving | Page | Pending | P2 | Ordered vs actually received and outstanding. |
| BUS-47 | Reports — cash and register | Page | Partial | P2 | Tender, refunds and variance by authorized shift, no SaaS revenue leakage. **29 Nov checkpoint:** Day Closing session list and variance implemented; consolidated report pending. |
| BUS-48 | Staff & Access — team list | Page | Partial | P1 | Business memberships and roles from server, not platform accounts. |
| BUS-49 | Staff & Access — invite/add/revoke | Form | Partial | P1 | Verified identity/eligibility, audit, scoped role and safe revocation. |
| BUS-50 | Staff & Access — location assignment | Form | Pending | P1 | Manager/cashier access only to assigned location(s). |
| BUS-51 | Subscription — status and entitlements | Page | Partial | P1 | Plan/version, trial/grace, limits and billing status for selected business. |
| BUS-52 | Subscription — approved payment / renewal | Flow | Partial | P1 | Real provider outcomes, secure checkout and verified reconciliation. |
| BUS-53 | Business Settings — Invoice & Print options | Tab | Partial | P1 |Owner-only saved/revision-checked/audited 80mm/A4 paper choice, optional time/rate/tender/change/footer visibility, footer text; required invoice fields cannot hide. Static RDLC templates, typed XSD/dataset contract and tests added. Legal identity/address/tax snapshot, report renderer, true thermal printing and physical-printer acceptance NOT implemented. **25 Nov audit:** BusinessReceiptSettings.tsx and static RDLC PDF renderer; physical silent print/cutter pending. |
| BUS-54 | Business Settings — Billing & Payments | Tab | Partial | P1 | Owner-only persisted Cash ON/OFF (revision-safe, audited), POS cash gate, blocked future credit release and read-only history are implemented with API/SQL tests. Owner can intentionally pause new cash checkout. Customer Credit/Udhar cannot be enabled before its invoice/receivable/collection workflow release. Card/UPI, tax, discount and refund policy remain unimplemented here; hosted acceptance pending. |
| BUS-55 | Business Settings — language and preferences | Tab | Partial | P2 | Published locale pack, correct currency and RTL independent of language. Built-in English/Hindi/Arabic browser selector and persisted browser locale; business/user server settings, published bundles and full RTL remain pending. |

### D. Cashier / POS — approved Ibdaa-inspired independent 61/39 layout

**Who sees this:** Cashier; Owner/Manager only if explicitly authorized; no permanent sidebar.

| ID | Screen / interaction | Type | Current | Priority | Required outcome / guardrail |
| --- | --- | --- | --- | --- | --- |
| POS-01 | New Sale — catalogue + basket | Page | Partial | P0 | FULL-WIDTH: 61% photo product/category/search grid left, 39% cart/customer/total right; no admin sidebar. |
| POS-02 | Product quick detail / selection | Modal | Pending | P1 | Only if required by real product configuration; use actual price/unit/stock, no tailoring-only fictional controls. |
| POS-03 | Customer search / walk-in selector | Panel | Partial | P1 |Business-scoped customer lookup; walk-in allowed for Cash but an active customer is mandatory for any released Customer Credit/Udhar sale, including credit-limit and overdue validations before posting. **25 Nov audit:** CashCheckout.tsx customer selection; posted customer snapshot; final role/device acceptance pending. |
| POS-04 | Quick add customer | Modal | Pending | P2 | Create customer without losing current cart, with duplicate checks. |
| POS-05 | Cart quantity / remove / clear | State | Partial | P0 | Inline fast edit, exact money and stock checks; no extra page. |
| POS-06 | Payment Popup — Cash first; Credit when released | Modal | Partial | P0 | Existing Development cash-only modal and stock-safe posting verified by SQL/Chromium regression tests. Eventually expose only Owner-enabled **and** released Cash/Credit options: Cash has tender/change, Credit requires customer, outstanding/credit limit and due date. Never show an enabled but unimplemented Credit option. Hosted and real printer acceptance still pending. |
| POS-07 | Payment Popup — processing / unknown outcome | State | Partial | P0 | Original request is held for receipt lookup and retry. Chromium fixture verified recovery after a lost response and denied retry using the same request key. Hosted acceptance remains pending. |
| POS-08 | Payment Popup — Card/UPI/Split | Tab | Deferred | P2 | Only show/enabled after verified backend and configured payment capability. |
| POS-09 | Sale complete / committed receipt | State | Partial | P0 | Chromium fixtures verified the receipt ID and that New Sale clears the original basket after normal posting and recovery. Hosted acceptance remains pending. |
| POS-10 | Receipt print / reprint | Page | Partial | P1 | Chromium fixtures verified Print is only offered after a receipt is returned and repeated print invocations do not submit another sale. Physical printer and hosted acceptance remain pending. |
| POS-11 | Find invoice / sale history | Page | Partial | P1 | POS supports receipt number lookup and paginated cash receipt history for the signed-in account and selected location. Chromium verified paging, opening a receipt and returning to the unchanged basket. Hosted acceptance remains pending. |
| POS-12 | Held bills — list / resume / cancel | Page | Partial | P2 | Draft only; SQL lifecycle and real hold/resume checkout passed; cancellation/reload browser regression pending. |
| POS-13 | Return/refund lookup | Flow | Pending | P1 | Read eligibility against posted invoice; show actions only to permitted role. |
| POS-14 | Cash Register — open shift | Modal | Partial | P1 | Authorized location, opening float and drawer rules; audit. **29 Nov checkpoint:** CashRegisterOpening.tsx; real cashier opening logged PASS. |
| POS-15 | Cash Register — shift summary | Page | Pending | P1 | Posted cash movements, expected vs counted, business date. |
| POS-16 | Cash Register — close shift | Modal | Pending | P1 | Count, variance and approval, no silent cash mutation. |
| POS-17 | Insufficient stock / changed price review | Modal | Partial | P0 | Server identifies the affected item for stale prices or insufficient stock. Checkout preserves the basket, clears cash entry, refreshes the catalog and blocks checkout until the flagged line is removed. Chromium fixtures verified checkout at the corrected price with a new request key and that an out-of-stock item cannot be re-added. Hosted acceptance remains pending. |
| POS-18 | Outage / pending-sale recovery | State | Partial | P0 | Existing pending/replay path; make status understandable and block duplicate posting. |

### E. Deferred product families — SCREEN IDs reserved, NOT Retail V1 commitments

**Who sees this:** Only when vertical/Enterprise feature is separately approved and fully supported.

| ID | Screen / interaction | Type | Current | Priority | Required outcome / guardrail |
| --- | --- | --- | --- | --- | --- |
| FUT-01 | Salon — business setup and locations | Family | Deferred | P3 | Services, working hours, locations, dedicated salon template. |
| FUT-02 | Salon — service and resource masters | Family | Deferred | P3 | Services, staff, resource capacity, pricing. |
| FUT-03 | Salon — appointments calendar and booking | Family | Deferred | P3 | Real availability, timezone, resource overlap and status. |
| FUT-04 | Salon — customer / visit history | Family | Deferred | P3 | Access-controlled client records and service history. |
| FUT-05 | Salon — checkout and payments | Family | Deferred | P3 | Service-linked, appointment-aware sale and receipt. |
| FUT-06 | Repair — job intake and customer | Family | Deferred | P3 | Job card, equipment/customer details and consent. |
| FUT-07 | Repair — technicians, workflow/status | Family | Deferred | P3 | Assignment, work queue, approval and turnaround. |
| FUT-08 | Repair — parts, stock and repairs billing | Family | Deferred | P3 | Parts movement, estimate, invoice and warranty rules after definition. |
| FUT-09 | Public customer portal | Family | Deferred | P3 | Only if vertical publishes customer booking/order journey. |
| FUT-10 | White-label / verified domain onboarding | Family | Deferred | P3 | Enterprise contract, brand review, DNS/TLS verification and rollback. |
| FUT-11 | Dedicated SQL Server tenant provisioning | Family | Deferred | P3 | Platform-only data assignment, backup, migration/restore tests. |
| FUT-12 | On-premises offline installation and activation | Family | Deferred | P3 | Local bootstrap, license import, no cloud dependency; separate release gate. |


## 3A. Implementation evidence / screen in progress

| Screen ID | Changes on `development` | Evidence | Gate |
| --- | --- | --- | --- |
| **AUTH-01..04** | Shared `AuthPage.tsx` sign-in; `App.tsx` server-driven routing, MFA and genuine business picker with separate loading/retry states. Old `WorkspaceEntry.tsx` removed. | [Gateway removal](https://github.com/dharmendra1031/business_saas/commit/35ba1ae4636dcce9b778453af3b4e9127305faf6) · [Error handling](https://github.com/dharmendra1031/business_saas/commit/e19c642faf9f9283148624eca58edcb65d44d4a1) | **Partial**, not DONE: desktop/mobile browser checks, keyboard, 401/network/session cases, roles/MFA and owner sign-off still required. |

**Important:** This change does not yet implement Super Admin-only business creation; the prior Owner creation path and API must be replaced in **SA-04 through SA-08** with server-enforced authorization and safe owner assignment.

## 3B. Super Admin visual implementation, evidence and remaining gaps (22 Nov)

**Reference:** User-approved final 12-screen Super Admin montage from 21 Nov 2026. **Detailed, itemized UI comparison:** [Businesses and Create Business Visual QA](./SUPER_ADMIN_BUSINESS_VISUAL_QA.md).

- `SA-03`: Business directory supports server-side name and owner email search, business type, plan and effective subscription status filters, and filtered pagination. Expired paid subscriptions appear under Inactive. Chromium fixture QA at 1366px and 360px verified combined owner and type filters, clearing filters, and the UTC creation date. Hosted visual sign-off remains pending.
- `SA-04`: business name, type, country, currency and timezone wizard step built.
- `SA-05`: verified existing owner lookup and secure email invitation/acceptance flow implemented. The Owner becomes email-verified only by a single-use link and sets their own password; separate platform provisioning still assigns the business. Email delivery is fail-closed until TLS SMTP and public HTTPS origin are configured; production mail acceptance remains pending.
- `SA-06`: The wizard shows the server-configured Starter trial duration and captures the first location. A duration change requires the operator to review and confirm again before creating a business. Creation and recovery show the persisted trial expiry in the selected business timezone. Published-plan selection and entitlement display remain pending.
- `SA-07`: review screen and MFA-required transactional platform API built; the wizard checks global type, required modules and blocking maintenance via the same server rules as create. Server event audit and duplicate-request protection are covered by integration tests. Chromium fixture QA verified the eligibility block and retry at 1366px and 360px. Hosted acceptance remains pending.
- `SA-08`: creation and replay show the numeric Business ID and verified Owner assignment, with a link to real details. Chromium fixture QA verified that an interrupted response can be recovered in the open wizard with identical details and the same request key. Hosted acceptance and invitation delivery remain pending.
- `SA-09`: Business Details shows the location count and primary location from the platform API. Chromium fixtures verified both at 1366px and 360px. Hosted acceptance remains pending.
- `SA-10`: Extend Trial shows current and estimated expiry in the business timezone and accepts whole days from 1 to 30. Chromium fixtures at 1366px and 360px verified the preview, submission with the prior expiry and reason, and display of the returned expiry and audit ID. Hosted acceptance remains pending.
- `SA-11`: Suspend and reactivate require a reason and confirmation. The result shows the audit ID and whether business access was restored. Chromium fixtures verified suspension and reactivation after paid expiry at 1366px and 360px. Hosted acceptance remains pending.
- `SA-14`: Customer directory combines email search with a server-side verification filter and paginates matching accounts with owned-business counts. Chromium fixtures verified both verification filters at 1366px and 360px. Hosted acceptance remains pending.
- `SA-15`: Chromium fixtures at 1366px and 360px verified opening Customer Details and following its owned-business link to Business Details. Hosted acceptance remains pending.
- `SA-41`: Trial extension and subscription status confirmations link to the exact audit record. Security & Audit supports direct event ID lookup and server-side actor filtering under its existing MFA requirement. Chromium fixtures at 1366px and 360px verified the confirmation link, record details, direct lookup, actor filtering and clearing the filter. Hosted acceptance remains pending.
- `SA-13`: Business Details shows the assigned paid plan version, trial and paid dates in the business timezone, and effective access status using the same server rules as the business dashboard. Chromium fixtures verified paid version, expiry timezone and inactive status at 1366px and 360px. Hosted acceptance remains pending.

All these entries remain **PARTIAL, not DONE**. Frontend/backend/SQL CI passed for provisioning and security test code on [run 44988100644](https://github.com/dharmendra1031/business_saas/actions/runs/44988100644); later style/docs commits require their own final checks. Real browser screenshots have not been compared pixel by pixel.

## 4. Critical end-to-end journeys — do not lose these

### Journey J-01: Super Admin provisions a business (P0)

`AUTH-02 → AUTH-05/06 → SA-01 → SA-03 → SA-04 → SA-05 → SA-06 → SA-07 → SA-08 → AUTH-07 → AUTH-03 → BUS-02 → BUS-01`

**Check:** Only server-authorized Super Admin can create; owner cannot. Validated country/template and plan; fresh numeric BusinessId, correct real Owner membership, default location and trial/subscription; audited, idempotent and safely retryable; owner invitation can be fulfilled.

### Journey J-02: Business Owner runs a store (P0/P1)

`AUTH-03 → AUTH-11 / BUS-03 → BUS-01 → BUS-06 → BUS-07 → BUS-27 / BUS-29 → BUS-20 → BUS-21 → BUS-23 → BUS-24 → BUS-27`

**Check:** business and branch identity always visible; PO approval alone doesn't increase stock; posting Goods Receipt increases stock once; search/filter/forms are understandable.

### Journey J-03: Cashier makes an actual sale (P0)

`AUTH-04 → POS-01 → POS-05 → POS-06 → POS-07 (if unknown) / POS-09 (if verified posted) → POS-10 → POS-01`

**Check:** Full-width Ibdaa 61/39 design, no admin sidebar; real product prices & location stock; modal cash tender/change and cancel; one authenticated idempotent server sale; receipt only after commit; no repeated stock deduction on retry/print; on uncertainty reconcile original request. Card/UPI/Split is disabled until actually integrated.

### Journey J-04: Return, shift close and reporting (P1)

`BUS-35 / POS-11 → BUS-38 → BUS-39 → BUS-37 → POS-15 → POS-16 → BUS-43 → BUS-44 / BUS-47`

**Check:** No over-return/refund; posted stock/financial movements reconcile; counted cash/variance and true business date report reconcile; SaaS subscription revenue never mixes into shop sales.

### Journey J-05: Platform subscription control (P1)

`SA-17 → SA-18 → SA-19 → SA-20 → SA-09 / SA-13 → SA-22 → SA-23 → SA-24 → SA-25`

**Check:** Versioned plans and historical terms, prepared request is not marked paid, actual provider/ledger proof and audited reconciliation. Distinguish SaaS payments from customer checkout.

## 5. One-screen-at-a-time completion protocol

For **each ID**, update a single row and short screen note (link a test or commit). Do not claim DONE when only a layout screenshot, empty form, migration or unit test exists:

1. **Pick ID:** confirm owning workspace, role, flow, baseline screenshot, source file and whether API exists.
2. **UX design:** approved exact component hierarchy, default/empty/loading/error/offline/forbidden states, mobile behavior, keyboard/dialog focus and visible location/business context. POS should match the approved image rather than a different generated layout.
3. **Small implementation:** build only the page's real operations (no dead buttons, duplicate services, speculative infrastructure or unrelated CSS); hide truly unsupported functions honestly.
4. **Backend authorization:** enforce platform vs owner vs manager vs cashier, BusinessId/LocationId, subscription entitlement, transaction idempotency and audit where relevant.
5. **Verification:** backend + SQL Server integration + frontend typecheck/build, real authenticated browser journey at **1536×864, 1366×768, 768px and 360px**, keyboard/touch and if relevant printer/payment recovery; compare screenshot with approved target.
6. **Record outcome:** status becomes DONE only after passed tests and product-owner UX acceptance. Record source commit, CI URL, browser evidence and known gaps. **Then** start the next ID.

### Per-screen check record (copy for each accepted ID)

```text
Screen ID:
Route / tab / modal:
Role(s), BusinessId / LocationId:
UX reference image / specific acceptance:
Backend and data contract:
Empty / loading / error / permission / mobile / keyboard states:
Commit:
CI/backend/SQL/frontend proof:
Real browser and 80mm printer/payment proof (if applicable):
Security / tenant boundary:
Reviewer approval + date:
Status: Partial | Missing | Deferred | DONE
```

## 6. Known source-code mismatches to fix first

| Mismatch | Source checked | Correct outcome |
| --- | --- | --- |
| Owner create was present in UI/API | The UI and creation handler have been retired. Provisioning integration tests use the MFA-protected platform endpoint and tenant feature tests seed existing businesses. | P0: verified owner invite and hosted login/provision acceptance |
| Shared sidebar persists in POS | `frontend/web/src/App.tsx` | P0: dedicated cashier shell, no admin sidebar; approved 61/39 design |
| Product-search dropdown instead of approved catalogue cards | `frontend/web/src/CashCheckout.tsx` | P0: real image/category cards, scan/search and exact prices |
| Cash tender inside page instead of approved Payment Popup | `frontend/web/src/CashCheckout.tsx` | P0: accessible modal and safe cash submit/retry |
| Owner dashboard mostly setup actions, not business insights | `frontend/web/src/App.tsx` | P0: real KPI and exception-first dashboard |
| Old three-card workspace gateway | `frontend/web/src/WorkspaceEntry.tsx` (removed) | Code refactored to shared sign-in; visual acceptance and end-to-end verification pending |
| Super Admin eight-menu baseline, but approved montage shows extra illustrative top-level links | `docs/APPROVED_UI_UX.md` and project-approved visuals | Keep eight modules; nest Subscriptions/Payments/Reports under proper groups |
| Development-only cash-sale API | `backend/BusinessSaas.Api/Features/RetailModule.cs` | Do not expose production POS until correct cash/financial/tax tests, rollout and release approval |
| Earlier requirement revisions suggested self-service creation | Historical SRS/UX wording (updated 21 Nov 2026) | Current SRS/UX/roadmap/tracker now reflect DR-001; **backend/UI implementation and tests remain P0** |

## 7. Ordered execution queue (do not jump around)

| Order | ID(s) | Deliverable |
| ---: | --- | --- |
| 1 | **AUTH-01, AUTH-02, AUTH-03, AUTH-04** | One login, server-verified role routing, MFA and session/business retry states |
| 2 | **SA-03 to SA-08** | Platform-only create business, assign owner, provision and owner invitation (backend safe) |
| 3 | **BUS-02, BUS-01, AUTH-11** | Owner sign-in, correct store context and useful premium dashboard |
| 4 | **POS-01, POS-05, POS-06** | Approved full-width photo grid/cart + payment modal |
| 5 | **POS-07, POS-09, POS-10, POS-17, POS-18** | Real sale posting, safe retry/recovery and receipt print |
| 6 | **BUS-06–BUS-08, BUS-10–BUS-15, BUS-17–BUS-18** | Premium shop masters with correct empty/edit flow |
| 7 | **BUS-20–BUS-32** | Purchase/receiving/stock workflow and approvals |
| 8 | **BUS-35–BUS-47, POS-11–POS-16** | Sales history, returns, register, reports |
| 9 | **SA-01–SA-02, SA-09–SA-47** | Finish platform admin tabs, billing, audits and approved later features by priority |
| 10 | **FUT-01–FUT-12** | Deferred unless explicitly re-prioritized |

**Rule:** This is a scope index and execution order, not a promise that each future Family is an independently approved feature. Keep every completed change on `development` and `main` untouched until formally released.


## 29 November 2026 — language foundation verification

[`54b9d7d`](https://github.com/dharmendra1031/business_saas/commit/54b9d7d6c55e5ac9f35bdc1b809aab664e8cbe8e) adds 53 stable built-in English, Hindi and Arabic keys, login/navigation selectors, browser-local preference and document direction. [Auth Browser QA 46237850218](https://github.com/dharmendra1031/business_saas/actions/runs/46237850218) passed login switching, reload persistence and direction checks. Frontend Build passed; complete Retail E2E remains blocked separately. Server-side preferences and language pack publication, complete UI translations, full RTL and localized RDLC are not yet verified. No item is certified Complete.

Current row counts: {"Partial":96,"Pending":36,"Deferred":13}, Complete: 0. Changed to Partial: BUS-55.


## 29 November 2026 — supplier financial acceptance

[Build 46243777439](https://github.com/dharmendra1031/business_saas/actions/runs/46243777439) passed all four jobs on `3b26c5f`, including 10/10 SQL integration tests and the extended real HTTPS browser scenario. Purchase return reduced stock without rewriting the posted receipt or supplier balance; the separate supplier invoice INR 8, linked credit INR 2 and recorded external payment INR 6 reconciled to zero outstanding. Supplier ledger totals, unchanged POS drawer, and non-member rejection of known return/account/ledger paths passed. The previous cash refund/exchange and other integrated scenarios also passed. This is an isolated per-receipt financial workflow, not a real bank payment, supplier reversal, multi-receipt invoice or multi-invoice settlement. Production route gates, staging and remaining financial policies are not certified. No item is promoted to Complete solely from this scenario.
BUS-26 and related supplier account/ledger screens retain Partial status. POS-12 Held Bills remains Pending. Draft status must be visibly distinct from posted and pending-payment status.


## 29 November 2026 — held bill acceptance

[Build 46246442083](https://github.com/dharmendra1031/business_saas/actions/runs/46246442083) and [Auth Browser QA 46246442199](https://github.com/dharmendra1031/business_saas/actions/runs/46246442199) passed on `c97ac28`. The real HTTPS POS hold/resume scenario preserved stock/register, restored the basket and completed the existing cash sale/refund/exchange scenario. The separate SQL-backed API lifecycle passed cancellation, replay and location/tenant isolation. BS-109 and POS-12 are Partial; new browser cancellation/reload regression coverage is not yet verified. No production deployment or cross-device recovery is certified. Held bills are not reservations or payment requests. Payment choice/due date must be selected again. Release remains NO-GO.

Current row counts: {"Partial":97,"Pending":35,"Deferred":13}, Complete: 0.
