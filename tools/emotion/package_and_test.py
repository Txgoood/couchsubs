# SPDX-License-Identifier: AGPL-3.0-only
"""Resolve an immutable upstream revision, verify LFS SHA256, and smoke-test real speech.
CI report is not an independent accuracy evaluation: RAVDESS may overlap training.
"""
import hashlib, json, pathlib, sys, time, urllib.request, zipfile, io, wave
import numpy as np
import onnxruntime as ort
from scipy.signal import resample_poly

REPO = "onnx-community/wav2vec2-emotion-recognition-ONNX"
BASE = "https://huggingface.co"
def get(url):
    with urllib.request.urlopen(url, timeout=180) as response:
        return response.read()
def sha(data):
    return hashlib.sha256(data).hexdigest()
def main():
    out = pathlib.Path(sys.argv[1]); out.mkdir(parents=True, exist_ok=True)
    meta = json.loads(get(f"{BASE}/api/models/{REPO}?blobs=true"))
    revision = meta["sha"]
    if len(revision) != 40 or not all(c in "0123456789abcdef" for c in revision):
        raise RuntimeError("Invalid revision")
    if meta.get("cardData", {}).get("license") != "mit":
        raise RuntimeError("Model license not verified")
    files = {f["rfilename"]: f for f in meta["siblings"]}
    candidates = ["onnx/model_quantized.onnx", "onnx/model_int8.onnx"]
    model = next((f for f in candidates if files.get(f, {}).get("lfs", {}).get("sha256")), None)
    if model is None: raise RuntimeError("No quantized model with published SHA256")
    manifest = {"repository": REPO, "revision": revision, "files": {}}
    for source, destination in [(model,"model.onnx"), ("config.json","config.json"), ("README.md","MODEL_CARD.md")]:
        data = get(f"{BASE}/{REPO}/resolve/{revision}/{source}")
        expected = files[source].get("lfs", {}).get("sha256")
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
    archive = zipfile.ZipFile(io.BytesIO(get("https://zenodo.org/records/1188976/files/Audio_Speech_Actors_01-24.zip?download=1")))
    expected_codes = {"01":"neutral","03":"happy","04":"sad","05":"angry","06":"fear"}
    rows = []
    for code, expected in expected_codes.items():
        matches = [n for n in sorted(archive.namelist()) if n.endswith(".wav") and pathlib.PurePosixPath(n).name.split("-")[2] == code][:6]
        if len(matches) != 6: raise RuntimeError("Missing speech fixtures")
        for name in matches:
            with wave.open(io.BytesIO(archive.read(name))) as w:
                if w.getsampwidth()!=2: raise RuntimeError("Unexpected PCM")
                audio = np.frombuffer(w.readframes(w.getnframes()),dtype="<i2").astype(np.float32).reshape(-1,w.getnchannels()).mean(1)/32768
                rate = w.getframerate()
            import math
            d=math.gcd(rate,16000); audio=resample_poly(audio,16000//d,rate//d).astype(np.float32)
            # Center 2s window; same duration and normalization as runtime.
            start=max(0,(len(audio)-32000)//2); audio=audio[start:start+32000]
            if len(audio)<19200 or np.var(audio)<.0001: raise RuntimeError("Fixture too short or quiet")
            audio=(audio-audio.mean())/np.sqrt(audio.var()+1e-7)
            t=time.perf_counter(); logits=session.run(["logits"],{"input_values":audio[None,:]})[0].reshape(-1); ms=(time.perf_counter()-t)*1000
            if len(logits)!=len(names) or not np.isfinite(logits).all(): raise RuntimeError("Invalid logits")
            p=np.exp(logits-logits.max()); p/=p.sum(); idx=np.argsort(p)[::-1]
            accepted=bool(p[idx[0]]>=.75 and p[idx[0]]-p[idx[1]]>=.25 and names[idx[0]] in expected_codes.values())
            rows.append(dict(fixture=name,expected=expected,predicted=names[idx[0]],score=float(p[idx[0]]),accepted=accepted,ms=ms))
    report=dict(revision=revision,backend="CPU",training_overlap_possible=True,samples=rows,
        top1_accuracy=sum(r["expected"]==r["predicted"] for r in rows)/len(rows),
        accepted=sum(r["accepted"] for r in rows),p50_ms=float(np.percentile([r["ms"] for r in rows],50)),p95_ms=float(np.percentile([r["ms"] for r in rows],95)))
    pathlib.Path("emotion-test-report.json").write_text(json.dumps(report,indent=2))
    print(json.dumps({k:v for k,v in report.items() if k!="samples"},indent=2))
if __name__=="__main__": main()
