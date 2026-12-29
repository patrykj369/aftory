# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
"""Who reports among several processes, and what is in the event. Delivery itself is tested by contracts/collector."""

import json
import os
import pathlib
import tempfile
import threading
import unittest
from unittest import mock

from aftory_collector import METHOD, Collector, _collector, _settings
from aftory_collector._observer import Artifact
from aftory_collector._turn import Turn

SETTINGS = _settings.Settings(None, "http://127.0.0.1:9/api/v1/ingest/events", "http://127.0.0.1:9", "test-token", "north-prod", "web-1", "shop-1")
RELEASE = [Artifact("tree:app", "a" * 64, False, True), Artifact("tree:lib@1.0", "b" * 64, False, False)]
CHANGED = [Artifact("tree:app", "a" * 64, True, True), RELEASE[1]]


class TurnTests(unittest.TestCase):
    def setUp(self) -> None:
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.folder = str(pathlib.Path(folder.name) / "locks")

    def collector(self, artifacts: list[Artifact]) -> Collector:
        c = Collector(SETTINGS, lambda: artifacts, [], 1_766_000_000.25, Turn(self.folder))
        self.addCleanup(c._turn.give_up)
        return c

    def test_event(self) -> None:
        c = self.collector(RELEASE)
        self.assertTrue(c.observe())
        event = json.loads(c._queue[0][0])
        self.assertRegex(event.pop("eventId"), r"^py-web-1-1766000000250-\d+-\d+$")
        self.assertRegex(event.pop("observedAt"), r"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{3}Z$")
        self.assertRegex(event.pop("runtime"), r"^\w+ 3\.\d+\.\d+")
        self.assertEqual({
            "schemaVersion": 1, "kind": "runtime", "installationExternalId": "north-prod", "nodeExternalId": "web-1", "claimedReleaseExternalId": "shop-1",
            "processStartedAt": "2025-12-17T19:33:20.250Z", "method": METHOD,
            "artifacts": [{"name": "tree:app", "algorithm": "sha256", "digest": "a" * 64, "diskChangedSinceStartup": False},
                          {"name": "tree:lib@1.0", "algorithm": "sha256", "digest": "b" * 64, "diskChangedSinceStartup": False, "loaded": False}],
        }, event)

    @unittest.skipIf(os.name == "nt", "no flock")
    def test_one_of_the_same_and_everyone_who_differs(self) -> None:
        # What is loaded differs from worker to worker; the release does not.
        first, second, other = self.collector(RELEASE), self.collector([RELEASE[0], Artifact("tree:lib@1.0", "b" * 64, False, True)]), self.collector(CHANGED)
        self.assertEqual([True, False, True], [first.observe(), second.observe(), other.observe()])
        self.assertEqual([False, True, False], [c.status.standby for c in (first, second, other)])
        self.assertIsNotNone(second.status.last_observed_at)
        first._turn.give_up()
        self.assertTrue(second.observe(), "somebody goes on when the first one ends")
        self.assertFalse(first.observe())
        # The files change: everybody sees it, and one reports it.
        other._turn.give_up()
        for c in (first, second):
            c._observe = lambda: CHANGED
        self.assertEqual([True, False], [second.observe(), first.observe()])

    @unittest.skipIf(os.name == "nt", "no flock")
    def test_what_only_another_worker_has_loaded_is_reported_too(self) -> None:
        # docs/108 §4: the reporter alone would leave the library "not seen" for ever.
        first, second = self.collector(RELEASE), self.collector([RELEASE[0], Artifact("tree:lib@1.0", "b" * 64, False, True)])
        first._send = second._send = lambda body: (True, None, False)
        self.assertEqual([True, False], [first.observe(), second.observe()], "the reporter first")
        first.deliver()
        self.assertFalse(second.observe(), "what is quarantined does not count")
        first._send = second._send = lambda body: (True, None, True)
        first.observe()
        first.deliver()
        self.assertTrue(second.observe())
        self.assertNotIn("loaded", json.loads(second._queue[0][0])["artifacts"][1])
        self.assertTrue(second.status.standby)
        self.assertTrue(second.observe(), "until it has arrived")
        second.deliver()
        self.assertFalse(second.observe(), "once is enough")
        self.assertTrue(first.observe())

    @unittest.skipIf(os.name == "nt", "no flock")
    def test_directory_of_somebody_else_is_not_used(self) -> None:
        os.mkdir(self.folder)
        os.chmod(self.folder, 0o777)
        self.assertEqual([True, True], [self.collector(RELEASE).observe(), self.collector(RELEASE).observe()], "twice is better than not at all")
        self.assertEqual([], os.listdir(self.folder))

    @unittest.skipUnless(hasattr(os, "fork"), "needs fork")
    def test_forked_child_leaves_the_lock_to_its_parent(self) -> None:
        parent = self.collector(RELEASE)
        self.assertTrue(parent.observe())
        read, write = os.pipe()
        pid = os.fork()
        if pid == 0:
            with mock.patch.object(threading.Thread, "start"):
                parent._after_fork()
            os.write(write, json.dumps([parent.status.queued, parent.observe(), parent.status.standby]).encode())
            os._exit(0)
        os.waitpid(pid, 0)
        self.assertEqual([0, False, True], json.loads(os.read(read, 100)))
        self.assertFalse(self.collector(RELEASE).observe(), "the parent still has it")

    def test_failed_observation_sends_nothing(self) -> None:
        def fail() -> list[Artifact]:
            raise PermissionError("/srv/secret/path")
        c = Collector(SETTINGS, fail, [], 0, Turn(self.folder))
        with self.assertLogs("aftory_collector", "INFO") as log:
            self.assertFalse(c.observe())
        self.assertEqual(("not_observed", 0), (c.status.last_failure, c.status.queued))
        self.assertNotIn("secret", "".join(log.output))


class StartTests(unittest.TestCase):
    def test_nothing_raises(self) -> None:
        for options in ({}, {"enabled": object()}, {"enabled": True, "endpoint": b"\xff"}, {"unknown": 1}):
            with mock.patch.object(_collector, "_current", None):
                collector = _collector.start(**options)
                self.assertFalse(collector.status.enabled)
                self.assertIs(collector, _collector.start(enabled=True))
