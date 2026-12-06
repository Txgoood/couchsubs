# SPDX-License-Identifier: AGPL-3.0-only
"""Analyze explicitly selected local video. No live CouchSubs services are used."""
import argparse
import json
import os
from pathlib import Path
import sys
import tempfile
import time

RATE = 48000
MAX_SECONDS = 60
PILOT = "Day Release – Meet Mattia & Kat"


def publish(path, value):
    temporary = path.with_suffix(".tmp")
    try:
        with temporary.open("x", encoding="utf-8") as stream:
            json.dump(value, stream, ensure_ascii=False, indent=2, allow_nan=False)
        temporary.replace(path)
    finally:
        temporary.unlink(missing_ok=True)


def local_file(value):
    supplied = Path(value)
    if not supplied.is_absolute():
        raise ValueError("Yerel video dosyası gerekli.")
    path = supplied.resolve(strict=True)
    if str(path).startswith("\\\\") or not path.is_file():
        raise ValueError("Yerel video dosyası gerekli.")
    return path


def seconds(value):
    hours, minutes, tail = value.split(":")
    return int(hours) * 3600 + int(minutes) * 60 + float(tail)


def bounds(manifest):
    start = seconds(manifest["start"]) if manifest["start"] is not None else 0
    duration = seconds(manifest["video"]["duration"])
    end = seconds(manifest["end"]) if manifest["end"] is not None else duration
    if not 0 <= start < end <= duration or not 0.1 <= end - start <= MAX_SECONDS:
        raise ValueError("Video içinden 0,1 ile 60 saniye arasında bir aralık seç.")
    return start, end


def source_frames(path, kind, start, end):
    import av

    with av.open(str(path), options={"protocol_whitelist": "file"}) as source:
        streams = getattr(source.streams, kind)
        if not streams:
            raise ValueError(f"Dosyada {kind} izi yok.")
        origin = (source.start_time or 0) / av.time_base
        if start > 1:
            source.seek(round((origin + start - 1) * av.time_base), backward=True)
        for frame in source.decode(streams[0]):
            if frame.time is None:
                continue
            timestamp = frame.time - origin
            if timestamp >= end:
                break
            yield timestamp, frame


def decode_audio(path, start, end):
    import av
    import numpy as np

    count = round((end - start) * RATE)
    audio = np.zeros((count, 2), dtype=np.float32)
    resampler = av.AudioResampler(format="fltp", layout="stereo", rate=RATE)
    offset = None
    written = 0

    def copy(block, index):
        nonlocal written
        samples = block.to_ndarray().T
        left = max(0, index)
        right = min(count, index + len(samples))
        if left < right:
            audio[left:right] = samples[left - index:right - index]
            written += right - left
        return index + len(samples)

    for timestamp, frame in source_frames(path, "audio", start, end):
        # Flush at discontinuities so silence and video-relative timing are preserved.
        incoming = round((timestamp - start) * RATE)
        if offset is None:
            offset = incoming
        elif abs(incoming - offset) > RATE // 20:
            for block in resampler.resample(None):
                offset = copy(block, offset)
            resampler = av.AudioResampler(format="fltp", layout="stereo", rate=RATE)
            offset = incoming
        for block in resampler.resample(frame):
            offset = copy(block, offset)
    if offset is not None:
        for block in resampler.resample(None):
            offset = copy(block, offset)
    if not written or not np.isfinite(audio).all():
        raise ValueError("Aralıkta okunabilir ses bulunamadı.")
    return audio


def scene_signatures(path, start, end):
    import numpy as np

    next_sample = start
    previous = None
    previous_luma = None
    signatures = []
    for timestamp, frame in source_frames(path, "video", start, end):
        if timestamp < next_sample:
            continue
        next_sample = timestamp + 0.5
        gray = frame.reformat(width=9, height=8, format="gray").to_ndarray()
        bits = (gray[:, 1:] > gray[:, :-1]).reshape(64)
        signature = int.from_bytes(np.packbits(bits).tobytes(), "big")
        luma = int(gray.mean())
        cut = previous is None or (signature ^ previous).bit_count() >= 22 or abs(luma - previous_luma) >= 30
        signatures.append({"time": round(timestamp, 3), "hash": f"{signature:016x}{luma:02x}", "cutCandidate": cut})
        previous, previous_luma = signature, luma
    if not signatures:
        raise ValueError("Aralıkta okunabilir video karesi yok.")
    return signatures


def split_background(background):
    """Estimate sustained tonal material and a residual with a spectrogram mask."""
    import numpy as np
    from scipy.ndimage import median_filter
    from scipy.signal import istft, stft

    estimates = []
    for channel in background.T:
        _, _, spectrum = stft(channel, fs=RATE, nperseg=2048, noverlap=1536)
        amplitude = np.abs(spectrum)
        sustained = median_filter(amplitude, size=(1, 31), mode="nearest")
        transient = median_filter(amplitude, size=(17, 1), mode="nearest")
        power = sustained ** 2
        mask = power / np.maximum(power + transient ** 2, 1e-12)
        _, estimate = istft(spectrum * mask, fs=RATE, nperseg=2048, noverlap=1536)
        estimates.append(estimate[:len(channel)])
    music = np.stack(estimates, axis=1)
    return music, background - music


def choose_cluster(embedding, clusters, threshold=0.64, margin=0.06):
    import numpy as np

    length = np.linalg.norm(embedding)
    if not np.isfinite(length) or length == 0:
        return None, None
    vector = embedding / length
    scores = sorted(((float(center @ vector), index) for index, center in enumerate(clusters)), reverse=True)
    if scores and scores[0][0] >= threshold:
        score, index = scores[0]
        if len(scores) > 1 and score - scores[1][0] < margin:
            return None, round(score, 3)
        return f"S{index + 1}", round(score, 3)
    clusters.append(vector)
    return f"S{len(clusters)}", None


def prosody(samples, words):
    import numpy as np
    from scipy.signal import correlate

    rms = float(np.sqrt(np.mean(samples ** 2))) if len(samples) else 0
    pitches = []
    for offset in range(0, len(samples) - 640, 640):
        frame = samples[offset:offset + 640]
        frame = frame - frame.mean()
        if float(frame @ frame) < 0.001:
            continue
        correlations = correlate(frame, frame, mode="full")[639:]
        lag = int(np.argmax(correlations[40:230])) + 40
        if correlations[lag] > 0.55 * correlations[0]:
            pitches.append(16000 / lag)
    pace = round(words * 16000 / len(samples), 2) if len(samples) else 0
    spread = round(float(np.percentile(pitches, 90) - np.percentile(pitches, 10)), 1) if len(pitches) >= 5 else None
    tone = None
    if spread is not None:
        tone = "animated" if spread >= 55 and pace >= 2.7 else "restrained" if spread <= 28 and pace <= 2 else None
    return {"rmsDb": round(20 * np.log10(max(rms, 0.00001)), 1), "wordsPerSecond": pace,
            "pitchMedianHz": round(float(np.median(pitches)), 1) if pitches else None,
            "pitchSpreadHz": spread, "toneCandidate": tone}


def infer_with_fallback(stage, preferred, report, action):
    started = time.perf_counter()
    fallback = None
    device = preferred
    try:
        value = action(device)
    except (RuntimeError, OSError, ValueError) as error:
        if device != "cuda":
            raise
        fallback = str(error)[:450]
        device = "cpu"
        value = action(device)
    report[stage] = {"device": device, "elapsedSeconds": round(time.perf_counter() - started, 3),
                     "fallback": fallback}
    return value


def transcribe(audio, model_path, device):
    from faster_whisper import WhisperModel

    model = WhisperModel(str(model_path), device=device, local_files_only=True, cpu_threads=4,
                         compute_type="float16" if device == "cuda" else "int8")
    segments, _ = model.transcribe(audio, language="tr", beam_size=3, vad_filter=True,
                                   word_timestamps=True, condition_on_previous_text=False)
    return list(segments)


def word_groups(segment):
    words = segment.words or []
    if not words:
        yield segment.start, segment.end, segment.text
        return
    group = []
    for word in words:
        if group and (word.start - group[-1].end >= 0.45 or word.end - group[0].start >= 4):
            yield group[0].start, group[-1].end, "".join(item.word for item in group)
            group.clear()
        group.append(word)
    if group:
        yield group[0].start, group[-1].end, "".join(item.word for item in group)


def timeline(segments, speech, start, end, speaker_model):
    import numpy as np
    import sherpa_onnx

    extractor = sherpa_onnx.SpeakerEmbeddingExtractor(sherpa_onnx.SpeakerEmbeddingExtractorConfig(
        model=str(speaker_model), num_threads=2, provider="cpu"))
    clusters = []
    lines = []
    groups = sorted((group for segment in segments for group in word_groups(segment)), key=lambda group: group[0])
    for begin, finish, transcript in groups:
        text = transcript.strip()
        left = max(0, begin)
        right = min(end - start, finish)
        if not text or not left < right:
            continue
        audio = speech[round(left * 16000):round(right * 16000)]
        label, score = None, None
        if len(audio) >= 19200:
            stream = extractor.create_stream()
            stream.accept_waveform(16000, audio.tolist())
            stream.input_finished()
            if extractor.is_ready(stream):
                label, score = choose_cluster(np.asarray(extractor.compute(stream)), clusters)
        metrics = prosody(audio, len(text.split()))
        lines.append({"order": len(lines) + 1, "start": round(start + left, 3), "end": round(start + right, 3),
                      "text": text, "speaker": label, "speakerSimilarity": score, "characterId": None,
                      "emotionCandidate": "surprised" if "?!" in text or "!?" in text else None,
                      "prosody": metrics})
    return lines


def analyze(args):
    # Cache misses fail visibly. The worker itself never provisions weights.
    os.environ["HF_HUB_OFFLINE"] = "1"
    import numpy as np
    from scipy.signal import resample_poly
    from inworld_streaming_probe import isolate_stream, save_pcm16_wav

    manifest = json.loads(args.manifest.read_text(encoding="utf-8"))
    if manifest["schemaVersion"] != 1 or manifest["pilot"] != PILOT:
        raise ValueError("Geçersiz Smart Dubbing pilot kaydı.")
    start, end = bounds(manifest)
    source = local_file(manifest["sourcePath"])
    model = args.asr_model.resolve(strict=True)
    if not (model / "model.bin").is_file():
        raise ValueError("Yerel çok dilli faster-whisper model klasörü gerekli.")
    speaker_model = local_file(args.speaker_model)
    result = args.manifest.with_suffix(".analysis")
    if result.exists():
        raise FileExistsError("Bu kayıt zaten analiz edilmiş. Yeni analiz için videoyu tekrar ekle.")
    stages = {}
    print("Ses ve sahne kareleri okunuyor…", flush=True)
    audio = decode_audio(source, start, end)
    scenes = scene_signatures(source, start, end)
    print("Konuşma ayrıştırılıyor…", flush=True)
    speech, _ = infer_with_fallback("separation", args.device, stages,
                                   lambda device: isolate_stream(audio, device, 2))
    background = audio - speech[:, None]
    music, effects = split_background(background)
    speech16 = np.ascontiguousarray(resample_poly(speech, 1, 3), dtype=np.float32)
    print("Türkçe replikler çözümleniyor…", flush=True)
    segments = infer_with_fallback("transcription", args.device, stages,
                                   lambda device: transcribe(speech16, model, device))
    lines = timeline(segments, speech16, start, end, speaker_model)
    with tempfile.TemporaryDirectory(prefix=".pilot-", dir=result.parent) as directory:
        staging = Path(directory) / "result"
        staging.mkdir()
        if args.save_stems:
            for name, samples in (("speech", speech), ("music-estimate", music), ("effects-residual", effects)):
                save_pcm16_wav(staging / f"{name}.wav", samples)
        publish(staging / "analysis.json", {"schemaVersion": 1, "pilot": PILOT, "start": start, "end": end,
                "language": "tr", "stages": stages, "speakerDevice": "cpu",
                "backgroundMethod": "harmonic estimate and residual",
                "stemsSaved": args.save_stems, "scenes": scenes, "lines": lines})
        staging.rename(result)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("manifest", type=Path)
    parser.add_argument("--asr-model", required=True, type=Path)
    parser.add_argument("--speaker-model", required=True, type=Path)
    parser.add_argument("--device", choices=("cpu", "cuda"), default="cpu")
    parser.add_argument("--save-stems", action="store_true", help="Write local WAV estimates from authorized input.")
    args = parser.parse_args()
    try:
        analyze(args)
    except Exception as error:
        print(str(error), file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())