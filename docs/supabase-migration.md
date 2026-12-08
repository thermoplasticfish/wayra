# Supabase migration and acceptance

## Scope and configuration

Target: Wayra-dev (development only). Hosted migration 20261129033911_create_api_trips is recorded in the repository. No existing Supabase auth users were found before it was applied. Legacy server data is in memory; no export or import has been performed. If any legacy data needs preserving, export it before stopping the running legacy process. This document records the earlier Flutter/Supabase migration; the target Avalonia architecture is in [wayra-mobile-design.md](wayra-mobile-design.md).

In Supabase Dashboard > Integrations > Data API > Settings, enable the Data API; set Exposed schemas to api only (remove public and graphql_public if present), and disable automatic table exposure. Do not grant access to all tables, routines, or sequences. The schema exists in PostgreSQL, but REST schema exposure must be checked separately. The settings are not part of the SQL migration; record and reapply them when creating another environment.

The api.trips table grants authenticated users SELECT, DELETE and INSERT on only destination, start_date, end_date and notes. The owner is assigned by auth.uid(). No UPDATE grant exists because the UI does not edit trips. RLS enforces owner-only access. Database constraints enforce lengths and date ordering. Client validation is not the security boundary.

Use Supabase Flutter 2.18.3 (pinned); dependency lockfile and native dependency artifacts must be refreshed with Flutter tooling. Session persistence uses FlutterSecureStorage with a project-specific key. The SDK handles refresh; transient connection failures should not clear credentials. Explicit invalid sessions must return to login, including from the trip form. No automatic replay after an ambiguous network failure is intended; after a lost save response, refresh the list before retrying because the first insert may already have committed.

## Authentication decisions and roadmap

- Email confirmation may be disabled ONLY for disposable development accounts during migration; verify the dashboard setting and re-enable before real users are permitted. If enabled, signup requires confirmation and the UI tells the user to check email.
- Local sign-out is scoped to the current session/device. Previously issued access JWTs can remain valid until expiry; do not equate refresh-token revocation with immediate access-token revocation.
- Keep refresh-token rotation enabled. Confirm JWT expiry, email/password minimum length (at least 8), rate limits and signup configuration before release. Never log passwords or session tokens.
- Next operational-foundation phase: email verification, password recovery, branded SMTP/email templates, Google/Apple or other selected SSO providers. Configure app link/redirect URLs and allowlists, PKCE, platform bundle IDs and signing, OAuth provider credentials stored server-side, and account-linking behavior; test both OSs. Do not enable deep-link flows without configuring them. Use separate dev and production projects. No SSO or recovery implementation is included here.

## Future trip collaboration (documentation only)

Keep owner_id as the single-owner authority now. Later introduce a trip_memberships table with trip_id and user_id as a composite key, foreign keys, and an explicit role (owner/editor/viewer). Backfill owner memberships, validate consistency and migrate policies in a transaction. Define invitation/acceptance and revocation rules; membership cannot be self-assigned by clients. Prevent privilege escalation and ownership removal without transfer. Use narrowly scoped functions if needed, test for recursive policies and cross-account denial, and add only required privileges. No collaborative features or membership table are implemented.

## Acceptance gates (not yet satisfied)

Hosted test: create two disposable, confirmed development accounts (A and B) using the app or dashboard; verify actual Data API schema exposure, denial of anonymous reads, authenticated create/list/delete, cross-account isolation, owner forgery and UPDATE denial, same-account access through independent sessions, and invalid JWT rejection. Delete test trips after the run and never log tokens.

Manual device checks:
1. Sign in as A on Android and iOS; create a trip on one, refresh on the other; relaunch and check session persistence.
2. Sign out on one device; confirm the other device remains signed in. Sign in as B on the first device; no A trips or A form data should remain. Switch back to A.
3. Turn off connectivity before opening the list, creating and swiping to delete. Expect a recoverable error, no logout, and no disappearance of a trip after a failed deletion. Reconnect and refresh. For an ambiguous save response, refresh before retrying.
4. Test access-token expiry with valid refresh credentials (the operation should recover). Separately revoke the current development session's refresh token and test a save after access JWT expiry. Expect return to login, form closure, no unauthorized write and no crash. Verify temporary refresh network errors keep the session.
5. Verify spring-forward and fall-back date spans, same-day trips, and invalid date/text constraints. Run local calendar tests with a DST-observing timezone.
6. Verify anonymous and cross-account requests are denied and public schema is not exposed using the script. Record the actual HTTP status and test result; do not infer a passing result from an empty schema or RLS metadata.
7. Re-run security advisors and record results. Review the migration and verify application behaviour before merging.

Status at documentation: hosted SQL migration, RLS policies, effective grants and prior security advisor inspection verified. User reports Data API enabled, public not exposed and automatic exposure disabled; dedicated api exposure is unverified. Flutter builds, lockfile regeneration, hosted REST acceptance and device tests have not been executed by this environment.

## Rollback and retirement

Do not drop or reset the hosted database to roll back application code; preserve any new data and use a separately reviewed migration if necessary.
