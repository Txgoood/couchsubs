# SPDX-License-Identifier: AGPL-3.0-only
"""Read the RAVDESS test inputs only. No recordings go into the installer."""
import hashlib
import io
import urllib.error
import zipfile

PRIMARY = "https://zenodo.org/records/1188976/files/Audio_Speech_Actors_01-24.zip?download=1"
MIRROR = ("https://huggingface.co/datasets/viks66/ravdess_speech/resolve/"
          "7d9639f0854a3a5d20df2552851abbe9f6493797/ravdess.zip")
MIRROR_SHA = "cb3f3c132c979d50cf13ac9d28e9451ff8066d16cbf6d47ab827e1616e8b7ee4"


def speech_archive(get, local=None):
    if local:
        return zipfile.ZipFile(local), ""
    try:
        data = get(PRIMARY)
    except (urllib.error.URLError, TimeoutError) as error:
        if isinstance(error, urllib.error.HTTPError) and error.code not in (429, 500, 502, 503, 504):
            raise
        print("RAVDESS source unavailable, checking pinned test mirror", flush=True)
        data = get(MIRROR)
        if hashlib.sha256(data).hexdigest() != MIRROR_SHA:
            raise RuntimeError("RAVDESS mirror checksum mismatch")
        return zipfile.ZipFile(io.BytesIO(data)), "ravdess/"
    return zipfile.ZipFile(io.BytesIO(data)), ""
