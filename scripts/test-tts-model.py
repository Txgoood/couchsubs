# SPDX-License-Identifier: AGPL-3.0-only
"""Download the exact model used by the macOS voice integration tests."""
import hashlib
import re
import subprocess
from pathlib import Path

source = Path("core/Sources/CouchSubsCore/Dubbing/DubbingModel.swift").read_text()
revision = re.search(r'revision = "([0-9a-f]+)"', source).group(1)
files = re.findall(r'File\(name: "([^"]+)", bytes: [\d_]+, sha256: "([0-9a-f]{64})"\)', source)
if not files or len(files) != source.count("File(name:"):
    raise ValueError("Incomplete model manifest")
for name, expected in files:
    path = Path("model") / name
    if not path.resolve().is_relative_to(Path("model").resolve()):
        raise ValueError(name)
    url = f"https://huggingface.co/wite-tech/pocket-tts-turkish/resolve/{revision}/{name}"
    subprocess.run(["curl", "--retry", "3", "-fsSL", "--create-dirs", "-o", path, url], check=True)
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(chunk)
    if digest.hexdigest() != expected:
        raise ValueError(name)
    print(f"Verified {name}")
