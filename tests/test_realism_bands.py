"""The realism gate's bands (contract revision 19): one set, judged the same way everywhere."""

from __future__ import annotations

from types import ModuleType

import pytest

from Tools import realism_analytics
from Tools.realism_analytics import RealismRecord, evaluate_drift, record_from_dict


def _promote_brain() -> ModuleType:
    """Tools/promote_brain.py needs onnx at import; skip where it is not installed."""
    pytest.importorskip("onnx")
    from Tools import promote_brain

    return promote_brain


def _game(**overrides: float | None) -> dict:
    game: dict = {
        "yards_per_play": 5.4,
        "fourth_downs": 3,
        "touchdowns_per_drive": 0.25,
        "scrimmage_plays": 60,
        "rush_yards_per_carry": 4.3,
        "first_downs": 18,
        "completion_rate": 0.64,
        "sack_rate": 0.06,
        "interception_rate": 0.02,
        "third_down_rate": 0.40,
        "explosive_rate": 0.06,
        "penalties_per_play": 0.07,
        "turnovers_per_drive": 0.12,
        "net_punt_yards": 41.0,
        "field_goal_rate": 0.85,
    }
    game.update(overrides)
    return game


def test_analytics_bands_match_the_promotion_gate() -> None:
    promote = dict(_promote_brain().REALISM_BANDS)
    promote["td_per_drive"] = promote.pop("touchdowns_per_drive")
    assert promote == realism_analytics.REALISM_BANDS


def test_a_game_with_no_punt_is_judged_on_the_games_that_had_one() -> None:
    promote_brain = _promote_brain()
    games = [_game(), _game(net_punt_yards=None), _game(net_punt_yards=45.0)]
    assert promote_brain.realism_mean(games, "net_punt_yards") == 43.0
    assert promote_brain.realism_mean(games[1:2], "net_punt_yards") is None


def test_a_dense_metric_missing_from_one_game_is_not_judged() -> None:
    promote_brain = _promote_brain()
    games = [_game(), _game(sack_rate=None), _game()]
    assert promote_brain.realism_mean(games, "sack_rate") is None


def test_judge_passes_football_and_fails_a_sack_fest() -> None:
    _promote_brain()
    from Tools.checkpoint_realism import judge

    assert judge({"games": [_game() for _ in range(4)]})["passed"] is True

    verdict = judge({"games": [_game(sack_rate=0.25) for _ in range(4)]})
    assert verdict["passed"] is False
    assert verdict["inside"]["sack_rate"] is False


def test_a_revision_18_record_is_judged_on_its_five_bands_only() -> None:
    record = record_from_dict(
        {
            "yards_per_play": 5.4,
            "td_per_drive": 0.25,
            "rush_yards_per_carry": 4.3,
            "completion_rate": 0.64,
            "first_downs_per_play": 0.28,
        }
    )
    assert record.sack_rate is None
    assert evaluate_drift(record) == []


def test_a_revision_19_record_drifts_on_a_new_band() -> None:
    record = RealismRecord(
        run_id="r19",
        contract_revision=19,
        timestamp_utc="2026-12-10T00:00:00Z",
        seeds=4,
        yards_per_play=5.4,
        td_per_drive=0.25,
        rush_yards_per_carry=4.3,
        completion_rate=0.64,
        first_downs_per_play=0.28,
        interception_rate=0.09,
    )
    findings = evaluate_drift(record)
    assert len(findings) == 1
    assert findings[0].startswith("interception_rate=")
