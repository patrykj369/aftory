# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
"""
Which files a Python release consists of, and their tree digests (docs/86 §2, ADR-033). The release manifest and the
collector use this one module, so both choose the same files.
"""

import csv
import hashlib
import importlib.metadata
import os
import re
import time
from collections.abc import Callable, Iterable, Iterator

#: Never part of a release: the collector itself, and the installer that put the packages there.
IGNORED_DISTRIBUTIONS = frozenset({"aftory-collector", "pip"})
MAX_FILES = 100_000

_CODE = re.compile(r".\.(py|pyw|pyc|so|pyd|dll|dylib)$|.\.so(\.[0-9]+)+$", re.IGNORECASE)
_HEADER = b"aftory-tree-v1\n"

Stamp = tuple[int, int, int, int]


class ScanError(Exception):
    """The code of this environment cannot be described; the message names no path."""


def is_code(relative: str) -> bool:
    """By the path alone. Bytecode in __pycache__ is written by Python itself and checked in another way (docs/86 §3)."""
    return "__pycache__" not in relative.split("/") and _CODE.search(relative) is not None


def tree_digest(files: Iterable[tuple[str, str]]) -> str:
    """docs/85 §3.4: the SHA-256 of the list of (path, sha256), ordered by the UTF-8 bytes of the path."""
    lines = []
    for path, sha256 in files:
        if any(ord(c) < 0x20 or c in "\\\x7f" for c in path) or any(s in ("", ".", "..") for s in path.split("/")):
            raise ValueError("invalid_path")
        if re.fullmatch(r"[0-9a-f]{64}", sha256) is None:
            raise ValueError("invalid_digest")
        try:
            lines.append((path.encode("utf-8"), sha256.encode("ascii")))
        except UnicodeEncodeError:
            raise ValueError("invalid_path") from None
    if not lines:
        raise ValueError("empty_tree")
    lines.sort()
    if any(a[0] == b[0] for a, b in zip(lines, lines[1:], strict=False)):
        raise ValueError("duplicate_path")
    return hashlib.sha256(_HEADER + b"".join(digest + b"  " + path + b"\n" for path, digest in lines)).hexdigest()


def stamp(path: str) -> Stamp:
    """How a file looks without reading it. The change time also moves when a file with an old date is put in place."""
    s = os.stat(path)
    return s.st_size, s.st_mtime_ns, s.st_ctime_ns, s.st_ino


class File:
    __slots__ = ("path", "sha256", "stamp")

    def __init__(self, path: str, sha256: str | None, seen: Stamp | None) -> None:
        self.path, self.sha256, self.stamp = path, sha256, seen


class Tree:
    """One artifact: the application's own code, or one installed package."""

    def __init__(self, name: str, place: str, files: dict[str, File], app: bool) -> None:
        self.name, self.files, self.app = name, files, app
        #: Where Python looks for it, and where that is now when links are followed.
        self.place, self.root = place, os.path.realpath(place)
        self.changed = False
        self.loaded = False
        self.inherited = False
        self.digest: str | None
        try:
            self.digest = tree_digest((path, f.sha256 or "") for path, f in files.items())
        except ValueError:
            self.digest = None

    def written(self) -> int | None:
        """The latest time in the dates of the files, and of the links that lead to them (ns); None when a file could not be read."""
        newest = _newest_link(self.place)
        for file in self.files.values():
            if file.stamp is None:
                return None
            newest = max(newest, file.stamp[1], file.stamp[2])
        return newest

    def provides(self, top: str) -> bool:
        """Whether 'import top' could mean this tree."""
        return any(p.startswith((f"{top}/", f"{top}.")) for p in self.files)


def _newest_link(path: str) -> int:
    """When the youngest link on the way to this path was made: a deployment that switches a link leaves the files with their old dates."""
    newest, at, rest = 0, os.path.splitdrive(path)[0] + os.sep, os.path.splitdrive(path)[1].strip(os.sep).split(os.sep)
    for _ in range(1000):
        if not rest:
            break
        step = os.path.normpath(os.path.join(at, rest.pop(0)))
        if os.path.islink(step):
            newest = max(newest, os.lstat(step).st_ctime_ns)
            target = os.path.join(at, os.readlink(step))
            at, rest = os.path.splitdrive(target)[0] + os.sep, os.path.splitdrive(target)[1].strip(os.sep).split(os.sep) + rest
        else:
            at = step
    return newest


class Pace:
    """Works for a moment, rests as long: the application's own threads need the interpreter too."""

    def __init__(self, rest: Callable[[float], object] = time.sleep) -> None:
        self._rest, self._from = rest, time.monotonic()

    def step(self) -> None:
        worked = time.monotonic() - self._from
        if worked > 0.005:
            self._rest(min(worked, 0.1))
            self._from = time.monotonic()


def read_file(path: str) -> File:
    """The digest of a file that did not change while it was read; without a digest otherwise."""
    try:
        before = stamp(path)
        sha = hashlib.sha256()
        with open(path, "rb") as f:
            while chunk := f.read(1 << 18):
                sha.update(chunk)
        return File(path, sha.hexdigest() if stamp(path) == before else None, before)
    except OSError:
        return File(path, None, None)


def application_files(root: str) -> Iterator[str]:
    """Code under the application's directory. Not in it: hidden directories, virtual environments and what links lead to."""
    count = 0
    for folder, folders, names in os.walk(root):
        if "pyvenv.cfg" in names:
            folders.clear()
            continue
        folders[:] = sorted(d for d in folders if not d.startswith(".") and d != "__pycache__")
        prefix = os.path.relpath(folder, root).replace(os.sep, "/") + "/"
        for name in sorted(names):
            relative = (prefix + name).removeprefix("./")
            if is_code(relative):
                count += 1
                if count > MAX_FILES:
                    raise ScanError(f"The application directory has more than {MAX_FILES} code files; is it the right one?")
                yield relative


def application(directory: str, pace: Pace) -> Tree | None:
    root = os.path.realpath(directory)
    files = {}
    for relative in application_files(root):
        files[relative] = read_file(os.path.join(root, *relative.split("/")))
        pace.step()
    return Tree("tree:app", directory, files, True) if files else None


def normalised(name: str) -> str:
    return re.sub(r"[-_.]+", "-", name).lower()


def packages(pace: Pace, ignored: frozenset[str] = IGNORED_DISTRIBUTIONS, path: list[str] | None = None) -> tuple[list[Tree], list[str]]:
    """
    The installed packages that have code, the first of each name on sys.path, as import finds them; and the names of
    those whose installer left no list of files. A package without code (stubs, data) is no artifact.
    """
    trees: list[Tree] = []
    unlisted: list[str] = []
    seen = set(ignored)
    found = importlib.metadata.distributions() if path is None else importlib.metadata.distributions(path=path)
    for distribution in found:
        name = normalised(distribution.metadata["Name"] or "")
        if not name or name in seen:
            continue
        seen.add(name)
        record = distribution.read_text("RECORD")
        place = os.path.abspath(str(distribution.locate_file("")))
        root = os.path.realpath(place)
        if record is None:
            unlisted.append(name)
            continue
        files = {}
        for row in csv.reader(record.splitlines()):
            relative = row[0].replace("\\", "/") if row else ""
            # Scripts and data files are outside (../../bin/x); *.dist-info describes the package and differs by installer.
            if relative.startswith(("/", "../")) or relative.split("/")[0].endswith(".dist-info") or not is_code(relative):
                continue
            files[relative] = read_file(os.path.join(root, *relative.split("/")))
            pace.step()
        if files:
            trees.append(Tree(f"tree:{name}@{distribution.version}".replace("/", "+"), place, files, False))
    return trees, unlisted
