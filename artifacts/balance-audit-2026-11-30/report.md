# Balance audit: Division 1, 2026-11-30 (initial morale 70)

## Result: FAIL

The real-morale D1 scenario (MOR 70, see GDD 4.5 calibration note) repeats
the 2026-11-28 result. Three section 19 bands fail in **both** independent
runs of 100,000 matches each: goals per match, home share of decided
matches, and draws. These are confirmed deviations and block acceptance
(E07). Goal conversion, the scoreline distribution, and the tactical effect
pass in both runs.

Raising initial morale from 60 to 70 on both sides did not move any metric
beyond sampling noise (goals 1.4898 → 1.4819/1.4886). It is symmetric, so it
cannot change home advantage, and it does not lift total goals enough to
matter.

| Check (section 19) | Band | Run 1 | Run 2 | Result |
|---|---|---|---|---|
| Total goals per match | 2.4–3.1 (target 2.6–2.9) | OUT | OUT | **FAIL (confirmed)** |
| Home wins among decided matches | 42–48% | OUT | OUT | **FAIL (confirmed)** |
| Draws, balanced league | alarm > 35% or < 15% | OUT | OUT | **FAIL (confirmed)** |
| Aggregate goals/xG | 0.85–1.15 | IN | IN | **PASS** |
| Scoreline distribution | 0–0, 1–0, 1–1, 2–1, 2–0 dominate; extremes rare | IN | IN | **PASS** |
| Tactical effect | ≥ 3% relative xG or shots, expected direction | IN | IN | **PASS** (warning: magnitude) |

## Method

- Engine `V10_10`; tool `tools/BT.Balance simulate`.
- Baseline: [`home-identical-d1.json`](../../config/balance-scenarios/home-identical-d1.json)
  (identical 4-4-2 sides, attributes 60, FIT 100, MOR 70, Balanced tactics,
  home venue). Seeds `20261130` and `20261131`.
- Treatment: [`home-attacking-tactics-d1.json`](./home-attacking-tactics-d1.json),
  identical to the baseline except that the home team uses
  Attacking/Direct/High/High/Wide. Seeds `20261132` and `20261133`.
- 100,000 matches per run, 400,000 in total.
- Analysis: `analyze.py`, since moved to
  [`tools/balance-check/balance_check.py`](../../tools/balance-check/balance_check.py)
  with bands in `bands.json` (E07-03) (Python standard library, reads
  `matches.csv`). Each run is evaluated on its own. A check is **FAIL** only
  when the 95% interval lies fully outside the band in both runs, and
  **PASS** when it lies fully inside in both. Anything else would be
  reported as UNCONFIRMED or INCONCLUSIVE; no check ended in either state.
- Intervals (95%):
  - **Wilson score** for every proportion: 1X2, draws, home share of
    decided matches, scorelines, and extreme scores.
  - **Normal interval** for mean goals per match.
  - **Delta method** for goals/xG (ratio of means) and for the relative
    tactical change.
  - Wilson is not defined for means or continuous ratios, so it is not used
    there.
- Provenance (SHA-256):
  - `config/params.json`: `2b8a351f9d4c583f15fb41f85edd34d0d8787fa1e68c285ea066973973fe384e`
  - `home-identical-d1.json`: `26a7da7aa128195a19bea7c112598961383b1c5c9a5a8cde895db0b6ab9ecf27`
  - `home-attacking-tactics-d1.json`: `c1fa32dea65456ee4e0260fae137c4cbfdc4e405a21343a3b7a9e2b603be66c2`
  - `matches.csv`, one hash per run:

    | Run | `matches.csv` SHA-256 |
    |---|---|
    | base-1 | `d2f5909185463a953adfe3d129ae6afad787c7c0507a34d757638f8e68fc2808` |
    | base-2 | `d85ccc5000af416d9947ed82f14a77741d0a98ad54a3fa290082624cccb1a25c` |
    | tactic-1 | `c2ccdffab3d09c413ff9975a0e82cb957ce6c2d8df763d6f63f801979ed63f8e` |
    | tactic-2 | `618626d9ffbeaf19a38fce5336b3a1b47a4f234bcf8c77f85786cfb25a61ba45` |

- Raw exports (about 7 GB per run) are not stored; the commands below
  regenerate them byte for byte.

## Goals, 1X2, conversion, draws

| Metric | base-1 (seed 20261130) | base-2 (seed 20261131) | Band |
|---|---:|---:|---|
| Goals/match (normal CI) | 1.4819 [1.4738, 1.4899] | 1.4886 [1.4806, 1.4967] | 2.4–3.1 |
| 1: home win (Wilson) | 30.640% [30.355%, 30.926%] | 30.561% [30.276%, 30.847%] | reported |
| X: draw (Wilson) | 38.784% [38.482%, 39.086%] | 38.771% [38.469%, 39.073%] | 15–35% |
| 2: away win (Wilson) | 30.576% [30.291%, 30.862%] | 30.668% [30.383%, 30.955%] | reported |
| Home share of decided (Wilson) | 50.052% [49.656%, 50.448%] | 49.913% [49.517%, 50.309%] | 42–48% |
| Goals/xG (delta) | 0.9961 [0.9915, 1.0007] | 0.9974 [0.9929, 1.0020] | 0.85–1.15 |

Conversion is centred on 1.0, so the goal shortfall comes from chance and xG
generation, not from finishing. That matches the section 19 action: "do not
compensate by altering finishing alone". Home wins equal away wins (≈50% of
decided matches in both runs), so the home-advantage term has no measurable
effect in this scenario.

## Scorelines (winner–loser, Wilson 95% CI)

| Score | base-1 | base-2 |
|---|---:|---:|
| 1–0 | 32.693% [32.403%, 32.984%] | 32.523% [32.233%, 32.814%] |
| 0–0 | 24.817% [24.550%, 25.086%] | 24.743% [24.477%, 25.011%] |
| 1–1 | 11.864% [11.665%, 12.066%] | 11.925% [11.726%, 12.127%] |
| 2–0 | 11.299% [11.104%, 11.497%] | 11.234% [11.040%, 11.431%] |
| 2–1 | 9.205% [9.027%, 9.386%] | 9.079% [8.902%, 9.259%] |
| 3–0 | 2.658% [2.560%, 2.760%] | 2.865% [2.763%, 2.970%] |
| 3–1 | 2.421% [2.328%, 2.518%] | 2.529% [2.433%, 2.628%] |
| 2–2 | 1.909% [1.826%, 1.996%] | 1.899% [1.816%, 1.985%] |
| Five named scores combined | 89.878% [89.690%, 90.063%] | 89.504% [89.313%, 89.692%] |
| Either side ≥ 4 goals | 1.802% [1.721%, 1.886%] | 1.826% [1.745%, 1.911%] |

The five named scorelines are exactly the top five in both runs, and extreme
scores stay below 2%, so the qualitative band passes. 0–0 at about 25% is
consistent with the low scoring already flagged by the goals check.

## Tactical effect

Home-side relative change against the pooled baseline (200,000 matches),
delta-method 95% CI:

| Run | Home xG | Home shots | Away xG | Away shots |
|---|---:|---:|---:|---:|
| tactic-1 (seed 20261132) | +28.51% [+28.09%, +28.93%] | +28.61% [+28.22%, +29.00%] | −93.20% [−93.28%, −93.13%] | −92.98% [−93.06%, −92.90%] |
| tactic-2 (seed 20261133) | +28.63% [+28.21%, +29.05%] | +28.61% [+28.22%, +29.01%] | −93.18% [−93.26%, −93.10%] | −92.96% [−93.04%, −92.89%] |

The band (≥ 3% in the expected direction) passes in both runs. The magnitude
is a confirmed balance warning. The opponent's tactics did not change, yet
its xG and shots fall by about 93% in both runs. Section 19 says "if it
changes too much, limit the modifier" but gives no numeric ceiling, so this
is reported as a warning, not a formal FAIL. For comparison, section 6.4
bounds a single severe incompatibility at 3–8%.

## Interpretation decisions

- **Wilson only for proportions.** The request asks for Wilson intervals.
  They are applied to every proportion. Means and ratios use the normal and
  delta-method intervals, the same as the 2026-11-28 audit.
- **Scorelines as winner–loser.** "1–0" in section 19 is read in football
  convention, so it includes 0–1. Counting by home–away order would push 0–1
  and 0–2 into the top five of a symmetric scenario and fail a band the GDD
  does not mean. The 2026-11-28 audit used home–away order (63% for the five
  named scores), so the two reports are not directly comparable on this line.
- **"Extreme scores rare"** has no number in the GDD. This audit uses an
  upper Wilson bound below 5% for "a side scores ≥ 4", and states that
  threshold explicitly. The observed value (about 1.8%) is far below it.

## Reproduction

```powershell
dotnet build tools\BT.Balance\BT.Balance.csproj
$o = "<output-dir>"
dotnet run --no-build --project tools\BT.Balance\BT.Balance.csproj -- simulate --scenario home-identical-d1 --matches 100000 --seed 20261130 --output $o\base-1
dotnet run --no-build --project tools\BT.Balance\BT.Balance.csproj -- simulate --scenario home-identical-d1 --matches 100000 --seed 20261131 --output $o\base-2
dotnet run --no-build --project tools\BT.Balance\BT.Balance.csproj -- simulate --scenario artifacts\balance-audit-2026-11-30\home-attacking-tactics-d1.json --matches 100000 --seed 20261132 --output $o\tactic-1
dotnet run --no-build --project tools\BT.Balance\BT.Balance.csproj -- simulate --scenario artifacts\balance-audit-2026-11-30\home-attacking-tactics-d1.json --matches 100000 --seed 20261133 --output $o\tactic-2
python -I artifacts\balance-audit-2026-11-30\analyze.py --baseline $o\base-1 $o\base-2 --treatment $o\tactic-1 $o\tactic-2
```

`analyze.py` exits with 1 when any check is a confirmed FAIL, and 0
otherwise.

---

# Extension: Division 2, neutral venue, and OVR gap (2026-11-30)

## Result: FAIL

Before these runs, every scenario in `config/balance-scenarios/` was moved
to initial morale 70 (GDD 4.5 calibration note: bands are measured with the
real initial morale). Only `home-identical-d1` had it before. Nine scenarios
were each run twice with 100,000 matches per run (18 runs, seeds `20261201`
to `20261218`).

| Scenario | Profile | Confirmed FAIL (both runs) | PASS |
|---|---|---|---|
| home-identical-d2 | home | goals/match 1.48–1.49; home share of decided ≈50.0%; draws ≈38.8% | goals/xG ≈1.00; scorelines |
| neutral-identical-d1 | neutral | goals/match ≈1.49; draws 38.5–38.8% | goals/xG ≈1.00; scorelines |
| neutral-identical-d2 | neutral | goals/match ≈1.49; draws ≈38.5% | goals/xG ≈1.00; scorelines |
| plus10-d1-neutral | +10 OVR | — | favourite win 86.4–86.7% (≥55%); goals/xG ≈1.05 |
| plus10-d2-neutral | +10 OVR | — | favourite win ≈89.7% (≥55%); goals/xG ≈1.05 |
| plus19-d1-neutral | report only | — (no band) | goals/xG ≈1.09 |
| plus19-d2-neutral | report only | — (no band) | goals/xG ≈1.09 |
| plus20-d1-neutral | ≥ +20 OVR | **underdog win 0.000% [0, 0.004%] vs 8–15%** | favourite win ≈97.0% (≥65%) |
| plus20-d2-neutral | ≥ +20 OVR | **underdog win 0.000% [0, 0.004%] vs 8–15%** | favourite win ≈98.4% (≥65%) |

Intervals use the same methods as the main audit: Wilson for proportions,
normal for mean goals, delta method for goals/xG. Detailed per-run tables
are produced by the commands below.

Underdog results for the OVR-gap scenarios (all runs):

| Scenario | Favourite W / D / L | Underdog shots per match | Underdog goals (100k matches) |
|---|---|---:|---:|
| plus10-d1 | 86.7% / 13.3% / 0.0% | 0.0000 | 0 |
| plus10-d2 | 89.7% / 10.3% / 0.0% | 0.0000 | 0 |
| plus19-d1 | 96.5% / 3.5% / 0.0% | 0.0000 | 0 |
| plus20-d1 | 97.0% / 3.0% / 0.0% | 0.0000 | 0 |

The +10 band ("wins at least 55%") passes formally. However, with any gap of
10 or more the underdog takes **zero shots in 400,000 matches**. That
contradicts the GDD 10.1 upset hypothesis (12–15%) and the ≥ +20 band
(8–15%). Division 2 gives the same results as Division 1 for identical
teams, because only the attribute *ratio* enters progression.

## Root-cause diagnosis

All confirmed deviations come from the provisional Vertical Slice rule
"V14-R" in GDD 10.5, which `MatchdaySimulator.ResolveAttack` implements as
written. A shot is created only when

    progression > 1.15 + U(−0.25, +0.25)    (threshold uniform in [0.90, 1.40])

where progression = (VIS+REG+VEL+FIN)/4 ÷ [(MAR+ENT+POS+FUE)/4 × pressure],
× mentality, ÷ rival line factor. The predictions below come straight from
this rule and match the measurements:

| Situation | Progression | P(shot) per action | Prediction | Measured |
|---|---:|---:|---|---|
| Identical teams | 1.000 | (1.000 − 0.90)/0.50 = 20% | 18 actions × 20% ≈ 3.6 + added time | 4.71 shots/team |
| Attacking package (home) | 1.030 | 26% | +30% | +28.6% |
| Its unchanged rival (High press ×1.06, High line ÷1.04) | 0.907 | 1.4% | −93% | −93.2% |
| +10 OVR underdog (60 vs 70) | 0.857 | 0% (below 0.90) | zero shots | 0 shots |
| +10 OVR favourite (70 vs 60) | 1.167 | 53% | ≈13 shots | 13.0 shots |

1. **Goals/match ≈ 1.49 (band 2.4–3.1).** For equal teams, progression ≈ 1.0
   sits at the very bottom of the threshold range, so only about 20% of
   actions become shots. With about 0.16 xG per shot and conversion ≈ 1.0,
   this caps goals near 1.5. Finishing is not the cause.
2. **Draws ≈ 38.8% (alarm > 35%).** A direct consequence of low scoring
   (0–0 ≈ 25%).
3. **Home share ≈ 50% (band 42–48%).** The simulator has no home-advantage
   term at all. `MatchInput.IsNeutralVenue` is never read in `src/BT.Core/Sim`.
   GDD 10.2 lists "Localía" as an input but defines no formula or magnitude.
   The only `homeAdvantage` parameter (`expectedPoints.homeAdvantage`) feeds
   board expectations, not matches.
4. **Underdog 0% at ≥ +10 OVR; tactical collapse −93%.** The uniform
   threshold has a hard floor at 0.90. Any side whose progression falls below
   it can never shoot. The response is linear and steep (slope 2 per unit of
   progression), so a 3–6% modifier becomes a ±30% or −93% change in shots.

Also observed (not changed here): the V14-R constants (1.15, 0.25,
pressure/mentality/line factors, shot-on-target formula, own-goal 0.015) are
hard-coded in `MatchdaySimulator.cs`. They are not in `config/params.json`,
which goes against the repository convention for balance constants.

## Decisions that need approval (not implemented)

Correcting these failures means changing a sports rule that the GDD itself
specifies (10.5 V14-R) and adding one it does not (in-match home
advantage). Under the repository rules this needs explicit authorisation
and a GDD update; it was not done in this audit. Options, to be decided
together with the GDD:

- **Shot creation:** move the threshold, its variability and the factor
  tables to `config/params.json`. Replace the hard-floored uniform threshold
  with a bounded smooth curve (for example a logistic with a floor/ceiling
  probability) so that weaker sides keep a non-zero chance. Recalibrate it so
  that equal teams average about 8–9 shots each (≈ 2.7 goals at the current
  xG/shot).
- **Home advantage:** define a small multiplicative venue factor on home
  progression (and/or rival pressure) in `params.json`, applied only when
  `IsNeutralVenue` is false, tuned so home teams win 42–48% of decided
  matches.
- **Tactical magnitude:** a smoother curve cuts the tactical response
  without touching the factor tables. Re-check it against the ≥3% band and
  the 3–8% guidance in 6.4.

## Reproduction (extension)

```powershell
$o = "<output-dir>"
# scenario/seed pairs: home-identical-d2 20261201/02, neutral-identical-d1 03/04,
# neutral-identical-d2 05/06, plus10-d1-neutral 07/08, plus10-d2-neutral 09/10,
# plus19-d1-neutral 11/12, plus19-d2-neutral 13/14, plus20-d1-neutral 15/16,
# plus20-d2-neutral 17/18 (prefix 202612)
dotnet run --no-build --project tools\BT.Balance\BT.Balance.csproj -- simulate --scenario <scenario> --matches 100000 --seed <seed> --output $o\<scenario>-<seed>
python -I artifacts\balance-audit-2026-11-30\analyze.py --profile home       --baseline $o\home-identical-d2-20261201 $o\home-identical-d2-20261202
python -I artifacts\balance-audit-2026-11-30\analyze.py --profile neutral    --baseline $o\neutral-identical-d1-20261203 $o\neutral-identical-d1-20261204
python -I artifacts\balance-audit-2026-11-30\analyze.py --profile ovr10      --baseline $o\plus10-d1-neutral-20261207 $o\plus10-d1-neutral-20261208
python -I artifacts\balance-audit-2026-11-30\analyze.py --profile ovr-report --baseline $o\plus19-d1-neutral-20261211 $o\plus19-d1-neutral-20261212
python -I artifacts\balance-audit-2026-11-30\analyze.py --profile ovr20      --baseline $o\plus20-d1-neutral-20261215 $o\plus20-d1-neutral-20261216
# (D2 variants analogous)
```

Scenario SHA-256 (morale 70; `config/params.json` unchanged at `2b8a351f…384e`):

| Scenario | SHA-256 |
|---|---|
| home-identical-d2 | `0a329658ba1a1a5349ef43e6a3d089d947d3e66a091f38cc08aad33ae857d292` |
| neutral-identical-d1 | `3644f93d6729b13b4e3a63876332fef485425c5cc5e6632dbd946805597537bd` |
| neutral-identical-d2 | `52d3c82824887029035c7891d9ba18858bdae222ef4df724cb01ef39fe93fca3` |
| plus10-d1-neutral | `2416436da13d1ce6bb2596d2fc7e3d675bba53d8f1e8d78ec6d74320ebe47dce` |
| plus10-d2-neutral | `0abcf7cec6bf85a1479f418a05c09f9e3027e80a84428ec0edf78d87b18115c2` |
| plus19-d1-neutral | `d50c7384972d9502f727a2aae91a4f81b6aa30ce80e7bd1a5a51626931036dd1` |
| plus19-d2-neutral | `41c1418b2014f4e5678abd8eeb17205451bb482f2d572765b213c23eab4f3370` |
| plus20-d1-neutral | `6cfa85e42b8e036e2cb999755c8f83b3c6140210b8cadf46ebe16a2da5b94022` |
| plus20-d2-neutral | `b253dfd12c1a2d8078e8bef7340b63a8cc273f0ab2c8372ae516a8ff4241e705` |

`matches.csv` SHA-256 per run:

| Run | SHA-256 |
|---|---|
| home-identical-d2-20261201 | `b38738362dc345071717e46d1abe86ab5fbffbd02661b6d4c1c91320715432a5` |
| home-identical-d2-20261202 | `b8771af7f473ffe8d9827479f625e623c08e414bbbee134e4858f09a69aebc23` |
| neutral-identical-d1-20261203 | `60ba9c85d412861bf1acd21e62ef9b2ea28e7c1e09bf532328ddf692da1c122d` |
| neutral-identical-d1-20261204 | `37dea1264f024faf14823c4455d989a5eb4412af31db5a652c8425abb9d44afe` |
| neutral-identical-d2-20261205 | `c22e3601df0d9b460ac28151d358486d1bd396657fd8de0e667cd2201c54565c` |
| neutral-identical-d2-20261206 | `b249ef4296f70abf4f09de500556f10761e544b32a2a49b8c8df5cf8e72be87c` |
| plus10-d1-neutral-20261207 | `3639c350a7ca43f987efe37ff54bf12d4ebe9622d91705d8e6a7a72ea61c9882` |
| plus10-d1-neutral-20261208 | `afca14f3890ffb887a974455906c104d793cb0682473e1de4dffc60b4919d379` |
| plus10-d2-neutral-20261209 | `33bb2ff8d7aad140c660c932626cd50a62fd193885365132e6318e20bf3216ae` |
| plus10-d2-neutral-20261210 | `1192e12eb10bd29668d9378ca756872becc0ab69c9bce396fbe434765a63fac8` |
| plus19-d1-neutral-20261211 | `6529a8f901a6b444b741b7ccee673a0d6e7720f72cdff0747d6ba27f27f40c6e` |
| plus19-d1-neutral-20261212 | `638d2497ba1c0bacaa780b43e72393f1963ce480e6742c3642ad4b8cb1501824` |
| plus19-d2-neutral-20261213 | `43409535e404ab50fa457fbe07d9f4d446db2dab088f1532a8a8fdbfec29bcc8` |
| plus19-d2-neutral-20261214 | `86b4349df1323414e8695bff45ac8b348a34aede4e6ac0d7e97c38ea4ab3dffb` |
| plus20-d1-neutral-20261215 | `96f00b9a9ee1723c49dacd03e5e7bce9d3bc359f523cd05f107fbc53d590c6d0` |
| plus20-d1-neutral-20261216 | `5d612db31c71d35f54846da4d86f8ee92986de56076ffdf2cfab4a7099e5826e` |
| plus20-d2-neutral-20261217 | `e92f748e868d80bf5202ea4acbb862b340d54e2b0b81bd60c0cd4c1f874eb636` |
| plus20-d2-neutral-20261218 | `80ca4740bc176b6add8a6e49113c56a63eba4077e87bc1282c2ecc8ed11d6ea5` |
