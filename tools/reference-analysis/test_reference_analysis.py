# SPDX-License-Identifier: AGPL-3.0-only
import importlib.util
from pathlib import Path
from types import SimpleNamespace
import unittest

import numpy as np

source = Path(__file__).resolve().parents[2] / "windows/src/CouchSubs.App/Services/ReferenceAnalysisWorker.py"
spec = importlib.util.spec_from_file_location("reference_worker", source)
worker = importlib.util.module_from_spec(spec)
spec.loader.exec_module(worker)


class ReferenceAnalysisTests(unittest.TestCase):
    def test_bounds_are_media_relative_and_bounded(self):
        manifest = {"video": {"duration": "00:02:00"}, "start": "00:00:47", "end": "00:01:07"}
        self.assertEqual((47, 67), worker.bounds(manifest))
        for start, end in [(None, None), ("00:01:07", "00:00:47"), ("00:01:40", "00:02:01")]:
            with self.subTest(start=start, end=end), self.assertRaises(ValueError):
                worker.bounds(dict(manifest, start=start, end=end))

    def test_background_estimate_conserves_the_unclipped_residual(self):
        rng = np.random.default_rng(7)
        time = np.arange(4800) / worker.RATE
        signal = np.column_stack((np.sin(2 * np.pi * 440 * time), rng.normal(0, 0.05, len(time))))
        tonal, residual = worker.split_background(signal)
        np.testing.assert_allclose(tonal + residual, signal, atol=1e-8)
        self.assertGreater(np.linalg.norm(tonal[:, 0]), np.linalg.norm(residual[:, 0]))

    def test_clusters_distinguish_known_examples_and_leave_ambiguous_audio_unassigned(self):
        clusters = []
        self.assertEqual(("S1", None), worker.choose_cluster(np.array([1., 0.]), clusters))
        self.assertEqual(("S2", None), worker.choose_cluster(np.array([0., 1.]), clusters))
        self.assertEqual("S1", worker.choose_cluster(np.array([.99, .1]), clusters)[0])
        self.assertIsNone(worker.choose_cluster(np.array([1., 1.]), clusters)[0])
        self.assertIsNone(worker.choose_cluster(np.zeros(2), clusters)[0])

    def test_replicas_keep_word_order_and_break_at_pauses(self):
        words = [SimpleNamespace(start=0.1, end=0.5, word=" Merhaba"),
                 SimpleNamespace(start=0.6, end=0.9, word=" dünya."),
                 SimpleNamespace(start=1.5, end=1.9, word=" Hoşça kal.")]
        self.assertEqual([(0.1, 0.9, " Merhaba dünya."), (1.5, 1.9, " Hoşça kal.")],
                         list(worker.word_groups(SimpleNamespace(words=words))))

    def test_cuda_failure_is_reported_with_cpu_execution(self):
        def run(device):
            if device == "cuda":
                raise RuntimeError("CUDA unavailable")
            return "verified"
        report = {}
        self.assertEqual("verified", worker.infer_with_fallback("asr", "cuda", report, run))
        self.assertEqual("cpu", report["asr"]["device"])
        self.assertEqual("CUDA unavailable", report["asr"]["fallback"])

    def test_silence_supplies_no_pitch_or_emotion_evidence(self):
        metrics = worker.prosody(np.zeros(16000), 0)
        self.assertIsNone(metrics["pitchMedianHz"])
        self.assertIsNone(metrics["toneCandidate"])


if __name__ == "__main__":
    unittest.main()