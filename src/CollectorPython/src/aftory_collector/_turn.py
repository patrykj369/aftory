# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
"""One reporter among the processes of an application (docs/86 §4)."""

import os
import stat
import tempfile

try:
    import fcntl
except ImportError:  # Windows: every process reports for itself.
    fcntl = None  # type: ignore[assignment]


class Turn:
    """
    Workers of one server run the same code, and one event an hour says the same as eight. Those that see the same code
    share a lock file, and only the one that holds it reports; when it ends, the system frees the lock and another
    process goes on. Processes that see different code have different locks, so Aftory hears of every kind.
    """

    def __init__(self, folder: str | None = None) -> None:
        self._folder = folder
        self._key: str | None = None
        self._fd: int | None = None

    def take(self, key: str) -> bool:
        """Whether this process reports for everybody with this key. True too where no lock can be had: twice is harmless."""
        if fcntl is None:
            return True
        if self._key == key and self._fd is not None:
            return True
        self.give_up()
        fd = self._open(key)
        if fd is None:
            return True
        try:
            fcntl.flock(fd, fcntl.LOCK_EX | fcntl.LOCK_NB)
        except OSError:
            os.close(fd)
            return False
        self._key, self._fd = key, fd
        return True

    def give_up(self) -> None:
        # Closing is enough, and right after a fork too: the lock stays with the parent, which has the file open as well.
        if self._fd is not None:
            os.close(self._fd)
        self._key = self._fd = None

    def news(self, key: str, names: list[str]) -> bool:
        """
        Whether this process has loaded something Aftory has not heard of from any process with this key (docs/108 §4). Only
        one worker reports, and a library may be loaded in another. False until the reporter has said what it loaded itself.
        """
        told = self._told(key)
        return told is not None and not told.issuperset(names)

    def told(self, key: str, names: list[str]) -> None:
        """Aftory has accepted an event that names these as loaded."""
        if fcntl is None:
            return
        known = self._told(key) or set()
        fd = self._open(key, "loaded", os.O_APPEND)
        if fd is not None:
            # Appending keeps what another process writes at this moment.
            with open(fd, "a", encoding="utf-8") as file:
                file.writelines(f"{name}\n" for name in names if name not in known)

    def _told(self, key: str) -> set[str] | None:
        fd = None if fcntl is None else self._open(key, "loaded", create=0)
        if fd is None:
            return None
        with open(fd, encoding="utf-8") as file:
            return set(file.read().split("\n"))

    def _open(self, key: str, kind: str = "lock", flags: int = 0, create: int = os.O_CREAT) -> int | None:
        folder = self._folder or os.path.join(tempfile.gettempdir(), f"aftory-collector-{os.getuid()}")
        try:
            os.makedirs(folder, mode=0o700, exist_ok=True)
            # In a directory everybody can write to, somebody else may have been first.
            found = os.lstat(folder)
            if not stat.S_ISDIR(found.st_mode) or found.st_uid != os.getuid() or found.st_mode & 0o022:
                return None
            return os.open(os.path.join(folder, f"{key}.{kind}"), os.O_RDWR | create | flags | os.O_NOFOLLOW | os.O_CLOEXEC, 0o600)
        except OSError:
            return None
