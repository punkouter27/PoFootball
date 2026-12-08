"""Train and export a compact local Sentis ONNX Neural Coach policy (#14).

Fits a lightweight 3-layer MLP on PoFootball's 4th-down decision surface
(GO FOR IT / FIELD GOAL / PUNT win probabilities) on CPU using the repository's
pinned PyTorch environment and exports an opset-15 ONNX graph compatible with
Unity Inference Engine (Sentis).
"""

from __future__ import annotations

import argparse
import math
import os
from pathlib import Path

os.environ["CUDA_VISIBLE_DEVICES"] = "-1"


def calibrated_fourth_down_targets(
    yards_to_go: float,
    yards_to_goal: float,
    margin: float,
    time_frac: float,
) -> tuple[float, float, float]:
    """Mirror Systems_CoachAdvisorView.ComputeCalibratedFourthDown exactly."""
    conv_prob = min(0.78, max(0.12, 0.74 - (yards_to_go * 0.048)))
    fg_dist = yards_to_goal + 17.0
    fg_prob = 0.0 if fg_dist > 57.0 else min(0.96, max(0.15, 1.18 - (fg_dist * 0.0135)))

    def expected_points(yard_line_from_own: float, down: int, ytg: float) -> float:
        return -1.6 + (0.068 * yard_line_from_own) - (0.45 * (down - 1)) - (0.04 * (ytg - 10.0))

    ep_convert = expected_points(100.0 - max(1.0, yards_to_goal - yards_to_go), 1, 10.0)
    ep_fail = -expected_points(yards_to_goal, 1, 10.0)

    go_ep = (conv_prob * ep_convert) + ((1.0 - conv_prob) * ep_fail)
    fg_ep = (fg_prob * 3.0) + ((1.0 - fg_prob) * ep_fail) if fg_prob > 0.0 else -9.0

    net_punt = min(41.0, max(15.0, yards_to_goal - 18.0))
    opp_start = min(80.0, max(1.0, 100.0 - (yards_to_goal - net_punt)))
    punt_ep = -expected_points(opp_start, 1, 10.0)

    if margin < 0.0 and time_frac < 0.25:
        go_ep += abs(margin) * 0.15

    denom = max(2.2, 13.9 * math.sqrt(max(0.03, time_frac)))

    def norm_cdf(z: float) -> float:
        return 1.0 / (1.0 + math.exp(-1.702 * z))

    go_wp = norm_cdf((margin + go_ep) / denom)
    fg_wp = norm_cdf((margin + fg_ep) / denom) if fg_prob > 0.0 else 0.0
    punt_wp = norm_cdf((margin + punt_ep) / denom)
    return go_wp, fg_wp, punt_wp


def train_and_export(output_path: Path, epochs: int = 80, samples: int = 4096) -> Path:
    import random

    import torch
    import torch.nn as nn

    torch.manual_seed(42)
    rng = random.Random(42)

    xs: list[list[float]] = []
    ys: list[list[float]] = []

    for _ in range(samples):
        ytg = rng.uniform(1.0, 18.0)
        ytgoal = rng.uniform(1.0, 95.0)
        margin = rng.uniform(-21.0, 21.0)
        time_frac = rng.uniform(0.02, 1.0)
        in_fg = 1.0 if ytgoal <= 40.0 else 0.0
        goal_to_go = 1.0 if ytgoal <= ytg else 0.0

        go_wp, fg_wp, punt_wp = calibrated_fourth_down_targets(ytg, ytgoal, margin, time_frac)
        xs.append([ytg / 20.0, ytgoal / 100.0, margin / 21.0, time_frac, in_fg, goal_to_go])
        ys.append([go_wp, fg_wp, punt_wp])

    x_tensor = torch.tensor(xs, dtype=torch.float32)
    y_tensor = torch.tensor(ys, dtype=torch.float32)

    model = nn.Sequential(
        nn.Linear(6, 32),
        nn.ReLU(),
        nn.Linear(32, 32),
        nn.ReLU(),
        nn.Linear(32, 3),
        nn.Sigmoid(),
    )

    optimizer = torch.optim.Adam(model.parameters(), lr=3e-3)
    loss_fn = nn.MSELoss()

    for _ in range(epochs):
        optimizer.zero_grad()
        pred = model(x_tensor)
        loss = loss_fn(pred, y_tensor)
        loss.backward()
        optimizer.step()

    output_path.parent.mkdir(parents=True, exist_ok=True)
    dummy = torch.zeros((1, 6), dtype=torch.float32)
    model.eval()
    torch.onnx.export(
        model,
        dummy,
        str(output_path),
        input_names=["situation"],
        output_names=["win_probabilities"],
        opset_version=15,
    )
    return output_path


def main() -> int:
    parser = argparse.ArgumentParser(description="Train and export local Sentis CoachPolicy.onnx on CPU.")
    parser.add_argument(
        "--output",
        type=Path,
        default=Path("Assets/_Project/Data/Resources/CoachPolicy.onnx"),
    )
    parser.add_argument("--epochs", type=int, default=80)
    args = parser.parse_args()

    out = train_and_export(args.output, epochs=args.epochs)
    print(f"Exported Sentis Coach ONNX model to {out}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
