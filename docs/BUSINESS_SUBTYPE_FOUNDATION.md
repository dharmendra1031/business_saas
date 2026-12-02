# Business subtype foundation

This batch is classification only. The existing BusinessType capability and release policies remain authoritative.

- Existing businesses retain their BusinessTypeId and a null BusinessSubtypeId; no backfill guesses are made.
- The optional composite foreign key enforces that any assigned subtype belongs to the same main business type. Code uniqueness is scoped to the parent.
- 69 classifications across all 15 main business types are seeded with stable numeric identities. The original 20 Retail and six Food & Restaurant classifications are unchanged. The 14 unsupported types remain Coming Soon. A subtype's active classification does not enable its parent.
- No provisioning API/UI, starter template mapping, billing mode, product identity, POS, payment, inventory or printing behavior changes are included.
- Future assignment endpoints must validate active subtype and parent eligibility, preserve idempotency, authorize platform operators and record audit events.
- The migration is additive. Take and verify a production backup before an approved deployment; destructive downgrade is blocked. Do not deploy until existing regression suites and SQL migration tests pass.
