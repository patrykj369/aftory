# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
"""Real processes, looked at with the collector's own eyes (docs/86 §3)."""

import os
import py_compile
import shutil
import unittest
from typing import Any

from tests.support import Environment, digest


class ObserverTests(Environment):
    def setUp(self) -> None:
        super().setUp()
        self.write(self.app / "main.py", "import lib_a\nfrom shop import models\n")
        self.write(self.app / "shop/__init__.py", "")
        self.write(self.app / "shop/models.py", "PRICE = 1\n")
        self.package("lib-a", "1.0", {"lib_a/__init__.py": "VALUE = 1\n", "lib_a/late.py": "LATE = 1\n"})
        self.package("lib-b", "1.0", {"lib_b.py": "B = 1\n"})
        self.app_digest = digest({"main.py": "import lib_a\nfrom shop import models\n", "shop/__init__.py": "", "shop/models.py": "PRICE = 1\n"})
        self.a_digest = digest({"lib_a/__init__.py": "VALUE = 1\n", "lib_a/late.py": "LATE = 1\n"})

    def test_an_ordinary_process(self) -> None:
        for seen in self.look("import main"):
            self.assertEqual({"digest": self.app_digest, "changed": False, "loaded": True}, seen["tree:app"])
            self.assertEqual({"digest": self.a_digest, "changed": False, "loaded": True}, seen["tree:lib-a@1.0"])
            self.assertEqual({"digest": digest({"lib_b.py": "B = 1\n"}), "changed": False, "loaded": False}, seen["tree:lib-b@1.0"])
            self.assertEqual("", seen["notes"]["all"])

    def test_replaced_files_are_a_change_and_the_digest_stays(self) -> None:
        path = self.packages / "lib_a/__init__.py"
        first, second = self.look("import main", f"open({str(path)!r}, 'w').write('VALUE = 2\\n')")
        self.assertFalse(first["tree:lib-a@1.0"]["changed"])
        self.assertEqual({"digest": self.a_digest, "changed": True, "loaded": True}, second["tree:lib-a@1.0"])
        self.assertFalse(second["tree:app"]["changed"])

    def test_same_bytes_again_are_no_change(self) -> None:
        path = self.packages / "lib_a/__init__.py"
        _, second = self.look("import main", f"p = pathlib.Path({str(path)!r}); t = p.read_text(); p.unlink(); p.write_text(t); os.chmod(p, 0o600)")
        self.assertFalse(second["tree:lib-a@1.0"]["changed"])

    def test_new_and_removed_application_files_are_a_change(self) -> None:
        _, second = self.look("import main", f"open({str(self.app / 'new.py')!r}, 'w').close()")
        self.assertTrue(second["tree:app"]["changed"])
        os.unlink(self.app / "new.py")
        _, second = self.look("import main", f"os.unlink({str(self.app / 'shop/models.py')!r})")
        self.assertTrue(second["tree:app"]["changed"])

    def test_directory_that_is_a_link_to_the_release(self) -> None:
        releases = self.root / "releases"
        self.app.rename(releases)
        self.app.symlink_to(releases)
        other = self.root / "other"
        self.write(other / "main.py", "")
        first, second = self.look("import main", f"os.unlink({str(self.app)!r}); os.symlink({str(other)!r}, {str(self.app)!r})")
        self.assertEqual({"digest": self.app_digest, "changed": False, "loaded": True}, first["tree:app"])
        self.assertEqual({"digest": self.app_digest, "changed": True, "loaded": True}, second["tree:app"])

    def test_files_written_after_the_start_prove_nothing(self) -> None:
        path = self.packages / "lib_a/__init__.py"
        # An old date does not hide it: the change time is new.
        code = f"import main; time.sleep(1.3); open({str(path)!r}, 'w').write('VALUE = 2\\n'); os.utime({str(path)!r}, (1e9, 1e9))"
        for seen in self.look(code):
            self.assertEqual({"digest": None, "changed": True, "loaded": True}, seen["tree:lib-a@1.0"])
            self.assertEqual(self.app_digest, seen["tree:app"]["digest"])

    def test_stale_bytecode_is_what_python_runs(self) -> None:
        source = self.packages / "lib_a/__init__.py"
        when = os.stat(source).st_mtime
        source.write_text("VALUE = 0\n")
        os.utime(source, (when, when))
        py_compile.compile(str(source))
        source.write_text("VALUE = 1\n")
        os.utime(source, (when, when))
        [ran], *seen = self.run_and_look()
        self.assertEqual(0, ran, "Python takes the cache of the old source")
        for s in seen:
            self.assertEqual({"digest": None, "changed": False, "loaded": True}, s["tree:lib-a@1.0"])
            self.assertIn("cached bytecode of tree:lib-a@1.0", s["notes"]["all"])

    def test_cache_without_a_date_is_checked_too(self) -> None:
        source = self.packages / "lib_a/__init__.py"
        source.write_text("VALUE = 7\n")
        py_compile.compile(str(source), invalidation_mode=py_compile.PycInvalidationMode.UNCHECKED_HASH)
        self.write(source, "VALUE = 1\n")
        [ran], first, _ = self.run_and_look()
        self.assertEqual((7, None), (ran, first["tree:lib-a@1.0"]["digest"]))

    def test_outdated_cache_is_not_what_ran(self) -> None:
        source = self.packages / "lib_a/__init__.py"
        source.write_text("VALUE = 123\n")
        py_compile.compile(str(source))
        self.write(source, "VALUE = 1\n")
        [ran], first, _ = self.run_and_look()
        self.assertEqual((1, self.a_digest), (ran, first["tree:lib-a@1.0"]["digest"]))

    def run_and_look(self) -> Any:
        # Without writing caches: the one on the disk has to be the one that was used.
        return self.look("sys.dont_write_bytecode = True; import main; print(json.dumps([main.lib_a.VALUE]))")

    def test_module_from_another_directory_in_front(self) -> None:
        self.write(self.root / "patched/lib_a/__init__.py", "VALUE = 9\n")
        first, _ = self.look(f"sys.path.insert(0, {str(self.root / 'patched')!r}); import main")
        self.assertIsNone(first["tree:lib-a@1.0"]["digest"])
        self.assertIn("another directory", first["notes"]["all"])
        self.assertNotIn(str(self.root), first["notes"]["all"], "no paths in the log")

    def test_file_that_the_package_does_not_list(self) -> None:
        self.write(self.packages / "lib_a/extra.py", "")
        first, _ = self.look("import main, lib_a.extra")
        self.assertIsNone(first["tree:lib-a@1.0"]["digest"])

    def test_virtual_environment_in_the_application_directory(self) -> None:
        site = self.app / ".venv/lib/python3/site-packages"
        site.parent.mkdir(parents=True)
        self.packages.rename(site)
        self.packages = site
        self.write(self.app / ".venv/pyvenv.cfg", "")
        # virtualenv and uv leave this one there, and every process loads it.
        self.write(site / "_virtualenv.py", "")
        first, _ = self.look("import _virtualenv, main")
        self.assertEqual((self.app_digest, self.a_digest, ""), (first["tree:app"]["digest"], first["tree:lib-a@1.0"]["digest"], first["notes"]["all"]))
        # Any other hidden directory is not in the release: code from there makes it unknown.
        self.write(self.app / ".plugins/extra.py", "")
        first, _ = self.look(f"sys.path.append({str(self.app / '.plugins')!r}); import main, extra")
        self.assertIsNone(first["tree:app"]["digest"])

    def test_application_as_a_package(self) -> None:
        first, _ = self.look("sys.path.pop(0); import lib_a", application=False)
        self.assertEqual({"tree:lib-a@1.0", "tree:lib-b@1.0", "notes"}, set(first))

    def test_module_imported_later(self) -> None:
        path = self.packages / "lib_a/late.py"
        _, second = self.look("import main", "import lib_a.late")
        self.assertEqual({"digest": self.a_digest, "changed": False, "loaded": True}, second["tree:lib-a@1.0"])
        _, second = self.look("import main", f"open({str(path)!r}, 'w').write('LATE = 2\\n'); import lib_a.late")
        self.assertTrue(second["tree:lib-a@1.0"]["changed"])

    def test_a_module_that_answers_every_question_is_left_alone(self) -> None:
        self.write(self.app / "shop/models.py", "def __getattr__(name):\n    raise SystemExit(name)\n")
        self.look("import main; import types; sys.modules['odd'] = object(); sys.modules['none'] = None")


@unittest.skipUnless(hasattr(os, "fork") and os.path.exists("/proc/self/stat"), "needs fork and /proc")
class ForkTests(Environment):
    """A server that was started long before the files were replaced, and a worker it forks now."""

    CODE = """
import json, logging, os, time
{before}
time.sleep(1.3)
{deploy}
time.sleep(0.1)
if os.fork() == 0:
    from aftory_collector import _observer, _process
    import lib_a
    seen = [dict(digest=a.digest, changed=a.changed) for a in _observer.Observer(None).observe()]
    print(json.dumps(seen + [_process.OWN_START - _process.STARTED, lib_a.value()]), flush=True)
    os._exit(0)
os.wait()
"""

    OLD, NEW = "def value():\n    return 1\n", "def value():\n    return 2\n"

    def worker(self, before: str, deploy: str) -> Any:
        self.package("lib-a", "1.0", {"lib_a.py": self.OLD})
        return self.run_python(self.CODE.format(before=before, deploy=deploy))[0]

    def replaced(self) -> str:
        return f"open({str(self.packages / 'lib_a.py')!r}, 'w').write({self.NEW!r})"

    def moved(self) -> str:
        """The new version was unpacked before the server started and its directory is moved into place: every date is old."""
        new = self.root / "new"
        shutil.copytree(self.packages, new)
        self.write(new / "lib_a.py", self.NEW)
        return f"os.rename({str(self.packages)!r}, {str(self.root / 'old')!r}); os.rename({str(new)!r}, {str(self.packages)!r})"

    def test_worker_that_loads_the_code_itself(self) -> None:
        for deploy in (self.replaced, self.moved):
            self.package("lib-a", "1.0", {"lib_a.py": self.OLD})
            seen, older, value = self.worker("", deploy())
            self.assertEqual(({"digest": digest({"lib_a.py": self.NEW}), "changed": False}, 2), (seen, value))
            self.assertGreater(older, 1, "the server is older than the worker")

    def test_worker_that_inherited_the_code(self) -> None:
        for deploy in (self.replaced, self.moved):
            self.package("lib-a", "1.0", {"lib_a.py": self.OLD})
            seen, _, value = self.worker("import lib_a", deploy())
            self.assertEqual(({"digest": None, "changed": True}, 1), (seen, value))

    def test_inherited_code_that_is_still_the_same(self) -> None:
        seen, _, value = self.worker("import lib_a", "")
        self.assertEqual(({"digest": digest({"lib_a.py": self.OLD}), "changed": False}, 1), (seen, value))

    def test_link_switched_under_a_running_server(self) -> None:
        new = self.root / "new"
        shutil.copytree(self.packages, new)
        self.package("lib-a", "1.0", {"lib_a.py": "VALUE = 1\n"})
        shutil.copytree(self.packages, new, dirs_exist_ok=True)
        self.write(new / "lib_a.py", "VALUE = 2\n")
        self.packages.rename(self.root / "old")
        self.packages.symlink_to(self.root / "old")
        deploy = f"os.unlink({str(self.packages)!r}); os.symlink({str(new)!r}, {str(self.packages)!r})"
        for before, expected in (("import lib_a", {"digest": None, "changed": True}), ("", {"digest": digest({"lib_a.py": "VALUE = 2\n"}), "changed": False})):
            self.packages.unlink()
            self.packages.symlink_to(self.root / "old")
            code = self.CODE.format(before=before, deploy=deploy).replace("lib_a.value()", "lib_a.VALUE")
            self.assertEqual(expected, self.run_python(code)[0][0])
