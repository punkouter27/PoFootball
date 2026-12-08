"""Tests for the Python analytics, Elo league, and coach ONNX pipelines (#14, #16, #20)."""

from __future__ import annotations

from pathlib import Path

from Tools.league_manager import (
    BrainRating,
    load_ladder,
    save_ladder,
    suggest_mlagents_hyperparams,
    update_elo,
)
from Tools.realism_analytics import (
    RealismRecord,
    archive_records,
    evaluate_drift,
    render_html_dashboard,
)
from Tools.train_coach_onnx import calibrated_fourth_down_targets


def test_realism_drift_and_dashboard(tmp_path: Path) -> None:
    nominal = RealismRecord(
        run_id="r18_nominal",
        contract_revision=18,
        timestamp_utc="2026-12-07T00:00:00Z",
        seeds=4,
        yards_per_play=5.4,
        td_per_drive=0.25,
        rush_yards_per_carry=4.3,
        completion_rate=0.64,
        first_downs_per_play=0.28,
    )
    drifting = RealismRecord(
        run_id="r18_drift",
        contract_revision=18,
        timestamp_utc="2026-12-07T01:00:00Z",
        seeds=4,
        yards_per_play=9.8,
        td_per_drive=0.52,
        rush_yards_per_carry=4.0,
        completion_rate=0.62,
        first_downs_per_play=0.30,
    )

    assert evaluate_drift(nominal) == []
    drift_findings = evaluate_drift(drifting)
    assert len(drift_findings) == 2

    outputs = archive_records([nominal, drifting], tmp_path / "archive")
    assert Path(outputs["jsonl"]).exists()
    assert Path(outputs["sqlite"]).exists()

    dash = render_html_dashboard([nominal, drifting], tmp_path / "dash.html")
    content = dash.read_text(encoding="utf-8")
    assert "r18_nominal" in content
    assert "DRIFT (2)" in content


def test_elo_league_and_hpo_suggestions(tmp_path: Path) -> None:
    ratings: dict[str, BrainRating] = {}
    elo_a, elo_b = update_elo(ratings, "Football_v04", "HeuristicBaseline", 28, 14)
    assert elo_a > 1200.0
    assert elo_b < 1200.0

    ladder_path = tmp_path / "elo_ladder.json"
    save_ladder(ratings, ladder_path)
    reloaded = load_ladder(ladder_path)
    assert set(reloaded.keys()) == {"Football_v04", "HeuristicBaseline"}
    assert reloaded["Football_v04"].wins == 1

    trials = suggest_mlagents_hyperparams(trials=4, seed=7)
    assert len(trials) == 4
    for item in trials:
        assert 512 <= item["batch_size"] <= 2048
        assert item["buffer_size"] == item["batch_size"] * 10


def test_coach_fourth_down_targets() -> None:
    go_backed, fg_backed, punt_backed = calibrated_fourth_down_targets(10.0, 82.0, 0.0, 0.75)
    assert punt_backed > go_backed
    assert fg_backed == 0.0

    go_short, fg_short, punt_short = calibrated_fourth_down_targets(1.0, 42.0, -3.0, 0.15)
    assert go_short > punt_short
    assert go_short >= fg_short
