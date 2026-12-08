# SPDX-License-Identifier: AGPL-3.0-only
"""Resolve an immutable upstream revision, verify LFS SHA256, and smoke-test real speech.
CI report is not an independent accuracy evaluation: RAVDESS may overlap training.
"""
import argparse, hashlib, json, pathlib, time, urllib.request, zipfile, io, wave
import numpy as np
import onnxruntime as ort
from scipy.signal import resample_poly

REPO = "onnx-community/wav2vec2-emotion-recognition-ONNX"
BASE = "https://huggingface.co"
REVISION = "8e0e66145d3a67fb99291f7834d35f073581114b"
MODEL = "onnx/model_q4.onnx"
MODEL_BYTES = 89_860_722
MODEL_SHA256 = "363653a4bce950ddd17026efdabdf6c7a6843e00089bcbaf424c0cdf0b6ebff2"
def get(url):
    with urllib.request.urlopen(url, timeout=180) as response:
        return response.read()
def sha(data):
    return hashlib.sha256(data).hexdigest()
def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=pathlib.Path)
    parser.add_argument("--fixture-archive", type=pathlib.Path,
                        help="Use a local copy of the official RAVDESS speech ZIP")
    parser.add_argument("--compare-gpu", action="store_true", help="Compare DirectML on a physical Windows GPU; report unavailable honestly")
    parser.add_argument("--device", type=int, default=0)
    args = parser.parse_args()
    out = args.output; out.mkdir(parents=True, exist_ok=True)
    meta = json.loads(get(f"{BASE}/api/models/{REPO}/revision/{REVISION}?blobs=true"))
    revision = meta["sha"]
    if revision != REVISION:
        raise RuntimeError("Unexpected model revision")
    if meta.get("cardData", {}).get("license") != "mit":
        raise RuntimeError("Model license not verified")
    files = {f["rfilename"]: f for f in meta["siblings"]}
    lfs = files.get(MODEL, {}).get("lfs", {})
    if lfs.get("sha256") != MODEL_SHA256 or lfs.get("size") != MODEL_BYTES:
        raise RuntimeError("Q4 LFS metadata does not match the pinned payload")
    manifest = {"repository": REPO, "revision": revision, "files": {}}
    for source, destination in [(MODEL,"model.onnx"), ("config.json","config.json"), ("README.md","MODEL_CARD.md")]:
        data = get(f"{BASE}/{REPO}/resolve/{revision}/{source}")
        expected = MODEL_SHA256 if source == MODEL else files[source].get("lfs", {}).get("sha256")
        if source == MODEL and len(data) != MODEL_BYTES: raise RuntimeError("Q4 model size mismatch")
        if expected and sha(data) != expected: raise RuntimeError("SHA256 mismatch: "+source)
        git_blob = files[source].get("blobId")
        if not expected and (not git_blob or hashlib.sha1(b"blob "+str(len(data)).encode()+b"\0"+data).hexdigest() != git_blob):
            raise RuntimeError("Git blob mismatch: "+source)
        (out/destination).write_bytes(data)
        manifest["files"][destination] = sha(data)
    (out/"manifest.json").write_text(json.dumps(manifest, indent=2))
    labels = json.loads((out/"config.json").read_text())["id2label"]
    options = ort.SessionOptions(); options.intra_op_num_threads = 1; options.inter_op_num_threads = 1
    session = ort.InferenceSession(str(out/"model.onnx"), sess_options=options, providers=["CPUExecutionProvider"])
    if [x.name for x in session.get_inputs()] != ["input_values"]: raise RuntimeError("Unsupported input contract")
    if "logits" not in [x.name for x in session.get_outputs()]: raise RuntimeError("Unsupported output contract")
    canonical = {"anger":"angry","fearful":"fear","happiness":"happy","sadness":"sad","calm":"neutral"}
    names = [canonical.get(labels[str(i)].lower(),labels[str(i)].lower()) for i in range(len(labels))]
    if not {"angry","fear","happy","sad","neutral"}.issubset(names): raise RuntimeError("Missing emotion classes")
    # Official RAVDESS actor archive; test only, not redistributed in installer.
    archive = zipfile.ZipFile(args.fixture_archive or io.BytesIO(get(
        "https://zenodo.org/records/1188976/files/Audio_Speech_Actors_01-24.zip?download=1")))
    expected_codes = {"01":"neutral","03":"happy","04":"sad","05":"angry","06":"fear"}
    rows = []
    gpu = None
    gpu_status = "not_requested"
    if args.compare_gpu:
        gpu_status = "provider_unavailable"
        if "DmlExecutionProvider" in ort.get_available_providers():
            try:
                gpu_options = ort.SessionOptions()
                gpu_options.enable_mem_pattern = False
                gpu_options.execution_mode = ort.ExecutionMode.ORT_SEQUENTIAL
                gpu = ort.InferenceSession(str(out/"model.onnx"), sess_options=gpu_options,
                    providers=[("DmlExecutionProvider", {"device_id": str(args.device)}), "CPUExecutionProvider"])
                gpu_status = "initialized" if "DmlExecutionProvider" in gpu.get_providers() else "provider_unavailable"
                if gpu_status != "initialized": gpu = None
            except Exception as exc:
                gpu_status = "initialization_failed: " + str(exc)
    for code, expected in expected_codes.items():
        # The same speakers and words at normal intensity for every class.
        # Do not cherry-pick using scores or amplify quiet fixtures to pass the app's gate.
        matches = [f"Actor_{actor:02d}/03-01-{code}-01-{statement:02d}-01-{actor:02d}.wav"
                   for actor in range(1, 13) for statement in (1, 2)]
        for name in matches:
            with wave.open(io.BytesIO(archive.read(name))) as w:
                if w.getsampwidth()!=2: raise RuntimeError("Unexpected PCM")
                audio = np.frombuffer(w.readframes(w.getnframes()),dtype="<i2").astype(np.float32).reshape(-1,w.getnchannels()).mean(1)/32768
                rate = w.getframerate()
            import math
            d=math.gcd(rate,16000); audio=resample_poly(audio,16000//d,rate//d).astype(np.float32)
            # Center 2s window; same duration and normalization as runtime.
            start=max(0,(len(audio)-32000)//2); audio=audio[start:start+32000]
            variance = float(np.var(audio)) if len(audio) else 0
            if len(audio) < 19200 or variance < .0001:
                rows.append(dict(fixture=name, expected=expected, predicted=None, score=None,
                    accepted=False, ms=None, skipped="too_short" if len(audio) < 19200 else "too_quiet"))
                continue
            audio=((audio-audio.mean())/np.sqrt(variance+1e-7)).astype(np.float32)
            t=time.perf_counter(); logits=session.run(["logits"],{"input_values":audio[None,:]})[0].reshape(-1); ms=(time.perf_counter()-t)*1000
            if len(logits)!=len(names) or not np.isfinite(logits).all(): raise RuntimeError("Invalid logits")
            p=np.exp(logits-logits.max()); p/=p.sum(); idx=np.argsort(p)[::-1]
            accepted=bool(p[idx[0]]>=.75 and p[idx[0]]-p[idx[1]]>=.25 and names[idx[0]] in expected_codes.values())
            row = dict(fixture=name,expected=expected,predicted=names[idx[0]],score=float(p[idx[0]]),accepted=accepted,ms=ms)
            if gpu is not None:
                try:
                    t=time.perf_counter(); g=gpu.run(["logits"],{"input_values":audio[None,:]})[0].reshape(-1); gm=(time.perf_counter()-t)*1000
                    if g.shape != logits.shape or not np.isfinite(g).all(): raise RuntimeError("Invalid GPU logits")
                    q=np.exp(g-g.max()); q/=q.sum(); gi=np.argsort(q)[::-1]
                    ga=bool(q[gi[0]]>=.75 and q[gi[0]]-q[gi[1]]>=.25 and names[gi[0]] in expected_codes.values())
                    row.update(gpu_ms=gm,gpu_predicted=names[gi[0]],gpu_accepted=ga,
                        gpu_probability_error=float(np.max(np.abs(p-q))),
                        gpu_parity=bool(idx[0]==gi[0] and accepted==ga and np.max(np.abs(p-q))<=.03))
                except Exception as exc:
                    gpu_status="inference_failed: "+str(exc); gpu=None
            rows.append(row)
    measured = [r for r in rows if r["ms"] is not None]
    by_class = {name: dict(
        total=sum(r["expected"] == name for r in rows),
        measured=sum(r["expected"] == name for r in measured),
        correct=sum(r["expected"] == name and r["predicted"] == name for r in measured),
        accepted=sum(r["expected"] == name and r["accepted"] for r in measured))
        for name in expected_codes.values()}
    if any(not values["measured"] for values in by_class.values()):
        raise RuntimeError("At least one speech fixture per label must exercise ONNX")
    times = [r["ms"] for r in measured]
    report=dict(revision=revision,onnxruntime=ort.__version__,backend="CPU",training_overlap_possible=True,samples=rows,
        total_fixtures=len(rows), measured=len(measured), rejected_at_input=len(rows)-len(measured), by_class=by_class,
        top1_accuracy=sum(r["expected"]==r["predicted"] for r in measured)/len(measured),
        accepted=sum(r["accepted"] for r in measured),
        accepted_correct=sum(r["accepted"] and r["expected"] == r["predicted"] for r in measured),
        p50_ms=float(np.percentile(times,50)),p95_ms=float(np.percentile(times,95)))
    compared=[r for r in measured if "gpu_ms" in r]
    report["gpu_comparison"]={"status":gpu_status,"device":args.device,"samples":len(compared),
        "parity_passed":sum(r["gpu_parity"] for r in compared),
        "p50_ms":float(np.percentile([r["gpu_ms"] for r in compared],50)) if compared else None,
        "p95_ms":float(np.percentile([r["gpu_ms"] for r in compared],95)) if compared else None,
        "note":"DirectML provider can fall back per operator to CPU; physical GPU utilization must be measured separately."}
    pathlib.Path("emotion-test-report.json").write_text(json.dumps(report,indent=2))
    print(json.dumps({k:v for k,v in report.items() if k!="samples"},indent=2))
if __name__=="__main__": main()
