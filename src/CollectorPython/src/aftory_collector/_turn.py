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

    def _open(self, key: str) -> int | None:
        folder = self._folder or os.path.join(tempfile.gettempdir(), f"aftory-collector-{os.getuid()}")
        try:
            os.makedirs(folder, mode=0o700, exist_ok=True)
            # In a directory everybody can write to, somebody else may have been first.
            found = os.lstat(folder)
            if not stat.S_ISDIR(found.st_mode) or found.st_uid != os.getuid() or found.st_mode & 0o022:
                return None
            return os.open(os.path.join(folder, f"{key}.lock"), os.O_RDWR | os.O_CREAT | os.O_NOFOLLOW | os.O_CLOEXEC, 0o600)
        except OSError:
            return None
