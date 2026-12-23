# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
"""Settings after opt-in, opt-out and validation (docs/85 §2): either usable, or the reason the collector stays off."""

import ipaddress
import math
import os
import re
import socket
from collections.abc import Mapping
from dataclasses import dataclass, field
from datetime import timedelta
from typing import Any
from urllib.parse import urlsplit

OPT_OUT_VARIABLE = "AFTORY_COLLECTOR_DISABLED"
TOKEN_VARIABLE = "AFTORY_COLLECTOR_TOKEN"

_EXTERNAL_ID = re.compile(r"[A-Za-z0-9][A-Za-z0-9._:/-]{0,127}")
_KNOWN = {
    "enabled", "endpoint", "installation_external_id", "node_external_id", "claimed_release_external_id", "application_directory",
    "heartbeat_interval", "max_queued_events", "request_timeout", "max_retry_delay",
}


@dataclass(frozen=True)
class Settings:
    disabled_reason: str | None = None
    ingest_url: str = ""
    origin: str = ""
    token: str = field(default="", repr=False)
    installation: str = ""
    node: str = ""
    claimed_release: str | None = None
    application_directory: str | None = None
    heartbeat: float = 900.0
    max_queued: int = 10
    timeout: float = 10.0
    max_retry_delay: float = 300.0
    max_event_bytes: int = 1024 * 1024

    @property
    def enabled(self) -> bool:
        return self.disabled_reason is None


def read(options: Mapping[str, Any], environment: Mapping[str, str] = os.environ) -> Settings:
    """Opt-out first, then opt-in, then everything a request needs. Never raises for a wrong value."""
    if environment.get(OPT_OUT_VARIABLE, "").strip().lower() in ("1", "true", "yes"):
        return Settings("opted_out")
    if str(options.get("enabled", "")).strip().lower() != "true":
        return Settings("not_enabled")
    endpoint = _endpoint(options.get("endpoint"))
    if endpoint is None:
        return Settings("endpoint_invalid")
    token = environment.get(TOKEN_VARIABLE, "").strip()
    # A token with a line break or a letter outside ASCII could not be a header; it is not one of Aftory's either.
    if not token or not token.isascii() or not token.isprintable():
        return Settings("token_missing")
    installation, node, claimed = (_text(options.get(k)) for k in ("installation_external_id", "node_external_id", "claimed_release_external_id"))
    node = node or socket.gethostname().lower()
    if not all(_EXTERNAL_ID.fullmatch(v) for v in (installation or "", node, claimed or "none")):
        return Settings("identity_invalid")
    try:
        heartbeat = _seconds(options.get("heartbeat_interval"), 900)
        timeout = _seconds(options.get("request_timeout"), 10)
        max_retry = _seconds(options.get("max_retry_delay"), 300)
        queued = 10 if options.get("max_queued_events") is None else int(options["max_queued_events"])
        directory = options.get("application_directory")
        directory = None if directory is None else os.path.abspath(os.fspath(directory))
    except (TypeError, ValueError, OverflowError):
        return Settings("setting_invalid")
    if not 10 <= heartbeat <= 86_400:
        return Settings("heartbeat_invalid")
    if options.keys() - _KNOWN or not 1 <= queued <= 1000 or not 0 < timeout <= 3600 or not 2 <= max_retry <= 86_400 \
            or (directory is not None and not os.path.isdir(directory)):
        return Settings("setting_invalid")
    return Settings(None, endpoint[0], endpoint[1], token, installation or "", node, claimed, directory, heartbeat, queued, timeout, max_retry)


def _text(value: Any) -> str | None:
    return str(value).strip() or None if value is not None else None


def _seconds(value: Any, default: float) -> float:
    if value is None:
        return float(default)
    seconds = value.total_seconds() if isinstance(value, timedelta) else float(value)
    if not math.isfinite(seconds):
        raise ValueError("not a duration")
    return seconds


def _endpoint(value: Any) -> tuple[str, str] | None:
    """The ingest address and its origin (for the log). https, or http to this machine; no credentials in the address."""
    text = _text(value)
    if text is None or not text.isascii() or not text.isprintable() or " " in text:
        return None
    try:
        url = urlsplit(text)
        host, _ = url.hostname, url.port
    except ValueError:
        return None
    if not host or "@" in url.netloc or url.query or url.fragment:
        return None
    if url.scheme != "https" and not (url.scheme == "http" and _loopback(host)):
        return None
    origin = f"{url.scheme}://{url.netloc}"
    return f"{origin}{url.path.rstrip('/')}/api/v1/ingest/events", origin


def _loopback(host: str) -> bool:
    if host == "localhost":
        return True
    try:
        return ipaddress.ip_address(host).is_loopback
    except ValueError:
        return False
