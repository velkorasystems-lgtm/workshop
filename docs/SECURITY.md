# Security

## What is in place (0.1.0)

- Passwords hashed with ASP.NET Core's PasswordHasher (PBKDF2 HMAC-SHA512, 100,000 iterations), compared in constant time.
- After 5 wrong passwords a login rests for 1, 2, 4 ... minutes, up to one hour. Sign in is also limited to 10 tries a minute per IP address.
- 1.7.2: every failed sign in gets the same message, whether the username is wrong, the password is wrong or the login
  is resting, and a resting login's password is not checked at all. Only someone who types the right password learns
  that a login is switched off. Wrong tries are counted in the database itself, so tries sent at the same moment all count.
- 1.7.2: new passwords need 10 characters and are refused when they are a common one (password, qwerty, the garage's
  name and the like, with or without digits at the end), only digits, a run such as abcdefghij, or one or two characters
  repeated. Existing passwords keep working until they are changed.
- Sessions: a random 256 bit token in an HttpOnly cookie (always Secure outside development, SameSite Lax). Only its hash is stored. Sessions end after 12 hours without use or 7 days in total, on sign out, and when the owner switches a login off. Without "keep me signed in" the cookie has no expiry date, so the browser drops it when it is closed; the server rules above apply either way. The app page is sent with Cache-Control: no-store so Back after signing out cannot show earlier screens.
- Requests that change data must carry the `X-Velkora-Request` header and must not come from another site's origin. With no CORS allowed, this blocks cross site request forgery.
- Every permission is checked in the Core services, not only in the browser. Profit is owner only.
- Costing sheets need two people: whoever typed the sheet in can't lock it (except the owner). Locked sheets can't be changed, and stock movements and the ledger stay read only.
- Garage isolation: separate databases, garage chosen by host name only, sessions stored per garage. A test signs in at one garage and checks the session and job ids are useless at the other.
- SQL is parameterised (EF Core). The one place a name is put into SQL (CREATE DATABASE) checks it against a strict pattern first.
- Errors: users see a short message and an error number; details go only to the server log.
- Headers: Content-Security-Policy (self only), X-Frame-Options DENY, nosniff, same-origin referrer, and from 1.7.2
  Strict-Transport-Security once the garage is reached over HTTPS.
- 1.7.2: forwarded headers are believed only from the proxy on the same machine or private network (or the networks in
  `Proxy:TrustedNetworks`, a comma separated list of networks in CIDR form such as `10.0.0.0/8`; Render needs
  `0.0.0.0/0,::/0`). A forwarded host is never used, so a header can't pick the
  garage.
- 1.7.2: the sign in page can fetch only the two garage logos; the letterheads and the dealer's logo need a signed in user.
- 1.7.2: two database logins on the own server. The owning login creates and upgrades databases; every request runs as
  a limited login that can read and write rows but owns no table, can't create one, can't empty one and can't touch
  triggers, so the guards on the history tables hold even against a bug in the app. Checked on 17 Dec 2026 from the
  catalog: the limited login owns 0 of 73 tables, has no CREATE on the schema and no TRUNCATE or TRIGGER on audit_log.
- 1.7.2: Velkora support login, made only from the server with `support-login` (DEPLOYMENT.md). Shown to the garage in
  Settings, can be switched off or deleted by the owner, every action in the activity log. Running the command again
  gives a new password and signs the old one out; once the owner switched it off or deleted it, the command refuses
  unless `--reactivate` is given, which is logged.
- 1.7.2: an office PC's backup key can only download files that PC has not copied yet, and every download is logged.
- Request body limit 2 MB.
- 1.2.0: the Admin position has every right the owner has, including profit and deleting jobs. Give it only to the
  person who runs the system for the garage. Money mistakes are still fixed by reversal, never by editing.
- 1.2.0: deleting a job is owner or admin only, needs a reason, and is refused while the job has money that is not
  reversed. The job is hidden, not erased, and the delete is written to the audit log.

## Not protected yet, and what to do

| Gap | Risk | Plan |
|---|---|---|
| No two-step sign in for the owner and admin | A stolen owner or support password gives full access | Accepted for the trial by the client (14 Dec 2026). Before go-live: authenticator app codes and recovery codes for owner and admin |
| One database login on the Render trial | A bug could change tables or switch off history guards there | Accepted for the trial. The own server uses two logins |
| Backups are kept on the server disk only | Lost with the server | Choose off-site storage before go-live; until then copy the newest backup off the server weekly |
| HTTPS is done by the proxy | If the app is exposed directly, the Secure cookie is not sent over plain HTTP and signing in fails | Bind to 127.0.0.1 only (compose file does), run behind Cloudflare Tunnel |
| Uploads are read into memory (up to 15 MB) and checked by their first bytes, not scanned for malware | Many large uploads at once use memory; a harmful PDF is stored as it came | Files are only ever sent back as downloads, never run. Add scanning if files from outside the garage are accepted |
| Secret scanning runs on GitHub only | A committed secret is found after the push, not before | The Check workflow runs gitleaks on every push (an organization owned repository needs a GITLEAKS_LICENSE secret) |

## Release checks (1.7.2)

GitHub Actions (`.github/workflows/ci.yml`) runs on every push: web build and `npm audit`, API build, all tests against
PostgreSQL 16, a check that the database model matches its migrations, a check for packages with known vulnerabilities,
and a gitleaks secret scan. Deploy only a commit whose Check is green.

On 17 Dec 2026 the package check found Microsoft.Extensions.Identity.Core 10.0.15 affected by two advisories
(GHSA-fq9x-gv3c-8fxr, high, Unicode normalization denial of service; GHSA-47j5-f64q-w7xc, moderate, passkeys). Updated
to 10.0.16; the check then found no vulnerable packages. The Docker image uses the `10.0` tag, so a new build runs the
patched runtime. `npm audit` found no vulnerabilities.
