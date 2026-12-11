# AGENTS.md — PoFootball

2D American football simulation in Unity `6000.6.9f1` (URP) with local Unity ML-Agents (`4.1.0` C# / `1.1.0` Python) self-play training.

> This repo owns every file in it. Only Azure resources in `PoShared` may be shared.

## Owner rules

- **No UNITE framework:** Unreal apps use UNITE; non-Unreal apps do not. Keep RL training on this repo's ML-Agents pipeline (`Training/FootballBase*.yaml` -> `Assets/_Project/RL_Models/`).
- **Hosting:** Azure Static Web App `pofootball` (Free tier, RG `PoFootball`), deployed via `.github/workflows/webgl.yml` from local `webgl-*` releases (`Tools/publish_webgl.ps1`). Includes `/diag` (`Tools/webgl/diag.html`). Never run test suites against the live site.
- **Architecture:** `PoFootball.Systems` must never reference `Unity.ML-Agents`. UI uses runtime C# UI Toolkit only. Scene edits go through Unity CLI / MCP, never hand-edited `.unity` YAML. Pin torch `2.5.1+cu121` and train on CPU (`CUDA_VISIBLE_DEVICES=-1`).

## Concurrent work

- Only `master` exists locally and on GitHub.
- Before committing/pushing: `git fetch origin && git rebase --autostash origin/master`.
- Stage only your own files (`git add <paths>`), never `git add -A`.
- One Unity instance at a time; close Editor before batch runs.
- **Agent rules:** Only run tests related to recently changed functionality — never run ALL tests. Always ask 3 follow-up questions on the work just done. Any answer over 100 words must include a simple TL;DR of 20 words or less.

## Verify

```powershell
$env:CI = 'true'; $env:UNITY_MCP_KEEP_CONNECTED = 'false'
uv run ruff format --check .; uv run ruff check .; uv run pytest -q
```

Run Unity EditMode (`PoFootball.Tests.EditMode`) and PlayMode (`PoFootball.Tests.PlayMode`, `-force-d3d11`) in batch mode with Unity `6000.6.9f1`.

## Detailed docs

- Full technical reference, layout, physics, training, Android release & deviations: [docs/AGENTS_REFERENCE.md](docs/AGENTS_REFERENCE.md)
- Tooling & Unity CLI: [docs/TOOLING.md](docs/TOOLING.md)
- Game layer, presentation & contracts: [docs/GAME_LAYER.md](docs/GAME_LAYER.md), [docs/PRESENTATION.md](docs/PRESENTATION.md), [docs/CONTRACT_HISTORY.md](docs/CONTRACT_HISTORY.md)
