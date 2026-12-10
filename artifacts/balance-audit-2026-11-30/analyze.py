"""Section 19 balance analysis for BT.Balance `matches.csv` exports.

Standard library only. Usage:

    python analyze.py --baseline <dir> [<dir> ...] --treatment <dir> [<dir> ...]

Each <dir> is a `simulate --output` directory. Each run is evaluated on its
own; a band deviation is CONFIRMED only when every baseline run falls
outside the band (section 19 diagnostic rule: two large runs).

Interval methods (95%):
- Proportions (1X2, draws, home share of decided matches, scorelines):
  Wilson score interval.
- Mean goals per match: normal interval on the sample mean.
- Goals/xG and relative xG/shots change: ratio of means with delta-method
  standard error. Wilson does not apply to means or continuous ratios.
"""

from __future__ import annotations

import argparse
import csv
import math
import sys
from pathlib import Path

Z = 1.959963984540054  # two-sided 95%

# Section 19 bands (GDD v1.4, table under 15.3).
GOALS_BAND = (2.4, 3.1)
GOALS_TARGET = (2.6, 2.9)
# GDD v1.4·B wording: home wins are 42-48% of all matches between equal
# sides (draws and away wins reported separately). The pre-v1.4·B wording
# "of decided matches" would demand an away advantage; see report.md.
HOME_WIN_BAND = (0.42, 0.48)
DRAW_BAND = (0.15, 0.35)
CONVERSION_BAND = (0.85, 1.15)
TACTICAL_MIN_RELATIVE = 0.03
COMMON_SCORES = ("0-0", "1-0", "1-1", "2-1", "2-0")
FAVOURITE_10_BAND = (0.55, 1.0)
FAVOURITE_20_BAND = (0.65, 1.0)
UNDERDOG_20_BAND = (0.08, 0.15)


def wilson(successes: int, n: int) -> tuple[float, float, float]:
    p = successes / n
    denom = 1 + Z * Z / n
    centre = (p + Z * Z / (2 * n)) / denom
    half = Z * math.sqrt(p * (1 - p) / n + Z * Z / (4 * n * n)) / denom
    return p, centre - half, centre + half


def mean_ci(values: list[float]) -> tuple[float, float, float]:
    n = len(values)
    m = sum(values) / n
    var = sum((v - m) ** 2 for v in values) / (n - 1)
    half = Z * math.sqrt(var / n)
    return m, m - half, m + half


def ratio_ci(num: list[float], den: list[float]) -> tuple[float, float, float]:
    """Ratio of means sum(num)/sum(den) with delta-method SE (paired rows)."""
    n = len(num)
    mx, my = sum(num) / n, sum(den) / n
    r = mx / my
    resid = [x - r * y for x, y in zip(num, den)]
    var = sum(e * e for e in resid) / (n - 1)
    half = Z * math.sqrt(var / n) / my
    return r, r - half, r + half


def relative_change_ci(base: list[float], treat: list[float]) -> tuple[float, float, float]:
    """(mean_t / mean_b - 1) for independent samples, delta method."""
    nb, nt = len(base), len(treat)
    mb, mt = sum(base) / nb, sum(treat) / nt
    vb = sum((v - mb) ** 2 for v in base) / (nb - 1) / nb
    vt = sum((v - mt) ** 2 for v in treat) / (nt - 1) / nt
    r = mt / mb
    se = r * math.sqrt(vt / (mt * mt) + vb / (mb * mb))
    return r - 1, r - 1 - Z * se, r - 1 + Z * se


def load(directory: str) -> dict:
    path = Path(directory) / "matches.csv"
    with path.open(newline="", encoding="utf-8") as fh:
        rows = list(csv.DictReader(fh))
    if not rows:
        sys.exit(f"empty export: {path}")
    first = rows[0]
    return {
        "dir": directory,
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


def classify_interval(lo: float, hi: float, band: tuple[float, float]) -> str:
    """OUT if the whole CI lies outside the band, IN if inside, else EDGE."""
    if hi < band[0] or lo > band[1]:
        return "OUT"
    if lo >= band[0] and hi <= band[1]:
        return "IN"
    return "EDGE"


def verdict(states: list[str]) -> str:
    if len(states) >= 2 and all(s == "OUT" for s in states):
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


def run_metrics(run: dict) -> dict:
    n = run["n"]
    totals = [h + a for h, a in zip(run["hg"], run["ag"])]
    home_w = sum(h > a for h, a in zip(run["hg"], run["ag"]))
    draws = sum(h == a for h, a in zip(run["hg"], run["ag"]))
    away_w = n - home_w - draws
    # Scorelines as winner-loser (0-1 counts as 1-0), as football convention
    # and the section 19 list (0-0, 1-0, 1-1, 2-1, 2-0) use them.
    scores: dict[str, int] = {}
    for h, a in zip(run["hg"], run["ag"]):
        key = f"{max(h, a)}-{min(h, a)}"
        scores[key] = scores.get(key, 0) + 1
    extreme = sum(max(h, a) >= 4 for h, a in zip(run["hg"], run["ag"]))
    goals = [float(t) for t in totals]
    xg = [h + a for h, a in zip(run["hxg"], run["axg"])]
    return {
        "goals": mean_ci(goals),
        "home": wilson(home_w, n),
        "draw": wilson(draws, n),
        "away": wilson(away_w, n),
        "home_decided": wilson(home_w, home_w + away_w),
        "conversion": ratio_ci(goals, xg),
        "scores": scores,
        "common": wilson(sum(scores.get(s, 0) for s in COMMON_SCORES), n),
        "extreme": wilson(extreme, n),
        "n": n,
    }


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--baseline", nargs="+", required=True)
    ap.add_argument("--treatment", nargs="+", default=[])
    ap.add_argument(
        "--profile", default="home", choices=("home", "neutral", "ovr10", "ovr20", "ovr-report"),
        help="home: identical sides at home; neutral: identical sides at a neutral venue; "
             "ovr10/ovr20: home side is the favourite at a neutral venue (+10 / >=+20 OVR "
             "bands); ovr-report: favourite scenario without its own band (1X2 only)")
    args = ap.parse_args()
    league = args.profile in ("home", "neutral")

    base = [load(d) for d in args.baseline]
    treat = [load(d) for d in args.treatment]
    out: list[str] = []
    p = out.append

    p("## Runs")
    p("| Dir | Scenario | Engine | Matches | configSha256 | scenarioSha256 |")
    p("|---|---|---|---:|---|---|")
    for r in base + treat:
        p(f"| {Path(r['dir']).name} | {r['scenario']} | {r['engine']} | {r['n']} | `{r['config'][:12]}…` | `{r['scenarioSha'][:12]}…` |")

    metrics = [run_metrics(r) for r in base]
    names = [Path(r["dir"]).name for r in base]
    results: list[tuple[str, str]] = []

    def band_row(label, key, band, as_pct, band_text):
        states = [classify_interval(m[key][1], m[key][2], band) for m in metrics]
        v = verdict(states)
        results.append((label, v))
        cells = " | ".join(f"{fmt(*m[key], as_pct=as_pct)} ({s})" for m, s in zip(metrics, states))
        p(f"| {label} | {cells} | {band_text} | **{v}** |")

    p("\n## Section 19 bands (per run, 95% CI)")
    p("| Metric | " + " | ".join(names) + " | Band | Result |")
    p("|---|" + "---:|" * len(names) + "---|---|")
    if league:
        band_row("Goals/match (normal CI)", "goals", GOALS_BAND, False, "2.4–3.1")
        if args.profile == "home":
            band_row("Home wins, all matches (Wilson)", "home", HOME_WIN_BAND, True, "42–48%")
        band_row("Draws (Wilson)", "draw", DRAW_BAND, True, "alarm >35% or <15%")
        band_row("Goals/xG (delta)", "conversion", CONVERSION_BAND, False, "0.85–1.15")
    elif args.profile == "ovr10":
        band_row("Favourite win, all matches (Wilson)", "home", FAVOURITE_10_BAND, True, "≥55%")
    elif args.profile == "ovr20":
        band_row("Favourite win, all matches (Wilson)", "home", FAVOURITE_20_BAND, True, "≥65%")
        band_row("Underdog win, all matches (Wilson)", "away", UNDERDOG_20_BAND, True, "8–15%")
    if not league:
        band_row("Goals/xG (delta)", "conversion", CONVERSION_BAND, False, "0.85–1.15")
        cells = " | ".join(fmt(*m["goals"]) for m in metrics)
        p(f"| Goals/match (normal CI) | {cells} | — | Reported |")
    for label, key in (("1 Home win (Wilson)", "home"), ("X Draw (Wilson)", "draw"), ("2 Away win (Wilson)", "away"),
                       ("Home share of decided (Wilson)", "home_decided")):
        cells = " | ".join(fmt(*m[key], as_pct=True) for m in metrics)
        p(f"| {label} | {cells} | — | Reported |")

    if league:
        goal_states = [classify_interval(m["goals"][1], m["goals"][2], GOALS_TARGET) for m in metrics]
        p(f"\nCalibration target 2.6–2.9 goals/match: {', '.join(goal_states)}.")

        p("\n## Scorelines, winner-loser (Wilson 95% CI)")
        top = sorted(metrics[0]["scores"].items(), key=lambda kv: (-kv[1], kv[0]))[:8]
        p("| Score | " + " | ".join(names) + " |")
        p("|---|" + "---:|" * len(names))
        for score, _ in top:
            cells = " | ".join(fmt(*wilson(m["scores"].get(score, 0), m["n"]), as_pct=True) for m in metrics)
            p(f"| {score} | {cells} |")
        p("| Five named (0-0,1-0,1-1,2-1,2-0) | " + " | ".join(fmt(*m["common"], as_pct=True) for m in metrics) + " |")
        p("| Either side ≥4 goals | " + " | ".join(fmt(*m["extreme"], as_pct=True) for m in metrics) + " |")
        # Qualitative band: the five named scores must be the five most frequent
        # and extreme scores (a side with ≥4) must be rare (< 5% chosen here; the
        # GDD gives no number, so the threshold is reported explicitly).
        score_states = []
        for name, m in zip(names, metrics):
            ranked = [s for s, _ in sorted(m["scores"].items(), key=lambda kv: (-kv[1], kv[0]))[:5]]
            dominant = set(ranked) == set(COMMON_SCORES)
            rare = m["extreme"][2] < 0.05
            score_states.append("IN" if dominant and rare else "OUT")
            p(f"\n{name}: top-5 = {', '.join(ranked)}; named five dominate: {dominant}; extreme upper CI < 5%: {rare}.")
        v = verdict(score_states)
        results.append(("Scoreline distribution", v))

    if treat:
        p("\n## Tactical effect (home side; relative change, delta-method 95% CI)")
        pooled_b = {k: sum((r[k] for r in base), []) for k in ("hxg", "hs", "axg", "as")}
        p("| Treatment run | Home xG Δ | Home shots Δ | Away xG Δ | Away shots Δ | ≥3% & expected direction |")
        p("|---|---:|---:|---:|---:|---|")
        tstates = []
        for t in treat:
            cells = []
            for k in ("hxg", "hs", "axg", "as"):
                d, lo, hi = relative_change_ci(pooled_b[k], t[k])
                cells.append(f"{100*d:+.2f}% [{100*lo:+.2f}%, {100*hi:+.2f}%]")
            xg_lo = relative_change_ci(pooled_b["hxg"], t["hxg"])[1]
            sh_lo = relative_change_ci(pooled_b["hs"], t["hs"])[1]
            ok = xg_lo >= TACTICAL_MIN_RELATIVE or sh_lo >= TACTICAL_MIN_RELATIVE
            tstates.append("IN" if ok else "OUT")
            p(f"| {Path(t['dir']).name} | " + " | ".join(cells) + f" | {'IN' if ok else 'OUT'} |")
        v = verdict(tstates)
        results.append(("Tactical effect ≥3%", v))

    p("\n## Verdict")
    p("| Check | Result |")
    p("|---|---|")
    for label, v in results:
        p(f"| {label} | **{v}** |")
    overall = "FAIL" if any(v == "FAIL" for _, v in results) else (
        "PASS" if all(v == "PASS" for _, v in results) else "INCONCLUSIVE")
    p(f"\n**Overall: {overall}**")
    sys.stdout.reconfigure(encoding="utf-8")
    print("\n".join(out))
    return 1 if overall == "FAIL" else 0


if __name__ == "__main__":
    sys.exit(main())
