# Security

## What is in place (0.1.0)

- Passwords hashed with ASP.NET Core's PasswordHasher (PBKDF2 HMAC-SHA512, 100,000 iterations), compared in constant time.
- After 5 wrong passwords a login is locked for 1, 2, 4 ... minutes, up to one hour. Sign in is also limited to 10 tries a minute per IP address.
- A wrong username takes as long as a wrong password, and both give the same message.
- Sessions: a random 256 bit token in an HttpOnly cookie (Secure when served over HTTPS, SameSite Lax). Only its hash is stored. Sessions end after 12 hours without use or 7 days in total, on sign out, and when the owner switches a login off. Without "keep me signed in" the cookie has no expiry date, so the browser drops it when it is closed; the server rules above apply either way. The app page is sent with Cache-Control: no-store so Back after signing out cannot show earlier screens.
- Requests that change data must carry the `X-Velkora-Request` header and must not come from another site's origin. With no CORS allowed, this blocks cross site request forgery.
- Every permission is checked in the Core services, not only in the browser. Profit is owner only.
- Costing sheets need two people: whoever typed the sheet in can't lock it (except the owner). Locked sheets can't be changed, and stock movements and the ledger stay read only.
- Garage isolation: separate databases, garage chosen by host name only, sessions stored per garage. A test signs in at one garage and checks the session and job ids are useless at the other.
- SQL is parameterised (EF Core). The one place a name is put into SQL (CREATE DATABASE) checks it against a strict pattern first.
- Errors: users see a short message and an error number; details go only to the server log.
- Headers: Content-Security-Policy (self only), X-Frame-Options DENY, nosniff, same-origin referrer.
- Request body limit 2 MB.
- 1.2.0: the Admin position has every right the owner has, including profit and deleting jobs. Give it only to the
  person who runs the system for the garage. Money mistakes are still fixed by reversal, never by editing.
- 1.2.0: deleting a job is owner or admin only, needs a reason, and is refused while the job has money that is not
  reversed. The job is hidden, not erased, and the delete is written to the audit log.

## Not protected yet, and what to do

| Gap | Risk | Plan |
|---|---|---|
| All garage databases use one PostgreSQL login | A bug that picks the wrong database name could read another garage | Before go-live: one PostgreSQL role per garage database |
| No two-step sign in for the owner | Stolen owner password gives full access | Phase 1: TOTP for owner and accounts |
| HTTPS is done by the proxy | If the app is exposed directly, cookies travel in clear text | Bind to 127.0.0.1 only (compose file does), run behind Cloudflare Tunnel |
| Backups not built | Data loss | Phase 1: pgBackRest to Backblaze B2, monthly restore test |
| No dependency or container scanning yet | Known vulnerable packages | Add to the release checklist |
| Security review and claude-security scan not run on this version | Unknown issues | Run before go-live, see TESTING.md |
