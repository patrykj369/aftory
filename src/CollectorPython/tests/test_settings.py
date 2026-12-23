# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import tempfile
import unittest
from datetime import timedelta

from aftory_collector import _settings

ENV = {"AFTORY_COLLECTOR_TOKEN": "test-token"}
GOOD = {"enabled": True, "endpoint": "https://aftory.example/", "installation_external_id": "north-prod", "node_external_id": "web-1"}


class SettingsTests(unittest.TestCase):
    def reason(self, env: dict[str, str] | None = None, **change: object) -> str | None:
        return _settings.read({**GOOD, **change}, ENV if env is None else env).disabled_reason

    def test_defaults(self) -> None:
        s = _settings.read(GOOD, ENV)
        self.assertEqual((None, "https://aftory.example/api/v1/ingest/events", 900, 10, 10, 300),
                         (s.disabled_reason, s.ingest_url, s.heartbeat, s.max_queued, s.timeout, s.max_retry_delay))
        self.assertNotIn("test-token", repr(s))

    def test_opt_out_wins_and_opt_in_is_needed(self) -> None:
        self.assertEqual("opted_out", self.reason({**ENV, "AFTORY_COLLECTOR_DISABLED": "Yes"}, enabled=False))
        for value in (None, False, "", "1", "yes", 1):
            self.assertEqual("not_enabled", self.reason(enabled=value))
        self.assertIsNone(self.reason(enabled="true"))

    def test_endpoints(self) -> None:
        for good in ("https://a.example:8443/x", "http://localhost:5080", "http://127.0.0.1", "http://[::1]:80", "HTTPS://a.example"):
            self.assertIsNone(self.reason(endpoint=good), good)
        for bad in (None, "", "a.example", "http://a.example", "ftp://a.example", "https://", "https://u:p@a.example", "https://@a.example", "https://a.example?x=1",
                    "https://a.example/#x", "https://a.example:port",
                    "https://a.example/a b", "https://a.example/\r\nX: y", "http://localhost.evil.example", 5):
            self.assertEqual("endpoint_invalid", self.reason(endpoint=bad), bad)

    def test_token_comes_from_the_environment_only(self) -> None:
        for env in ({}, {"AFTORY_COLLECTOR_TOKEN": "  "}, {"AFTORY_COLLECTOR_TOKEN": "a\nb"}, {"AFTORY_COLLECTOR_TOKEN": "tokeń"}):
            self.assertEqual("token_missing", self.reason(env))
        self.assertEqual("setting_invalid", self.reason(token="from-code"))

    def test_identities(self) -> None:
        for bad in ({"installation_external_id": None}, {"installation_external_id": "a b"}, {"node_external_id": "-x"}, {"node_external_id": "x" * 129},
                    {"claimed_release_external_id": "a\nb"}):
            self.assertEqual("identity_invalid", self.reason(**bad), bad)

    def test_numbers(self) -> None:
        for bad in (9, 86_401, timedelta(seconds=5)):
            self.assertEqual("heartbeat_invalid", self.reason(heartbeat_interval=bad), bad)
        self.assertIsNone(self.reason(heartbeat_interval=timedelta(minutes=5)))
        for bad_setting in ({"heartbeat_interval": "soon"}, {"heartbeat_interval": float("nan")}, {"max_queued_events": 0}, {"request_timeout": 0},
                            {"max_retry_delay": 1}, {"application_directory": 5}, {"application_directory": "/no/such/directory"}, {"typo": 1}):
            self.assertEqual("setting_invalid", self.reason(**bad_setting), bad_setting)
        with tempfile.TemporaryDirectory() as d:
            self.assertIsNone(self.reason(application_directory=d))
