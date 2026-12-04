# Unified business identity — staged migration

## Foundation
Existing Businesses rows remain workspaces. No automatic directory, owner creation, subscription, supplier merge or backfill. BusinessIdentifiers is a registry for independently reviewed identifiers only. No public write/search endpoint yet. Formatting is not verification. Unique country/kind/number. FSSAI is linked to a branch of the same business. Regular GSTIN and Udyam are registration/enterprise identifiers, not branch identifiers. Municipal, establishment and vending certificates require an issuing-authority/jurisdiction namespace before enabling. No Aadhaar, OTP or raw document images in this registry.

Sources: https://foscos.fssai.gov.in/public/fbo/open-eligibility/N ; https://udyamregistration.gov.in/Important.aspx ; https://www.udyamregistration.gov.in/Udyam_Verify.aspx ; https://cbic-gst.gov.in/gst-registration-rules.html .

## Target (not implemented)
A canonical business identity independent of enabled workspace and login membership. Current Businesses requires creator, country, business type and workspace settings; do not create fake owners or subscriptions for suppliers. Supplier becomes a tenant-specific relationship to a canonical business; unregistered counterparties receive private provisional records, not verified/public identities. Review identity/workspace migration and preserve existing IDs, invoice, ledger and inventory history. Do not merge solely by names, mobile, address or different document types. Legal enterprises may have several branches and registrations. Never expose tenant-specific financial or contact information. Ownership claim requires separate verified authority, consent and audit; possession of a document number or OTP is not sufficient. No unverified claim reserves a verified identifier.

Before activation: SQL Server concurrent uniqueness, migration reconciliation, tenant security, no-document purchase entry, backup/restore and full regression; approved official verification/manual-review workflow and revocation/merge policy. Keep legacy RetailSuppliers IDs until references are reconciled. Do not assume government API access.
