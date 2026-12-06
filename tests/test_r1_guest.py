"""Tools/r1_guest.py: the R1 golden to 1e-5, the action rule, and the R14 refusal.

Needs only numpy and ../PoPunkouterSoftware/docs/unite; skips on a checkout without UNITE (CI, a fresh clone).
"""

from __future__ import annotations

import hashlib
import json
import types

import pytest

np = pytest.importorskip("numpy")
import r1_guest as g  # noqa: E402

pytestmark = pytest.mark.skipif(not g.CONTRACT_PATH.is_file(), reason="PoPunkouterSoftware/docs/unite not present")


@pytest.fixture(scope="module")
def contract():
    return g.load_contract()


@pytest.fixture(scope="module")
def names(contract):
    return [j["name"] for j in contract["morphology"]["joints"]]


def test_reproduces_the_r1_golden(contract, names):
    z = np.load(g.GOLDEN_PATH)
    assert str(z["interface_sha256_16"][0]) == contract["hashes"]["interface_sha256_16"]
    iface = g.RoleInterface(contract, names)
    index = {n: i for i, n in enumerate(names)}
    worst = 0.0
    for i in range(z["obs"].shape[0]):
        s = g.RoleState(
            q=np.zeros(len(names)), dq=np.zeros(len(names)), imu_quat=z["pelvis_quat"][i], gyro=z["pelvis_angvel"][i]
        )
        for n, v in json.loads(z["joint_pos_json"][i]).items():
            s.q[index[n]] = v
        for n, v in json.loads(z["joint_vel_json"][i]).items():
            s.dq[index[n]] = v
        t = float(z["gait_phase"][i]) * iface.gait_period_s
        got = iface.build(s, z["prev_action"][i], z["command"][i], t)
        worst = max(worst, float(np.abs(got - z["obs"][i]).max()))
    assert worst <= 1e-5, f"max deviation {worst:.3g}"


def test_masked_roles_are_pd_held_and_a_is_not_clipped(contract, names):
    amap = g.RoleActionMap(contract, names)
    q = amap.targets(np.full(28, 100.0))
    assert np.allclose(q[list(amap.joint_of_role.values())], amap.hi[list(amap.joint_of_role.values())])
    small = amap.targets(np.full(28, 0.01))
    for j in amap.joint_of_role.values():
        assert small[j] == pytest.approx(amap.q_default[j] + 0.01 * amap.scale[j])


def test_refuses_a_sidecar_from_another_body(contract, names, tmp_path):
    onnx = tmp_path / "p.onnx"
    onnx.write_bytes(b"not a real graph")
    sc = {k: contract["hashes"][k] for k in g.HASH_KEYS}
    sc.update(
        creature=contract["creature"],
        n_obs=131,
        n_action=28,
        policy_sha256=hashlib.sha256(onnx.read_bytes()).hexdigest(),
        contract_version=contract["contract_version"],
        mujoco=contract["physics"]["mujoco"],
    )
    sc["morphology_sha256"] = "0" * 64
    onnx.with_suffix(".json").write_text(json.dumps(sc), encoding="utf-8")
    nn = types.SimpleNamespace(path=onnx, num_obs=131, num_actions=28)
    with pytest.raises(g.ContractMismatch, match="morphology_sha256"):
        g.for_policy(nn, names, contract)
    sc["morphology_sha256"] = contract["hashes"]["morphology_sha256"]
    onnx.with_suffix(".json").write_text(json.dumps(sc), encoding="utf-8")
    assert g.for_policy(nn, names, contract).foreign is False


def test_field_comes_from_the_game_constants():
    d = g.field_dims()
    assert d["total_length_m"] == pytest.approx(120 * 0.9144, abs=1e-4)
    assert d["field_width_m"] == pytest.approx(53.3 * 0.9144, abs=1e-4)


def test_refuses_a_brain_from_an_older_contract_or_mujoco(contract, names, tmp_path):
    assert (contract["contract_version"], contract["physics"]["mujoco"]) == (g.CONTRACT_MAJOR, g.MUJOCO_PIN)
    onnx = tmp_path / "p.onnx"
    onnx.write_bytes(b"not a real graph")
    sc = {k: contract["hashes"][k] for k in g.HASH_KEYS}
    sc.update(
        creature=contract["creature"],
        n_obs=131,
        n_action=28,
        policy_sha256=hashlib.sha256(onnx.read_bytes()).hexdigest(),
        contract_version=2,
        mujoco="4.0.0",
    )
    onnx.with_suffix(".json").write_text(json.dumps(sc), encoding="utf-8")
    nn = types.SimpleNamespace(path=onnx, num_obs=131, num_actions=28)
    with pytest.raises(g.ContractMismatch, match=r"UNITE v2 .*R46.*mujoco 4\.0\.0"):
        g.for_policy(nn, names, contract)


def test_golden_check_passes(contract):
    assert g.golden_check(contract)["within_1e-5"]
