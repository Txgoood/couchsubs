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
    previous_chroma = None
    last_cut = None
    signatures = []
    for timestamp, frame in source_frames(path, "video", start, end):
        if timestamp < next_sample:
            continue
        next_sample = timestamp + 0.5
        gray = frame.reformat(width=9, height=8, format="gray").to_ndarray()
        bits = (gray[:, 1:] > gray[:, :-1]).reshape(64)
        signature = int.from_bytes(np.packbits(bits).tobytes(), "big")
        luma = int(gray.mean())
        rgb = frame.reformat(width=12, height=8, format="rgb24").to_ndarray().mean(axis=(0, 1))
        chroma = tuple(int(channel / 8) for channel in rgb)
        changed = previous is None or (signature ^ previous).bit_count() >= 24 or (
            abs(luma - previous_luma) >= 28 and sum(abs(a - b) for a, b in zip(chroma, previous_chroma)) >= 12)
        cut = changed and (last_cut is None or timestamp - last_cut >= 0.9)
        if cut:
            last_cut = timestamp
        signatures.append({"time": round(timestamp, 3), "hash": f"{signature:016x}{luma:02x}",
                           "color": "".join(f"{channel:02x}" for channel in chroma), "cutCandidate": cut})
        previous, previous_luma, previous_chroma = signature, luma, chroma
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


def transcribe(audio, model_path, device, language):
    from faster_whisper import WhisperModel

    model = WhisperModel(str(model_path), device=device, local_files_only=True, cpu_threads=4,
                         compute_type="float16" if device == "cuda" else "int8")
    segments, info = model.transcribe(audio, language=None if language == "auto" else language, beam_size=5, vad_filter=True,
                                   word_timestamps=True, condition_on_previous_text=False)
    return list(segments), info.language, float(info.language_probability)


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


def cluster_turns(embeddings, threshold=0.66):
    """Use evidence from all turns so the first noisy embedding cannot anchor a scene."""
    import numpy as np

    vectors = {}
    for index, embedding in enumerate(embeddings):
        if embedding is not None and np.isfinite(embedding).all():
            norm = np.linalg.norm(embedding)
            if norm > 0:
                vectors[index] = embedding / norm
    groups = [[i] for i in vectors]
    while len(groups) > 1:
        best = max((float(np.mean([vectors[a] @ vectors[b] for a in left for b in right])), i, j)
                   for i, left in enumerate(groups) for j, right in enumerate(groups[:i]))
        similarity, i, j = best
        if similarity < threshold:
            break
        groups[j].extend(groups.pop(i))

    assignments = [(None, None)] * len(embeddings)
    for label, group in enumerate(sorted((g for g in groups if len(g) > 1), key=min), start=1):
        for index in group:
            peers = [float(vectors[index] @ vectors[peer]) for peer in group if index != peer]
            # A single turn has no independent evidence to support a speaker cluster.
            if peers and min(peers) >= threshold - 0.08:
                assignments[index] = (f"S{label}", round(float(np.mean(peers)), 3))
    return assignments


def timeline(segments, speech, start, end, speaker_model):
    import numpy as np
    import sherpa_onnx

    extractor = sherpa_onnx.SpeakerEmbeddingExtractor(sherpa_onnx.SpeakerEmbeddingExtractorConfig(
        model=str(speaker_model), num_threads=2, provider="cpu"))
    lines, embeddings = [], []
    groups = sorted((group for segment in segments
                     if segment.no_speech_prob < 0.6 or segment.avg_logprob >= -0.8
                     for group in word_groups(segment)), key=lambda group: group[0])
    for begin, finish, transcript in groups:
        text = transcript.strip()
        left = max(0, begin)
        right = min(end - start, finish)
        if not text or not left < right:
            continue
        audio = speech[round(left * 16000):round(right * 16000)]
        metrics = prosody(audio, len(text.split()))
        embedding = None
        if len(audio) >= 24000 and metrics["rmsDb"] >= -46:
            stream = extractor.create_stream()
            stream.accept_waveform(16000, audio.tolist())
            stream.input_finished()
            if extractor.is_ready(stream):
                embedding = np.asarray(extractor.compute(stream))
        embeddings.append(embedding)
        lines.append({"order": len(lines) + 1, "start": round(start + left, 3), "end": round(start + right, 3),
                      "text": text, "characterId": None, "emotionCandidate": None, "prosody": metrics})
    for line, (speaker, similarity) in zip(lines, cluster_turns(embeddings)):
        line.update(speaker=speaker, speakerSimilarity=similarity)
    for line in lines:
        speaker = line["speaker"]
        if speaker is None:
            continue
        peers = [other["prosody"]["pitchMedianHz"] for other in lines if other is not line and
                 other.get("speaker") == speaker and other["prosody"]["pitchMedianHz"] is not None]
        pitch = line["prosody"]["pitchMedianHz"]
        if len(peers) >= 2 and pitch and pitch > 1.18 * np.median(peers) and ("?!" in line["text"] or "!?" in line["text"]):
            line["emotionCandidate"] = "surprised"
    return lines


def analyze(args):
    # Cache misses fail visibly. The worker itself never provisions weights.
    os.environ["HF_HUB_OFFLINE"] = "1"
    import numpy as np
    from scipy.signal import resample_poly
    from inworld_streaming_probe import isolate_stream, save_pcm16_wav

    manifest = json.loads(args.manifest.read_text(encoding="utf-8"))
    if manifest["schemaVersion"] != 1 or manifest["pilot"] not in {PILOT, "Smart Dubbing"}:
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
    print("Replikler kaynak dilinde çözümleniyor…", flush=True)
    language = args.language or manifest.get("sourceLanguage", "auto")
    if language not in {"auto", "tr", "en"}:
        raise ValueError("Desteklenmeyen kaynak dil.")
    asr16 = speech16 if args.asr_audio == "isolated" else np.ascontiguousarray(
        resample_poly(audio.mean(axis=1), 1, 3), dtype=np.float32)
    segments, detected_language, probability = infer_with_fallback("transcription", args.device, stages,
                                   lambda device: transcribe(asr16, model, device, language))
    lines = timeline(segments, speech16, start, end, speaker_model)
    with tempfile.TemporaryDirectory(prefix=".pilot-", dir=result.parent) as directory:
        staging = Path(directory) / "result"
        staging.mkdir()
        if args.save_stems:
            for name, samples in (("speech", speech), ("music-estimate", music), ("effects-residual", effects)):
                save_pcm16_wav(staging / f"{name}.wav", samples)
        publish(staging / "analysis.json", {"schemaVersion": 1, "pilot": manifest["pilot"], "start": start, "end": end,
                "language": detected_language, "languageProbability": probability, "asrAudio": args.asr_audio,
                "stages": stages, "speakerDevice": "cpu",
                "backgroundMethod": "harmonic estimate and residual",
                "stemsSaved": args.save_stems, "scenes": scenes, "lines": lines})
        staging.rename(result)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("manifest", type=Path)
    parser.add_argument("--asr-model", required=True, type=Path)
    parser.add_argument("--speaker-model", required=True, type=Path)
    parser.add_argument("--language", choices=("auto", "tr", "en"))
    parser.add_argument("--asr-audio", choices=("original", "isolated"), default="original")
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