"""Acceptance tests for balance_check.py with deliberately broken synthetic engines.

Each synthetic "engine" is a deterministic scoreline table (matches per
1,000). It is written as two `matches.csv` runs of different size, as two
large BT.Balance runs would be, and checked against the real bands.json.
A broken engine must FAIL exactly the check it breaks and PASS every other.

Run: python -I -m unittest discover -s tools/balance-check -v
"""

from __future__ import annotations

import csv
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

import balance_check as bc

HEADER = ["matchIndex", "scenarioId", "engineVersion", "configSha256", "scenarioSha256",
          "homeGoals", "awayGoals", "homeShots", "awayShots", "homeXg", "awayXg"]

# Healthy engine: goals 2.56, home 45%, draws 26%, away 29%, either side ≥4 6.5%.
HEALTHY = {
    "1-0": 105, "2-0": 80, "2-1": 100, "3-0": 35, "3-1": 30, "3-2": 50,
    "4-0": 15, "4-1": 20, "4-2": 10, "5-1": 5,
    "0-0": 80, "1-1": 120, "2-2": 50, "3-3": 10,
    "0-1": 80, "0-2": 50, "1-2": 70, "0-3": 20, "1-3": 30, "2-3": 25, "0-4": 5, "1-4": 10,
}

# Goals far below 2.4 (1.47), every other metric in band.
LOW_GOALS = {
    "1-0": 250, "2-0": 100, "2-1": 100,
    "0-0": 130, "1-1": 130,
    "0-1": 180, "0-2": 50, "1-2": 60,
}

# Draws 40% (> 35%), home wins still 45%.
MANY_DRAWS = {
    "1-0": 105, "2-0": 80, "2-1": 100, "3-0": 35, "3-1": 50, "3-2": 30,
    "4-0": 15, "4-1": 20, "4-2": 10, "5-1": 5,
    "0-0": 110, "1-1": 180, "2-2": 90, "3-3": 20,
    "0-1": 35, "0-2": 30, "1-2": 45, "1-3": 40,
}

# Home wins 55% of all matches between equal sides (> 48%).
HOME_BIAS = {
    "1-0": 130, "2-0": 100, "2-1": 120, "3-0": 45, "3-1": 40, "3-2": 55,
    "4-0": 20, "4-1": 20, "4-2": 15, "5-1": 5,
    "0-0": 70, "1-1": 120, "2-2": 60, "3-3": 10,
    "0-1": 60, "0-2": 30, "1-2": 50, "0-3": 10, "1-3": 20, "2-3": 10, "1-4": 10,
}

# Goals 2.65 and named scorelines on top, but 21% of matches have a side with ≥4.
HEAVY_TAIL = {
    "1-0": 110, "2-1": 100, "2-0": 70, "3-1": 30, "4-0": 35, "4-1": 40, "4-2": 35, "5-1": 30,
    "0-0": 90, "1-1": 120, "2-2": 40, "4-4": 10,
    "0-1": 100, "1-2": 80, "0-2": 50, "1-4": 30, "2-4": 30,
}

# 3-1 displaces 0-0 among the five most frequent scorelines (HEALTHY with
# 30 matches moved from 0-0 to 1-3).
WRONG_TOP5 = dict(HEALTHY, **{"0-0": 50, "1-3": 60})

RUN_SCALES = (20, 23)  # 20,000 and 23,000 matches per run


def write_run(directory: Path, table: dict[str, int], scale: int,
              xg_factor: float = 1.0, home_attack: float = 1.0) -> Path:
    """Write a matches.csv for `table` repeated `scale` times.

    xG keeps per-row variance (half the goals, half the mean) so that total
    goals/xG equals 1 / xg_factor. home_attack scales home xG and shots,
    as an attacking tactic would.
    """
    matches = []
    for score, count in sorted(table.items()):
        h, a = (int(x) for x in score.split("-"))
        matches += [(h, a)] * (count * scale)
    n = len(matches)
    mean_h = sum(h for h, _ in matches) / n
    mean_a = sum(a for _, a in matches) / n
    directory.mkdir(parents=True)
    with (directory / "matches.csv").open("w", newline="", encoding="utf-8") as fh:
        w = csv.writer(fh, quoting=csv.QUOTE_ALL)
        w.writerow(HEADER)
        for i, (h, a) in enumerate(matches, 1):
            hxg = (0.5 * h + 0.5 * mean_h) * xg_factor * home_attack
            axg = (0.5 * a + 0.5 * mean_a) * xg_factor
            hs = round((10 + 2 * h) * home_attack)
            w.writerow([i, "synthetic", "TEST", "c" * 64, "s" * 64, h, a, hs, 10 + 2 * a,
                        f"{hxg:.6f}", f"{axg:.6f}"])
    return directory


class BalanceCheckTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.bands = bc.load_bands()
        cls._tmp = tempfile.TemporaryDirectory()
        cls.root = Path(cls._tmp.name)

    @classmethod
    def tearDownClass(cls):
        cls._tmp.cleanup()

    def runs(self, name: str, table: dict[str, int], **kw) -> list[str]:
        return [str(write_run(self.root / f"{name}-{s}", table, s, **kw)) for s in RUN_SCALES]

    def check(self, baseline, treatment=(), profile="home"):
        _, results, overall = bc.analyze(list(baseline), list(treatment), profile, self.bands)
        return results, overall

    def assert_only_fails(self, results: dict[str, str], failing: str):
        self.assertEqual(results.pop(failing), "FAIL", failing)
        self.assertTrue(results, "no other checks evaluated")
        for check, v in results.items():
            self.assertEqual(v, "PASS", check)

    def test_tables_cover_1000_matches(self):
        for table in (HEALTHY, LOW_GOALS, MANY_DRAWS, HOME_BIAS, HEAVY_TAIL, WRONG_TOP5):
            self.assertEqual(sum(table.values()), 1000)

    def test_healthy_engine_passes_every_check(self):
        base = self.runs("healthy", HEALTHY)
        treat = self.runs("healthy-attack", HEALTHY, home_attack=1.10)
        results, overall = self.check(base, treat)
        self.assertEqual(set(results), {bc.GOALS, bc.HOME, bc.DRAWS, bc.CONVERSION,
                                        bc.TOP5, bc.EXTREME, bc.TACTICAL})
        self.assertTrue(all(v == "PASS" for v in results.values()), results)
        self.assertEqual(overall, "PASS")

    def test_low_goals_fails_only_goals_per_match(self):
        results, overall = self.check(self.runs("low-goals", LOW_GOALS))
        self.assert_only_fails(results, bc.GOALS)
        self.assertEqual(overall, "FAIL")

    def test_many_draws_fails_only_draws(self):
        results, _ = self.check(self.runs("many-draws", MANY_DRAWS))
        self.assert_only_fails(results, bc.DRAWS)

    def test_home_bias_fails_only_home_wins(self):
        results, _ = self.check(self.runs("home-bias", HOME_BIAS))
        self.assert_only_fails(results, bc.HOME)

    def test_overconversion_fails_only_goals_per_xg(self):
        # xG underestimates goals: goals/xG = 1 / 0.75 = 1.33 > 1.15.
        results, _ = self.check(self.runs("overconversion", HEALTHY, xg_factor=0.75))
        self.assert_only_fails(results, bc.CONVERSION)

    def test_heavy_tail_fails_only_extreme_scorelines(self):
        results, _ = self.check(self.runs("heavy-tail", HEAVY_TAIL))
        self.assert_only_fails(results, bc.EXTREME)

    def test_wrong_top5_fails_only_named_scorelines(self):
        results, _ = self.check(self.runs("wrong-top5", WRONG_TOP5))
        self.assert_only_fails(results, bc.TOP5)

    def test_inert_tactic_fails_only_tactical_effect(self):
        base = self.runs("inert-base", HEALTHY)
        treat = self.runs("inert-attack", HEALTHY, home_attack=1.0)
        results, _ = self.check(base, treat)
        self.assert_only_fails(results, bc.TACTICAL)

    def test_single_out_of_band_run_is_not_fail(self):
        base = [self.runs("single-low", LOW_GOALS)[0]]
        results, overall = self.check(base)
        self.assertEqual(results[bc.GOALS], "UNCONFIRMED")
        self.assertNotEqual(overall, "FAIL")

    def test_neutral_profile_skips_home_band(self):
        results, _ = self.check(self.runs("neutral-home-bias", HOME_BIAS), profile="neutral")
        self.assertNotIn(bc.HOME, results)
        self.assertTrue(all(v == "PASS" for v in results.values()), results)

    def test_cli_exit_code_and_report(self):
        script = str(Path(bc.__file__))
        for name, table, code, overall in (("cli-healthy", HEALTHY, 0, "PASS"),
                                           ("cli-low-goals", LOW_GOALS, 1, "FAIL")):
            proc = subprocess.run([sys.executable, "-I", script, "--profile", "home",
                                   "--baseline", *self.runs(name, table)],
                                  capture_output=True, encoding="utf-8")
            self.assertEqual(proc.returncode, code, proc.stderr)
            self.assertIn(f"**Overall: {overall}**", proc.stdout)


class BandsFileTests(unittest.TestCase):
    def test_bands_match_gdd_section_19_and_decisions(self):
        b = bc.load_bands()
        self.assertEqual(bc.band(b, "goalsPerMatch"), (2.4, 3.1))
        self.assertEqual(bc.band(b, "homeWinsEqualSides"), (0.42, 0.48))
        self.assertEqual(bc.band(b, "draws"), (0.15, 0.35))
        self.assertEqual(bc.band(b, "goalsPerXg"), (0.85, 1.15))
        self.assertEqual(b["extremeScorelines"], {"minGoalsEitherSide": 4, "maxUpperCi": 0.13})
        self.assertEqual(b["minRunsForFail"], 2)
        self.assertAlmostEqual(b["z"], 1.959963984540054, places=9)

    def test_bands_are_read_from_file(self):
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / "bands.json"
            text = (Path(bc.DEFAULT_BANDS).read_text(encoding="utf-8")
                    .replace('"min": 2.4, "max": 3.1', '"min": 1.0, "max": 1.5'))
            path.write_text(text, encoding="utf-8")
            bands = bc.load_bands(path)
            self.assertEqual(bc.band(bands, "goalsPerMatch"), (1.0, 1.5))
            base = [str(write_run(Path(tmp) / f"low-{s}", LOW_GOALS, s)) for s in RUN_SCALES]
            _, results, _ = bc.analyze(base, [], "home", bands)
            self.assertEqual(results[bc.GOALS], "PASS")


if __name__ == "__main__":
    unittest.main()
