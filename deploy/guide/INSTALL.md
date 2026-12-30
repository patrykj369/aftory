<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# Installing Aftory

This guide is for the person who runs the server. [Polska wersja](INSTALL.pl.md). Daily operation and alarms: [RUNBOOK.md](RUNBOOK.md). Safe use, support period and removing data: [SECURITY_INFORMATION.md](SECURITY_INFORMATION.md).

Aftory runs on your own server. Installing it needs no internet connection and no account with us.

## 1. What is in the bundle

`aftory-<version>.tar.gz` unpacks to the installation directory.

| File | What it is |
|---|---|
| `images/aftory-images-<version>.tar` | Container images: `api`, `worker`, `web` and `db` (PostgreSQL 17 with current package fixes). Loaded from this file, without a registry |
| `compose.yaml` | The services: `db`, `migrate`, `api`, `worker`, `web` |
| `.env.example` | All settings with an explanation. `aftoryctl install` makes `.env` from it |
| `aftoryctl` | The tool for everything in this guide |
| `backup.sh`, `restore.sh` | Used by `aftoryctl` |
| `nginx/`, `postgres/`, `tls/` | Web server, database settings, and the place for your certificate |
| `demo/` | A small set of synthetic data to try Aftory with (§7) |
| `sbom/` | SBOMs of the .NET and web libraries and of every image, in CycloneDX |
| `CHANGELOG.md`, `LICENSE.md`, `AFTORY_COMMUNITY.en.md`, `NOTICE.md`, `SECURITY.md`, `VERSION` | Changes, licence, notices, how to report a vulnerability, version |
| `SHA256SUMS` | Checksums of all files. `aftoryctl` checks them before it loads the images |

## 2. Before you start

- **Server:** Linux on x86-64 with Docker Engine, the Compose plugin v2.24 or newer, `bash`, `curl`, `openssl` and `tar`. Docker Desktop and Windows Server are not tested.
- **Size:** 4 cores and 16 GB RAM were measured with 1500 nodes at the default heartbeat, with room to spare. The database grows by about 1.3 GB for every 500,000 heartbeats before old ones are compacted. Use an SSD.
- **Sign-in:** one of these ways, or several.
  - *Accounts in Aftory*, when the company has no identity provider. Nothing to set: an invited person chooses a password of at least 15 characters.
  - *An identity provider* with OpenID Connect, for example Entra ID, Keycloak or Okta. Register a confidential client with the authorization code flow and the redirect address `<AFTORY_PUBLIC_URL>/api/v1/auth/callback`, and fill in `AFTORY_OIDC_*`. There are no accounts with a password then, unless you set `AFTORY_LOCAL_ACCOUNTS=true`.
  - *A Windows domain* (Active Directory). Set `AFTORY_DOMAIN` to its DNS name, for example `firma.local`. People sign in with their Windows login, and somebody with an account in Aftory can link it to theirs under **Password and sign-in** in the account menu. Aftory needs no service account in the domain. A domain controller must accept LDAPS (port 636) with a certificate for its name; put your own authority's certificate in `tls/ca/` (§3).
- **Address:** a DNS name and a TLS certificate for it, or your own reverse proxy with TLS (§3).
- **Outgoing traffic:** only to your identity provider or domain controllers, if you use them. Optional features need more, each listed in §5.
- **Licence:** Aftory is not free for every company. `LICENSE.md` says which use is free for everyone. Other companies need the Community licence (free, up to 10 active installations, confirmed by email: `AFTORY_COMMUNITY.en.md`) or a paid one. The contact is in `NOTICE.md`.

## 3. TLS

| `AFTORY_WEB_MODE` | When | What to do |
|---|---|---|
| `https` (default) | Aftory takes the traffic itself | Put the certificate in `tls/tls.crt` (full chain, your server's certificate first) and the key in `tls/tls.key`. The key must belong to uid 101 with mode 600. `aftoryctl install` does that when run as root, otherwise it prints the command. Port 80 redirects to 443 |
| `http` | Behind your own TLS proxy | Send the traffic to `AFTORY_HTTP_PORT` and set the header `X-Forwarded-Proto: https`. Do not make this port reachable past the proxy: use `AFTORY_BIND_ADDRESS=127.0.0.1` when the proxy is on the same machine |

**Your own certificate authority.** If your identity provider, Dependency-Track, Jira or mail relay uses a certificate from an authority of your company, put the certificate of that authority (PEM, `.crt`) in `tls/ca/` and run `docker compose restart api worker`. Aftory then trusts it next to the public ones. Checking certificates cannot be turned off.

To renew the certificate, replace both files in `tls/`, keep their owner, and run `docker compose restart web`. With another `AFTORY_HTTPS_PORT` than 443 the redirect does not apply: people open `https://…:<port>` directly.

## 4. Install

```bash
sha256sum -c aftory-0.1.0.tar.gz.sha256          # the checksum comes from the download page
tar -xzf aftory-0.1.0.tar.gz && cd aftory-0.1.0  # this becomes the installation directory, e.g. /opt/aftory
./aftoryctl install      # writes .env with generated passwords, then lists what is still missing
vi .env                  # AFTORY_PUBLIC_URL; with an identity provider also AFTORY_OIDC_AUTHORITY, _CLIENT_ID and _CLIENT_SECRET
cp /path/cert.pem tls/tls.crt && cp /path/key.pem tls/tls.key
sudo ./aftoryctl install # loads the images, starts, waits until everything is healthy
./aftoryctl create-tenant acme "Acme Software" Anna Nowak anna.nowak@acme.example   # prints an invitation for this first administrator, valid once
```

The administrator opens the invitation (`https://…/invite#token=…`), sets a password or signs in through your identity provider, and joins. A login other than the e-mail address goes last in the command. Everybody else is invited in the application in the same way: an administrator gives their name, address and login, and they only set a password, and roles are changed there too. An administrator does not approve assessments: that takes the role Security manager, which one person in a small team can hold as well. Creating an organisation does not make you a member of it.

**Mail.** Aftory shows every invitation and link on the screen. To e-mail them as well, an administrator sets up a mailbox under **Settings → Mail**; it is saved once your mail server takes a test message. You can also set one mail server for the whole installation, `AFTORY_ALERT_SMTP_*` in `.env`. It has to offer STARTTLS on port 587, 25 or 2525. Microsoft 365 is switching off SMTP sign-in with a password, so use a relay there.

**A lost password.** An administrator gives the person a one-time link under **Settings → Members** with the button "Link for a new password". If the only administrator lost theirs, or the person belongs to several organisations, `./aftoryctl password-link <e-mail>` prints the link. After five wrong attempts in a row the account waits 1 to 15 minutes; after a hundred it needs a new password.

**A Windows domain.** After setting `AFTORY_DOMAIN`, run `./aftoryctl up` and `./aftoryctl domain-check`. It tries each controller without anybody's password and says what is wrong: the name, the connection or the certificate. When the certificate is for the server's name only, list the servers in `AFTORY_DOMAIN_CONTROLLERS`. A Windows login alone gives no access: a person joins with an invitation, or gets roles from a domain group under **Settings → Members**. Keep one administrator with a password in Aftory, for the day the domain does not answer.

**Where the package comes from.** The checksum shows that the download is complete. To check also that the package was built from the Aftory repository, run this on a computer with internet access and [GitHub CLI](https://cli.github.com) before you unpack it:

```bash
gh attestation verify aftory-0.1.0.tar.gz --repo patrykj369/aftory --signer-workflow patrykj369/aftory/.github/workflows/release.yml
```

**Keep a copy of `.env` in a safe place, apart from the database backups.** It holds the database passwords, the OIDC client secret and `AFTORY_DATA_PROTECTION_KEY`. Without that key, a restored Aftory ends all sessions, the passwords of accounts in Aftory stop working (a link as above sets new ones), and the API keys of integrations must be entered again. Never put `.env` in a repository or a ticket.

The API and the worker use their own database accounts, which cannot read past the limits of an organisation. To change their passwords, put new values in `.env` (`AFTORY_DB_API_PASSWORD`, `AFTORY_DB_WORKER_PASSWORD`) and run `./aftoryctl up`.

Finish with `./aftoryctl smoke` (§7) and set up daily backups ([RUNBOOK.md](RUNBOOK.md) §3).

## 5. Optional features

All of them are off until you set them in `.env`. The file explains every setting. Apply a change with `./aftoryctl up`.

| Feature | Settings | Traffic to allow |
|---|---|---|
| Dependency-Track and Jira | The addresses in `AFTORY_DEPENDENCY_TRACK_URL_1` and `_2`, `AFTORY_JIRA_URL_1` and `_2`. An administrator of the organisation then connects under **Settings → Integrations** | `api` and worker to these servers |
| Following public advisories (OSV, NVD, Microsoft, CISA KEV) | `AFTORY_ADVISORY_*` | Worker to the hosts in `AFTORY_ADVISORY_HOSTS`. Nothing about your products is sent. Without internet, use a local copy of the files |
| Mail for the whole installation, and alerts by SMS | `AFTORY_ALERT_SMTP_*`, `AFTORY_MAIL_ALLOWED_HOSTS`, `AFTORY_ALERT_SMS_*` | `api` and `worker` to your mail relay and SMS gateway |
| Notices to customers | `AFTORY_COMMS_*`, with the mail server above or the mailbox of the organisation | As above. Nothing is sent without a person's approval |
| Messages to Slack, Teams or your own receiver | `AFTORY_WEBHOOK_HOSTS` | Worker to these hosts |
| Public form for vulnerability reports | `AFTORY_PUBLIC_REPORT_FORM=true` | People from outside must reach `/report/*`, `/assets/*` and `/api/v1/public/*`, and nothing else |
| A page where a customer sees its own data | `AFTORY_CUSTOMER_PORTAL_*` | Worker to the portal, a separate small server. Customers never connect to Aftory. See `INSTALL.md` in the bundle `aftory-portal-<version>` |
| AI | `AFTORY_AI_*` | Worker to your own model server or to the addresses you list |

**The public form behind another proxy.** The limit of 5 reports an hour counts per address that the `web` container sees. Behind your own proxy or NAT that is one address for everybody: limit the traffic there, and raise `AFTORY_PUBLIC_REPORTS_PER_HOUR` and `AFTORY_PUBLIC_REPORT_VIEWS_PER_MINUTE`.

**Signing in behind another proxy.** The limit on password attempts (`AFTORY_PASSWORD_ATTEMPTS_PER_MINUTE`, 30 by default) counts per address in the same way. Behind your own proxy everybody shares it: raise it for a larger company, so that one person's mistakes do not make others wait.

**AI.** Aftory works fully without it. You decide what is possible on this server; each organisation then chooses for itself. For a model on your own machine, set `AFTORY_AI_LOCAL_*` and the network it is in (`AFTORY_AI_LOCAL_NETWORKS`). Outside services work only at the addresses in `AFTORY_AI_EXTERNAL_ENDPOINT_1` to `_3`, with the organisation's own key, a monthly limit, and its consent to the categories of data that are sent.

**Settings without a name in `.env`** go into `advanced.env` ([RUNBOOK.md](RUNBOOK.md) §5).

## 6. Upgrading and going back

```bash
tar -xzf aftory-0.2.0.tar.gz -C /tmp
cd /opt/aftory && ./aftoryctl upgrade /tmp/aftory-0.2.0
```

`aftoryctl` checks the new bundle, **makes a backup**, keeps the current files in `.previous/`, starts the new version and verifies the data. Your `.env`, `advanced.env`, certificates and `postgres/local.conf` stay as they are. New passwords and keys are generated. Other new settings have safe defaults: compare your `.env` with the new `.env.example`.

- **If anything fails after the backup, `aftoryctl` goes back by itself** to the previous version and its data.
- **If you find a problem later,** run `./aftoryctl rollback --yes`. Everything written since the upgrade is lost, because an older version cannot work with a newer database.

Aftory does not look for new versions on the internet. Follow the place you downloaded it from. After an upgrade, administrators see what changed under **Settings → Version and changes**.

## 7. Checking, trying out, removing

### Smoke test

`./aftoryctl smoke` after the installation and after every upgrade. The exit code is the number of failed checks.

| Check | What it means |
|---|---|
| `api`, `worker` and `web` healthy | The containers run and answer |
| Ready through the web container | The way from the web server to the database works |
| API refuses a request without sign-in | Signing in is required |
| HSTS, certificate valid for 14 more days | Only in `https` mode |
| Verify | Database schema, protection of the history and stored documents are consistent |
| Alarms | Nothing in [RUNBOOK.md](RUNBOOK.md) §2 needs attention |
| Backup younger than 26 hours | Backups really run |

Check by hand once: signing in, accepting an invitation, signing out, and that an account without an invitation sees no data.

### Trying it with synthetic data

The demo has three builds of a small application, two of them with a vulnerable library, and four customers with five servers. Use a separate organisation for it.

1. `./aftoryctl create-tenant demo "Demo" <first name> <last name> <e-mail>` with your own data, then open the link and accept the invitation. Under **Settings → Members**, use **Change access** to give yourself the role Security manager as well: only this role approves assessments.
2. **Products:** add a product with the identifier `lab-app`.
3. `./aftoryctl demo prepare ./demo-out`, then import the three CSV files under **Installations**.
4. **Settings → Integrations:** add two sources: “Demo pipeline” (type Pipeline, data Pipeline) and “Demo collector” (type Collector, data Running version). On the page of each, select the installations of customers A, B and C under Scope (one source covers at most 1000 installations and servers; add another source for the rest), press Activate under Status, and issue a credential under Connection. Leave D without a source on purpose. Copy both tokens.
5. `./aftoryctl demo send` asks for the two tokens and does not store them. If your certificate comes from an authority this machine does not know: `AFTORY_DEMO_CACERT=tls/ca/<file>.crt ./aftoryctl demo send`.
6. In the releases b101 and b103, import `demo/findings/lab-app-b101.json` and `lab-app-b103.json`.
7. Assess GHSA-5crp-9r3c-p9vr and approve each assessment: b101 and b103 are affected, b102 is fixed. No scanner reports anything for b102, so type the identifier under **Assess a vulnerability not on the list**. “Fixed” needs an evidence reference, for example “SBOM revision 1, Newtonsoft.Json 13.0.1”.
8. **Vulnerabilities:** check GHSA-5crp-9r3c-p9vr.

The result: A is fixed. B is affected, because one of its two servers still runs the old build. C is affected although it reported the fixed version number, because the file that runs there is another one. D is unknown, never “not affected”, because nothing reports from there. From here you can open a campaign and see which evidence is missing.

Observations from running code are valid for 24 hours, so the next day the demo shows outdated evidence. That is how it should be.

### Removing an organisation

1. Export what must be kept, and revoke the links given to customers. Wait until each link shows as revoked: later Aftory cannot do it any more.
2. `./aftoryctl purge-tenant <slug>` asks for the slug again, makes a backup, and removes **all** data of the organisation, including its history and documents.
3. Older backups still contain the organisation. Delete them, or let them expire under your own policy. The backup from step 2 is the only way back.

To remove Aftory completely: `docker compose down --volumes` in the installation directory, then delete the directory and the backups. **This deletes all data.**

## 8. Limits

- One server. There is no high availability and no database replication.
- You renew the certificate yourself.
- The bundle carries no cryptographic signature yet. Compare its SHA-256 checksum with the one on the download page.
