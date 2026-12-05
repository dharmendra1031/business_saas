# Business subtype foundation

This batch is classification only. The existing BusinessType capability and release policies remain authoritative.

- Existing businesses retain their BusinessTypeId and a null BusinessSubtypeId; no backfill guesses are made.
- The optional composite foreign key enforces that any assigned subtype belongs to the same main business type. Code uniqueness is scoped to the parent.
- 69 classifications across all 15 main business types are seeded with stable numeric identities. The original 20 Retail and six Food & Restaurant classifications retain their identities; FOOD-01 is displayed as Food & Snacks Shop. The 14 unsupported types remain Coming Soon. A subtype's active classification does not enable its parent.
- Starter template mapping, billing mode, product identity, POS, payment, inventory and printing behavior are unchanged.
- Future assignment endpoints must validate active subtype and parent eligibility, preserve idempotency, authorize platform operators and record audit events.
- The migration is additive. Take and verify a production backup before an approved deployment; destructive downgrade is blocked. Do not deploy until existing regression suites and SQL migration tests pass.

## Super Admin management

The existing Business Type Availability page links to subtype management. MFA-verified platform owners can list by parent, add a subtype, edit its name and deactivate/reactivate it, with mandatory audit reasons and stale-edit checks. The permanent code and parent cannot be changed; no delete API exists. These changes never enable a business type or alter existing tenant assignments. Provisioning selection and template mapping remain separate batches.

## Business creation selection

The provisioning eligibility response contains active classifications for provisionable parent types only. The wizard's subtype is optional for backward compatibility and is included in review and exact request recovery. The backend validates parent and active status inside the existing serializable transaction, includes the subtype in replay matching and persists it with the business and audit record. A previously committed exact replay remains recoverable after subtype deactivation. Future existing-business assignment must preserve creation replay semantics. No existing business is automatically classified.
