# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
"""When the interpreter this process runs in started (docs/86 §3)."""

import logging
import os
import sys
import time


def _process_start() -> float:
    """The start of this process, to 10 ms. Elsewhere than on Linux: now, the import of the collector."""
    if sys.platform.startswith("linux"):
        try:
            with open("/proc/self/stat", "rb") as f:
                ticks = int(f.read().rsplit(b")", 1)[1].split()[19])
            return time.time() - (time.clock_gettime(time.CLOCK_BOOTTIME) - ticks / os.sysconf("SC_CLK_TCK"))
        except (OSError, ValueError, IndexError):
            pass
    return time.time()


def _interpreter_start(own: float) -> float:
    """
    A worker forked from a server that already had the application loaded (gunicorn --preload) runs code that is older
    than the worker. The logging module notes the moment it was first imported, and a fork inherits that: when it is
    earlier than the process, the interpreter is older than the process. All workers of one server give the same answer.
    """
    record = logging.LogRecord("", 0, "", 0, "", None, None)
    first_logging = record.created - record.relativeCreated / 1000
    try:
        booted = time.time() - time.clock_gettime(time.CLOCK_BOOTTIME)
    except (AttributeError, OSError):
        booted = 0.0
    # Before the machine started means that the clock was set in between: no use.
    return min(own, first_logging) if first_logging > booted else own


def _finished_modules() -> frozenset[str]:
    """Modules that were complete before the collector was imported. The one that imports it is still being executed."""
    return frozenset(name for name, module in list(sys.modules.items())
                     if not getattr(getattr(module, "__spec__", None), "_initializing", False))


#: Taken once, at import, and kept by forked children.
OWN_START = _process_start()
STARTED = _interpreter_start(OWN_START)
#: What a forked worker may have inherited. Everything else it loaded itself, after OWN_START.
MAYBE_INHERITED = _finished_modules()
