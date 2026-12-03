"""A guest creature on this app's field: the Unitree R1 driven by an UNCHANGED portable UNITE brain.

    Tools/.venv/Scripts/python.exe Tools/r1_guest.py --policy <policy.onnx> [--seconds 30] [--replay trace.npz]
        [--json out.json]

PoFootball itself is a 2D Unity ML-Agents game with no MuJoCo world (AGENTS.md "Repo-specific exception",
rl_optimization_log.md section 0). This module is the minimal MuJoCo host for a guest body, and nothing else in
the repo depends on it.

What is this app's, and what is the brain's:

* **This app's:** the field. Its dimensions (120 x 53.3 yd incl. end zones) are read at run time from
  ``Systems_FieldModel.cs`` and the goalposts (crossbar height, upright spacing) from ``Systems_SimConstants.cs``,
  so the MJCF host is built from the game's own numbers, never a second copy of them. Also this app's: the
  role-interface builder below (``RoleObs`` / ``RoleActionMap`` / ``for_policy``) and the MuJoCo loop.
* **The brain's:** the ``.onnx`` + sidecar, read in place (never copied, never re-exported), and the R1 creature
  + contract read from ``../PoPunkouterSoftware/docs/unite`` (R26/R27: read, never vendored). Every interface
  number (slots, scales, roles, mask, defaults, gains, action scales, soft limits, timing, solver option) comes
  from ``contract.json``.

The host has no ``<option>`` of its own: the contract's physics option is applied and asserted after compile
(R15). It names no body the R1 lacks, so there are no contact pairs to strip.

Runs in ``Tools/.venv`` (Python 3.12, mujoco 4.1.0 as the contract pins, R17). The repo's ``.venv`` is Python
3.10 for mlagents 1.1.0 / torch 2.5.1 and cannot install mujoco 4.1.0 (it requires Python >= 3.11).

Scenario: stand ``--seconds`` at command 0 with a base push every 5 s. Fall = pelvis below 0.55 x home or
|g_z| < 0.3 (R36).
"""

from __future__ import annotations

import argparse
import ast
import hashlib
import json
import math
import operator
import pathlib
import re
import subprocess
import sys
import tempfile
from collections.abc import Sequence
from dataclasses import dataclass

import numpy as np

ROOT = pathlib.Path(__file__).resolve().parents[1]
UNITE = ROOT.parent / "PoPunkouterSoftware" / "docs" / "unite"
CREATURE = "unitree_r1_a5"
CREATURE_DIR = UNITE / "creatures" / CREATURE
CONTRACT_PATH = CREATURE_DIR / "contract.json"
GOLDEN_PATH = CREATURE_DIR / "golden_role_obs.npz"
VERIFY = UNITE / "tools" / "verify_policy.py"
FIELD_MODEL_CS = ROOT / "Assets" / "_Project" / "Core" / "Systems" / "Model" / "Systems_FieldModel.cs"
SIM_CONSTANTS_CS = ROOT / "Assets" / "_Project" / "Core" / "Systems" / "Model" / "Systems_SimConstants.cs"

ROLE_SLOTS = (
    "joint_pos_rel",
    "joint_vel",
    "prev_action",
    "base_ang_vel",
    "projected_gravity",
    "velocity_commands",
    "gait_phase",
    "role_mask",
    "morphology_desc",
)
# UNITE v3 before the morphology_desc change named the last slot morphology_onehot (same 8 floats, one-hot values)
LEGACY_ROLE_SLOTS = ROLE_SLOTS[:-1] + ("morphology_onehot",)
CONTRACT_MAJOR = 3  # UNITE contract major this runtime implements (R46)
MUJOCO_PIN = "4.1.0"  # the MuJoCo the v3 contract pins (R17)
DEFAULT_GAIT_PERIOD_S = 0.8  # used only when the sidecar does not carry gait_period_s
MOVING_COMMAND_THRESHOLD = 0.1  # slot rule: "both 0 while |command| < 0.1"
PUSHES = ((0.0, 0.5), (0.5, 0.0), (0.0, -0.5), (-0.5, 0.0))
PUSH_EVERY_S = 5.0
SPAWN_XY = (0.0, 0.0)  # midfield: ~55 m from either goalpost, nothing else in the world
UPRIGHT_ABOVE_CROSSBAR_M = 10.668  # 35 ft; the 2D game has no upright height, only the crossbar
FLOOR_FRICTION = (1.0, 0.005, 0.0001)  # no 3D turf value exists in this app: MuJoCo's default, condim 3 (R37)
INTEGRATORS = {0: "Euler", 1: "RK4", 2: "implicit", 3: "implicitfast"}
CONES = {0: "pyramidal", 1: "elliptic"}
SOLVERS = {0: "PGS", 1: "CG", 2: "Newton"}
JACOBIANS = {0: "dense", 1: "sparse", 2: "auto"}


class ContractMismatch(RuntimeError):
    """The policy does not match the contract it would drive (R14): refuse, never degrade."""


# ---------------------------------------------------------------- contract


def load_contract() -> dict:
    if not CONTRACT_PATH.is_file():
        raise SystemExit(f"no UNITE contract for {CREATURE} at {CONTRACT_PATH}; stop and report (R28)")
    contract = json.loads(CONTRACT_PATH.read_text(encoding="utf-8"))
    major = int(contract.get("contract_version", 1))
    if major != CONTRACT_MAJOR:
        raise SystemExit(
            f"contract is UNITE v{major}, this runtime implements v{CONTRACT_MAJOR}; stop and report (R46)"
        )
    if contract["physics"]["mujoco"] != MUJOCO_PIN:
        raise SystemExit(f"contract pins mujoco {contract['physics']['mujoco']}, this runtime {MUJOCO_PIN} (R17)")
    return contract


def check_mujoco(version: str, contract: dict) -> None:
    """R17: one MuJoCo per contract; a different one is a different contract."""
    if version != contract["physics"]["mujoco"]:
        raise SystemExit(f"mujoco {version} is installed but the contract pins {contract['physics']['mujoco']} (R17)")


def quat_to_mat(q: Sequence[float]) -> np.ndarray:
    """(w, x, y, z) -> 3x3 rotation matrix, MuJoCo convention."""
    w, x, y, z = (float(v) for v in q)
    n = w * w + x * x + y * y + z * z
    if n < 1e-12:
        return np.eye(3)
    s = 2.0 / n
    return np.array(
        [
            [1 - s * (y * y + z * z), s * (x * y - z * w), s * (x * z + y * w)],
            [s * (x * y + z * w), 1 - s * (x * x + z * z), s * (y * z - x * w)],
            [s * (x * z - y * w), s * (y * z + x * w), 1 - s * (x * x + y * y)],
        ]
    )


def projected_gravity(quat: Sequence[float]) -> np.ndarray:
    """World gravity (0, 0, -1) in the body frame: R^T g."""
    return quat_to_mat(quat).T @ np.array([0.0, 0.0, -1.0])


@dataclass
class RoleState:
    """The four sensor inputs the universal observation needs, in the caller's joint order."""

    q: np.ndarray
    dq: np.ndarray
    imu_quat: np.ndarray  # (w, x, y, z), root body in world
    gyro: np.ndarray  # body-frame angular velocity (free-joint qvel[3:6])

    @classmethod
    def from_mjdata(cls, d, qadr: np.ndarray, vadr: np.ndarray, root_q: int, root_v: int) -> RoleState:
        return cls(
            q=np.asarray(d.qpos[qadr], dtype=np.float64).copy(),
            dq=np.asarray(d.qvel[vadr], dtype=np.float64).copy(),
            imu_quat=np.asarray(d.qpos[root_q + 3 : root_q + 7], dtype=np.float64).copy(),
            gyro=np.asarray(d.qvel[root_v + 3 : root_v + 6], dtype=np.float64).copy(),
        )


class RoleObs:
    """131 floats, role ordered, zero where this body has no joint for a role (R6/R8)."""

    def __init__(self, contract: dict, joint_names: Sequence[str]):
        self.roles: list[str] = list(contract["roles"]["canonical_order"])
        self.n_roles = len(self.roles)
        self.mask = np.asarray(contract["roles"]["mask"], dtype=np.float64)
        self.slots = {
            s["name"]: (int(s["start"]), int(s["size"]), float(s["scale"])) for s in contract["observation"]["slots"]
        }
        self.n_obs = int(contract["observation"]["n_obs"])
        self.onehot_size = int(contract["roles"]["morphology_onehot_size"])
        self.morphology_id = int(contract["roles"]["morphology_id"])
        # UNITE role_obs.py: the 8 continuous physical descriptors from the contract, else the legacy one-hot
        if "morphology_desc" in contract["roles"]:
            self.morphology_desc = np.asarray(contract["roles"]["morphology_desc"], dtype=np.float64)
        else:
            self.morphology_desc = np.zeros(self.onehot_size)
            if 0 <= self.morphology_id < self.onehot_size:
                self.morphology_desc[self.morphology_id] = 1.0
        if tuple(self.slots) not in (ROLE_SLOTS, LEGACY_ROLE_SLOTS):
            raise ContractMismatch(f"contract slots {list(self.slots)} are not the role interface {ROLE_SLOTS}")
        self.morph_slot = list(self.slots)[-1]
        if sum(size for _, size, _ in self.slots.values()) != self.n_obs:
            raise ContractMismatch("contract slot sizes do not add up to n_obs")
        index = {n: i for i, n in enumerate(joint_names)}
        self.joint_of_role: dict[int, int] = {}
        self.default_of_role = np.zeros(self.n_roles, dtype=np.float64)
        for j in contract["morphology"]["joints"]:
            role = j.get("role")
            if role in self.roles and j["name"] in index:
                r = self.roles.index(role)
                self.joint_of_role[r] = index[j["name"]]
                self.default_of_role[r] = float(j.get("default") or 0.0)

    def build(
        self,
        state: RoleState,
        prev_action: Sequence[float],
        command: Sequence[float] = (0.0, 0.0, 0.0),
        t: float = 0.0,
        gait_period_s: float = DEFAULT_GAIT_PERIOD_S,
    ) -> np.ndarray:
        pos = np.zeros(self.n_roles)
        vel = np.zeros(self.n_roles)
        act = np.zeros(self.n_roles)
        prev = np.asarray(prev_action, dtype=np.float64).reshape(-1)
        for r, j in self.joint_of_role.items():
            if self.mask[r] == 0:
                continue
            pos[r] = float(state.q[j]) - self.default_of_role[r]
            vel[r] = float(state.dq[j])
            act[r] = float(prev[r])  # RAW policy output, never clipped
        cmd = np.zeros(3)
        c = np.asarray(command, dtype=np.float64).reshape(-1)
        cmd[: min(3, c.shape[0])] = c[:3]
        if float(np.linalg.norm(cmd)) >= MOVING_COMMAND_THRESHOLD:
            p = (t / float(gait_period_s)) % 1.0
            gait = np.array([math.sin(2.0 * math.pi * p), math.cos(2.0 * math.pi * p)])
        else:
            gait = np.zeros(2)
        morph = self.morphology_desc
        blocks = {
            "joint_pos_rel": pos,
            "joint_vel": vel,
            "prev_action": act,
            "base_ang_vel": np.asarray(state.gyro, dtype=np.float64).reshape(3),
            "projected_gravity": projected_gravity(state.imu_quat),
            "velocity_commands": cmd,
            "gait_phase": gait,
            "role_mask": self.mask,
            self.morph_slot: morph,
        }
        obs = np.zeros(self.n_obs, dtype=np.float32)
        for name, values in blocks.items():
            start, size, scale = self.slots[name]
            if len(values) != size:
                raise ContractMismatch(f"slot {name}: built {len(values)} values, contract says {size}")
            obs[start : start + size] = np.asarray(values, dtype=np.float64) * scale
        return obs


class RoleActionMap:
    """28 role actions -> joint targets: clip(default + a*scale, soft_lo, soft_hi); masked roles PD-held (R7)."""

    def __init__(self, contract: dict, joint_names: Sequence[str]):
        self.roles: list[str] = list(contract["roles"]["canonical_order"])
        self.mask = np.asarray(contract["roles"]["mask"], dtype=np.float64)
        factor = float(contract["action"]["soft_limit_factor"])
        n = len(joint_names)
        index = {name: i for i, name in enumerate(joint_names)}
        self.q_default, self.scale = np.zeros(n), np.zeros(n)
        self.lo, self.hi = np.zeros(n), np.zeros(n)
        self.joint_of_role: dict[int, int] = {}
        for j in contract["morphology"]["joints"]:
            i = index.get(j["name"])
            if i is None:
                continue
            self.q_default[i] = float(j.get("default") or 0.0)
            self.scale[i] = float(j.get("action_scale") or 0.0)
            lo, hi = (float(x) for x in j["range"])
            pad = (1.0 - factor) * 0.5 * (hi - lo)
            self.lo[i], self.hi[i] = lo + pad, hi - pad
            if j.get("role") in self.roles:
                self.joint_of_role[self.roles.index(j["role"])] = i

    def targets(self, action: Sequence[float]) -> np.ndarray:
        a = np.asarray(action, dtype=np.float64).reshape(-1)
        if a.shape[0] != len(self.roles):
            raise ContractMismatch(f"action has {a.shape[0]} values, the role interface wants {len(self.roles)}")
        q = self.q_default.copy()  # unmapped joints and masked roles stay at default
        for r, j in self.joint_of_role.items():
            if self.mask[r] == 0:
                continue
            q[j] = min(max(self.q_default[j] + a[r] * self.scale[j], self.lo[j]), self.hi[j])  # no clip on a
        return q


class RoleInterface:
    def __init__(self, contract: dict, joint_names: Sequence[str]):
        self.obs = RoleObs(contract, joint_names)
        self.action = RoleActionMap(contract, joint_names)
        self.n_obs = self.obs.n_obs
        self.n_action = int(contract["action"]["n_action"])
        if self.n_action != self.obs.n_roles:
            raise ContractMismatch(f"contract roles ({self.obs.n_roles}) != action.n_action ({self.n_action})")
        self.gait_period_s = DEFAULT_GAIT_PERIOD_S
        self.foreign = False
        self.trained_for: str | None = None

    def build(self, state: RoleState, prev_action, command=(0.0, 0.0, 0.0), t: float = 0.0) -> np.ndarray:
        return self.obs.build(state, prev_action, command, t, self.gait_period_s)

    def targets(self, action) -> np.ndarray:
        return self.action.targets(action)


def sha256_file(path: pathlib.Path) -> str:
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def sidecar_problems(policy: pathlib.Path, contract: dict, *, foreign: bool = False) -> list[str]:
    """What this runtime checks before trusting a brain (R10/R13/R14). Empty list = loadable."""
    sidecar = policy.with_suffix(".json")
    if not sidecar.is_file():
        return [f"{policy.name} has no sidecar ({sidecar.name}); R10 requires one"]
    sc = json.loads(sidecar.read_text(encoding="utf-8"))
    problems = [f"sidecar is missing {k}" for k in HASH_KEYS + ("policy_sha256",) if not sc.get(k)]
    # R46: compatible only within one major; a sidecar without contract_version predates R46 and is v1.
    major, want_major = int(sc.get("contract_version", 1)), int(contract["contract_version"])
    if major != want_major:
        problems.append(f"brain is UNITE v{major} but the contract is v{want_major} (R46)")
    if sc.get("mujoco") != contract["physics"]["mujoco"]:
        problems.append(
            f"brain was trained on mujoco {sc.get('mujoco')}, the contract pins {contract['physics']['mujoco']} (R17)"
        )
    for key in ("interface_sha256",) if foreign else HASH_KEYS:
        want, got = contract["hashes"][key], sc.get(key)
        if got and got != want:
            problems.append(f"sidecar {key} = {got[:16]}... but contract has {want[:16]}...")
    if sc.get("policy_sha256") and sc["policy_sha256"] != sha256_file(policy):
        problems.append("policy_sha256 does not match the onnx; the file changed after the sidecar was written")
    if int(sc.get("n_obs", -1)) != int(contract["observation"]["n_obs"]):
        problems.append(f"sidecar n_obs {sc.get('n_obs')} != contract {contract['observation']['n_obs']}")
    if int(sc.get("n_action", -1)) != int(contract["action"]["n_action"]):
        problems.append(f"sidecar n_action {sc.get('n_action')} != contract {contract['action']['n_action']}")
    return problems


HASH_KEYS = ("interface_sha256", "morphology_sha256", "physics_sha256")


def for_policy(nn, joint_names: Sequence[str], contract: dict) -> RoleInterface:
    """The interface for a conforming ONNX, or ContractMismatch: this path does not degrade (R14).

    A brain whose sidecar names another creature is accepted when the interface hash matches (R13) and is
    marked ``foreign``: loadable here, correct only on the body it was trained for.
    """
    want = (int(contract["observation"]["n_obs"]), int(contract["action"]["n_action"]))
    if (int(nn.num_obs), int(nn.num_actions)) != want:
        raise ContractMismatch(f"policy io {nn.num_obs}->{nn.num_actions} is not the role interface {want}")
    sc_path = pathlib.Path(nn.path).with_suffix(".json")
    sc = json.loads(sc_path.read_text(encoding="utf-8")) if sc_path.is_file() else {}
    foreign = bool(sc.get("creature")) and sc.get("creature") != contract["creature"]
    problems = sidecar_problems(pathlib.Path(nn.path), contract, foreign=foreign)
    if problems:
        raise ContractMismatch("; ".join(problems))
    iface = RoleInterface(contract, joint_names)
    iface.foreign = foreign
    iface.trained_for = sc.get("creature")
    if sc.get("gait_period_s"):
        iface.gait_period_s = float(sc["gait_period_s"])
    return iface


# ---------------------------------------------------------------- this app's field, as an MJCF host

_OPS = {ast.Add: operator.add, ast.Sub: operator.sub, ast.Mult: operator.mul, ast.Div: operator.truediv}


def cs_float_consts(path: pathlib.Path) -> dict[str, float]:
    """``public const float NAME = <arithmetic>;`` from a C# file, evaluated in file order (no eval)."""
    out: dict[str, float] = {}

    def ev(node):
        if isinstance(node, ast.Expression):
            return ev(node.body)
        if isinstance(node, ast.Constant) and isinstance(node.value, (int, float)):
            return float(node.value)
        if isinstance(node, ast.Name):
            return out[node.id]
        if isinstance(node, ast.UnaryOp) and isinstance(node.op, ast.USub):
            return -ev(node.operand)
        if isinstance(node, ast.BinOp) and type(node.op) in _OPS:
            return _OPS[type(node.op)](ev(node.left), ev(node.right))
        raise ValueError(ast.dump(node))

    for name, expr in re.findall(r"public const float (\w+)\s*=\s*([^;]+);", path.read_text(encoding="utf-8")):
        try:
            out[name] = ev(ast.parse(re.sub(r"(\d)f\b", r"\1", expr), mode="eval"))
        except (KeyError, ValueError, SyntaxError):
            continue
    return out


def field_dims() -> dict[str, float]:
    fm, sc = cs_float_consts(FIELD_MODEL_CS), cs_float_consts(SIM_CONSTANTS_CS)
    return {
        "total_length_m": fm["TOTAL_LENGTH"],
        "field_width_m": fm["FIELD_WIDTH"],
        "back_line_y_m": fm["ATTACKING_BACK_LINE_Y"],
        "goal_line_y_m": fm["ATTACKING_GOAL_LINE_Y"],
        "crossbar_height_m": sc["CROSSBAR_HEIGHT"],
        "goalpost_half_width_m": sc["GOALPOST_HALF_WIDTH"],
    }


def field_xml(dims: dict[str, float]) -> str:
    """The game's field (top-down 2D: x across, y downfield) as a MuJoCo world, without an <option>."""
    hw, hl = dims["field_width_m"] / 2, dims["total_length_m"] / 2
    gy, top = dims["goal_line_y_m"], dims["crossbar_height_m"] + UPRIGHT_ABOVE_CROSSBAR_M
    posts = []
    for side in (1, -1):
        y = side * dims["back_line_y_m"]
        bar, half = dims["crossbar_height_m"], dims["goalpost_half_width_m"]
        posts.append(
            f'    <geom name="crossbar_{side:+d}" type="capsule" fromto="{-half:g} {y:g} {bar:g} {half:g} {y:g} {bar:g}"'
            f' size="0.06" material="post"/>\n'
            f'    <geom name="upright_l_{side:+d}" type="capsule" fromto="{-half:g} {y:g} {bar:g} {-half:g} {y:g} {top:g}"'
            f' size="0.05" material="post"/>\n'
            f'    <geom name="upright_r_{side:+d}" type="capsule" fromto="{half:g} {y:g} {bar:g} {half:g} {y:g} {top:g}"'
            f' size="0.05" material="post"/>\n'
            f'    <geom name="gooseneck_{side:+d}" type="capsule" fromto="0 {y:g} 0 0 {y:g} {bar:g}" size="0.09"'
            f' material="post"/>\n'
            f'    <geom name="goal_line_{side:+d}" type="box" pos="0 {side * gy:g} 0.001" size="{hw:g} 0.05 0.001"'
            f' rgba="1 1 1 1" contype="0" conaffinity="0"/>\n'
        )
    fr = " ".join(f"{v:g}" for v in FLOOR_FRICTION)
    return f"""<mujoco model="pofootball_field">
  <asset>
    <texture type="2d" name="turf" builtin="checker" rgb1="0.16 0.45 0.18" rgb2="0.14 0.42 0.16" width="64" height="64"/>
    <material name="turf" texture="turf" texrepeat="{hw / 4.572:g} {hl / 4.572:g}"/>
    <material name="post" rgba="0.95 0.85 0.1 1"/>
  </asset>
  <worldbody>
    <light name="sun" pos="0 0 30" dir="0 0 -1" directional="true"/>
    <geom name="floor" type="plane" size="{hw:g} {hl:g} 0.1" material="turf" friction="{fr}" condim="3"/>
{"".join(posts)}  </worldbody>
</mujoco>
"""


def host_xml(contract: dict, field: pathlib.Path) -> str:
    """R3 mount: compiler + field + creature include, then the contract's option (R15) and a home keyframe."""
    o = contract["physics"]["option"]
    morph = contract["morphology"]
    joints = {j["name"]: j for j in morph["joints"]}
    root_z = float(morph["bodies"][morph["root_body"]]["pos"][2])
    free = {"[0]": SPAWN_XY[0], "[1]": SPAWN_XY[1], "[2]": root_z, "[3]": 1.0, "[4]": 0.0, "[5]": 0.0, "[6]": 0.0}
    key = [
        free[n[-3:]] if n[-3:] in free and n[:-3] not in joints else float(joints[n].get("default") or 0.0)
        for n in morph["qpos_names"]
    ]
    return f"""<mujoco model="pofootball_field_with_{CREATURE}">
  <compiler angle="radian" autolimits="true"/>
  <include file="{field.as_posix()}"/>
  <include file="{(CREATURE_DIR / "creature.xml").as_posix()}"/>
  <option timestep="{o["timestep"]:g}" integrator="{INTEGRATORS[int(o["integrator"])]}"
    cone="{CONES[int(o["cone"])]}" solver="{SOLVERS[int(o["solver"])]}" jacobian="{JACOBIANS[int(o["jacobian"])]}"
    iterations="{int(o["iterations"])}" ls_iterations="{int(o["ls_iterations"])}" impratio="{o["impratio"]:g}"
    tolerance="{o["tolerance"]:g}" gravity="{" ".join(f"{g:g}" for g in o["gravity"])}"/>
  <keyframe><key name="home" qpos="{" ".join(f"{v:.9g}" for v in key)}"/></keyframe>
</mujoco>
"""


def assert_physics(m, contract: dict) -> dict:
    """R15/R19: the contract's solver settings survived the include, and timestep x decimation == control_dt."""
    o, ph = contract["physics"]["option"], contract["physics"]
    got = {
        "timestep": m.opt.timestep,
        "integrator": int(m.opt.integrator),
        "cone": int(m.opt.cone),
        "solver": int(m.opt.solver),
        "jacobian": int(m.opt.jacobian),
        "iterations": int(m.opt.iterations),
        "ls_iterations": int(m.opt.ls_iterations),
        "impratio": m.opt.impratio,
        "tolerance": m.opt.tolerance,
        "gravity": [float(g) for g in m.opt.gravity],
    }
    for k, v in got.items():
        want = o[k]
        bad = list(v) != list(want) if isinstance(v, list) else abs(float(v) - float(want)) > 1e-12
        if bad:
            raise SystemExit(f"R15: model {k} = {v}, contract says {want}")
    if abs(float(ph["timestep"]) * int(ph["decimation"]) - float(ph["control_dt"])) > 1e-12:
        raise SystemExit("R19: timestep x decimation != control_dt in the contract")
    return got


def build_model(contract: dict):
    import mujoco

    dims = field_dims()
    with tempfile.TemporaryDirectory() as td:
        field = pathlib.Path(td) / "pofootball_field.xml"
        field.write_text(field_xml(dims), encoding="utf-8")
        host = pathlib.Path(td) / "host.xml"
        host.write_text(host_xml(contract, field), encoding="utf-8")
        m = mujoco.MjModel.from_xml_path(str(host))
    if m.nq != len(contract["morphology"]["qpos_names"]):
        raise SystemExit(f"host nq {m.nq} != contract qpos_names {len(contract['morphology']['qpos_names'])}")
    return m, dims


# ---------------------------------------------------------------- the brain and the loop


class Onnx:
    def __init__(self, path: pathlib.Path):
        import onnxruntime as ort

        self.path = path
        self.session = ort.InferenceSession(str(path), providers=["CPUExecutionProvider"])
        self.input_name = self.session.get_inputs()[0].name
        self.num_obs = int(self.session.get_inputs()[0].shape[-1])
        self.num_actions = int(self.session.get_outputs()[0].shape[-1])

    def act(self, obs) -> np.ndarray:
        out = self.session.run(None, {self.input_name: np.asarray(obs, np.float32).reshape(1, -1)})[0]
        return np.asarray(out, np.float32).reshape(-1)


def contact_block(m, d, floor_id: int) -> dict | None:
    """R18: the floor contact actually used (after geom priority / condim / friction mixing)."""
    for i in range(d.ncon):
        c = d.contact[i]
        if floor_id in (int(c.geom1), int(c.geom2)):
            return {
                "friction": [round(float(x), 6) for x in c.friction],
                "condim": int(c.dim),
                "solref": [float(x) for x in c.solref],
                "solimp": [float(x) for x in c.solimp],
                "cone": CONES[int(m.opt.cone)],
            }
    return None


def run(policy: pathlib.Path, seconds: float, contract: dict) -> dict:
    import mujoco

    m, dims = build_model(contract)
    physics = assert_physics(m, contract)
    d = mujoco.MjData(m)
    mujoco.mj_resetDataKeyframe(m, d, 0)
    mujoco.mj_forward(m, d)
    names = [j["name"] for j in contract["morphology"]["joints"]]
    nn = Onnx(policy)
    iface = for_policy(nn, names, contract)  # R14: refuses on any sidecar mismatch
    jid = [mujoco.mj_name2id(m, mujoco.mjtObj.mjOBJ_JOINT, n) for n in names]
    qadr, vadr = np.array([m.jnt_qposadr[j] for j in jid]), np.array([m.jnt_dofadr[j] for j in jid])
    fj = mujoco.mj_name2id(m, mujoco.mjtObj.mjOBJ_JOINT, "floating_base_joint")
    rq, rv = int(m.jnt_qposadr[fj]), int(m.jnt_dofadr[fj])
    act_ids = np.array(
        [mujoco.mj_name2id(m, mujoco.mjtObj.mjOBJ_ACTUATOR, j["actuator"]) for j in contract["morphology"]["joints"]]
    )
    floor_id = mujoco.mj_name2id(m, mujoco.mjtObj.mjOBJ_GEOM, "floor")
    dec, dt = int(contract["physics"]["decimation"]), float(contract["physics"]["control_dt"])
    home_z = float(d.qpos[rq + 2])
    xy0 = d.qpos[rq : rq + 2].copy()
    prev = np.zeros(iface.n_action, np.float32)
    cmd = (0.0, 0.0, 0.0)
    falls, fallen, worst_tilt, contact = 0, False, 0.0, None
    steps, every = int(round(seconds / dt)), int(round(PUSH_EVERY_S / dt))
    for k in range(steps):
        if k > 0 and k % every == 0:
            dv = PUSHES[(k // every - 1) % len(PUSHES)]
            d.qvel[rv] += dv[0]
            d.qvel[rv + 1] += dv[1]
        state = RoleState.from_mjdata(d, qadr, vadr, rq, rv)
        a = nn.act(iface.build(state, prev, cmd, k * dt))
        d.ctrl[act_ids] = iface.targets(a)
        for _ in range(dec):
            mujoco.mj_step(m, d)
        prev = a  # raw policy output
        contact = contact or contact_block(m, d, floor_id)
        g = projected_gravity(d.qpos[rq + 3 : rq + 7])
        worst_tilt = max(worst_tilt, float(np.degrees(np.arccos(np.clip(-g[2], -1, 1)))))
        down = d.qpos[rq + 2] < 0.55 * home_z or abs(g[2]) < 0.3
        if down and not fallen:
            falls += 1
        fallen = bool(down)
    return {
        "scene": "Tools/r1_guest.py field_xml(): PoFootball field from Systems_FieldModel.cs + Systems_SimConstants.cs"
        " (turf plane + both goalposts), no host <option>, + UNITE unitree_r1_a5 creature.xml by path",
        "field": {k: round(v, 4) for k, v in dims.items()},
        "spawn_xy": list(SPAWN_XY),
        "physics_asserted": physics,
        "floor_geom": {
            "friction": [float(x) for x in m.geom_friction[floor_id]],
            "condim": int(m.geom_condim[floor_id]),
            "priority": int(m.geom_priority[floor_id]),
        },
        "floor_contact_used": contact,
        "trained_for": iface.trained_for,
        "foreign": iface.foreign,
        "seconds": seconds,
        "pushes_mps": [list(p) for p in PUSHES],
        "falls": falls,
        "standing_at_end": not fallen,
        "height_start_end": [round(home_z, 3), round(float(d.qpos[rq + 2]), 3)],
        "worst_tilt_deg": round(worst_tilt, 2),
        "drift_m": round(float(np.linalg.norm(d.qpos[rq : rq + 2] - xy0)), 3),
    }


def replay(policy: pathlib.Path, trace: pathlib.Path, contract: dict) -> dict:
    """Same sensor stream -> same 131 floats -> same 28 actions, in this app's code.

    The observation half needs no brain: it checks this builder against another app's recorded observations
    and always runs. The action half runs the policy, so it goes through ``for_policy`` and an R14 refusal
    skips it (recorded, never bypassed).
    """
    z = np.load(trace)
    names = [str(n) for n in z["joint_names"]]
    builder = RoleInterface(contract, names)
    nn = Onnx(policy)
    try:
        iface = for_policy(nn, names, contract)
        builder.gait_period_s = iface.gait_period_s
        refusal = None
    except ContractMismatch as exc:
        iface, refusal = None, str(exc)
    obs_err, act_err = 0.0, None if iface is None else 0.0
    for i in range(z["obs"].shape[0]):
        s = RoleState(q=z["q"][i], dq=z["dq"][i], imu_quat=z["quat"][i], gyro=z["gyro"][i])
        obs = builder.build(s, z["prev"][i], (0.0, 0.0, 0.0), float(z["t"][i]))
        obs_err = max(obs_err, float(np.abs(obs - z["obs"][i]).max()))
        if iface is not None:
            act_err = max(act_err, float(np.abs(nn.act(obs) - z["act"][i]).max()))
    return {
        "trace": str(trace),
        "replayed_steps": int(z["obs"].shape[0]),
        "max_obs_diff": obs_err,
        "obs_identical_to_1e-5": bool(obs_err <= 1e-5),
        "max_action_diff": act_err,
        "action_replay": "skipped: R14 refused the policy" if refusal else "ran",
        "identical_to_1e-5": bool(obs_err <= 1e-5 and act_err is not None and act_err <= 1e-5),
    }


def golden_check(contract: dict) -> dict:
    """Reproduce the creature's golden_role_obs.npz with this module's builder (R12), no brain needed."""
    z = np.load(GOLDEN_PATH)
    if str(z["interface_sha256_16"][0]) != contract["hashes"]["interface_sha256_16"]:
        raise ContractMismatch("golden was written against a different interface")
    names = [j["name"] for j in contract["morphology"]["joints"]]
    iface = RoleInterface(contract, names)
    worst = 0.0
    for i in range(z["obs"].shape[0]):
        jp, jv = json.loads(str(z["joint_pos_json"][i])), json.loads(str(z["joint_vel_json"][i]))
        s = RoleState(
            q=np.array([jp.get(n, 0.0) for n in names]),
            dq=np.array([jv.get(n, 0.0) for n in names]),
            imu_quat=z["pelvis_quat"][i],
            gyro=z["pelvis_angvel"][i],
        )
        t = float(z["gait_phase"][i]) * iface.gait_period_s
        worst = max(worst, float(np.abs(iface.build(s, z["prev_action"][i], z["command"][i], t) - z["obs"][i]).max()))
    return {"samples": int(z["obs"].shape[0]), "max_diff": worst, "within_1e-5": worst <= 1e-5}


def verify_portable(policy: pathlib.Path) -> dict:
    cmd = [sys.executable, str(VERIFY), str(policy), "--creature", CREATURE, "--verify-sidecar", "--require-portable"]
    r = subprocess.run(cmd, capture_output=True, text=True, encoding="utf-8", errors="replace")
    return {"exit": r.returncode, "output": (r.stdout + r.stderr).strip().splitlines()[-6:]}


def main() -> int:
    ap = argparse.ArgumentParser(description="Drive the UNITE R1 on PoFootball's field with an unchanged brain")
    ap.add_argument("--policy", required=True, type=pathlib.Path)
    ap.add_argument("--seconds", type=float, default=30.0)
    ap.add_argument("--replay", type=pathlib.Path, help="trace.npz recorded by another app")
    ap.add_argument("--json", type=pathlib.Path)
    a = ap.parse_args()
    import mujoco

    contract = load_contract()
    check_mujoco(mujoco.__version__, contract)
    policy = a.policy.resolve()
    sc_path = policy.with_suffix(".json")
    sc = json.loads(sc_path.read_text(encoding="utf-8")) if sc_path.is_file() else {}
    res: dict = {
        "app": "PoFootball",
        "runtime": "Tools/r1_guest.py (RoleObs, RoleActionMap, for_policy) + mujoco + onnxruntime CPU",
        "python": sys.version.split()[0],
        "mujoco": mujoco.__version__,
        "contract_mujoco": contract["physics"]["mujoco"],
        "contract_version": int(contract["contract_version"]),
        "sidecar_contract_version": int(sc.get("contract_version", 1)) if sc else None,
        "sidecar_mujoco": sc.get("mujoco"),
        "contract": str(CONTRACT_PATH),
        "policy": str(policy),
        "policy_sha256": sha256_file(policy),
        "hashes": {k: {"sidecar": sc.get(k), "contract": contract["hashes"][k]} for k in HASH_KEYS},
        "golden_role_obs": golden_check(contract),
    }
    ok = res["golden_role_obs"]["within_1e-5"]
    try:
        res.update(run(policy, a.seconds, contract))
        res["refused"] = False
        ok = ok and res["falls"] == 0
    except ContractMismatch as exc:
        print(f"REFUSED (R14), policy incompatible: {exc}")
        for k, v in res["hashes"].items():
            print(f"  {k}: sidecar {str(v['sidecar'])[:16]}  contract {v['contract'][:16]}")
        res["refused"] = True
        res["refusal"] = str(exc)
        m, dims = build_model(contract)  # the host still compiles and holds the contract physics (R15)
        res["scene_compiled"] = {
            "field": {k: round(v, 4) for k, v in dims.items()},
            "nq": int(m.nq),
            "physics_asserted": assert_physics(m, contract),
        }
        ok = False
    if a.replay:
        res["replay"] = replay(policy, a.replay.resolve(), contract)
        ok = ok and res["replay"]["identical_to_1e-5"]
    res["verify_portable"] = verify_portable(policy)
    print(json.dumps(res, indent=2))
    if a.json:
        a.json.parent.mkdir(parents=True, exist_ok=True)
        a.json.write_text(json.dumps(res, indent=2) + "\n", encoding="utf-8")
    return 0 if ok else 1


if __name__ == "__main__":
    raise SystemExit(main())
