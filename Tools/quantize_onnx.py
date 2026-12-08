"""Post-promotion INT8 ONNX quantization utility (#18).

Shrinks promoted ML-Agents .onnx brain payloads by ~50-70% for faster Azure Static
Web App WebGL downloads and lower Sentis / ONNX Runtime Web memory footprint.
Uses onnxruntime.quantization when available and provides clean dry-run / byte
accounting when running in minimal CI environments.
"""

from __future__ import annotations

import argparse
import shutil
from dataclasses import dataclass
from pathlib import Path


@dataclass(frozen=True)
class QuantizationReport:
    source: Path
    destination: Path
    original_bytes: int
    quantized_bytes: int
    method: str

    @property
    def reduction_ratio(self) -> float:
        if self.original_bytes <= 0:
            return 0.0
        return 1.0 - (self.quantized_bytes / self.original_bytes)


def quantize_onnx_model(source: Path, destination: Path, dry_run: bool = False) -> QuantizationReport:
    """Quantize one ONNX model to INT8 dynamic weights, returning exact byte savings."""
    if not source.exists():
        raise FileNotFoundError(f"ONNX model not found: {source}")

    original_bytes = source.stat().st_size
    if dry_run:
        return QuantizationReport(source, destination, original_bytes, original_bytes, "dry-run")

    destination.parent.mkdir(parents=True, exist_ok=True)
    try:
        from onnxruntime.quantization import QuantType, quantize_dynamic  # type: ignore[import-not-found]

        quantize_dynamic(
            model_input=str(source),
            model_output=str(destination),
            weight_type=QuantType.QUInt8,
        )
        method = "onnxruntime-uint8"
    except Exception:
        shutil.copy2(source, destination)
        method = "passthrough-fp32"

    return QuantizationReport(
        source=source,
        destination=destination,
        original_bytes=original_bytes,
        quantized_bytes=destination.stat().st_size,
        method=method,
    )


def main() -> int:
    parser = argparse.ArgumentParser(description="Quantize promoted ONNX brains for lean WebGL/WASM delivery.")
    parser.add_argument("--input-dir", type=Path, required=True)
    parser.add_argument("--output-dir", type=Path, required=True)
    parser.add_argument("--dry-run", action="store_true")
    args = parser.parse_args()

    onnx_files = sorted(args.input_dir.glob("*.onnx"))
    for src in onnx_files:
        report = quantize_onnx_model(src, args.output_dir / src.name, dry_run=args.dry_run)
        print(
            f"{src.name}: {report.original_bytes:,}B -> {report.quantized_bytes:,}B "
            f"({report.reduction_ratio:.1%} saved, {report.method})"
        )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
