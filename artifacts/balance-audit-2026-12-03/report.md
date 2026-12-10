# Balance audit: engine V10_11, GDD section 19 (runs 2026-12-03)

Task E07-04 (calibrate goals and conversion). Report written 2026-12-09.
Comparison baseline: engine `V10_10`, audit of 2026-11-30
([`../balance-audit-2026-11-30/report.md`](../balance-audit-2026-11-30/report.md)).

## Result

**E07-04: PASS. No parameter changes.**

Goals per match (2.4–3.1) and goals/xG (0.85–1.15) pass in both runs of every
scenario where they are banded. The E07-04 gate needs 2 runs. For the
reference scenario, `home-identical-d1`, both runs pass:

| Run | Goals/match (normal 95% CI) | Goals/xG (delta 95% CI) |
|---|---:|---:|
| home-identical-d1, seed 2026120301 | 2.6905 [2.6791, 2.7019] | 0.9976 [0.9942, 1.0010] |
| home-identical-d1, seed 2026120302 | 2.7020 [2.6906, 2.7134] | 1.0014 [0.9980, 1.0048] |

Both runs also fall inside the tighter calibration target of 2.6–2.9 goals.
Following the E07-04 rule, `config/params.json` and the code were not
touched.

All ten section 19 analyses (22 runs, 2.2 million matches) end with
**Overall: PASS**. Every check that failed under V10_10 now passes in both
runs. Two results belong to later tasks and are listed separately in
[Out of scope](#out-of-scope-e07-05-and-e07-06): the ≥ +20 OVR underdog
(E07-05) and the size of the tactical effect (E07-06).

## V10_11 against V10_10

V10_10 values are taken from the 2026-11-30 report. Ranges cover both runs.

| Metric (scenario) | Band | V10_10 (2026-11-30) | V10_11 (2026-12-03) | Change |
|---|---|---|---|---|
| Goals/match (home D1) | 2.4–3.1 | 1.4819 / 1.4886, **FAIL** | 2.6905 / 2.7020, **PASS** | +1.21 |
| Goals/match (home D2) | 2.4–3.1 | 1.48–1.49, **FAIL** | 2.6872 / 2.6905, **PASS** | +1.20 |
| Goals/match (neutral D1) | 2.4–3.1 | ≈1.49, **FAIL** | 2.6729 / 2.6829, **PASS** | +1.19 |
| Goals/match (neutral D2) | 2.4–3.1 | ≈1.49, **FAIL** | 2.6758 / 2.6664, **PASS** | +1.18 |
| Goals/xG (home D1) | 0.85–1.15 | 0.9961 / 0.9974, PASS | 0.9976 / 1.0014, **PASS** | ≈0 |
| Goals/xG (home D2) | 0.85–1.15 | ≈1.00, PASS | 1.0014 / 1.0017, **PASS** | ≈0 |
| Goals/xG (neutral D1 / D2) | 0.85–1.15 | ≈1.00, PASS | 0.9950–1.0022, **PASS** | ≈0 |
| Goals/xG (+10 D1 / D2) | 0.85–1.15 | ≈1.05, PASS | 1.0052–1.0173, **PASS** | −0.03 to −0.04 |
| Goals/xG (+20 D1 / D2) | 0.85–1.15 | not reported | 1.0331–1.0436, **PASS** | — |
| Home wins, all matches (home D1) | 42–48% | 30.640% / 30.561%, FAIL¹ | 45.303% / 45.311%, **PASS** | +14.7 pp |
| Home wins, all matches (home D2) | 42–48% | ≈30.6%, FAIL¹ | 44.972% / 45.103%, **PASS** | +14.4 pp |
| Draws (home D1) | 15–35% | 38.784% / 38.771%, **FAIL** | 26.965% / 26.833%, **PASS** | −11.9 pp |
| Draws (neutral D1 / D2) | 15–35% | 38.5–38.8%, **FAIL** | 27.735–27.756%, **PASS** | −10.9 pp |
| Favourite win, +10 (D1) | ≥ 55% | 86.4–86.7%, PASS | 57.414% / 57.919%, **PASS** | −29 pp |
| Favourite win, +10 (D2) | ≥ 55% | ≈89.7%, PASS | 60.270% / 59.917%, **PASS** | −30 pp |
| Favourite win, ≥ +20 (D1) | ≥ 65% | ≈97.0%, PASS | 69.906% / 69.881%, **PASS** | −27 pp |
| Favourite win, ≥ +20 (D2) | ≥ 65% | ≈98.4%, PASS | 72.007% / 71.992%, **PASS** | −26 pp |
| Underdog win, ≥ +20 (D1 / D2) | 8–15% | 0.000%, **FAIL** | 9.492–10.679%, **PASS** | see E07-05 |
| Scorelines: named five dominate | qualitative | PASS | PASS (all profiles) | — |
| Scorelines: either side ≥ 4 goals | upper CI ≤ 13% | ≈1.8%² | 10.3–11.3%, **PASS** | +9 pp |
| Tactical effect ≥ 3% in expected direction | ≥ 3% | PASS (+28.5% / −93.2%) | **PASS** (+5.4% / −18.8%) | see E07-06 |

¹ The 2026-11-30 report measured home wins as a share of **decided** matches
(≈50%, FAIL). Since E07-03, the band applies to **all** matches, as written
in section 19 (`docs/DECISIONES.md`, 2026-12-09). The V10_10 1X2 shares
(home ≈30.6%) are also out of band under the new reading, so the verdict
for V10_10 does not change.

² The 2026-11-30 threshold was a provisional 5%. It was replaced by ≤ 13% in
E07-03 (`docs/DECISIONES.md`). The rise from 1.8% to ≈11% follows from going
from 1.5 to 2.7 goals per match. A Poisson reference with G = 2.7 gives
≈9.4%.

### Reading the change

- **Goals.** In V10_10, equal sides created only ≈20% of actions as shots, a
  hard floor of the threshold rule (V14-R). V10_11 replaces it with a smooth
  shot-creation curve (GDD 10.5, "Regla calibrada de creación de tiro").
  Shots per team on a neutral pitch are now 8.44–8.50 and xG 1.33–1.35.
  Goals rose by about 80% with no change to finishing.
- **Conversion.** Goals/xG stays centred on 1.00 in balanced scenarios
  (0.995–1.002). Section 19 says "do not compensate by altering finishing
  alone". This is met: the goal rise comes from chance creation, while
  conversion did not move.
- **Home advantage.** The V10_11 venue factor gives the home side 9.67–9.72
  shots against 7.30–7.34 for the away side (home D1/D2). It wins 45.0–45.3%
  of all matches, in the middle of the 42–48% band. On a neutral pitch the
  split is symmetric: home share of decided matches is 49.7–50.1%, and the
  CI contains 50%.
- **Divisions.** D1 and D2 differ by less than 0.02 goals/match within each
  profile. With an OVR gap, D2 widens the favourite's edge by 2–3 pp.

## Section 19 checks per analysis

Each cell gives the verdict across both runs. Each run is evaluated on its
own; a check FAILs only if the 95% CI lies outside the band in both runs.
"—" means the profile has no band for that check.

| # | Profile | Scenario (runs) | Goals/match | Goals/xG | Home wins | Draws | Scorelines | Extremes | Favourite | Underdog | Tactic | Overall |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | home | home-identical-d1 (+ tactic) | PASS | PASS | PASS | PASS | PASS | PASS | — | — | PASS | **PASS** |
| 2 | home | home-identical-d2 | PASS | PASS | PASS | PASS | PASS | PASS | — | — | — | **PASS** |
| 3 | neutral | neutral-identical-d1 | PASS | PASS | — | PASS | PASS | PASS | — | — | — | **PASS** |
| 4 | neutral | neutral-identical-d2 | PASS | PASS | — | PASS | PASS | PASS | — | — | — | **PASS** |
| 5 | ovr10 | plus10-d1-neutral | reported | PASS | — | — | — | — | PASS | — | — | **PASS** |
| 6 | ovr10 | plus10-d2-neutral | reported | PASS | — | — | — | — | PASS | — | — | **PASS** |
| 7 | ovr-report | plus19-d1-neutral | reported | PASS | — | — | — | — | — | — | — | **PASS** |
| 8 | ovr-report | plus19-d2-neutral | reported | PASS | — | — | — | — | — | — | — | **PASS** |
| 9 | ovr20 | plus20-d1-neutral | reported | PASS | — | — | — | — | PASS | PASS | — | **PASS** |
| 10 | ovr20 | plus20-d2-neutral | reported | PASS | — | — | — | — | PASS | PASS | — | **PASS** |

No check ended as UNCONFIRMED or INCONCLUSIVE. Every 95% CI lies fully inside
its band in both runs.

### Goals, conversion, 1X2 (per run, 95% CI)

Goals/match uses a normal CI, goals/xG the delta method, proportions Wilson.

| Run | Goals/match | Goals/xG | 1 | X | 2 |
|---|---:|---:|---:|---:|---:|
| home-identical-d1-2026120301 | 2.6905 [2.6791, 2.7019] | 0.9976 [0.9942, 1.0010] | 45.303% [44.995, 45.612] | 26.965% [26.691, 27.241] | 27.732% [27.455, 28.010] |
| home-identical-d1-2026120302 | 2.7020 [2.6906, 2.7134] | 1.0014 [0.9980, 1.0048] | 45.311% [45.003, 45.620] | 26.833% [26.559, 27.109] | 27.856% [27.579, 28.135] |
| home-identical-d2-2026120303 | 2.6872 [2.6758, 2.6986] | 1.0014 [0.9980, 1.0048] | 44.972% [44.664, 45.281] | 27.412% [27.136, 27.689] | 27.616% [27.340, 27.894] |
| home-identical-d2-2026120304 | 2.6905 [2.6791, 2.7020] | 1.0017 [0.9982, 1.0051] | 45.103% [44.795, 45.412] | 27.136% [26.861, 27.412] | 27.761% [27.484, 28.039] |
| neutral-identical-d1-2026120305 | 2.6729 [2.6616, 2.6843] | 0.9950 [0.9916, 0.9985] | 36.043% [35.746, 36.341] | 27.756% [27.479, 28.034] | 36.201% [35.904, 36.499] |
| neutral-identical-d1-2026120306 | 2.6829 [2.6715, 2.6942] | 0.9985 [0.9950, 1.0019] | 36.230% [35.933, 36.528] | 27.735% [27.458, 28.013] | 36.035% [35.738, 36.333] |
| neutral-identical-d2-2026120307 | 2.6758 [2.6644, 2.6872] | 1.0022 [0.9987, 1.0057] | 35.948% [35.651, 36.246] | 27.736% [27.459, 28.014] | 36.316% [36.018, 36.615] |
| neutral-identical-d2-2026120308 | 2.6664 [2.6550, 2.6777] | 0.9991 [0.9956, 1.0025] | 35.957% [35.660, 36.255] | 27.756% [27.479, 28.034] | 36.287% [35.990, 36.586] |
| plus10-d1-neutral-2026120309 | 2.7646 [2.7530, 2.7762] | 1.0052 [1.0018, 1.0086] | 57.414% [57.107, 57.720] | 24.390% [24.125, 24.657] | 18.196% [17.958, 18.436] |
| plus10-d1-neutral-2026120310 | 2.7869 [2.7753, 2.7985] | 1.0114 [1.0080, 1.0148] | 57.919% [57.613, 58.225] | 23.869% [23.606, 24.134] | 18.212% [17.974, 18.452] |
| plus10-d2-neutral-2026120311 | 2.8063 [2.7946, 2.8180] | 1.0173 [1.0139, 1.0207] | 60.270% [59.966, 60.573] | 23.345% [23.084, 23.608] | 16.385% [16.157, 16.616] |
| plus10-d2-neutral-2026120312 | 2.8003 [2.7886, 2.8119] | 1.0153 [1.0119, 1.0187] | 59.917% [59.613, 60.220] | 23.479% [23.217, 23.743] | 16.604% [16.375, 16.836] |
| plus19-d1-neutral-2026120313 | 2.9297 [2.9178, 2.9416] | 1.0306 [1.0272, 1.0340] | 69.231% [68.944, 69.516] | 19.642% [19.397, 19.889] | 11.127% [10.934, 11.323] |
| plus19-d1-neutral-2026120314 | 2.9281 [2.9161, 2.9400] | 1.0299 [1.0265, 1.0333] | 69.103% [68.816, 69.389] | 19.904% [19.658, 20.153] | 10.993% [10.801, 11.188] |
| plus19-d2-neutral-2026120315 | 2.9759 [2.9639, 2.9879] | 1.0412 [1.0378, 1.0446] | 71.262% [70.981, 71.542] | 18.834% [18.593, 19.078] | 9.904% [9.720, 10.091] |
| plus19-d2-neutral-2026120316 | 2.9727 [2.9607, 2.9848] | 1.0408 [1.0375, 1.0442] | 71.090% [70.808, 71.370] | 18.932% [18.690, 19.176] | 9.978% [9.794, 10.165] |
| plus20-d1-neutral-2026120317 | 2.9462 [2.9342, 2.9582] | 1.0331 [1.0297, 1.0364] | 69.906% [69.621, 70.190] | 19.465% [19.221, 19.712] | 10.629% [10.439, 10.822] |
| plus20-d1-neutral-2026120318 | 2.9519 [2.9399, 2.9639] | 1.0358 [1.0324, 1.0392] | 69.881% [69.596, 70.165] | 19.440% [19.196, 19.686] | 10.679% [10.489, 10.872] |
| plus20-d2-neutral-2026120319 | 2.9864 [2.9744, 2.9985] | 1.0421 [1.0388, 1.0455] | 72.007% [71.728, 72.284] | 18.501% [18.262, 18.743] | 9.492% [9.312, 9.675] |
| plus20-d2-neutral-2026120320 | 2.9898 [2.9778, 3.0019] | 1.0436 [1.0403, 1.0470] | 71.992% [71.713, 72.269] | 18.492% [18.253, 18.734] | 9.516% [9.336, 9.699] |

In the OVR scenarios the home side is the favourite and the venue is
neutral, so column 1 is the favourite's win and column 2 the underdog's.

### Scorelines (winner–loser, Wilson 95% CI)

| Analysis | Named five (0-0, 1-0, 1-1, 2-1, 2-0) | Either side ≥ 4 goals | Top five in both runs |
|---|---|---|---|
| home D1 | 66.178% [65.884, 66.471] / 65.833% [65.538, 66.126] | 11.100% [10.907, 11.296] / 11.310% [11.115, 11.508] | the named five |
| home D2 | 66.389% [66.096, 66.681] / 66.292% [65.998, 66.584] | 11.016% [10.823, 11.212] / 11.213% [11.019, 11.410] | the named five |
| neutral D1 | 66.839% [66.547, 67.130] / 66.650% [66.357, 66.942] | 10.284% [10.097, 10.474] / 10.490% [10.302, 10.681] | the named five |
| neutral D2 | 66.843% [66.551, 67.134] / 66.895% [66.603, 67.186] | 10.478% [10.290, 10.669] / 10.464% [10.276, 10.655] | the named five |

The most common score is 1-0 (≈19.4%), followed by 2-1 (≈14.6%). 0-0 fell
from ≈24.8% (V10_10) to ≈9.1%.

### Shots and xG per side (run means, from `matches.csv`)

| Scenario (runs) | Home/favourite shots | Away/underdog shots | Home/fav. xG | Away/und. xG | Home/fav. goals | Away/und. goals |
|---|---:|---:|---:|---:|---:|---:|
| home-identical-d1 | 9.72 | 7.32–7.34 | 1.537–1.539 | 1.158–1.161 | 1.535–1.541 | 1.155–1.161 |
| home-identical-d2 | 9.67–9.68 | 7.30–7.32 | 1.530 | 1.154–1.156 | 1.529–1.532 | 1.158 |
| neutral-identical-d1 | 8.49–8.50 | 8.48–8.50 | 1.343–1.346 | 1.341–1.343 | 1.335–1.343 | 1.338–1.340 |
| neutral-identical-d2 | 8.44 | 8.44 | 1.334–1.335 | 1.335 | 1.331–1.335 | 1.336–1.341 |
| plus10-d1-neutral | 11.07–11.10 | 6.32–6.33 | 1.751–1.755 | 0.999–1.001 | 1.825–1.841 | 0.940–0.946 |
| plus10-d2-neutral | 11.43–11.45 | 6.00–6.01 | 1.807–1.809 | 0.949–0.951 | 1.896–1.906 | 0.901–0.905 |
| plus19-d1-neutral | 12.60–12.61 | 5.37 | 1.994–1.995 | 0.849 | 2.168–2.170 | 0.760 |
| plus19-d2-neutral | 12.94–12.96 | 5.10–5.11 | 2.048–2.051 | 0.807–0.808 | 2.241–2.243 | 0.731–0.733 |
| plus20-d1-neutral | 12.73 | 5.29 | 2.012–2.014 | 0.838 | 2.196–2.201 | 0.751 |
| plus20-d2-neutral | 13.06–13.07 | 5.05 | 2.067 | 0.798 | 2.271–2.273 | 0.715–0.717 |

**Observation (not a FAIL).** Aggregate goals/xG drifts upwards with the OVR
gap: ≈1.00 for equal teams, 1.01–1.02 at +10, 1.03–1.04 at +19/+20. The
favourite scores above its xG (≈1.09–1.10 at +20) and the underdog below it
(≈0.90). Conversion therefore depends on the shooter's quality against the
goalkeeper, as section 19 expects ("dependence on quality/attributes"). The
aggregate stays well inside 0.85–1.15. No action in E07-04.

## Out of scope: E07-05 and E07-06

These are reported as found. Nothing was corrected.

### Underdog at ≥ +20 OVR (E07-05)

| Run | Underdog win (Wilson 95% CI) | Band | Position in band |
|---|---:|---|---|
| plus20-d1-neutral-2026120317 | 10.629% [10.439%, 10.822%] | 8–15% | IN, lower half |
| plus20-d1-neutral-2026120318 | 10.679% [10.489%, 10.872%] | 8–15% | IN, lower half |
| plus20-d2-neutral-2026120319 | 9.492% [9.312%, 9.675%] | 8–15% | IN, 1.5 pp above the floor (CI lower bound +1.3 pp) |
| plus20-d2-neutral-2026120320 | 9.516% [9.336%, 9.699%] | 8–15% | IN, 1.5 pp above the floor (CI lower bound +1.3 pp) |

The band passes in all four runs. Under V10_10 the underdog won 0 of 400,000
matches. It now takes 5.0–5.3 shots per match. Two things for E07-05 to
consider:

- In D2 the result sits near the lower limit (CI lower bound 9.31%, floor 8%). A
  calibration change that reduces variance or steepens the OVR curve could
  push it out.
- At +10 the favourite wins only 57.4–60.3%, 2.4–5.3 pp above the 55% floor,
  and the underdog wins 16.4–18.2%, above the 12–15% upset hypothesis of
  section 10.1 (no formal band at +10). At +19 the underdog wins
  9.9–11.1%. The +10/+20 thresholds are listed together as an open decision
  in `docs/DECISIONES.md` ("Calibración conjunta de umbrales +10/+20 OVR").

### Size of the tactical effect (E07-06)

Home side switched to Attacking/Direct/High/High/Wide; away side unchanged.
The change is relative to the pooled home-identical-d1 baseline, with delta
95% CIs.

| Treatment run | Home xG | Home shots | Away xG | Away shots |
|---|---:|---:|---:|---:|
| home-attacking-tactics-d1-2026120321 | +5.42% [+5.17, +5.67] | +5.44% [+5.21, +5.68] | −18.79% [−19.03, −18.54] | −16.01% [−16.25, −15.77] |
| home-attacking-tactics-d1-2026120322 | +5.64% [+5.39, +5.89] | +5.69% [+5.45, +5.92] | −18.80% [−19.04, −18.55] | −16.05% [−16.29, −15.81] |
| V10_10, for comparison (2026-11-30) | +28.5–28.6% | +28.6% | −93.2% | −93.0% |

The ≥ 3% band in the expected direction passes in both runs. The response is
much smaller than in V10_10 (−93% → −19% for the rival). The effect is
lopsided, though: the rival, whose tactics did not change, loses ≈3.4 times
more xG in relative terms than the team that changed gains (−0.22 against
+0.08 xG per match). The tactic adds ≈+0.30 xG of net swing per match. Home
advantage on its own is ≈+0.38 (home D1 1.54 − 1.16, against 0 on a neutral
pitch), so the tactical package is almost as strong as the venue. The rival's
drop is consistent with the treatment side's High pressing and High line
acting on the rival's progression; this audit does not isolate which factor
drives it.

Section 19 gives no numeric ceiling ("if it changes too much, limit the
modifier"). Section 6.4 bounds a single severe incompatibility at 3–8%. The
home gain (+5.4–5.7%) sits inside that range; the rival's drop (−16 to −19%)
is twice its upper end. This report keeps it as a **warning**, not a FAIL.
The decision belongs to E07-06.

## Method

- Engine `V10_11`, the default in `tools/BT.Balance` (code commit `9b7a8f9`;
  analysis run at `407bdd3`). Tool: `tools/BT.Balance simulate`, .NET SDK
  8.0.428.
- 11 scenarios × 2 seeds × 100,000 matches = 22 runs, 2,200,000 matches.
  Seeds `2026120301`–`2026120322`, one per run (table below). Each match
  derives its own sub-seed from the base seed, the scenario ID and the match
  index.
- Analysis: [`tools/balance-check/balance_check.py`](../../tools/balance-check/balance_check.py)
  with [`bands.json`](../../tools/balance-check/bands.json) version 1 (E07-03),
  run with Python 3.11.8. Only the standard library is used, and only
  `matches.csv` is read.
  - Intervals at 95%: Wilson for proportions, normal for mean goals, delta
    method for goals/xG and for relative tactical change.
  - A check is FAIL only if the CI lies fully outside the band in both runs
    (`minRunsForFail: 2`), and PASS if it lies fully inside in both.
  - Scorelines are counted as winner–loser.
- Criterion decisions applied (approved 2026-12-09, `docs/DECISIONES.md`):
  - Home wins are 42–48% of **all** matches between equal sides.
  - Extreme scorelines are rare if the upper Wilson bound for "either side
    scores ≥ 4" is ≤ 13%.
- Run integrity, checked 2026-12-09:
  - Each `matches.csv` has 100,000 data rows.
  - Each log ends with `PASS: exported 100000 matches` and `exit=0`.
  - Column `configSha256` has a single value in every file, equal to the
    current `config/params.json`.
  - Column `scenarioSha256` equals the hash of the scenario file.
  - Only `matches.csv` is kept. `events.csv`, `player-ratings.csv` and
    `simulation.json` (≈7 GB per run) were deleted after each run; the
    commands below regenerate them.

### Provenance (SHA-256)

`config/params.json`: `1258184b74e4f555b32dbab5b7d430cc2cf68c73384d0258a280466d36079e73`.
V10_10 used `2b8a351f9d4c583f15fb41f85edd34d0d8787fa1e68c285ea066973973fe384e`.

| Scenario | Scenario file SHA-256 |
|---|---|
| home-identical-d1 | `26a7da7aa128195a19bea7c112598961383b1c5c9a5a8cde895db0b6ab9ecf27` |
| home-identical-d2 | `0a329658ba1a1a5349ef43e6a3d089d947d3e66a091f38cc08aad33ae857d292` |
| neutral-identical-d1 | `3644f93d6729b13b4e3a63876332fef485425c5cc5e6632dbd946805597537bd` |
| neutral-identical-d2 | `52d3c82824887029035c7891d9ba18858bdae222ef4df724cb01ef39fe93fca3` |
| plus10-d1-neutral | `2416436da13d1ce6bb2596d2fc7e3d675bba53d8f1e8d78ec6d74320ebe47dce` |
| plus10-d2-neutral | `0abcf7cec6bf85a1479f418a05c09f9e3027e80a84428ec0edf78d87b18115c2` |
| plus19-d1-neutral | `d50c7384972d9502f727a2aae91a4f81b6aa30ce80e7bd1a5a51626931036dd1` |
| plus19-d2-neutral | `41c1418b2014f4e5678abd8eeb17205451bb482f2d572765b213c23eab4f3370` |
| plus20-d1-neutral | `6cfa85e42b8e036e2cb999755c8f83b3c6140210b8cadf46ebe16a2da5b94022` |
| plus20-d2-neutral | `b253dfd12c1a2d8078e8bef7340b63a8cc273f0ab2c8372ae516a8ff4241e705` |
| home-attacking-tactics-d1 ([file](../balance-audit-2026-11-30/home-attacking-tactics-d1.json)) | `c1fa32dea65456ee4e0260fae137c4cbfdc4e405a21343a3b7a9e2b603be66c2` |

The scenario hashes match those of the 2026-11-30 audit (morale 70), so the
V10_10 → V10_11 comparison only changes the engine and `params.json`.

| Run (scenario-seed) | Bytes | `matches.csv` SHA-256 |
|---|---:|---|
| home-identical-d1-2026120301 | 41328293 | `35d460d72c34797fc57cd4951e18b45451bb5d50e1da7787148381a7e78f69c1` |
| home-identical-d1-2026120302 | 41327851 | `1fb7d1bfa907993f758bbc754a75f216dcd749b1e5f9eef22803713478eca230` |
| home-identical-d2-2026120303 | 41325084 | `af86916ec1cedcb2ffaeef2cc34c657c9303037dbaf7821c8562f90ef75010ef` |
| home-identical-d2-2026120304 | 41324856 | `0ae6718fa8da3220a5a9da09ec720d9794c6017f1d502b5e52a2e8181b3d2692` |
| neutral-identical-d1-2026120305 | 41623230 | `94ff5fc367cc4e9efaa9f4c1bbaa903e21d51606961bb1638b4ee1288ae3697b` |
| neutral-identical-d1-2026120306 | 41622770 | `a6e931da2d7f1d50264269c0d8a6daf10b741ca86fa068fc87c95514f9f77df1` |
| neutral-identical-d2-2026120307 | 41620488 | `4d24c5b4ac6d86cc939565f56e2e2eb5d49d950c87abd428e8bd3bebb5fcb4e3` |
| neutral-identical-d2-2026120308 | 41620391 | `1bc7876c4f7e65e0da92e330e946bc066107d948f5ead064d38aead0ca62b2a1` |
| plus10-d1-neutral-2026120309 | 45141960 | `5a3891f3a1c1fb250f680525d65af3f5e613987ce9c10368b9f80c7a3f97a937` |
| plus10-d1-neutral-2026120310 | 45142496 | `9cfed53b9a07aca3b3407492ee33d5d5f35093693947ab1559db5deff5a278c2` |
| plus10-d2-neutral-2026120311 | 45144727 | `6b1e614d9716f3a4d9942248ab57872fb7eb607bcd166205fc467607bb0250f4` |
| plus10-d2-neutral-2026120312 | 45143377 | `5a6f7b9ef4e4250c9c585e7b98e1fc98c615e9863a71697b2a06d4bf1932e296` |
| plus19-d1-neutral-2026120313 | 45163130 | `df72b99ab1503e09827f926908115f76aee6efdd0d639325d7556d1feab01f9d` |
| plus19-d1-neutral-2026120314 | 45162568 | `32937bde91e1908b38658bca881648459850c0c7fd9863d5a7e4344f6c549ae1` |
| plus19-d2-neutral-2026120315 | 45162431 | `38f31120e59fb36584ec4f30e52d3f3253286ebe0c5b0aea9bd122b5861b7e1c` |
| plus19-d2-neutral-2026120316 | 45161936 | `d6759b15a53c7252e6a6be4fc6f6a9d17530ebd2e4bd70fce9537166969be2f5` |
| plus20-d1-neutral-2026120317 | 45164757 | `33d8b16c9dfd302087ed62b3277dd9c52664dc7d1e94f6948bce72a6e9470b18` |
| plus20-d1-neutral-2026120318 | 45162953 | `d8daf8ab54376f99bfefc7cdbd9882218bab5c8f5fa6231a010efbf4ab3bd01b` |
| plus20-d2-neutral-2026120319 | 45364131 | `8897c5e63ece6f4e44e44462d340cf7a263d04a31a113bf1f98b2343287202c0` |
| plus20-d2-neutral-2026120320 | 45363734 | `0a30788598112ec8af7e34586ec10bf03165f7ede802656891adf44435187686` |
| home-attacking-tactics-d1-2026120321 | 45329336 | `74d6a80560da3d24a9c76333cb6c2b6f8e226fdea4a831a7d74eb6b18c915410` |
| home-attacking-tactics-d1-2026120322 | 45330692 | `d05f992549d7b69f2b1e68f51719233913bb4587d96326f0647c899e6d567185` |

## Reproduction

From Git Bash at the repository root. First check that
`sha256sum config/params.json` gives `1258184b…9e73`. If it does not, the
results are not comparable.

```bash
cd /c/quepaaa/movil
dotnet build tools/BT.Balance/BT.Balance.csproj
# out/e07-03/runs.txt: one "<scenario|file.json> <seed>" line per run (22 lines)
xargs -P 4 -L 1 bash -c 'n=$(basename "$0" .json)-$1; dotnet run --no-build --project tools/BT.Balance/BT.Balance.csproj -- simulate --scenario "$0" --matches 100000 --seed "$1" --output out/e07-03/$n > out/e07-03/$n.log 2>&1; echo exit=$? >> out/e07-03/$n.log; rm -f out/e07-03/$n/events.csv out/e07-03/$n/player-ratings.csv out/e07-03/$n/simulation.json' < out/e07-03/runs.txt
grep -H exit out/e07-03/*.log
sha256sum out/e07-03/*/matches.csv   # compare with the table above
```

Contents of `runs.txt` (scenario, seed):

```
home-identical-d1 2026120301
home-identical-d1 2026120302
home-identical-d2 2026120303
home-identical-d2 2026120304
neutral-identical-d1 2026120305
neutral-identical-d1 2026120306
neutral-identical-d2 2026120307
neutral-identical-d2 2026120308
plus10-d1-neutral 2026120309
plus10-d1-neutral 2026120310
plus10-d2-neutral 2026120311
plus10-d2-neutral 2026120312
plus19-d1-neutral 2026120313
plus19-d1-neutral 2026120314
plus19-d2-neutral 2026120315
plus19-d2-neutral 2026120316
plus20-d1-neutral 2026120317
plus20-d1-neutral 2026120318
plus20-d2-neutral 2026120319
plus20-d2-neutral 2026120320
artifacts/balance-audit-2026-11-30/home-attacking-tactics-d1.json 2026120321
artifacts/balance-audit-2026-11-30/home-attacking-tactics-d1.json 2026120322
```

Analyses (all ten end with `Overall: PASS`, exit 0):

```bash
O=out/e07-03
python -I tools/balance-check/balance_check.py --profile home       --baseline $O/home-identical-d1-2026120301 $O/home-identical-d1-2026120302 --treatment $O/home-attacking-tactics-d1-2026120321 $O/home-attacking-tactics-d1-2026120322
python -I tools/balance-check/balance_check.py --profile home       --baseline $O/home-identical-d2-2026120303 $O/home-identical-d2-2026120304
python -I tools/balance-check/balance_check.py --profile neutral    --baseline $O/neutral-identical-d1-2026120305 $O/neutral-identical-d1-2026120306
python -I tools/balance-check/balance_check.py --profile neutral    --baseline $O/neutral-identical-d2-2026120307 $O/neutral-identical-d2-2026120308
python -I tools/balance-check/balance_check.py --profile ovr10      --baseline $O/plus10-d1-neutral-2026120309 $O/plus10-d1-neutral-2026120310
python -I tools/balance-check/balance_check.py --profile ovr10      --baseline $O/plus10-d2-neutral-2026120311 $O/plus10-d2-neutral-2026120312
python -I tools/balance-check/balance_check.py --profile ovr-report --baseline $O/plus19-d1-neutral-2026120313 $O/plus19-d1-neutral-2026120314
python -I tools/balance-check/balance_check.py --profile ovr-report --baseline $O/plus19-d2-neutral-2026120315 $O/plus19-d2-neutral-2026120316
python -I tools/balance-check/balance_check.py --profile ovr20      --baseline $O/plus20-d1-neutral-2026120317 $O/plus20-d1-neutral-2026120318
python -I tools/balance-check/balance_check.py --profile ovr20      --baseline $O/plus20-d2-neutral-2026120319 $O/plus20-d2-neutral-2026120320
```
