# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
"""The Aftory Collector SDK for Python (PSCP-106, docs/86).

    import aftory_collector
    aftory_collector.start(enabled=True, endpoint="https://aftory.customer.example",
                           installation_external_id="hospital-north-prod", application_directory="/srv/app")

Call it once, in the module every process of the application imports. It observes its own process at start-up and on a
heartbeat and pushes each observation to the operator's Aftory. It opens no port, and nothing it does can block or fail
the application.
"""

from ._collector import METHOD, USER_AGENT, Collector, Status, current, start

__all__ = ["METHOD", "USER_AGENT", "Collector", "Status", "current", "start"]
__version__ = "0.1.0"
