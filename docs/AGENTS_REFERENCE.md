# PoFootball — Full Agent Reference

This document preserves the full technical reference previously kept in `AGENTS.md` and `CLAUDE.md`. Keep `AGENTS.md` concise (`< 300` words) and maintain detailed reference notes here.

## 1. Engine, stack & layout

- **Engine:** Unity `6000.6.9f1` (`ProjectSettings/ProjectVersion.txt`), URP 17.6.0, ML-Agents C# `4.1.0` / Python `mlagents` `1.1.0` (comms API **1.5.0** — must match).
- **Python:** 3.10.11 in `.venv/`, torch pinned to `2.5.1+cu121` (**do not upgrade**; torch >= 2.6 requires `onnxscript`/`numpy 2.x`, breaking ML-Agents ONNX export). Train on CPU (`$env:CUDA_VISIBLE_DEVICES = "-1"` — 6x faster than GPU for this net).
- **Fresh clone:** run `git lfs pull` first (72 LFS files including `Assets/Plugins/NuGet` DLLs), then recreate `.venv` from `requirements.txt`.
- **Ownership:** This repo owns every file in it. Only Azure resources in `PoShared` may be shared.

| Path | Holds |
| --- | --- |
| `Assets/_Project/Agents/{Agent,Sensor,Reward}` | `Agent_*`, `Sensor_*`, `Reward_*` scripts (`PoFootball.Agents` / `Sensors` / `Rewards`) |
| `Assets/_Project/Core/Systems` (+ `Model`) | `Systems_*` rules, referee, game flow (`PoFootball.Systems` / `Models` — never references `Unity.ML-Agents`) |
| `Assets/_Project/Core/Editor`, `Core/Tests/{EditMode,PlayMode}` | `Editor_*` tools (menu root `Tools/PoFootball/`), Unity test assemblies |
| `Assets/_Project/Data/{Resources,Settings}` | ScriptableObjects and settings assets (panel settings, role shapes, brain table, penalty weights, showcase settings, URP) |
| `Assets/_Project/Environments/Art` | shaders, shapes, fonts, exports |
| `Assets/_Project/RL_Models/<Name>_v<NN>` | promoted `.onnx` brains + `MANIFEST.md` (overwrite `.onnx` in place to preserve `.meta` GUIDs) |
| `Assets/_Project/Scenes` | `SCN_MENU`, `SCN_GAME`, `SCN_TRAIN_FOOTBALL` |
| `Assets/_Project/UI/{View,Icons,UI Toolkit}` | `Systems_*` UI Toolkit screens and presentation (`PoFootball.Views`), app icons, theme |
| `Training/` | `mlagents-learn` configs (`FootballBase31.yaml`–`34.yaml` current; `archive/` superseded) |
| `Tools/`, `tests/` | Python tooling (promotion gate, watchers, WebGL publish) and pytest suite |

Third-party code stays where Unity or its package puts it (`Assets/Plugins`, `Assets/BroAudio`, `Assets/ML-Agents`, `Assets/Packages`); `Assets/WebGLTemplates/PoFootball` must stay at that path. Move assets only with `git mv` of both the asset and its `.meta`.

### Assembly layering (enforced by asmdefs)

```text
PoFootball.Models    (Systems/Model)  — pure data, references nothing
PoFootball.Systems   -> Models        — rules, referee, game flow; NO Unity.ML-Agents
PoFootball.Views     -> Models, Systems — UI Toolkit, audio, presentation
PoFootball.Rewards   -> Models
PoFootball.Sensors   -> Models, Unity.ML-Agents
PoFootball.Agents    -> Models, Systems, Sensors, Rewards, Unity.ML-Agents
```

Training-only concerns reach `PoFootball.Systems` through `Systems_ITrainingHandle`, `Systems_ITrainingEpisodeBoundary`, and `Systems_IInjectableBehaviour`.

## 2. Coding, physics & display rules

- **C#:** `.claude/rules/*.md` (MVS + VContainer + MessagePipe, `[SerializeField] private`, no LINQ/allocations per frame, UI Toolkit built from C# at runtime — no UGUI/IMGUI/`.uxml`/`.uss`, no legacy Input, 0 compiler warnings).
- **Python:** ruff (`pyproject.toml`), line length 120.
- **Physics (2D `Rigidbody2D`):** Fixed `dt = 0.02 s` locked in ProjectSettings (never override at runtime or via trainer flag); actions applied only in `FixedUpdate` and normalized to `[-1, 1]`; fatigue reads applied force/torque + contact impulse and resets via `RestBetweenPlays` before restoring bodies. No articulated skeleton, PD actuators, or gaze tracking (2D repo-specific exception).
- **Display & UI:** Portrait 9:16 on phones (WebGL also fills 16:9, scaling panel on height via `Systems_ScreenView`), 60 FPS (`vSyncCount = 0`). One status HUD (`Systems_StatusHudBootstrap`) across screens; DEBUG sheet opens via chip/TAB/3-finger tap (worst finding first); release WebGL shows STATS chip (RL readout + 3s BENCHMARK SIM SPEED). Android Back routes through `Systems_StatusHudView.RouteBack`. No controls in top 40% except MENU chip (`Systems_UiTheme.REACH_EXEMPT_CLASS`), verified by `Systems_AspectSweepTests` and `Systems_UiFitAudit`. Attract mode starts after 30 s idle (`Systems_AttractModeView`, clock skips frames > 0.25 s).
- **Presentation:** Runtime-built stadium light rig, post-processing, diagnostics, broadcast mic, and typography in `PoFootball.Views`, gated at construction time by `Systems_PresentationBudget`. See `docs/PRESENTATION.md` and `docs/GAME_LAYER.md`.

## 3. WebGL hosting & `/diag`

- **Hosting:** Azure Static Web App `pofootball` (Free tier, resource group `PoFootball`, configured in `Tools/webgl.json`). Never run test suites against the live site; live checks = at most 6 page loads + `/diag` + `X-Commit`.
- **Web page chrome:** `Assets/WebGLTemplates/PoFootball/index.html` renders three non-overlapping flex bands: header (title upper-left, `/diag` link upper-right), `<main>` canvas filling 16:9 and 9:16, footer (`vYYMMDD` lower-right). Viewport allows pinch zoom; text contrast >= 4.5:1. In a browser, Unity hides duplicate title/version (`Systems_StatusHudView.PageDrawsChrome`).
- **`/diag`:** `Tools/webgl/diag.html` (templated by `Tools/publish_webgl.ps1` with `Tools/webgl.json` checks + HEAD probes for every `Build/*` file, rewritten from `/diag` by `Tools/webgl/staticwebapp.config.json`). Live browser probes cached 60 s in `sessionStorage`; `/diag?fresh` re-probes immediately.
- **Workflow:** `.github/workflows/webgl.yml` runs Python checks on every push/PR and deploys `webgl-*` GitHub Releases to Azure Static Web App, verifying `X-Commit` and `/diag`.
- **Inference proof:** First decision per promoted brain logs `[PoFootball] <brain>: <model>.onnx inference running (...)` (`Agent_InferenceLog`).
- **Known issue (open):** WebGL player repeatedly logs `MethodAccessException: ... Unity.InferenceEngine.ITensorData.get_backendType on type ''` once brains run (likely ML-Agents `TensorProxy` finalizer reading disposed tensor); policies still run.

## 4. ML-Agents training, promotion & realism

- **Do NOT use UNITE:** Owner rule (2026-11-30): **Unreal apps use UNITE; non-Unreal apps do not.** Unity apps train exclusively with their own ML-Agents pipeline (`Training/FootballBase*.yaml`). Do not adopt UNITE contracts, sidecars, or `unite_train.py` for Unity training.
- **Contract revision 18:** Moved QB call latch from 0.8 s to 1.5 s (`Systems_SimConstants.DROPBACK_TICKS` 40 -> 75); see `docs/CONTRACT_HISTORY.md`. Heuristic-only is a supported playable state when no promoted brain matches the current contract.
- **Editor-first config:** Control penalty weights in `Data/Resources/PoFootballRewardPenalties.asset` (`Reward_PenaltyWeights`), showcase settings in `Data/Resources/PoFootballShowcase.asset` (`Systems_ShowcaseSettings`), curriculum in `Training/*.yaml` `environment_parameters`. Control penalties (`Reward_Penalty`: Effort, AngularVelocity, ActionJitter, Slide) log under `Reward/<brain>/Penalty/*`. No mocap data (PPO/POCA only).
- **Training commands:**
  - Always set `$env:CUDA_VISIBLE_DEVICES = "-1"` before `mlagents-learn`.
  - Rebuild `Builds/FootballEnv/` (*Tools > PoFootball > Build Training Env*) whenever the contract revision changes.
  - Headless: `mlagents-learn Training\FootballBase31.yaml --run-id=football_base31 --env=Builds\FootballEnv\PoFootball.exe --no-graphics --base-port=5400 --num-envs=4`.
  - Record `--num-envs` in `results/<run-id>/MANIFEST.md`. Shutdown order: trainer -> envs -> TensorBoard (kill TensorBoard before `--force`).
- **Promotion gate & watchers:**
  - `.venv\Scripts\python.exe Tools\promote_brain.py --verify`
  - `.venv\Scripts\python.exe Tools\promote_brain.py --run <run-id> --version NN --num-envs 4` then Unity *Tools > PoFootball > Build Brain Table*.
  - Watchers: `Tools/watch_entropy.py`, `Tools/watch_hacks.py`, `Tools/run_unattended.py`, `Tools/checkpoint_realism.py`, `Tools/prune_results.py`.
- **Realism bands (4 fixed seeds 1–4 via *Tools > PoFootball > Evaluate Realism*):** yards/play 4.5–6.5, TD/drive 0.15–0.40, rush yd/carry 3.0–6.0, completion 0.50–0.80, first downs/play 0.15–0.45. Compare means over fixed seeds, never single games.
- **QB Challenge:** 1-player mode (one 180 s period, `Systems_GameLength.QbChallenge`, 9 of 20 plays dealt per down, tap to run/handoff/pitch, double-tap spot pass via `Systems_BallSystem.ThrowToSpot`, best score in PlayerPrefs).

## 5. Android release & Play internal testing

- **Identity (permanent):** `com.punkoutersoftware.pofootball`, min/target SDK 26/36, ARM64 IL2CPP Release, portrait locked (`Editor_ConfigureAndroidRelease`).
- **Secrets outside repo:** `C:\Users\punko\OneDrive\VAULT\_CODE\` (`pofootball-upload.jks`, `.pass`, `.pem`, `pofootball-play-service-account.json`). Builders read `POFOOTBALL_KEYSTORE_PASS` or `.pass` file; development APK falls back to debug key.
- **Tools:** *Tools > PoFootball > Configure Android Release Settings*, *Build Android AAB (Play release)*, *Build Android APK* (release / development), `Tools/play_publish.py` (uses separate `Tools/publish-venv`), `Tools/publish.ps1` (see `Tools/PUBLISHING.md`).
- **Shipped scenes (`Editor_BuildAndroidAAB.SHIP_SCENES`):** `SCN_MENU.unity`, `SCN_GAME.unity` only (never `SCN_TRAIN_FOOTBALL`).
- **Icons:** `Assets/_Project/UI/Icons/` (adaptive foreground inside middle 66%, legacy 512x512) vs `StoreAssets/PlayStoreIcon_512.png` (full-bleed).

## 6. Deliberate deviations

| Deviation | Why | Commit / date | How to undo |
| --- | --- | --- | --- |
| Layout moved to `Assets/_Project/...` + `/Training` | v3 layout rule; GUIDs preserved | `7863c72` 2026-11-22 | `git revert 7863c72` |
| 2D `Rigidbody2D` game: no skeleton/PD actuators/gaze | Owner exception | — | — |
| Phone builds stay portrait 9:16; browser fills 16:9 | Portrait rule on phones; 16:9 on web | `7863c72` 2026-11-22 | `Systems_ScreenView.ApplyBrowserAspect` |
| Unity build/tests run locally; CI runs Python + SWA deploy | Unity license unavailable in CI | `433cb63` 2026-11-22 | — |
| PlayMode runs with `-force-d3d11`, `CI=true`, `UNITY_MCP_KEEP_CONNECTED=false` | Avoid D3D12 device loss & MCP auth log failures | 2026-11-22 | — |
| Release WebGL shows STATS chip only; findings sheet dev-only | Owner gated findings sheet | `7863c72` 2026-11-22 | — |

## 7. Verification commands

Set `$env:CI = 'true'; $env:UNITY_MCP_KEEP_CONNECTED = 'false'` before Unity batch runs (prevents MCP reconnect error logs). Close the Unity Editor first.

| Check | Command | Expect |
| --- | --- | --- |
| Python format | `uv run ruff format --check .` | no file would be reformatted |
| Python lint | `uv run ruff check .` | All checks passed |
| Python tests | `uv run pytest -q` | all pass |
| Unity EditMode | `& "C:\Program Files\Unity\Hub\Editor\6000.6.9f1\Editor\Unity.exe" -batchmode -nographics -projectPath . -runTests -testPlatform EditMode -assemblyNames PoFootball.Tests.EditMode -testResults Logs/editmode.xml -logFile Logs/editmode.log` | 0 failed, 0 `warning CS` |
| Unity PlayMode | `& "C:\Program Files\Unity\Hub\Editor\6000.6.9f1\Editor\Unity.exe" -batchmode -force-d3d11 -projectPath . -runTests -testPlatform PlayMode -assemblyNames PoFootball.Tests.PlayMode -testResults Logs/playmode.xml -logFile Logs/playmode.log` | 0 failed, 3 skipped (Editor-only) |
| WebGL build | `pwsh -File Tools/publish_webgl.ps1 -NoPublish` | `WEBGL BUILD RESULT: Succeeded` |
| Publish + deploy | Push first, then `pwsh -File Tools/publish_webgl.ps1` | `webgl-*` release deployed, `X-Commit` & `/diag` OK |

See also `docs/TOOLING.md`, `docs/GAME_LAYER.md`, `docs/PRESENTATION.md`, `docs/CONTRACT_HISTORY.md`, and `Tools/PUBLISHING.md`.
