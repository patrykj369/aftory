# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
"""What this process runs (docs/86 §3): the trees of the environment, compared with the modules that are loaded."""

import hashlib
import importlib.machinery
import importlib.util
import marshal
import os
import re
import sys
import sysconfig
import types
import warnings
from collections.abc import Mapping
from dataclasses import dataclass

from . import _process, _trees
from ._trees import File, Pace, Tree

#: Files written later than this after the interpreter started may not be what it loaded. File systems round their times.
SLACK_NS = 1_000_000_000

_COMPILED_AS = "<aftory-collector check>"


@dataclass(frozen=True)
class Artifact:
    name: str
    digest: str | None
    changed: bool
    loaded: bool


class Observer:
    """
    Reads files and sys.modules, nothing else: no other process, no environment variable, no setting of the application.
    The first look hashes every file; later ones only see whether a file is still the same.
    """

    def __init__(self, application_directory: str | None, started: float = _process.STARTED, own_start: float = _process.OWN_START,
                 maybe_inherited: frozenset[str] = _process.MAYBE_INHERITED, modules: Mapping[str, object] | None = None,
                 path: list[str] | None = None) -> None:
        self._directory = application_directory
        self._started, self._own_start, self._maybe_inherited = started, own_start, maybe_inherited
        self._modules = sys.modules if modules is None else modules
        self._path = path
        self._trees: list[Tree] = []
        # Set last: a process forked in the middle of the first look, or an error in it, starts again.
        self._looked = False
        self._files: dict[str, tuple[Tree, File]] = {}
        # Where a module came from when it was first seen: a link in its path may lead somewhere else by now.
        self._origins: dict[str, tuple[str, str]] = {}
        self._checked: set[str] = set()
        self._standard = _standard_library()
        #: For the log: names only, no paths.
        self.notes: list[str] = []

    def observe(self, pace: Pace | None = None) -> list[Artifact]:
        pace = pace or Pace()
        first = not self._looked
        if first:
            self._first_look(pace)
        else:
            self._look_again(pace)
        trees = self._trees
        for name, module in list(self._modules.items()):
            origin = _origin(module)
            if origin is not None:
                self._place(name, module, origin)
                pace.step()
        if first:
            for tree in trees:
                self._check_dates(tree)
            self._looked = True
        if not any(t.loaded for t in trees):
            raise _trees.ScanError("No code of the application is loaded from a file; check application_directory.")
        return sorted((Artifact(t.name, t.digest, t.changed, t.loaded) for t in trees), key=lambda a: a.name)

    # --- files ---------------------------------------------------------------------------------------------------------

    def _first_look(self, pace: Pace) -> None:
        trees, unlisted = _trees.packages(pace, path=self._path)
        if self._directory is not None and (app := _trees.application(self._directory, pace)) is not None:
            trees.insert(0, app)
        files: dict[str, tuple[Tree, File]] = {}
        for tree in trees:
            for file in tree.files.values():
                # The application first: a package vendored into its directory belongs to both.
                files.setdefault(file.path, (tree, file))
                if os.path.islink(file.path):
                    files.setdefault(os.path.realpath(file.path), (tree, file))
        if unlisted:
            self._note(f"packages without a list of files are not reported: {', '.join(sorted(unlisted))}")
        self._files, self._trees = files, trees

    def _check_dates(self, tree: Tree) -> None:
        """Files written after the interpreter started: what it loaded may have been others, and nobody can tell any more."""
        # A worker of a server that did not load the application for it (gunicorn without --preload) loaded it itself.
        since = self._started if tree.inherited else self._own_start
        written = tree.written()
        if written is None or written > int(since * 1e9) + SLACK_NS:
            tree.digest, tree.changed = None, True

    def _look_again(self, pace: Pace) -> None:
        for tree in self._trees:
            if tree.changed:
                continue
            tree.changed = tree.app and self._application_moved(tree)
            for file in tree.files.values():
                if tree.changed:
                    break
                tree.changed = _differs(file)
                pace.step()

    def _application_moved(self, tree: Tree) -> bool:
        """The directory now is another one (a link to the current release), or has files that were not there."""
        if self._directory is None or os.path.realpath(self._directory) != tree.root:
            return True
        return any(relative not in tree.files for relative in _trees.application_files(tree.root))

    # --- modules -------------------------------------------------------------------------------------------------------

    def _place(self, name: str, module: object, origin: str) -> None:
        known = self._origins.get(name)
        if known is None or known[0] != origin:
            known = self._origins[name] = (origin, os.path.realpath(origin))
        real = known[1]
        found = self._files.get(real) or self._files.get(origin)
        if found is not None:
            tree, file = found
            tree.loaded = True
            inherited = name in self._maybe_inherited
            tree.inherited = tree.inherited or inherited
            if real not in self._checked:
                if not _bytecode_is_the_source(module, file):
                    tree.digest = None
                    self._note(f"cached bytecode of {tree.name} is not its source")
                if inherited and self._own_start > self._started and not _functions_are_in_the_source(module, origin, file):
                    tree.digest, tree.changed = None, True
                    self._note(f"{tree.name} is older in memory than on the disk")
                self._checked.add(real)
            return
        if any(_under(real, d) for d in self._standard) and not re.search(r"[\\/](site|dist)-packages[\\/]", real):
            return
        if _under(real, os.path.dirname(os.path.realpath(__file__))):
            return
        owner = self._owner(real)
        if owner is not None:
            # Next to the files of a package, but not one of them: the release did not have it.
            owner.digest, owner.loaded = None, True
            owner.changed = True
            self._note(f"{owner.name} runs a file that does not belong to it")
            return
        top = name.partition(".")[0]
        for other in self._trees:
            if other.provides(top):
                # The file of the release is on the disk, but another one of the same name is what runs.
                other.digest = None
                self._note(f"{other.name} is not what runs: its module comes from another directory")
        if name not in ("__main__", "sitecustomize", "usercustomize", "_virtualenv"):
            self._note(f"module {top} is loaded from outside application_directory and the installed packages")

    def _owner(self, real: str) -> Tree | None:
        """The tree with files in the same directory or in the nearest one above, below the tree's own root."""
        app = None
        folder = os.path.dirname(real)
        for tree in self._trees:
            if not _under(real, tree.root):
                continue
            if tree.app:
                app = None if _in_virtual_environment(real, tree.root) else tree
                continue
            at = folder
            while at != tree.root and _under(at, tree.root):
                if any(os.path.dirname(f.path) == at for f in tree.files.values()):
                    return tree
                at = os.path.dirname(at)
        return app

    def _note(self, text: str) -> None:
        if text not in self.notes:
            self.notes.append(text)


def _bytecode_is_the_source(module: object, file: File) -> bool:
    """
    Python runs the cached bytecode instead of the source when size and date of the source fit. They may fit another
    source: with every date set to the same moment, as reproducible images do, an old cache outlives an update.
    Compiling the source again tells, once for each module.
    """
    spec = _attributes(module).get("__spec__")
    if type(getattr(spec, "loader", None)) is not importlib.machinery.SourceFileLoader:
        return True
    cache = getattr(spec, "cached", None)
    if not cache:
        return True
    try:
        with open(cache, "rb") as f:
            cached = f.read()
        with open(file.path, "rb") as f:
            source = f.read()
    except OSError:
        # No cache: the source itself was compiled.
        return True
    if hashlib.sha256(source).hexdigest() != file.sha256:
        # The source changed meanwhile; that is reported as such.
        return True
    if cached[:4] != importlib.util.MAGIC_NUMBER or not _fits(cached, file):
        return True
    # Our copy of a warning the application saw when it compiled the file itself; the filter fits this name only.
    warnings.filterwarnings("ignore", module=re.escape(_COMPILED_AS))
    try:
        return bool(marshal.loads(cached[16:]) == compile(source, _COMPILED_AS, "exec", dont_inherit=True))
    except Exception:  # noqa: BLE001 - a cache that cannot be read or a source that does not compile proves nothing
        return False


def _functions_are_in_the_source(module: object, origin: str, file: File) -> bool:
    """
    A forked worker inherited this module from its server, possibly long ago, and a directory moved into place brings
    files with old dates. So the functions in memory are looked up in the file.
    """
    held: list[object] = list(_attributes(module).values())
    held += [member for c in held if isinstance(c, type) for member in vars(c).values()]
    code = [f.__code__ for f in held if isinstance(f, types.FunctionType) and f.__code__.co_filename == origin]
    if not code:
        return True
    try:
        with open(file.path, "rb") as f:
            todo = [compile(f.read(), _COMPILED_AS, "exec", dont_inherit=True)]
    except (OSError, SyntaxError, ValueError):
        return False
    known = set()
    while todo:
        for constant in todo.pop().co_consts:
            if isinstance(constant, types.CodeType):
                known.add(constant)
                todo.append(constant)
    return known.issuperset(code)


def _fits(cached: bytes, file: File) -> bool:
    """Whether Python would take this cache for this source without looking further."""
    if int.from_bytes(cached[4:8], "little") != 0:
        # Hash-based (PEP 552): taken without a look at the date.
        return True
    if file.stamp is None:
        return False
    size, modified = file.stamp[0], file.stamp[1] // 1_000_000_000
    return cached[8:16] == (modified & 0xFFFFFFFF).to_bytes(4, "little") + (size & 0xFFFFFFFF).to_bytes(4, "little")


def _differs(file: File) -> bool:
    try:
        now = _trees.stamp(file.path)
    except OSError:
        return True
    if now == file.stamp:
        return False
    # Touched, copied over with the same bytes, or given to another owner: only other content is a change.
    again = _trees.read_file(file.path)
    if again.sha256 is None or again.sha256 != file.sha256:
        return True
    file.stamp = again.stamp
    return False


def _attributes(module: object) -> dict[str, object]:
    """Without the module's own __getattr__: some libraries import more when they are asked for an attribute."""
    return types.ModuleType.__getattribute__(module, "__dict__") if isinstance(module, types.ModuleType) else {}


def _origin(module: object) -> str | None:
    attributes = _attributes(module)
    spec = attributes.get("__spec__")
    origin = getattr(spec, "origin", None) if getattr(spec, "has_location", False) else attributes.get("__file__")
    return os.path.abspath(origin) if isinstance(origin, str) and origin else None


def _in_virtual_environment(path: str, root: str) -> bool:
    """An environment in the application's directory is not the application, and its files belong to packages or to nobody."""
    at = os.path.dirname(path)
    while at != root and _under(at, root):
        if os.path.exists(os.path.join(at, "pyvenv.cfg")):
            return True
        at = os.path.dirname(at)
    return False


def _under(path: str, folder: str) -> bool:
    return path == folder or path.startswith(folder.rstrip(os.sep) + os.sep)


def _standard_library() -> list[str]:
    return sorted({os.path.realpath(p) for k in ("stdlib", "platstdlib") if (p := sysconfig.get_paths().get(k))})
