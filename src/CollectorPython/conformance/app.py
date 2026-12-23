# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
"""The application the conformance kit talks to (PSCP-105, docs/85 §4): app.py <settings.json> <packages> <collector>."""

import dataclasses
import json
import logging
import sys
from datetime import datetime

sys.path[1:1] = sys.argv[2:4]

import aftory_collector  # noqa: E402
import conformance_library  # noqa: E402

logging.basicConfig(stream=sys.stderr, level=logging.INFO)
with open(sys.argv[1], encoding="utf-8") as f:
    collector = aftory_collector.start(**json.load(f))
print(json.dumps({"ready": conformance_library.ready()}), flush=True)
for line in sys.stdin:
    if line.strip() == "stop":
        break
    if line.strip() == "status":
        names = {"disabled_reason": "disabledReason", "last_observed_at": "lastObservedAt", "last_delivered_at": "lastDeliveredAt",
                 "last_failure": "lastFailure", "last_failure_at": "lastFailureAt", "consecutive_failures": "consecutiveFailures"}
        status = dataclasses.asdict(collector.status)
        del status["standby"]
        print(json.dumps({"status": {names.get(k, k): v.isoformat() if isinstance(v, datetime) else v for k, v in status.items()}}), flush=True)
