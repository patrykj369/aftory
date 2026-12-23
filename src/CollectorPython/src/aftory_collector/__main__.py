# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
"""
Writes the manifest of a release (docs/86 §5). Run it with the Python of the environment that ships:

    python -m aftory_collector manifest --release shop-3.0.1 --version 3.0.1 --application-directory /srv/app --out manifest.json
"""

import argparse
import json
import os
import re
import sys
from collections.abc import Sequence
from datetime import datetime

from . import _trees


def manifest(release: str, version: str, directory: str | None, exclude: Sequence[str] = (), published_at: str | None = None,
             path: list[str] | None = None) -> dict[str, object]:
    pace = _trees.Pace(rest=lambda _: None)
    ignored = {_trees.normalised(n) for n in exclude}
    trees, unlisted = _trees.packages(pace, _trees.IGNORED_DISTRIBUTIONS | ignored, path)
    if directory is not None:
        if not os.path.isdir(directory):
            raise _trees.ScanError(f"No such directory: {directory}")
        app = _trees.application(directory, pace)
        if app is None:
            raise _trees.ScanError(f"No code in {directory}.")
        trees.append(app)
    if unlisted:
        raise _trees.ScanError(f"Installed without a list of files (RECORD): {', '.join(sorted(unlisted))}. "
                               "Install with pip or uv, or leave out with --exclude.")
    broken = sorted(t.name for t in trees if t.digest is None)
    if broken:
        raise _trees.ScanError(f"Files are missing or cannot be read: {', '.join(broken)}.")
    if not trees:
        raise _trees.ScanError("No packages and no application: is this the environment that ships?")
    result: dict[str, object] = {"schemaVersion": 1, "releaseExternalId": release, "versionLabel": version,
                                 "identity": "tree digest of the application and of each installed package (ADR-033)"}
    if published_at is not None:
        result["publishedAt"] = published_at
    result["artifacts"] = [{"name": t.name, "algorithm": "sha256", "digest": t.digest} for t in sorted(trees, key=lambda t: t.name)]
    return result


def main(arguments: Sequence[str] | None = None) -> int:
    parser = argparse.ArgumentParser(prog="aftory-collector", description="Aftory Collector SDK for Python")
    command = parser.add_subparsers(dest="command", required=True).add_parser("manifest", help="write the manifest of the release installed here")
    command.add_argument("--release", required=True, help="identifier of the build, unique in Aftory")
    command.add_argument("--version", required=True, help="version label; never used to recognise a release")
    command.add_argument("--application-directory", help="the same directory the application passes to start(); leave out when the application is a package")
    command.add_argument("--exclude", action="append", default=[], metavar="PACKAGE", help="a package of this environment that does not ship")
    command.add_argument("--published-at", help="RFC 3339 time with an offset")
    command.add_argument("--out", help="file to write; standard output otherwise")
    a = parser.parse_args(arguments)
    if re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9._:/-]{0,127}", a.release) is None or not 1 <= len(a.version) <= 64:
        parser.error("--release or --version is not valid (docs/86 §5)")
    try:
        if a.published_at is not None and datetime.fromisoformat(a.published_at).tzinfo is None:
            raise ValueError
    except ValueError:
        parser.error("--published-at needs a time with an offset")
    try:
        result = manifest(a.release, a.version, a.application_directory, a.exclude, a.published_at)
    except _trees.ScanError as e:
        print(e, file=sys.stderr)
        return 1
    text = json.dumps(result, indent=2) + "\n"
    if a.out:
        with open(a.out, "w", encoding="utf-8") as f:
            f.write(text)
        print(f"{len(result['artifacts'])} trees -> {a.out}")  # type: ignore[arg-type]
    else:
        sys.stdout.write(text)
    return 0


if __name__ == "__main__":
    sys.exit(main())
