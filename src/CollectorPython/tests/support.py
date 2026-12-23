# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
"""An environment on the disk (application + packages) and processes that run it."""

import hashlib
import json
import os
import pathlib
import subprocess
import sys
import tempfile
import unittest
from typing import Any

SOURCE = str(pathlib.Path(__file__).resolve().parent.parent / "src")


def digest(files: dict[str, str]) -> str:
    """The tree digest, written down a second time from docs/85 §3.4."""
    lines = sorted((p.encode(), hashlib.sha256(c.encode()).hexdigest()) for p, c in files.items())
    return hashlib.sha256(b"aftory-tree-v1\n" + b"".join(d.encode() + b"  " + p + b"\n" for p, d in lines)).hexdigest()


class Environment(unittest.TestCase):
    def setUp(self) -> None:
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = pathlib.Path(folder.name).resolve()
        self.app, self.packages = self.root / "app", self.root / "packages"
        self.app.mkdir()
        self.packages.mkdir()

    def write(self, path: pathlib.Path, text: str, age: float = 3600) -> pathlib.Path:
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(text)
        when = path.stat().st_mtime - age
        os.utime(path, (when, when))
        return path

    def package(self, name: str, version: str, files: dict[str, str], record: bool = True) -> None:
        info = self.packages / f"{name.replace('-', '_')}-{version}.dist-info"
        for path, text in files.items():
            self.write(self.packages / path, text)
        self.write(info / "METADATA", f"Metadata-Version: 2.1\nName: {name}\nVersion: {version}\n")
        if record:
            self.write(info / "RECORD", "".join(f"{p},,\n" for p in [*files, f"{info.name}/METADATA", f"{info.name}/RECORD", "../../bin/tool"]))

    def run_python(self, code: str, *arguments: str, env: dict[str, str] | None = None) -> list[Any]:
        """Runs code that prints JSON lines, with the application and the packages on the path; -S leaves the machine's packages out."""
        script = f"import sys\nsys.path[0:1] = {[str(self.app), str(self.packages), SOURCE]!r}\n" + code
        done = subprocess.run([sys.executable, "-S", "-c", script, *arguments], capture_output=True, text=True, timeout=60,
                              env={"PATH": os.environ.get("PATH", ""), "SYSTEMROOT": os.environ.get("SYSTEMROOT", ""), **(env or {})}, check=False)
        self.assertEqual(done.returncode, 0, done.stderr)
        return [json.loads(line) for line in done.stdout.splitlines()]

    def look(self, before: str = "", between: str = "", application: bool = True) -> list[Any]:
        """What a process sees: after `before`, and again after `between`. One dict for each look: name -> digest, changed, loaded."""
        return self.run_python(f"""
import json, os, pathlib, time
from aftory_collector import _observer
{before}
o = _observer.Observer({str(self.app)!r} if {application} else None)
def look():
    seen = {{a.name: dict(digest=a.digest, changed=a.changed, loaded=a.loaded) for a in o.observe()}}
    print(json.dumps(seen | {{'notes': dict(all=' | '.join(o.notes))}}), flush=True)
look()
{between}
look()
""")
