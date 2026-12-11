# Football_v06

Promoted 2026-12-11 from `results/football_base36` at repository commit `fd3ab27`.

## Contract

- Vector observations: **50**
- Ray observations: **84**
- Continuous actions: **2** (**4** for `Quarterback`)
- Discrete branches: **[8, 2]** on `Quarterback`, none elsewhere

Every file below was validated against these numbers by `Tools/promote_brain.py` before being copied. A brain that does not match is refused, not warned about.

## Run

- Run id: `football_base36`
- `--num-envs`: **6** — changes how experience is batched; runs with different values are not comparable
- Judge on `Call/Entropy` and the `Play/*` and `Pass/*` rates — self-play is not running, so there is no `Self-play/ELO` — then on the REALISM section below (`--check-realism`). Mean reward is zero-sum and stays near 0 however strong the policies get (UNITY_RULES §4).
- `Control/SpeedClampRate` was at most 0.001 for every brain.

## Files

| Brain | Source checkpoint |
|---|---|
| `Defense.onnx` | `results/football_base36/Defense/Defense-8499941.onnx` |
| `DefenseCall.onnx` | `results/football_base36/DefenseCall/DefenseCall-14999.onnx` |
| `Offense.onnx` | `results/football_base36/Offense/Offense-7699985.onnx` |
| `Quarterback.onnx` | `results/football_base36/Quarterback/Quarterback-779980.onnx` |

## Realism

Judged 2026-12-11 from `results/realism/realism-20261211-095923.json`, 4 games: **FAILED**

- yards per play: **7.53** (band 4.50-6.50) OUT OF BAND
- touchdowns per drive: **0.33** (band 0.15-0.40) ok
- rush yards per carry: **2.10** (band 3.00-6.00) OUT OF BAND
- completion rate: **0.65** (band 0.50-0.80) ok
- first downs per play: **0.07** (band 0.15-0.45) OUT OF BAND
- sack rate: **0.05** (band 0.03-0.11) ok
- interception rate: **0.05** (band 0.01-0.04) OUT OF BAND
- third down rate: **0.10** (band 0.28-0.50) OUT OF BAND
- explosive rate: **0.12** (band 0.03-0.12) OUT OF BAND
- penalties per play: **0.11** (band 0.03-0.12) ok
- turnovers per drive: **0.14** (band 0.04-0.22) ok
- net punt yards: **40.00** (band 33.00-48.00) ok
- field goal rate: **0.92** (band 0.60-0.98) ok
- fourth downs per game: **13.8** (reported, not judged)
