"""Realism telemetry analytics & DuckDB/Parquet archiving pipeline (#20).

Ingests 4-seed realism evaluation JSON/JSONL records, validates them against
PoFootball's target realism bands, archives history to Parquet/DuckDB when
installed (falling back cleanly to SQLite + JSONL), and renders a standalone
HTML trend dashboard.
"""

from __future__ import annotations

import argparse
import html
import json
import sqlite3
from dataclasses import asdict, dataclass
from datetime import datetime, timezone
from pathlib import Path
from typing import Any

REALISM_BANDS: dict[str, tuple[float, float]] = {
    "yards_per_play": (4.5, 6.5),
    "td_per_drive": (0.15, 0.40),
    "rush_yards_per_carry": (3.0, 6.0),
    "completion_rate": (0.50, 0.80),
    "first_downs_per_play": (0.15, 0.45),
    # Contract revision 19: the same bands as Tools/promote_brain.py REALISM_BANDS.
    "sack_rate": (0.03, 0.11),
    "interception_rate": (0.01, 0.045),
    "third_down_rate": (0.28, 0.50),
    "explosive_rate": (0.03, 0.12),
    "penalties_per_play": (0.03, 0.12),
    "turnovers_per_drive": (0.04, 0.22),
    "net_punt_yards": (33.0, 48.0),
    "field_goal_rate": (0.60, 0.98),
}

# Metrics a record written before contract revision 19 does not carry.
OPTIONAL_METRICS = (
    "sack_rate",
    "interception_rate",
    "third_down_rate",
    "explosive_rate",
    "penalties_per_play",
    "turnovers_per_drive",
    "net_punt_yards",
    "field_goal_rate",
)


@dataclass(frozen=True)
class RealismRecord:
    run_id: str
    contract_revision: int
    timestamp_utc: str
    seeds: int
    yards_per_play: float
    td_per_drive: float
    rush_yards_per_carry: float
    completion_rate: float
    first_downs_per_play: float
    sack_rate: float | None = None
    interception_rate: float | None = None
    third_down_rate: float | None = None
    explosive_rate: float | None = None
    penalties_per_play: float | None = None
    turnovers_per_drive: float | None = None
    net_punt_yards: float | None = None
    field_goal_rate: float | None = None


def evaluate_drift(record: RealismRecord) -> list[str]:
    """Return human-readable drift warnings for every metric outside target bands."""
    findings: list[str] = []
    values = asdict(record)
    for metric, (low, high) in REALISM_BANDS.items():
        if values.get(metric) is None:
            continue
        val = float(values[metric])
        if val < low:
            findings.append(f"{metric}={val:.3f} below band [{low:.2f}, {high:.2f}]")
        elif val > high:
            findings.append(f"{metric}={val:.3f} above band [{low:.2f}, {high:.2f}]")
    return findings


def archive_records(records: list[RealismRecord], archive_dir: Path) -> dict[str, str]:
    """Persist realism records into SQLite, JSONL, and DuckDB/Parquet when available."""
    archive_dir.mkdir(parents=True, exist_ok=True)
    outputs: dict[str, str] = {}

    jsonl_path = archive_dir / "realism_history.jsonl"
    with jsonl_path.open("a", encoding="utf-8") as handle:
        for rec in records:
            handle.write(json.dumps(asdict(rec)) + "\n")
    outputs["jsonl"] = str(jsonl_path)

    sqlite_path = archive_dir / "realism_history.sqlite"
    with sqlite3.connect(sqlite_path) as conn:
        conn.execute(
            """
            CREATE TABLE IF NOT EXISTS realism_runs (
                run_id TEXT,
                contract_revision INTEGER,
                timestamp_utc TEXT,
                seeds INTEGER,
                yards_per_play REAL,
                td_per_drive REAL,
                rush_yards_per_carry REAL,
                completion_rate REAL,
                first_downs_per_play REAL
            )
            """
        )
        conn.executemany(
            """
            INSERT INTO realism_runs VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?)
            """,
            [
                (
                    r.run_id,
                    r.contract_revision,
                    r.timestamp_utc,
                    r.seeds,
                    r.yards_per_play,
                    r.td_per_drive,
                    r.rush_yards_per_carry,
                    r.completion_rate,
                    r.first_downs_per_play,
                )
                for r in records
            ],
        )
    outputs["sqlite"] = str(sqlite_path)

    try:
        import duckdb  # type: ignore[import-not-found]

        parquet_path = archive_dir / "realism_history.parquet"
        con = duckdb.connect()
        con.execute("CREATE TABLE t AS SELECT * FROM read_json_auto(?)", [str(jsonl_path)])
        con.execute("COPY t TO ? (FORMAT PARQUET)", [str(parquet_path)])
        con.close()
        outputs["parquet"] = str(parquet_path)
    except Exception:
        pass

    return outputs


def render_html_dashboard(records: list[RealismRecord], out_path: Path) -> Path:
    """Render a self-contained HTML realism trend & drift dashboard."""
    out_path.parent.mkdir(parents=True, exist_ok=True)
    rows: list[str] = []
    for rec in records:
        drift = evaluate_drift(rec)
        status = "PASS" if not drift else f"DRIFT ({len(drift)})"
        status_cls = "ok" if not drift else "warn"
        notes = html.escape("; ".join(drift)) if drift else "All bands nominal"
        rows.append(
            "<tr>"
            f"<td>{html.escape(rec.run_id)}</td>"
            f"<td>r{rec.contract_revision}</td>"
            f"<td>{rec.yards_per_play:.2f}</td>"
            f"<td>{rec.td_per_drive:.2f}</td>"
            f"<td>{rec.rush_yards_per_carry:.2f}</td>"
            f"<td>{rec.completion_rate:.2%}</td>"
            f"<td>{rec.first_downs_per_play:.2f}</td>"
            f"<td class='{status_cls}'>{status}</td>"
            f"<td>{notes}</td>"
            "</tr>"
        )

    doc = f"""<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8" />
<title>PoFootball Realism Analytics Dashboard</title>
<style>
  body {{ font-family: system-ui, sans-serif; background: #0f1419; color: #e6edf3; padding: 24px; }}
  h1 {{ margin-top: 0; color: #f6c945; }}
  table {{ border-collapse: collapse; width: 100%; background: #161d26; }}
  th, td {{ border: 1px solid #2b3644; padding: 8px 10px; text-align: left; font-size: 14px; }}
  th {{ background: #1e2836; }}
  .ok {{ color: #4ade80; font-weight: 700; }}
  .warn {{ color: #fbbf24; font-weight: 700; }}
</style>
</head>
<body>
  <h1>PoFootball Realism Band Dashboard</h1>
  <p>Target bands: yd/play 4.5-6.5 | TD/drive 0.15-0.40 | rush yd/carry 3.0-6.0 | comp 50%-80% | 1st/play 0.15-0.45</p>
  <table>
    <thead>
      <tr>
        <th>Run</th><th>Rev</th><th>Yd/Play</th><th>TD/Drive</th><th>Rush Y/C</th>
        <th>Comp %</th><th>1st/Play</th><th>Status</th><th>Findings</th>
      </tr>
    </thead>
    <tbody>
      {"".join(rows)}
    </tbody>
  </table>
</body>
</html>
"""
    out_path.write_text(doc, encoding="utf-8")
    return out_path


def record_from_dict(payload: dict[str, Any]) -> RealismRecord:
    return RealismRecord(
        run_id=str(payload.get("run_id", "unnamed")),
        contract_revision=int(payload.get("contract_revision", 19)),
        timestamp_utc=str(payload.get("timestamp_utc") or datetime.now(timezone.utc).isoformat()),
        seeds=int(payload.get("seeds", 4)),
        yards_per_play=float(payload["yards_per_play"]),
        td_per_drive=float(payload["td_per_drive"]),
        rush_yards_per_carry=float(payload["rush_yards_per_carry"]),
        completion_rate=float(payload["completion_rate"]),
        first_downs_per_play=float(payload["first_downs_per_play"]),
        **{key: float(payload[key]) for key in OPTIONAL_METRICS if payload.get(key) is not None},
    )


def main() -> int:
    parser = argparse.ArgumentParser(description="Archive PoFootball realism telemetry and generate HTML dashboard.")
    parser.add_argument("--input", type=Path, required=True, help="JSON file containing a record or list of records.")
    parser.add_argument("--archive-dir", type=Path, default=Path("Logs/realism_archive"))
    parser.add_argument("--dashboard", type=Path, default=Path("Logs/realism_dashboard.html"))
    args = parser.parse_args()

    raw = json.loads(args.input.read_text(encoding="utf-8"))
    items = raw if isinstance(raw, list) else [raw]
    records = [record_from_dict(item) for item in items]
    outputs = archive_records(records, args.archive_dir)
    dash = render_html_dashboard(records, args.dashboard)
    print(f"Archived {len(records)} record(s): {outputs}; dashboard -> {dash}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
