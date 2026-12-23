# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import hashlib
import json
import os
import pathlib
import unittest

from aftory_collector import __main__ as cli
from aftory_collector import _trees
from tests.support import Environment, digest

VECTORS = pathlib.Path(__file__).resolve().parents[3] / "contracts/collector/tree-digest.v1.json"
FAST = _trees.Pace(rest=lambda _: None)


class DigestTests(unittest.TestCase):
    def test_vectors_of_the_specification(self) -> None:
        shared = json.loads(VECTORS.read_text(encoding="utf-8"))
        self.assertTrue(shared["cases"] and shared["refused"])
        for v in shared["cases"]:
            files = [(f["path"], hashlib.sha256(f["content"].encode()).hexdigest()) for f in v["files"]]
            self.assertEqual(v["digest"], _trees.tree_digest(files), v["name"])
        for v in shared["refused"]:
            with self.assertRaises(ValueError, msg=v["name"]) as refused:
                _trees.tree_digest((f["path"], f["sha256"]) for f in v["files"])
            self.assertEqual(v["error"], str(refused.exception), v["name"])

    def test_what_is_code(self) -> None:
        for path in ("a.py", "a/b.PY", "a.pyc", "x.cpython-313-x86_64-linux-gnu.so", "libs/libz.so.1.3", "a.pyd", "a.dll", "a.dylib"):
            self.assertTrue(_trees.is_code(path), path)
        for path in ("a.txt", "a.html", "__pycache__/a.cpython-313.pyc", "a.pyi", "a.so.txt", "py", ".py"):
            self.assertFalse(_trees.is_code(path), path)


class TreeTests(Environment):
    def test_application(self) -> None:
        self.write(self.app / "main.py", "a")
        self.write(self.app / "shop/models.py", "b")
        for other in ("shop/page.html", "shop/__pycache__/models.cpython-313.pyc", ".git/hook.py", "settings.env", "node/venv/x.py"):
            self.write(self.app / other, "x")
        self.write(self.app / "node/venv/pyvenv.cfg", "")
        tree = _trees.application(str(self.app), FAST)
        assert tree is not None
        self.assertEqual(("tree:app", digest({"main.py": "a", "shop/models.py": "b"})), (tree.name, tree.digest))

    def test_packages(self) -> None:
        self.package("Shop_Core.Lib", "2.0+local.1", {"shop_core/__init__.py": "x", "shop_core/data.json": "{}"})
        self.package("types-only", "1.0", {"types_only/py.typed": ""})
        self.package("pip", "25.0", {"pip/__init__.py": ""})
        self.package("no-record", "1.0", {"no_record.py": ""}, record=False)
        self.package("half", "1.0", {"half/a.py": "a", "half/b.py": "b"})
        (self.packages / "half/b.py").unlink()
        trees, unlisted = _trees.packages(FAST, path=[str(self.packages)])
        self.assertEqual({"tree:shop-core-lib@2.0+local.1": digest({"shop_core/__init__.py": "x"}), "tree:half@1.0": None}, {t.name: t.digest for t in trees})
        self.assertEqual(["no-record"], unlisted)

    def test_manifest(self) -> None:
        self.package("lib-a", "1.0", {"lib_a.py": "a"})
        self.package("gunicorn", "27.0", {"gunicorn/app.py": "g"})
        self.write(self.app / "main.py", "m")
        found = cli.manifest("shop-1", "1.0", str(self.app), ["Gunicorn"], path=[str(self.packages)])
        self.assertEqual([{"name": "tree:app", "algorithm": "sha256", "digest": digest({"main.py": "m"})},
                          {"name": "tree:lib-a@1.0", "algorithm": "sha256", "digest": digest({"lib_a.py": "a"})}], found["artifacts"])
        (self.packages / "lib_a.py").unlink()
        with self.assertRaisesRegex(_trees.ScanError, "lib-a"):
            cli.manifest("shop-1", "1.0", str(self.app), path=[str(self.packages)])
        with self.assertRaisesRegex(_trees.ScanError, "No code"):
            os.unlink(self.app / "main.py")
            cli.manifest("shop-1", "1.0", str(self.app), ["lib-a"], path=[str(self.packages)])
