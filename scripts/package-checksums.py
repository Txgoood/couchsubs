#!/usr/bin/env python3
# SPDX-License-Identifier: AGPL-3.0-only
"""Hash development artifacts. Run from the repository root after packaging."""
import hashlib
import json
import os
from pathlib import Path
import sys


def manifest(roots):
    files = {}
    for root in roots:
        paths = sorted(p for p in root.rglob("*") if p.is_file())
        if not paths:
            raise ValueError(f"Empty package directory {root}")
        for path in paths:
            if path.is_symlink() or path.name.lower() in {"secure.dat", "settings.json", "live-diagnostics.jsonl"}:
                raise ValueError(f"Unexpected package member {path}")
            digest = hashlib.sha256()
            with path.open("rb") as stream:
                for block in iter(lambda: stream.read(1024 * 1024), b""):
                    digest.update(block)
            files[path.as_posix()] = digest.hexdigest()
    return {"schema": 1, "commit": os.environ.get("GITHUB_SHA"), "sha256": files}


if __name__ == "__main__":
    if len(sys.argv) < 2:
        raise SystemExit("Provide the package directories")
    result = manifest([Path(arg) for arg in sys.argv[1:]])
    Path("package-sha256.json").write_text(json.dumps(result, indent=2), encoding="utf-8")
