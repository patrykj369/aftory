# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
"""The Python lab application (PSCP-106): one page from a Jinja2 template, served by Gunicorn with several workers."""

import logging
import os
import pathlib

import aftory_collector

HERE = pathlib.Path(__file__).parent

logging.basicConfig(level=logging.INFO)
aftory_collector.start(
    enabled=True,
    endpoint=os.environ["LAB_AFTORY"],
    installation_external_id=os.environ["LAB_INSTALLATION_ID"],
    node_external_id=os.environ["LAB_NODE_ID"],
    application_directory=HERE,
    heartbeat_interval=10,
)

from shop.page import render  # noqa: E402  - the collector starts first


def app(environ, start_response):  # type: ignore[no-untyped-def]
    body = render(str(HERE / "templates")).encode()
    start_response("200 OK", [("Content-Type", "text/plain; charset=utf-8"), ("Content-Length", str(len(body)))])
    return [body]
