# 8. Paddle for payments; billing self-service in Paddle's hosted customer portal

Status: accepted · 2026-12-16 (closes build plan 7.4.1)

## Context
Phase 7 needs sandbox payments, and guide 08 left the provider open (Paddle or Stripe). Learners who pay also
need to manage their subscription: payment method, invoices, cancellation. Building that UI
ourselves means handling card updates, proration and tax documents, which is a lot of work and risk for a
learning project.

## Decision
- **Paddle** (merchant of record: it handles sales tax). Sandbox only until we deliberately go live.
- **Upgrade** runs Paddle.js checkout from the web app with the public client token (7.4.2).
- **Everything after the purchase happens in Paddle's hosted customer portal**: payment method, invoices,
  cancellation. `/me` shows a "Manage billing" link to the portal URL from the Paddle dashboard
  (`PADDLE_CUSTOMER_PORTAL_URL`, public; sandbox and live URLs differ). CodeBench builds no billing screens.
- **One paid plan (Pro), so no plan changes.** Upgrades/downgrades between paid plans in the portal need product
  collections and an authenticated portal session, which a plain link doesn't give. A second paid tier (guide 08's
  `PADDLE_PRICE_PRO_PLUS`) would reopen this ADR.
- The signed webhook (`POST /webhooks/paddle`) is the only thing that changes `User.Plan`: subscription created /
  activated → Pro; canceled, or past due beyond Paddle's retries → Free. It answers **200** to every verified
  notification, applied or ignored: Paddle treats any other status (204 included) as a failed delivery and retries.
  The portal never talks to our API.

## Consequences
- No card data, invoices or tax logic in CodeBench. The API keeps the server key and webhook secret (never
  the browser, RA-05); the web app gets only the client token and the portal URL.
- The plain portal link asks the learner to sign in to the portal by email. If that becomes annoying,
  a later slice can create an authenticated portal session through Paddle's API (needs the Paddle customer
  id stored on `User`). Not needed now.
- Stripe rows in guide 08 stay as the documented alternative, unused.
