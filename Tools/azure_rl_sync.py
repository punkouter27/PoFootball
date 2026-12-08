"""Azure Blob warm-start checkpoint registry & Spot CPU offload helper (#19).

Uses Azure resources in PoShared (Cool Blob tier) to archive compressed ML-Agents
warm-start checkpoints so runs like FootballBase35 never waste hours cold-starting,
and generates Azure Container Instances (Spot CPU, CUDA_VISIBLE_DEVICES=-1) run specs.
Strictly Azure-first — zero third-party cloud dependencies.
"""

from __future__ import annotations

import argparse
import hashlib
import json
import tarfile
from dataclasses import asdict, dataclass
from datetime import datetime, timezone
from pathlib import Path
from typing import Any

DEFAULT_RESOURCE_GROUP = "PoShared"
DEFAULT_CONTAINER = "pofootball-checkpoints"


@dataclass(frozen=True)
class CheckpointBundle:
    run_id: str
    contract_revision: int
    archive_name: str
    sha256: str
    size_bytes: int
    created_utc: str
    azure_resource_group: str = DEFAULT_RESOURCE_GROUP
    azure_container: str = DEFAULT_CONTAINER


def pack_warmstart_bundle(run_dir: Path, out_dir: Path, contract_revision: int = 18) -> CheckpointBundle:
    """Pack .pt / .onnx / MANIFEST.md files into a compressed warm-start tarball + checksum."""
    out_dir.mkdir(parents=True, exist_ok=True)
    archive_name = f"{run_dir.name}_r{contract_revision}.tar.gz"
    archive_path = out_dir / archive_name

    with tarfile.open(archive_path, "w:gz") as tar:
        for file_path in sorted(run_dir.rglob("*")):
            if file_path.is_file() and file_path.suffix in {".onnx", ".pt", ".md", ".yaml", ".json"}:
                tar.add(file_path, arcname=file_path.relative_to(run_dir))

    digest = hashlib.sha256(archive_path.read_bytes()).hexdigest()
    bundle = CheckpointBundle(
        run_id=run_dir.name,
        contract_revision=contract_revision,
        archive_name=archive_name,
        sha256=digest,
        size_bytes=archive_path.stat().st_size,
        created_utc=datetime.now(timezone.utc).isoformat(),
    )

    manifest_path = out_dir / f"{run_dir.name}_bundle.json"
    manifest_path.write_text(json.dumps(asdict(bundle), indent=2), encoding="utf-8")
    return bundle


def build_azure_spot_cpu_spec(
    run_id: str,
    config_rel_path: str,
    storage_account: str,
    cpu_cores: int = 4,
    memory_gb: int = 8,
) -> dict[str, Any]:
    """Generate an Azure Container Instances Spot CPU job template (CUDA_VISIBLE_DEVICES=-1)."""
    return {
        "resourceGroup": DEFAULT_RESOURCE_GROUP,
        "name": f"pofootball-{run_id.replace('_', '-')}",
        "priority": "Spot",
        "osType": "Linux",
        "restartPolicy": "Never",
        "containers": [
            {
                "name": "mlagents-cpu-trainer",
                "resources": {"requests": {"cpu": cpu_cores, "memoryInGB": memory_gb}},
                "environmentVariables": [
                    {"name": "CUDA_VISIBLE_DEVICES", "value": "-1"},
                    {"name": "POFOOTBALL_RUN_ID", "value": run_id},
                    {"name": "POFOOTBALL_CONFIG", "value": config_rel_path},
                    {"name": "POFOOTBALL_STORAGE_ACCOUNT", "value": storage_account},
                    {"name": "POFOOTBALL_BLOB_CONTAINER", "value": DEFAULT_CONTAINER},
                ],
            }
        ],
    }


def main() -> int:
    parser = argparse.ArgumentParser(description="Pack warm-start bundles for Azure PoShared Blob Storage.")
    parser.add_argument("--run-dir", type=Path, required=True)
    parser.add_argument("--out-dir", type=Path, default=Path("Logs/azure_bundles"))
    parser.add_argument("--contract-revision", type=int, default=18)
    args = parser.parse_args()

    bundle = pack_warmstart_bundle(args.run_dir, args.out_dir, args.contract_revision)
    print(f"Packed {bundle.archive_name} ({bundle.size_bytes:,} bytes, sha256={bundle.sha256[:12]}...)")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
