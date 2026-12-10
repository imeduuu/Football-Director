"""Section 19 balance check for BT.Balance `matches.csv` exports.

Standard library only. Usage:

    python -I tools/balance-check/balance_check.py --profile home \
        --baseline <dir> [<dir> ...] [--treatment <dir> ...] [--bands <file>]

Each <dir> is a `simulate --output` directory. Bands come from a JSON file
(default: bands.json next to this script), never from the code. Each run is
evaluated on its own; a band deviation is FAIL only when at least
`minRunsForFail` runs (GDD section 19: two large runs) fall wholly outside
the band.

Interval methods (confidence level from the bands file, 95% by default):
- Proportions (1X2, draws, home share of decided matches, scorelines):
  Wilson score interval.
- Mean goals per match: normal interval on the sample mean.
- Goals/xG and relative xG/shots change: ratio of means with delta-method
  standard error. Wilson does not apply to means or continuous ratios.

Exit code: 1 when any check is FAIL, 0 otherwise.
"""

from __future__ import annotations

import argparse
import csv
import json
import math
import sys
from pathlib import Path
from statistics import NormalDist

DEFAULT_BANDS = Path(__file__).resolve().parent / "bands.json"
PROFILES = ("home", "neutral", "ovr10", "ovr20", "ovr-report")

# Check names; tests and reports refer to them.
GOALS = "Goals/match"
HOME = "Home wins, all matches"
DRAWS = "Draws"
CONVERSION = "Goals/xG"
TOP5 = "Named scorelines dominate"
EXTREME = "Extreme scorelines rare"
FAV10 = "Favourite win +10"
FAV20 = "Favourite win +20"
DOG20 = "Underdog win +20"
TACTICAL = "Tactical effect"


def load_bands(path: str | Path = DEFAULT_BANDS) -> dict:
    with Path(path).open(encoding="utf-8") as fh:
        bands = json.load(fh)
    level = bands["confidenceLevel"]
    bands["z"] = NormalDist().inv_cdf(1 - (1 - level) / 2)
    return bands


def band(bands: dict, key: str) -> tuple[float, float]:
    return bands[key]["min"], bands[key]["max"]


def wilson(successes: int, n: int, z: float) -> tuple[float, float, float]:
    p = successes / n
    denom = 1 + z * z / n
    centre = (p + z * z / (2 * n)) / denom
    half = z * math.sqrt(p * (1 - p) / n + z * z / (4 * n * n)) / denom
    return p, centre - half, centre + half


def mean_ci(values: list[float], z: float) -> tuple[float, float, float]:
    n = len(values)
    m = sum(values) / n
    var = sum((v - m) ** 2 for v in values) / (n - 1)
    half = z * math.sqrt(var / n)
    return m, m - half, m + half


def ratio_ci(num: list[float], den: list[float], z: float) -> tuple[float, float, float]:
    """Ratio of means sum(num)/sum(den) with delta-method SE (paired rows)."""
    n = len(num)
    mx, my = sum(num) / n, sum(den) / n
    r = mx / my
    resid = [x - r * y for x, y in zip(num, den)]
    var = sum(e * e for e in resid) / (n - 1)
    half = z * math.sqrt(var / n) / my
    return r, r - half, r + half


def relative_change_ci(base: list[float], treat: list[float], z: float) -> tuple[float, float, float]:
    """(mean_t / mean_b - 1) for independent samples, delta method."""
    nb, nt = len(base), len(treat)
    mb, mt = sum(base) / nb, sum(treat) / nt
    vb = sum((v - mb) ** 2 for v in base) / (nb - 1) / nb
    vt = sum((v - mt) ** 2 for v in treat) / (nt - 1) / nt
    r = mt / mb
    se = r * math.sqrt(vt / (mt * mt) + vb / (mb * mb))
    return r - 1, r - 1 - z * se, r - 1 + z * se


def load(directory: str | Path) -> dict:
    path = Path(directory) / "matches.csv"
    with path.open(newline="", encoding="utf-8") as fh:
        rows = list(csv.DictReader(fh))
    if not rows:
        raise ValueError(f"empty export: {path}")
    first = rows[0]
    return {
        "dir": str(directory),
        "scenario": first["scenarioId"],
        "engine": first["engineVersion"],
        "config": first["configSha256"],
        "scenarioSha": first["scenarioSha256"],
        "n": len(rows),
        "hg": [int(r["homeGoals"]) for r in rows],
        "ag": [int(r["awayGoals"]) for r in rows],
        "hxg": [float(r["homeXg"]) for r in rows],
        "axg": [float(r["awayXg"]) for r in rows],
        "hs": [int(r["homeShots"]) for r in rows],
        "as": [int(r["awayShots"]) for r in rows],
    }


def classify_interval(lo: float, hi: float, limits: tuple[float, float]) -> str:
    """OUT if the whole CI lies outside the band, IN if inside, else EDGE."""
    if hi < limits[0] or lo > limits[1]:
        return "OUT"
    if lo >= limits[0] and hi <= limits[1]:
        return "IN"
    return "EDGE"


def verdict(states: list[str], min_runs_for_fail: int) -> str:
    if len(states) >= min_runs_for_fail and all(s == "OUT" for s in states):
        return "FAIL"
    if all(s == "IN" for s in states):
        return "PASS"
    if any(s == "OUT" for s in states):
        return "UNCONFIRMED"
    return "INCONCLUSIVE"


def pct(x: float) -> str:
    return f"{100 * x:.3f}%"


def fmt(est, lo, hi, as_pct=False) -> str:
    if as_pct:
        return f"{pct(est)} [{pct(lo)}, {pct(hi)}]"
    return f"{est:.4f} [{lo:.4f}, {hi:.4f}]"


def run_metrics(run: dict, bands: dict) -> dict:
    z = bands["z"]
    n = run["n"]
    pairs = list(zip(run["hg"], run["ag"]))
    home_w = sum(h > a for h, a in pairs)
    draws = sum(h == a for h, a in pairs)
    away_w = n - home_w - draws
    # Scorelines as winner-loser (0-1 counts as 1-0), as football convention
    # and the section 19 list (0-0, 1-0, 1-1, 2-1, 2-0) use them.
    scores: dict[str, int] = {}
    for h, a in pairs:
        key = f"{max(h, a)}-{min(h, a)}"
        scores[key] = scores.get(key, 0) + 1
    extreme_goals = bands["extremeScorelines"]["minGoalsEitherSide"]
    extreme = sum(max(h, a) >= extreme_goals for h, a in pairs)
    goals = [float(h + a) for h, a in pairs]
    xg = [h + a for h, a in zip(run["hxg"], run["axg"])]
    common = bands["commonScorelines"]
    return {
        "goals": mean_ci(goals, z),
        "home": wilson(home_w, n, z),
        "draw": wilson(draws, n, z),
        "away": wilson(away_w, n, z),
        "home_decided": wilson(home_w, home_w + away_w, z),
        "conversion": ratio_ci(goals, xg, z),
        "scores": scores,
        "common": wilson(sum(scores.get(s, 0) for s in common), n, z),
        "extreme": wilson(extreme, n, z),
        "n": n,
    }


def analyze(baseline: list, treatment: list, profile: str, bands: dict) -> tuple[list[str], dict[str, str], str]:
    """Return (markdown lines, {check: verdict}, overall verdict)."""
    if profile not in PROFILES:
        raise ValueError(f"unknown profile: {profile}")
    z = bands["z"]
    min_fail = bands["minRunsForFail"]
    league = profile in ("home", "neutral")
    base = [load(d) for d in baseline]
    treat = [load(d) for d in treatment]
    out: list[str] = []
    p = out.append
    results: dict[str, str] = {}

    p("## Runs")
    p("| Dir | Scenario | Engine | Matches | configSha256 | scenarioSha256 |")
    p("|---|---|---|---:|---|---|")
    for r in base + treat:
        p(f"| {Path(r['dir']).name} | {r['scenario']} | {r['engine']} | {r['n']} | `{r['config'][:12]}…` | `{r['scenarioSha'][:12]}…` |")

    metrics = [run_metrics(r, bands) for r in base]
    names = [Path(r["dir"]).name for r in base]

    def record(check: str, states: list[str]) -> str:
        v = verdict(states, min_fail)
        results[check] = v
        return v

    def band_row(check, key, limits, as_pct, method):
        states = [classify_interval(m[key][1], m[key][2], limits) for m in metrics]
        v = record(check, states)
        cells = " | ".join(f"{fmt(*m[key], as_pct=as_pct)} ({s})" for m, s in zip(metrics, states))
        lo, hi = limits
        text = f"{100 * lo:g}–{100 * hi:g}%" if as_pct else f"{lo}–{hi}"
        p(f"| {check} ({method}) | {cells} | {text} | **{v}** |")

    level = f"{100 * bands['confidenceLevel']:g}%"
    p(f"\n## Section 19 bands (per run, {level} CI)")
    p("| Metric | " + " | ".join(names) + " | Band | Result |")
    p("|---|" + "---:|" * len(names) + "---|---|")
    if league:
        band_row(GOALS, "goals", band(bands, "goalsPerMatch"), False, "normal")
        if profile == "home":
            band_row(HOME, "home", band(bands, "homeWinsEqualSides"), True, "Wilson")
        band_row(DRAWS, "draw", band(bands, "draws"), True, "Wilson")
    elif profile == "ovr10":
        band_row(FAV10, "home", band(bands, "favouritePlus10Win"), True, "Wilson")
    elif profile == "ovr20":
        band_row(FAV20, "home", band(bands, "favouritePlus20Win"), True, "Wilson")
        band_row(DOG20, "away", band(bands, "underdogPlus20Win"), True, "Wilson")
    band_row(CONVERSION, "conversion", band(bands, "goalsPerXg"), False, "delta")
    if not league:
        cells = " | ".join(fmt(*m["goals"]) for m in metrics)
        p(f"| Goals/match (normal) | {cells} | — | Reported |")
    for label, key in (("1 Home win (Wilson)", "home"), ("X Draw (Wilson)", "draw"), ("2 Away win (Wilson)", "away"),
                       ("Home share of decided (Wilson)", "home_decided")):
        cells = " | ".join(fmt(*m[key], as_pct=True) for m in metrics)
        p(f"| {label} | {cells} | — | Reported |")

    if league:
        target = band(bands, "goalsPerMatchTarget")
        goal_states = [classify_interval(m["goals"][1], m["goals"][2], target) for m in metrics]
        p(f"\nCalibration target {target[0]}–{target[1]} goals/match: {', '.join(goal_states)}.")

        common = bands["commonScorelines"]
        ext = bands["extremeScorelines"]
        p(f"\n## Scorelines, winner-loser (Wilson {level} CI)")
        top = sorted(metrics[0]["scores"].items(), key=lambda kv: (-kv[1], kv[0]))[:8]
        p("| Score | " + " | ".join(names) + " |")
        p("|---|" + "---:|" * len(names))
        for score, _ in top:
            cells = " | ".join(fmt(*wilson(m["scores"].get(score, 0), m["n"], z), as_pct=True) for m in metrics)
            p(f"| {score} | {cells} |")
        p(f"| Named ({', '.join(common)}) | " + " | ".join(fmt(*m["common"], as_pct=True) for m in metrics) + " |")
        p(f"| Either side ≥{ext['minGoalsEitherSide']} goals | "
          + " | ".join(fmt(*m["extreme"], as_pct=True) for m in metrics) + " |")

        # Named scorelines must be exactly the most frequent ones.
        top_states = []
        for name, m in zip(names, metrics):
            ranked = [s for s, _ in sorted(m["scores"].items(), key=lambda kv: (-kv[1], kv[0]))[:len(common)]]
            top_states.append("IN" if set(ranked) == set(common) else "OUT")
            p(f"\n{name}: top-{len(common)} = {', '.join(ranked)}.")
        v = record(TOP5, top_states)
        p(f"\n{TOP5}: {', '.join(top_states)} → **{v}**.")

        # Extreme scorelines: PASS when the upper CI bound is ≤ the limit,
        # OUT when even the lower bound exceeds it.
        limit = ext["maxUpperCi"]
        ext_states = [classify_interval(m["extreme"][1], m["extreme"][2], (0.0, limit)) for m in metrics]
        v = record(EXTREME, ext_states)
        p(f"{EXTREME} (upper CI ≤ {pct(limit)}): {', '.join(ext_states)} → **{v}**.")

    if treat:
        minimum = bands["tacticalMinRelativeChange"]
        p(f"\n## Tactical effect (home side; relative change, delta-method {level} CI)")
        pooled_b = {k: sum((r[k] for r in base), []) for k in ("hxg", "hs", "axg", "as")}
        p(f"| Treatment run | Home xG Δ | Home shots Δ | Away xG Δ | Away shots Δ | ≥{100 * minimum:g}% & expected direction |")
        p("|---|---:|---:|---:|---:|---|")
        tstates = []
        for t in treat:
            cells = []
            for k in ("hxg", "hs", "axg", "as"):
                d, lo, hi = relative_change_ci(pooled_b[k], t[k], z)
                cells.append(f"{100*d:+.2f}% [{100*lo:+.2f}%, {100*hi:+.2f}%]")
            xg_lo = relative_change_ci(pooled_b["hxg"], t["hxg"], z)[1]
            sh_lo = relative_change_ci(pooled_b["hs"], t["hs"], z)[1]
            ok = xg_lo >= minimum or sh_lo >= minimum
            tstates.append("IN" if ok else "OUT")
            p(f"| {Path(t['dir']).name} | " + " | ".join(cells) + f" | {'IN' if ok else 'OUT'} |")
        record(TACTICAL, tstates)

    p("\n## Verdict")
    p("| Check | Result |")
    p("|---|---|")
    for check, v in results.items():
        p(f"| {check} | **{v}** |")
    overall = "FAIL" if any(v == "FAIL" for v in results.values()) else (
        "PASS" if all(v == "PASS" for v in results.values()) else "INCONCLUSIVE")
    p(f"\n**Overall: {overall}**")
    return out, results, overall


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(description="GDD section 19 balance check for BT.Balance exports.")
    ap.add_argument("--baseline", nargs="+", required=True)
    ap.add_argument("--treatment", nargs="+", default=[])
    ap.add_argument("--bands", default=str(DEFAULT_BANDS), help="bands JSON file (default: bands.json)")
    ap.add_argument(
        "--profile", default="home", choices=PROFILES,
        help="home: identical sides at home; neutral: identical sides at a neutral venue; "
             "ovr10/ovr20: home side is the favourite at a neutral venue (+10 / >=+20 OVR "
             "bands); ovr-report: favourite scenario without its own band (1X2 only)")
    args = ap.parse_args(argv)
    lines, _, overall = analyze(args.baseline, args.treatment, args.profile, load_bands(args.bands))
    sys.stdout.reconfigure(encoding="utf-8")
    print("\n".join(lines))
    return 1 if overall == "FAIL" else 0


if __name__ == "__main__":
    sys.exit(main())
