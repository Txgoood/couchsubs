# SPDX-License-Identifier: AGPL-3.0-only
import hashlib
import pathlib
import runpy
import tempfile
import unittest

manifest = runpy.run_path(str(pathlib.Path(__file__).with_name("package-checksums.py")))["manifest"]


class PackageTests(unittest.TestCase):
    def test_multi_block_hash(self):
        with tempfile.TemporaryDirectory() as folder:
            root = pathlib.Path(folder)
            payload = b"test" * 270000
            (root / "App.exe").write_bytes(payload)
            self.assertEqual(list(manifest([root])["sha256"].values()),
                             [hashlib.sha256(payload).hexdigest()])

    def test_empty_directory_and_local_state_rejected(self):
        with tempfile.TemporaryDirectory() as folder:
            root = pathlib.Path(folder)
            with self.assertRaises(ValueError):
                manifest([root])
            (root / "SECURE.dat").write_bytes(b"dummy")
            with self.assertRaises(ValueError):
                manifest([root])
