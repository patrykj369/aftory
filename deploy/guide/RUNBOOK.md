<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# Running Aftory

For the person who runs the server. [Polska wersja](RUNBOOK.pl.md). Installation, upgrades and removal: [INSTALL.md](INSTALL.md). Run every command in the installation directory.

## 1. Every day

| Command | What it does |
|---|---|
| `./aftoryctl status` | Containers, their health and the alarms from §2. Exit code 0 is fine, 1 a warning, 2 critical: use it in cron or in your monitoring |
| `./aftoryctl logs [service]` | Logs of `api`, `worker`, `web` or `db`. JSON lines, at most 5 files of 20 MB per service. No tokens or passwords in them |
| `./aftoryctl backup` | A backup (§3) |
| `./aftoryctl verify` | Checks the database schema, the protection of the history, and every stored document against its checksum |
| `./aftoryctl up`, `./aftoryctl down` | Start and stop. The data stays |

Docker restarts a service that crashes. For your own monitoring inside the network, the `api` container answers `GET /health/operations` with the same alarms as JSON (HTTP 200 when all is well, 503 otherwise). From outside this address gives 404 on purpose.

## 2. Alarms

| Alarm | What happened | What to do |
|---|---|---|
| `worker_silent` (critical) | The worker has not reported for 2 minutes. No assessments, imports, alerts or scheduled reports are made. Pages still work and still treat old evidence as expired | `./aftoryctl logs worker`, then `docker compose restart worker` |
| `job_queue_lag` | A task has waited over 5 minutes | Check that the worker runs. A large import takes a while and the alarm goes away with it |
| `jobs_dead_lettered` | A task used up all its attempts. Nothing is retried silently | The reason is in the worker's log. Remove the cause, then repeat the task |
| `outbox_lag` | An event has waited over 2 minutes to be assessed | Normal after an outage, when all collectors report at once. If it stays: send heartbeats less often, or add a worker (§5) |
| `outbox_quarantined` | An event failed on every attempt | Report it as a bug, with the message number from the worker's log. An assessment may be missing |
| `dependency_track_stale`, `dependency_track_failing` | No successful synchronisation, or the last one failed | See the error under **Settings → Integrations**. Usually the server is unreachable or the key has expired. Earlier findings stay |
| `ingest_rejections` | Over 20% of the events in the last hour were refused | See the source under **Settings → Integrations**: a scope that is too narrow, a revoked token, or a wrong clock on the reporting server |
| `advisory_source_stale`, `advisory_source_failing` | Public advisories have not arrived for 3 hours, or the last download failed | See the error under **Settings → Vulnerability sources**. Usually your firewall, or a host missing in `AFTORY_ADVISORY_HOSTS`. Aftory tries again by itself and loses nothing |

These alarms are for you. Organisations set up their own alerts in the application. They cannot tell you that the worker has stopped, because the worker sends them.

## 3. Backups

```bash
./aftoryctl backup                       # to AFTORY_BACKUP_DIR, by default ./backups/aftory-<UTC time>/
./aftoryctl restore <directory> --yes    # replaces the current data; there is no way back
```

A backup holds the database and all original documents, with a manifest of checksums. Neither part is enough without the other. It is made while Aftory runs.

- **Every day**, for example from cron: `15 2 * * * cd /opt/aftory && ./aftoryctl backup`. Old backups are not deleted for you.
- **On another machine.** Copy the backups away from the server. They contain the data of every organisation, so protect them like the database. Set `AFTORY_BACKUP_GPG_RECIPIENT` to encrypt them.
- **`.env` separately.** Backups do not contain `AFTORY_DATA_PROTECTION_KEY`. Without it, a restored Aftory ends all sessions and the API keys of integrations must be entered again.
- **Try a restore** before you need one, on another machine: install the same version, put the saved `.env` in place, and restore.

`restore` checks the manifest, stops the application, replaces the database and the documents, starts it and compares the number of records with those at the time of the backup. A difference is an error, not a warning. In our test, 1.3 GB of data took 17 seconds to save and 20 seconds to load.

## 4. What Aftory deletes by itself

An application that reports every 15 minutes leaves 96 records a day, and most of them say the same. Once a day, the worker removes the middle of such a series when it is **older than 90 days**. The first and the last record of the series stay, and so does every change, everything a report or an assessment points to, all deployments, and the audit log. You can still see from when to when a server ran a release.

Nothing else is deleted on its own. To keep every record, for example during an investigation, or to change the time, use `advanced.env` (§5):

```
Retention__Enabled=false
Retention__CompactAfterDays=180
```

## 5. Size and speed

- **One worker is enough** for 1500 nodes at the default heartbeat. Add another one with `AFTORY_WORKERS=2` and `./aftoryctl up` when `outbox_lag` keeps coming back in normal work. In our test on 4 cores, two workers were 1.6 times and three workers 2 times as fast as one.
- **Heartbeat first.** A heartbeat every minute is 15 times the work of the default one, and rarely tells you more.
- **One source** may send 600 events a minute. If thousands of servers report through a single token, raise `Ingest__EventsPerMinute`, or give them several tokens.

**Database.** `postgres/aftory.conf` fits a server with 16 GB RAM and an SSD. For another size, write your values to `postgres/local.conf` and run `docker compose restart db`: `shared_buffers` about a quarter of the memory, `effective_cache_size` about half. Upgrades keep `local.conf`. Never turn off `fsync`, `full_page_writes` or `synchronous_commit`: a power cut could then destroy the data.

**Settings without a name in `.env`** go into `advanced.env`, a file you create next to it (mode 600), one `Name=value` per line. The `api` and `worker` containers read it, and upgrades keep it. `.env` wins where both set the same thing. Apply with `./aftoryctl up`. Besides the ones above, the limits of the alarms may be useful, for example `Operations__OutboxLag=00:05:00`.

## 6. When something does not arrive

| What | Where to look |
|---|---|
| Alerts by e-mail or SMS | **Settings → Alerts and notifications** shows which channels are set up and how many messages failed in the last 7 days. Each alert shows the reason. The test message in **Settings → My alert channels** checks the whole way |
| Invitations and links by e-mail | The screen says why a message did not go out. An administrator checks the mailbox under **Settings → Mail** with a test message. `AFTORY_PUBLIC_URL` must be set, or links stay on the screen |
| Notices to customers | The messages of the notice show the state of each one. `unknown` means that the connection broke during sending: ask the recipient before you send it again |
| Messages to Slack, Teams or your own receiver | The webhooks in **Settings → Alerts and notifications** show failed ones. Then check the firewall of the `worker` container and `AFTORY_WEBHOOK_HOSTS` |
| The customer's page | The reason is next to each link, for example `unreachable` or `token`. Aftory sends the data again by itself |
| Integrations, sign-in or mail with a certificate error | The server uses a certificate from your own authority: see [INSTALL.md](INSTALL.md) §3 |
| Signing in with a Windows login | `./aftoryctl domain-check` says whether a controller is reachable and its certificate trusted. While the domain is down, an administrator with a password in Aftory still signs in, and `./aftoryctl password-link <e-mail>` gives somebody with a linked account a password again |
| AI | **Settings → AI** gives the reason for each feature: no adapter, no consent, a used-up limit. `egress_refused` means an address outside the networks you allowed, `model_missing` a model that is not on the server. After 5 failures in a row, Aftory waits 5 minutes. Prompts and answers are never in the logs |

If you need help, send the version, the output of `./aftoryctl status` and the log lines around the problem. Never send `.env`, a backup, or the names of your customers.
