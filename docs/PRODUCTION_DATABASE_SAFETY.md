# Production database safety

**Status:** Operator checklist only. A real production backup, restore and migration rehearsal has **not** been performed.

Use a private SQL Server staging environment and approved backup destination. Do not commit database backups, connection strings, passwords or certificates to Git.

## Before a release

1. Confirm the target branch/commit, database name, migration plan and a rollback decision-maker.
2. Stop business writes for schema changes that require downtime. Test the same migration script on a **restored staging copy** first.
3. Create a full backup and verify it. Store a protected copy off the application VPS.
4. Generate and review the idempotent EF script from the repository root:

   ```powershell
   dotnet ef migrations script --idempotent --project backend/BusinessSaas.Api --startup-project backend/BusinessSaas.Api --output retail-migrations.sql
   ```

   Review any destructive statements before applying the script with an authorized SQL operator. Do not enable automatic production migration or edit an already-applied migration.

5. Apply the approved script to the intended database, verify schema and tenant/business counts, then deploy the matching API/web build. Check `/api/ready` and run scoped smoke tests before accepting live traffic. Readiness requires the SQL Server migration history to match the running binary, rejecting both missing and unexpected migration IDs. It is not a full schema or data-integrity audit.

### Financial schema rollback

Do not run destructive EF downgrade scripts for posted inventory valuation, pricing and discount history. Some existing Down migrations remove financial snapshot columns. Do not edit already-applied migrations. Prefer a tested forward correction. If a restore is approved, first stop writes, preserve the current database and transaction logs, reconcile transactions after the backup point, and restore to a separate verified database before a controlled cutover. A previous binary must not be placed in service against an incompatible newer schema. Rehearse on a restored staging copy and obtain operator approval; CI backup/restore alone does not certify an actual merchant database upgrade.

## Backup and restore rehearsal (SQL Server)

Illustrative T-SQL; replace database, file path and logical filenames with **verified actual values**. The SQL Server service account needs access to these paths.

```sql
BACKUP DATABASE [BusinessSaasProd]
TO DISK = N'D:\SqlBackups\BusinessSaasProd_YYYYMMDD.bak'
WITH INIT, CHECKSUM, STATS = 5;

RESTORE VERIFYONLY
FROM DISK = N'D:\SqlBackups\BusinessSaasProd_YYYYMMDD.bak'
WITH CHECKSUM;

RESTORE FILELISTONLY
FROM DISK = N'D:\SqlBackups\BusinessSaasProd_YYYYMMDD.bak';
```

After inspecting the logical file names, restore to a **different staging database**, never over the production database:

```sql
RESTORE DATABASE [BusinessSaasRestoreTest]
FROM DISK = N'D:\SqlBackups\BusinessSaasProd_YYYYMMDD.bak'
WITH MOVE N'<actual-data-logical-name>' TO N'D:\SqlData\BusinessSaasRestoreTest.mdf',
     MOVE N'<actual-log-logical-name>' TO N'D:\SqlData\BusinessSaasRestoreTest_log.ldf',
     CHECKSUM, RECOVERY;

DBCC CHECKDB([BusinessSaasRestoreTest]) WITH NO_INFOMSGS;
```

Test access with a restricted staging account; compare business/member counts and stock balances to the source snapshot. Record the recovery time, data-loss window and evidence of a successful restore. `RESTORE VERIFYONLY` alone is **not** a restore test.

## Operational requirements before go-live

- Assign a scheduled backup owner and define recovery-point/recovery-time objectives (RPO/RTO). A daily full backup alone can lose up to a day of transactions.
- Encrypt and access-control backup storage, keep off-host copies and periodically rehearse restoration.
- Configure HTTPS, protected secrets and a persistent encrypted ASP.NET Core Data Protection key ring. Production and Staging HTTP hosts now reject startup without `DataProtection:KeyDirectory`, its certificate path/password, an existing key directory, a successful protection/unprotection round trip and a persisted key file. Provision the protected directory and certificate before starting the host; offline owner bootstrap/recovery retains its existing behavior. Non-development `/api/ready` continues to check the key ring and database readiness after startup. Confirm the mount is writable, protected and retained across deployment. The isolated CI production-host restart test reuses the same authentication cookie across two processes; real server permissions, certificate rotation and shared storage across nodes still require operator acceptance.
- Login is limited to 30 attempts/minute and development registration to 10 attempts/minute per server-observed remote IP. Limits are **per app instance**, not shared across servers. Behind a reverse proxy, configure an explicit trusted-proxy/forwarded-header policy before using client IPs; never trust arbitrary `X-Forwarded-For` request headers. Shared office/NAT IPs may also share a quota.
- Monitor `/api/health` (process alive) separately from `/api/ready` (DB reachable; migrations applied).
- Confirm administrator-controlled account creation, authorization, concurrent write tests, deployment rollback and production monitoring before allowing actual merchants. Public registration is disabled. The platform owner creates credentials directly, records an approval reason, and shares the password privately with the intended account holder. No SMTP or invitation link is needed. Administrative account approval is not mailbox verification. The obsolete invitation table is removed by the reviewed AdminManagedAccounts migration; prior migration files and PlatformAuditEvents remain. Back up before migration. Owner and staff password resets rotate the security stamp, invalidating previous sessions on their next authenticated request. Staff activation/deactivation is available for exclusively assigned staff accounts; legacy multi-business identities require separate operator review rather than a cross-tenant reset.

The Build workflow now includes a disposable SQL Server backup/restore rehearsal after real browser acceptance. It backs up the populated CI database with checksums, verifies and restores it to a separate CI database, runs DBCC CHECKDB, and compares all user tables and their rows, including migration history and posted financial/stock records. The test must pass in CI before it counts as evidence. It never uploads backups or runs against a merchant database. See [retail-ci-restore.sql](../scripts/retail-ci-restore.sql).

This does not prove production recovery: actual off-host encrypted storage, retention, credentials, transaction-log backup policy, restore onto the intended staging server, application restart and measured RPO/RTO still require operator acceptance.

## Retail release configuration

Keep the application environment as Production (or Staging for isolated rehearsal). The default `RetailRelease:Enabled=false` keeps the previous restricted host behavior. For an approved Retail release, set the following environment variables before startup and restart the process when changing them:

```text
RetailRelease__Enabled=true
RetailCashRegister__OpeningEnabled=true
RetailCashRegister__LinkingEnabled=true
RetailCashRegister__ClosingEnabled=true
```

The released host rejects incomplete cash lifecycle settings at startup. Credit posting also requires collections; exchanges and credit returns require return posting. Other existing capabilities remain explicitly controlled by their existing flags; do not enable an unapproved business workflow merely to pass readiness. Physical RDLC printing still requires a supported Windows host and acceptance of the actual printer. Keep live payment disabled until separately approved. Never use Development or RetailAcceptance as a live-host workaround.


### FOOD-01 / Without Stock release (verified CI baseline 92ec5a1)

In addition to the Retail cash lifecycle switches above, the exact configuration exercised by the successful isolated Production-mode browser run is:

```text
ASPNETCORE_ENVIRONMENT=Production
DOTNET_ENVIRONMENT=Production
RetailInventory__UntrackedEnabled=true
RetailInventory__UntrackedCheckoutTestEnabled=false
RetailReturns__PostingEnabled=true
RetailExchanges__PostingEnabled=true
RetailCredit__PostingEnabled=true
RetailCredit__CollectionsEnabled=true
RetailCredit__ReturnsEnabled=true
RetailSales__AlternateUnitsEnabled=true
Payments__Enabled=false
Payments__AllowLive=false
Razorpay__Mode=Test
```

Credit and alternate units are enabled here to reproduce the tested scope; any deliberately narrower merchant release requires its own acceptance. Both release switches default to false in source control. Set deployment secrets outside Git. The test-only switch must never be enabled on a Production or Staging host. Untracked activation requires the Retail release, cash return/exchange settings and credit return when credit posting is enabled. Treat these settings as startup configuration; restart after approved changes. Do not turn off the Untracked switch as an emergency rollback after posting non-stock transactions: historical reversal paths require the enabled policy. Pause new provisioning using the platform controls while preserving existing tenant operations; review transaction history and a forward recovery plan before changing host release settings.

After the approved staging rehearsal, the MFA-verified platform owner may set the Food & Restaurant release state to Available, limited to FOOD-01. Do not change the parent classification, subtype ID 101, or activate other subtypes. Existing business access is separate from the new-provisioning pause. Validate that the eligibility list offers only Food & Snacks Shop under that parent.

Operator sign-off remains mandatory before live merchant deployment:

| Gate | Evidence required on intended staging/production infrastructure |
| --- | --- |
| Release identity | Approved commit, build hash, Windows hosting/runtime, real SQL Server target, exact environment and approved flags |
| Database | Reviewed migration script, verified off-host backup and separate restore, measured recovery time and recovery point, migration history and reconciliation |
| Transport and secrets | Valid HTTPS certificate/renewal, restricted SQL credentials, protected key ring/certificate and access permissions, trusted proxy policy if applicable, allowed host configuration |
| Security | Staging preflight, MFA and role/location/tenant checks, no public signup, no live payment, restart with persisted keys |
| Operational acceptance | Real scanner and A4/80mm printer tests, representative concurrent load, monitoring/alerting, support and rollback owner |
| Release approval | Recorded operator decision; no merchant activation until all applicable gates pass |

CI evidence: [Build 46872100355](https://github.com/dharmendra1031/business_saas/actions/runs/46872100355). This proves isolated test-host transactions and database recovery, not the intended merchant server or hardware.

## Staging measurement before deployment

Use [API Performance Baseline](PERFORMANCE_BASELINE.md) on an isolated staging system with synthetic users and records. Capture the API commit and SQL Server environment. Do not use merchant credentials or point the smoke script at production; a passing localhost test is not a production load test.

## Read-only staging preflight

When the API is deployed as `Production` or another non-development environment **against an isolated staging SQL Server**, run:

```powershell
node scripts/staging-preflight.mjs http://127.0.0.1:5080
```

For a remote **HTTPS staging** hostname, set `BS_SMOKE_REMOTE_STAGING=yes` and pass the staging base URL. Never use a production hostname without operational approval. The script checks `/api/health`, `/api/ready`, no-store and browser security headers, and that `/api/auth/options` reports signup disabled. It does **not** confirm backup durability, restore success, IIS permissions, HTTPS certificate renewal, or real-world capacity.
