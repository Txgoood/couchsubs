# SPDX-License-Identifier: AGPL-3.0-only
import sys
import unittest
from pathlib import Path

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'priority1'))
from stem_quality import measure


class StemQualityTests(unittest.TestCase):
    def setUp(self):
        self.voice = np.tile(np.array([.1, -.1, .1, -.1]), 240)
        self.background = np.tile(np.array([.2, .2, -.2, -.2]), 240)
        center = self.voice + self.background
        self.stereo = np.column_stack((center + .01, center - .01))

    def test_voice_only(self):
        report = measure(self.voice, self.stereo, self.voice)
        self.assertAlmostEqual(report["voice_gain"], 1)
        self.assertAlmostEqual(report["background_leakage_gain"], 0)
        self.assertLess(report["side_error_peak"], 1e-6)

    def test_mixed_stem_quantifies_leakage(self):
        report = measure(self.voice, self.stereo, self.voice * .7 + self.background * .3)
        self.assertAlmostEqual(report["voice_gain"], .7)
        self.assertAlmostEqual(report["background_leakage_gain"], .3)

    def test_bad_or_misaligned_input(self):
        for bad in (self.voice[1:], self.voice * np.nan, self.voice * 20):
            with self.assertRaises(ValueError):
                measure(self.voice, self.stereo, bad)
        with self.assertRaises(ValueError):
            measure(self.voice, np.zeros_like(self.stereo), self.voice)
