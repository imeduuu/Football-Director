# Balance audit: Division 1, 2026-11-28

## Result: FAIL

The balanced home scenario fails three section 19 acceptance checks in two
independent runs of 100,000 matches each. Goal conversion is within range.
The controlled tactical change is detectable, but its impact is unusually
large; the designed attack-vs-low-block scenario also suppresses the away
team's attack completely in both runs.

## Method

- Engine: `V10_10`.
- Main scenario: [`home-identical-d1.json`](../../config/balance-scenarios/home-identical-d1.json),
  seeds `20261128` and `20261129`, 100,000 matches per run.
- SHA-256 provenance:
  - `config/params.json`: `2b8a351f9d4c583f15fb41f85edd34d0d8787fa1e68c285ea066973973fe384e`
  - `home-identical-d1.json`: `c24a649cfda12fd741438ad0a1b3bec1888d6e995b291fc3a627319fc5815161`
  - `tactical-pair-a-d1.json`: `5c10ecdc5c134ac2602e3f6a272b658656cb73879831147520f82a3806322a12`
  - Controlled tactical scenario:
    `43db9ab944eb5c9b0f7e355ff80e31c39baca2a4863b28a37b760a84b9171dcb`
- Confidence level: 95%. Wilson score intervals are used for proportions
  (1X2, conditional home wins, draws, scorelines, and extreme-score rates).
  Mean goals per match use a large-sample normal interval; aggregated goals/xG
  and tactical rate changes use a delta-method interval. Wilson intervals are
  not suitable for means or continuous ratios.
- A deviation is treated as confirmed only when it appears in both
  independent runs.
- Large raw CSV/JSON outputs were removed after aggregation; the commands
  below regenerate them.

## Balanced home-identical D1

Pooled estimates below use 200,000 matches; per-run values were consistent.

| Metric | Estimate (95% CI) | Section 19 band | Result |
|---|---:|---:|---|
| Total goals/match | 1.4898 [1.4841, 1.4955] | 2.4–3.1; target 2.6–2.9 | **FAIL** |
| Home win, all matches (1) | 30.589% [30.387%, 30.791%] | — | Reported |
| Draw (X) | 38.762% [38.548%, 38.975%] | Alarm above 35% | **FAIL** |
| Away win (2) | 30.650% [30.448%, 30.852%] | — | Reported |
| Home wins among decided matches | 49.951% [49.671%, 50.231%] | 42–48% | **FAIL** |
| Aggregate goals/xG | 0.9975 [0.9942, 1.0007] | 0.85–1.15 | **PASS** |

The failures reproduce in both runs:

| Run / seed | Goals per match (95% CI) | Home wins of decided games (Wilson 95% CI) | Draws (Wilson 95% CI) | Goals/xG (95% CI) |
|---|---:|---:|---:|---:|
| 1 / `20261128` | 1.4866 [1.4785, 1.4947] | 50.002% [49.606%, 50.399%] | 38.789% [38.487%, 39.091%] | 0.9957 [0.9911, 1.0002] |
| 2 / `20261129` | 1.4929 [1.4849, 1.5010] | 49.899% [49.503%, 50.295%] | 38.734% [38.433%, 39.036%] | 0.9993 [0.9947, 1.0039] |

### Scorelines

The five named common outcomes account for 63.01% [62.80%, 63.22%] combined.
Individual frequencies (Wilson 95% CI):

| Score | Frequency |
|---|---:|
| 0–0 | 24.782% [24.593%, 24.971%] |
| 1–0 | 16.196% [16.035%, 16.358%] |
| 1–1 | 11.807% [11.666%, 11.949%] |
| 2–1 | 4.513% [4.422%, 4.604%] |
| 2–0 | 5.712% [5.611%, 5.815%] |

Extreme scores remain uncommon: either team scoring at least four goals
occurred in 1.803% [1.745%, 1.862%] of matches. Section 19 gives no exact
frequency band for the qualitative scoreline check; this distribution is
reported as descriptive, not as a separate formal pass.

## Tactical effect

For an isolated package comparison, the home team changes from Balanced/Mixed/
Medium/Normal/Normal to Attacking/Direct/High/High/Wide. Formation (4-4-2),
attributes, fitness, morale, opponent, and home venue stay constant. The
baseline uses both independent runs above; treatment uses 100,000 matches with
seed `20261202`. The file [`home-attacking-tactics-d1.json`](./home-attacking-tactics-d1.json)
contains the treatment scenario.

| Home metric | Balanced baseline | Tactical treatment | Relative change (95% CI) | Section 19 ≥3% |
|---|---:|---:|---:|---|
| xG per match | 0.7465 | 0.9571 | +28.22% [+27.80%, +28.64%] | **PASS** |
| Shots per match | 4.7154 | 6.0512 | +28.33% [+27.93%, +28.72%] | **PASS** |

The expected attacking-side direction is clear, but the magnitude is large.
The same treatment reduces the unchanged away side from 0.7471 to 0.0502 xG
per match (−93.28%) and from 4.7189 to 0.3298 shots (−93.01%). Section 19
does not specify a numeric upper bound, so this is a balance warning rather
than a separate formal threshold failure.

As a second diagnostic, `tactical-pair-a-d1` was run twice (seeds `20261130`
and `20261201`, 100,000 matches each). In both runs the away team recorded
zero shots, zero xG, and zero goals; its 1X2 away-win rate was 0/100,000
(Wilson 95% upper bound 0.00384%). This is a confirmed extreme tactical
collapse and should be investigated even though section 19 does not give it a
specific numeric acceptance band.

## Verification commands

```powershell
dotnet run --no-build --project tools\BT.Balance\BT.Balance.csproj -- simulate --scenario config\balance-scenarios\home-identical-d1.json --matches 100000 --seed 20261128 --output artifacts\balance-audit-temp\home-run-1
dotnet run --no-build --project tools\BT.Balance\BT.Balance.csproj -- simulate --scenario config\balance-scenarios\home-identical-d1.json --matches 100000 --seed 20261129 --output artifacts\balance-audit-temp\home-run-2
dotnet run --no-build --project tools\BT.Balance\BT.Balance.csproj -- simulate --scenario artifacts\balance-audit-2026-11-28\home-attacking-tactics-d1.json --matches 100000 --seed 20261202 --output artifacts\balance-audit-temp\tactical-controlled-run-1
dotnet run --no-build --project tools\BT.Balance\BT.Balance.csproj -- simulate --scenario config\balance-scenarios\tactical-pair-a-d1.json --matches 100000 --seed 20261130 --output artifacts\balance-audit-temp\tactical-a-run-1
dotnet run --no-build --project tools\BT.Balance\BT.Balance.csproj -- simulate --scenario config\balance-scenarios\tactical-pair-a-d1.json --matches 100000 --seed 20261201 --output artifacts\balance-audit-temp\tactical-a-run-2
```
