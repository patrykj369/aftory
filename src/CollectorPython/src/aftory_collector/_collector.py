# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
"""Observes on a heartbeat and delivers (docs/85 §3). One daemon thread; every error is caught, counted and logged."""

import hashlib
import json
import logging
import os
import platform
import random
import socket
import threading
import time
from collections import deque
from collections.abc import Callable, Mapping
from dataclasses import dataclass
from datetime import UTC, datetime
from typing import Any

from . import _process, _settings
from ._observer import Artifact, Observer
from ._settings import Settings
from ._turn import Turn

METHOD = "collector-sdk-python-v1"
USER_AGENT = "aftory-collector-python/0.1"

LOG = logging.getLogger("aftory_collector")
#: A forked child lets its parent go first; often it lives for a moment only.
_AFTER_FORK = 10.0


@dataclass(frozen=True)
class Status:
    """What the collector did last, for the application's own health page. Never contains the token."""

    enabled: bool
    disabled_reason: str | None
    last_observed_at: datetime | None
    last_delivered_at: datetime | None
    last_failure: str | None
    last_failure_at: datetime | None
    consecutive_failures: int
    queued: int
    dropped: int
    #: Another process of this application runs the same code and reports it.
    standby: bool


class Collector:
    def __init__(self, settings: Settings, observe: Callable[[], list[Artifact]], notes: list[str], started: float = _process.STARTED,
                 turn: Turn | None = None) -> None:
        self.settings = settings
        self._observe, self._notes, self._noted = observe, notes, 0
        self._started = datetime.fromtimestamp(started, UTC)
        self._turn = turn or Turn()
        self._reset(0.0)

    def _reset(self, first_after: float) -> None:
        self._gate = threading.Lock()
        self._stopped = threading.Event()
        self._thread: threading.Thread | None = None
        self._queue: deque[tuple[bytes, str, list[str]]] = deque()
        self._first_after = first_after
        self._observed: datetime | None = None
        self._delivered: datetime | None = None
        self._failure: str | None = None
        self._failure_at: datetime | None = None
        self._failures = self._dropped = 0
        self._standby = False

    @property
    def status(self) -> Status:
        with self._gate:
            return Status(self.settings.enabled, self.settings.disabled_reason, self._observed, self._delivered, self._failure, self._failure_at,
                          self._failures, len(self._queue), self._dropped, self._standby)

    def _start(self) -> None:
        self._thread = threading.Thread(target=self._run, name="aftory-collector", daemon=True)
        self._thread.start()

    def _after_fork(self) -> None:
        """In the child: threads do not survive a fork, and what is queued is the parent's to send."""
        self._turn.give_up()
        self._reset(_AFTER_FORK)
        self._start()

    def stop(self) -> None:
        """Ends the reports of this process. An application need not call it: the thread never holds the interpreter up."""
        self._stopped.set()

    def _run(self) -> None:
        s = self.settings
        LOG.info("Aftory collector reports node %s of installation %s to %s every %g s.", s.node, s.installation, s.origin, s.heartbeat)
        next_observation = time.monotonic() + self._first_after
        while not self._stopped.is_set():
            try:
                if time.monotonic() >= next_observation:
                    next_observation = time.monotonic() + s.heartbeat
                    self.observe()
                retry = self.deliver()
                wait = next_observation - time.monotonic()
                self._stopped.wait(max(0.0, wait if retry is None else min(wait, retry)))
            except Exception as e:  # noqa: BLE001 - a bug here must not touch the application
                self._fail("internal", f"Unexpected collector error: {type(e).__name__}")
                self._stopped.wait(30)

    def observe(self) -> bool:
        """Looks at the process once and queues the event. False when there is nothing to send, or another process sends it."""
        try:
            artifacts = self._observe()
        except Exception as e:  # noqa: BLE001 - no event: Aftory keeps what it knew and freshness shows the gap
            self._fail("not_observed", f"The process could not be observed: {e if type(e).__module__.startswith(__package__) else type(e).__name__}")
            return False
        for note in self._notes[self._noted:]:
            LOG.warning("Aftory collector: %s.", note)
        self._noted = len(self._notes)
        now = datetime.now(UTC)
        key, names = self._key(artifacts), [a.name for a in artifacts if a.loaded]
        mine = self._turn.take(key)
        with self._gate:
            self._observed, self._standby = now, not mine
        if not mine and not self._turn.news(key, names):
            return False
        body = self._event(artifacts, now)
        if len(body) > self.settings.max_event_bytes:
            self._fail("too_large", "The observation is larger than the event limit and was not sent.")
            return False
        with self._gate:
            while len(self._queue) >= self.settings.max_queued:
                self._queue.popleft()
                self._dropped += 1
            self._queue.append((body, key, names))
        return True

    def _key(self, artifacts: list[Artifact]) -> str:
        """The same for processes that would say the same. Which files are loaded differs from worker to worker and does not count."""
        s = self.settings
        same = [s.ingest_url, s.installation, s.node, s.application_directory, s.claimed_release, self._started.isoformat(timespec="milliseconds"),
                [(a.name, a.digest, a.changed) for a in artifacts]]
        return hashlib.sha256(json.dumps(same).encode()).hexdigest()[:32]

    def _event(self, artifacts: list[Artifact], now: datetime) -> bytes:
        s = self.settings
        started, observed = _milliseconds(self._started), _milliseconds(now)
        event_id = f"py-{s.node}-{started}-{observed}-{os.getpid()}"
        if len(event_id) > 128:
            event_id = "py-" + hashlib.sha256(event_id.encode()).hexdigest()[:40]
        event: dict[str, Any] = {
            "schemaVersion": 1, "eventId": event_id, "kind": "runtime", "installationExternalId": s.installation, "nodeExternalId": s.node,
            "observedAt": _time(now), "processStartedAt": _time(self._started), "method": METHOD,
            "runtime": f"{platform.python_implementation()} {platform.python_version()}",
        }
        if s.claimed_release:
            event["claimedReleaseExternalId"] = s.claimed_release
        event["artifacts"] = [{"name": a.name, "algorithm": "sha256", "digest": a.digest, "diskChangedSinceStartup": a.changed}
                              | ({} if a.loaded else {"loaded": False}) for a in artifacts]
        return json.dumps(event, separators=(",", ":"), ensure_ascii=False).encode()

    def deliver(self) -> float | None:
        """Sends what is queued, oldest first. How long to wait before trying again; None when there is nothing to retry."""
        while not self._stopped.is_set():
            with self._gate:
                if not self._queue:
                    return None
                body, key, names = self._queue[0]
            delivered, retry, counts = self._send(body)
            if retry is not None:
                return retry
            if counts:
                self._turn.told(key, names)
            with self._gate:
                self._queue.popleft()
                if not delivered:
                    self._dropped += 1
        return None

    def _send(self, body: bytes) -> tuple[bool, float | None, bool]:
        """Whether it arrived, how long to wait before trying again, and whether it counts for Aftory."""
        # Imported here: an application whose collector is off does not pay for the HTTP client.
        import http.client
        import urllib.error
        import urllib.request

        class NoRedirect(urllib.request.HTTPRedirectHandler):
            def redirect_request(self, *args: Any, **kwargs: Any) -> None:
                """The token must not follow a redirect."""

        s = self.settings
        request = urllib.request.Request(s.ingest_url, data=body, method="POST", headers={"Content-Type": "application/json", "User-Agent": USER_AGENT})
        # Not kept in the headers urllib copies from request to request.
        request.add_unredirected_header("Authorization", f"Bearer {s.token}")
        try:
            with urllib.request.build_opener(NoRedirect).open(request, timeout=s.timeout) as response:
                status, retry_after, answer = response.status, None, response.read(64 * 1024)
        except urllib.error.HTTPError as e:
            with e:
                status, retry_after, answer = e.code, e.headers.get("Retry-After"), b""
        except (OSError, http.client.HTTPException) as e:
            reason = getattr(e, "reason", e)
            if isinstance(reason, socket.timeout):
                self._fail("timeout", "Aftory did not answer in time.")
            else:
                self._fail("unreachable", f"Aftory could not be reached: {type(reason).__name__}.")
            return False, self._backoff(), False

        if status in (200, 201, 202):
            counts = self._read_receipt(answer)
            with self._gate:
                self._delivered, self._failure, self._failures = datetime.now(UTC), None, 0
            return True, None, counts
        if status == 429:
            self._fail("rate_limited", "Aftory asked to slow down.")
            asked = retry_after.strip() if retry_after else ""
            return False, min(float(asked), s.max_retry_delay) if asked.isascii() and asked.isdigit() else self._backoff(), False
        if status >= 500:
            self._fail("server_error", f"Aftory answered {status}.")
            return False, self._backoff(), False
        self._fail({401: "unauthorized", 403: "forbidden"}.get(status, "rejected"), f"Aftory refused the observation ({status}); it is not sent again.", True)
        return False, None, False

    def _read_receipt(self, answer: bytes) -> bool:
        """Whether the observation counts. A quarantined one does not: the log says why, so that the vendor can fix the identity."""
        try:
            receipt = json.loads(answer)
        except ValueError:
            return True
        if not isinstance(receipt, dict) or receipt.get("validation") != "quarantined":
            return True
        reasons = receipt.get("validationReasons")
        LOG.warning("Aftory quarantined the observation of node %s: %s.", self.settings.node,
                    ", ".join(str(r)[:100] for r in reasons[:10]) if isinstance(reasons, list) else "")
        return False

    def _backoff(self) -> float:
        """2 s, 4 s, 8 s ... up to the maximum, give or take 20%."""
        return float(min(2.0 ** min(max(self._failures, 1), 30), self.settings.max_retry_delay) * random.uniform(0.8, 1.2))

    def _fail(self, code: str, message: str, warn: bool = False) -> None:
        with self._gate:
            self._failures += 1
            self._failure, self._failure_at = code, datetime.now(UTC)
        LOG.log(logging.WARNING if warn else logging.INFO, "Aftory collector: %s [%s]", message, code)


def _milliseconds(at: datetime) -> int:
    return int(at.timestamp() * 1000)


def _time(at: datetime) -> str:
    return at.isoformat(timespec="milliseconds").replace("+00:00", "Z")


_current: Collector | None = None
_starting = threading.Lock()


def current() -> Collector | None:
    """The collector of this process, or None before start()."""
    return _current


def start(**options: Any) -> Collector:
    """
    Starts the collector of this process, once; a second call returns the first one. A wrong setting leaves it off, with
    the reason in its status. Never raises into the application.
    """
    global _current
    with _starting:
        if _current is None:
            _current = _create(options, os.environ)
            if _current.settings.enabled:
                _current._start()
                if hasattr(os, "register_at_fork"):
                    os.register_at_fork(after_in_child=_child)
            else:
                LOG.info("Aftory collector is off (%s).", _current.settings.disabled_reason)
        return _current


def _create(options: Mapping[str, Any], environment: Mapping[str, str]) -> Collector:
    try:
        settings = _settings.read(options, environment)
    except Exception:  # noqa: BLE001 - whatever the application passed, it goes on
        settings = Settings("setting_invalid")
    observer = Observer(settings.application_directory)
    return Collector(settings, observer.observe, observer.notes)


def _child() -> None:
    if _current is not None:
        try:
            _current._after_fork()
        except Exception as e:  # noqa: BLE001 - the child is the application's
            LOG.info("Aftory collector does not run in a forked process: %s", type(e).__name__)
