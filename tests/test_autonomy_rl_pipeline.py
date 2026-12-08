"""Tests for the cleaned ML-Agents pipeline, unified watcher, quantization, and Azure sync (#17-#19)."""

from __future__ import annotations

import json
from pathlib import Path

from Tools.azure_rl_sync import build_azure_spot_cpu_spec, pack_warmstart_bundle
from Tools.quantize_onnx import quantize_onnx_model
from Tools.watch_unified import IncrementalMetricTailer, evaluate_metrics


def test_football_base35_config_preserves_contract_and_uses_annealing() -> None:
    cfg = Path("Training/FootballBase35.yaml").read_text(encoding="utf-8")
    assert "normalize: false" in cfg
    assert "time_horizon: 124" in cfg
    assert "gamma: 0.99" in cfg
    assert "threaded: false" in cfg
    assert "device: cpu" in cfg
    assert "learning_rate_schedule: linear" in cfg
    assert "beta_schedule: linear" in cfg
    assert "keep_checkpoints: 5" in cfg
    assert "max_steps: 250000" in cfg


def test_unified_incremental_watcher_tails_only_new_records(tmp_path: Path) -> None:
    stream = tmp_path / "metrics.jsonl"
    stream.write_text(
        json.dumps({"step": 60_000, "scalars": {"Control/SpeedClampRate": 0.0002}}) + "\n",
        encoding="utf-8",
    )

    tailer = IncrementalMetricTailer()
    batch1 = tailer.read_new_records(stream)
    assert len(batch1) == 1
    assert evaluate_metrics(60_000, batch1[0]["scalars"]) == []

    # Second read with no new writes returns empty (zero reparsing).
    assert tailer.read_new_records(stream) == []

    with stream.open("a", encoding="utf-8") as handle:
        handle.write(
            json.dumps({"step": 600_000, "scalars": {"Play/TimeExpiredRate": 0.12, "Call/Entropy": 0.50}}) + "\n"
        )

    batch2 = tailer.read_new_records(stream)
    assert len(batch2) == 1
    alerts = evaluate_metrics(600_000, batch2[0]["scalars"])
    severities = [sev for sev, _ in alerts]
    assert severities.count("HALT") == 2


def test_onnx_quantization_dry_run_and_passthrough(tmp_path: Path) -> None:
    dummy = tmp_path / "Offense.onnx"
    dummy.write_bytes(b"ONNX_DUMMY_PAYLOAD" * 64)

    dry = quantize_onnx_model(dummy, tmp_path / "out" / "Offense.onnx", dry_run=True)
    assert dry.method == "dry-run"
    assert dry.original_bytes == dummy.stat().st_size

    out = quantize_onnx_model(dummy, tmp_path / "out" / "Offense.onnx", dry_run=False)
    assert out.destination.exists()
    assert out.quantized_bytes > 0


def test_azure_warmstart_bundle_and_spot_spec(tmp_path: Path) -> None:
    run_dir = tmp_path / "football_base35"
    run_dir.mkdir()
    (run_dir / "Offense.onnx").write_bytes(b"weights")
    (run_dir / "MANIFEST.md").write_text("# Run manifest\n", encoding="utf-8")

    bundle = pack_warmstart_bundle(run_dir, tmp_path / "bundles", contract_revision=18)
    assert bundle.azure_resource_group == "PoShared"
    assert (tmp_path / "bundles" / bundle.archive_name).exists()
    assert len(bundle.sha256) == 64

    spec = build_azure_spot_cpu_spec("football_base35", "Training/FootballBase35.yaml", "posharedsa")
    assert spec["resourceGroup"] == "PoShared"
    assert spec["priority"] == "Spot"
    env_map = {item["name"]: item["value"] for item in spec["containers"][0]["environmentVariables"]}
    assert env_map["CUDA_VISIBLE_DEVICES"] == "-1"
