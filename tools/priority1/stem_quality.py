# SPDX-License-Identifier: AGPL-3.0-only
"""Offline, matched-reference analysis. No approval for live mixing is inferred."""
import argparse
import json
from pathlib import Path

import numpy as np

from inworld_streaming_probe import read_pcm16_wav, subtract_center_stem


def measure(voice, stereo, estimate):
    if voice.ndim != 1 or stereo.shape != (len(voice), 2) or estimate.shape != voice.shape:
        raise ValueError("Expected aligned mono speech, stereo mix and mono stem")
    if not len(voice) or not all(np.isfinite(x).all() and np.abs(x).max() <= 1
                                for x in (voice, stereo, estimate)):
        raise ValueError("Invalid PCM")
    background = stereo.mean(axis=1) - voice
    references = np.column_stack((voice, background)).astype(np.float64)
    gains, _, rank, _ = np.linalg.lstsq(references, estimate, rcond=None)
    if rank != 2:
        raise ValueError("Speech and background must be independent")
    mixed = subtract_center_stem(stereo, estimate)
    return {
        "frames": len(voice),
        "voice_gain": float(gains[0]),
        "background_leakage_gain": float(gains[1]),
        "stem_error_rms": float(np.sqrt(np.mean((estimate - voice) ** 2))),
        "side_error_peak": float(np.abs(np.diff(stereo, axis=1) - np.diff(mixed, axis=1)).max()),
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("speech", type=Path)
    parser.add_argument("mix", type=Path)
    source = parser.add_mutually_exclusive_group(required=True)
    source.add_argument("--rnnoise", action="store_true")
    source.add_argument("--inworld", choices=("cpu", "cuda"))
    source.add_argument("--stem", type=Path, help="Aligned offline model result, e.g. ONNX")
    args = parser.parse_args()
    clean = read_pcm16_wav(args.speech).mean(axis=1)
    stereo = read_pcm16_wav(args.mix)
    if stereo.shape != (len(clean), 2):
        parser.error("The mix must be a matching stereo PCM16 WAV")
    if args.rnnoise:
        from rnnoise_listening_probe import separate
        estimate = separate(stereo, np)
    elif args.inworld:
        from inworld_streaming_probe import isolate_stream
        estimate, _ = isolate_stream(stereo, args.inworld, 2)
    else:
        estimate = read_pcm16_wav(args.stem).mean(axis=1)
    print(json.dumps(measure(clean, stereo, estimate), indent=2, allow_nan=False))


if __name__ == "__main__":
    main()
