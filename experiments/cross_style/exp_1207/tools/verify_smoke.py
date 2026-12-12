import argparse
from hashlib import sha256
import json
from pathlib import Path
import re
import shutil

import onnx
from onnx import numpy_helper
from tensorboard.backend.event_processing.event_accumulator import EventAccumulator
import yaml

from smoke_runs import BRANCHES, EXP, RUNS, verify_flags


ACTIONS = (
    "grabTry", "grabOk", "grabHoldSec", "hbTry", "punchTry", "hbHit", "hbTaken",
    "punchHit", "punchTaken", "stunTaken", "stunDealt",
)
DUEL_METRICS = ("win", "loss", "mutualFall", "timeout", "length") + ACTIONS
LEGACY_MATCH = ("Win", "Loss", "RingOutWin", "MutualFall", "Length")
LEGACY_SKILL = (
    "Headbutts", "HeadbuttHits", "OpponentHeadbuttHits", "Punches", "PunchHits",
    "StunKOsDealt", "StunKOsTaken", "StunnedRingOut",
)


def check_model(path, published_name, skills):
    graph = onnx.load(path).graph
    input_widths = {x.name: x.type.tensor_type.shape.dim[-1].dim_value for x in graph.input}
    output_widths = {x.name: x.type.tensor_type.shape.dim[-1].dim_value for x in graph.output}
    mask_width = input_widths["action_masks"]
    expected = BRANCHES + ((2, 2) if skills else ())
    named_as_skills = "Skill" in published_name
    assert not published_name.startswith(("AI_Bar", "AI_Vis")) and named_as_skills == skills
    assert input_widths == {"obs_0": 45 if skills else 40, "action_masks": sum(expected)}, input_widths
    assert output_widths["discrete_actions"] == len(expected), output_widths
    constants = {item.name: numpy_helper.to_array(item) for item in graph.initializer}
    for node in graph.node:
        if node.op_type == "Constant":
            for attr in node.attribute:
                if attr.name == "value":
                    constants[node.output[0]] = numpy_helper.to_array(attr.t)

    slices = set()
    for node in graph.node:
        if node.op_type != "Slice" or node.input[0] != "action_masks":
            continue
        if len(node.input) >= 3:
            starts, ends = (constants[name].tolist() for name in node.input[1:3])
            axes = constants[node.input[3]].tolist() if len(node.input) >= 4 else [0]
        else:
            attrs = {attr.name: list(attr.ints) for attr in node.attribute}
            starts, ends, axes = attrs["starts"], attrs["ends"], attrs.get("axes", [0])
        if axes in ([1], [-1]):
            slices.add((starts[0], min(ends[0], mask_width)))
    offsets = [0]
    for size in expected:
        offsets.append(offsets[-1] + size)
    assert sorted(slices) == list(zip(offsets, offsets[1:])), (path, sorted(slices), expected)
    print(f"ONNX path={path} name={published_name} obs={input_widths['obs_0']} "
          f"branches={expected} discrete_actions={output_widths['discrete_actions']} mask_width={mask_width}")


def verify_players(run_id, run, run_dir):
    players = sorted((run_dir / "run_logs").glob("Player-*.log"))
    assert len(players) == 4, f"{run_id}: expected four player logs, found {len(players)}"
    markers = []
    if "-opponentModel" in run.args:
        opponent = run.args[run.args.index("-opponentModel") + 1]
        markers.append(f"[Exploit] training against fixed model {opponent} (found=True)")
    if run_id == "smoke_b":
        markers.append("[Learner] skills=False globalSkills=True")
    if run_id == "smoke_d":
        markers.append("[Duel] arenas=8 FighterSkill and FighterPhys, teamId=0, alternating seats.")
    for player in players:
        text = player.read_text(encoding="utf-8", errors="replace")
        issues = re.findall(r"^.*(?:Exception:|failed to load model|model not found|shape mismatch).*$", text, re.I | re.M)
        assert not issues, f"{player}: {issues}"
        for marker in markers:
            assert marker in text, f"{player}: missing {marker}"
            print(f"{player.name} {marker}")


def trace_summary(run_id, behavior, stdout):
    summaries = re.findall(rf"^.*\b{behavior}\. Step: (\d+)\. Time Elapsed: [^\n]+$", stdout, re.M)
    for line in stdout.splitlines():
        if f"{behavior}. Step:" in line:
            print(line)
    assert "20000" in summaries, f"{run_id} {behavior}: missing 20000-step summary: {summaries}"
    return summaries


def read_metrics(run_id, behavior, run_dir):
    accumulator = EventAccumulator(str(run_dir / behavior), size_guidance={"scalars": 0}).Reload()
    keys = set(accumulator.Tags()["scalars"])
    behavior_keys = {f"Behavior/{metric}" for metric in ACTIONS}
    duel_keys = {f"Duel/{role}_{metric}" for role in ("Skill", "Phys") for metric in DUEL_METRICS}
    keys_required = duel_keys if run_id == "smoke_d" else behavior_keys
    keys_required |= {f"Match/{name}" for name in LEGACY_MATCH} | {f"Skill/{name}" for name in LEGACY_SKILL}
    assert keys_required <= keys, f"{run_id} {behavior}: missing stats: {sorted(keys_required - keys)}"
    selected = {}
    for tag in sorted(keys):
        if not tag.startswith(("Behavior/", "Duel/", "Match/", "Skill/")):
            continue
        for point in accumulator.Scalars(tag):
            print(f"TFEVENT {run_id} {behavior} {tag} step={point.step} value={point.value:.9g}")
            if point.step == 20000:
                selected[tag] = point.value
    assert keys_required <= selected.keys(), f"{run_id} {behavior}: required tags missing at step 20000"
    if run_id == "smoke_d":
        for role in ("Skill", "Phys"):
            rates = [selected[f"Duel/{role}_{metric}"] for metric in ("win", "loss", "mutualFall", "timeout")]
            assert abs(sum(rates) - 1.0) < 1e-5, f"{behavior} {role}: {rates}"
        for item in ("Skill_win:Phys_loss", "Phys_win:Skill_loss", "Skill_mutualFall:Phys_mutualFall",
                     "Skill_timeout:Phys_timeout", "Skill_length:Phys_length"):
            left, right = item.split(":")
            assert abs(selected[f"Duel/{left}"] - selected[f"Duel/{right}"]) < 1e-6, item
    return selected


def check_c_limits(metrics):
    b_dir = EXP / "results" / "smoke_b"
    b = EventAccumulator(str(b_dir / "Fighter"), size_guidance={"scalars": 0}).Reload()
    for tag in ("Behavior/hbTry", "Behavior/punchTry"):
        value = metrics[tag]
        print(f"C_EXPLORATION {tag}={value:.9g}")
        assert value > 0, f"{tag} is zero"
    for tag in ("Match/Length", "Match/MutualFall"):
        b_value, = [p.value for p in b.Scalars(tag) if p.step == 20000]
        c_value = metrics[tag]
        delta = c_value - b_value
        relative = delta / b_value if b_value else float("inf") if delta else 0.0
        # A reduction in simultaneous falls is an improvement. Expose absolute rate changes for low bases.
        passed = abs(relative) <= 0.5 if tag == "Match/Length" else relative <= 0.5
        print(f"C_VS_B {tag} B={b_value:.9g} C={c_value:.9g} absolute_delta={delta:.9g} "
              f"relative_delta={relative:.9g} within_requested_range={passed}")
        assert passed, f"C vs B: {tag} exceeded the specified range"


def verify(run_id):
    run = RUNS[run_id]
    results = EXP / "results"
    run_dir = results / run_id
    logs = EXP / "logs"
    launch = (logs / f"{run_id}.launch.txt").read_text(encoding="utf-8-sig")
    status = (logs / f"{run_id}.exit.txt").read_text(encoding="utf-8-sig").strip()
    print(launch.rstrip())
    print(f"EXIT_FILE={status}")
    assert status == "0" and re.search(r"^TRAINER_EXIT=0 .* ELAPSED_SECONDS=\d+(?:\.\d+)?$", launch, re.M)
    assert f"--run-id={run_id}" in launch and "--seed=1" in launch
    if run.source:
        assert f"--initialize-from={run.source}" in launch
    else:
        assert "--initialize-from=" not in launch
    config_path = EXP / "configs" / f"{run_id}.yaml"
    assert f"CONFIG_SHA256={sha256(config_path.read_bytes()).hexdigest().upper()}" in launch
    config = yaml.safe_load(config_path.read_text(encoding="utf-8-sig"))
    active_config = yaml.safe_load((run_dir / "configuration.yaml").read_text(encoding="utf-8-sig"))
    for configured in (config, active_config):
        verify_flags(configured["env_settings"]["env_args"], run_id)
        assert set(configured["behaviors"]) == {item.name for item in run.behaviors}
        assert all(options["max_steps"] == 20000 for options in configured["behaviors"].values())
        if run_id == "smoke_d":
            for options in configured["behaviors"].values():
                assert options["checkpoint_interval"] == 500000 and options["keep_checkpoints"] == 10
                assert options.get("self_play") is None
        print(f"ENV_ARGS {configured['env_settings']['env_args']}")

    stdout = (logs / f"{run_id}.stdout.log").read_text(encoding="utf-8", errors="replace")
    stderr = (logs / f"{run_id}.stderr.log").read_text(encoding="utf-8", errors="replace")
    failed = re.findall(r"^.*Failed to load.*$", stdout + "\n" + stderr, re.M | re.I)
    for line in failed:
        print(line)
    print(f"FAILED_TO_LOAD_LINES={len(failed)}")
    if run_id == "smoke_c":
        assert len(failed) == 1 and "Failed to load for module Optimizer:value_optimizer. Initializing" in failed[0]
    else:
        assert not failed, failed

    verify_players(run_id, run, run_dir)
    training_status = json.loads((run_dir / "run_logs" / "training_status.json").read_text(encoding="utf-8"))
    published = results / "smoke_onnx"
    published.mkdir(exist_ok=True)
    summaries = {}
    finals = {}
    metrics = {}
    for behavior in run.behaviors:
        name = behavior.name
        if run.source:
            checkpoint = results / run.source / name / "checkpoint.pt"
            init_line = f"Initializing from {checkpoint}."
            assert init_line in stdout and f"Starting training from step 0 and saving to {run_dir / name}." in stdout
            print(next(line for line in stdout.splitlines() if init_line in line))
        summaries[name] = trace_summary(run_id, name, stdout)
        final = training_status[name]["final_checkpoint"]
        assert final["steps"] >= 20000 and Path(final["file_path"]).is_file(), final
        finals[name] = final["steps"]
        print(f"FINAL_CHECKPOINT {name} steps={final['steps']} file={final['file_path']}")
        raw = run_dir / f"{name}.onnx"
        additional = sorted((run_dir / name).glob("*.onnx"))
        for model in (raw, *additional):
            check_model(model, behavior.model, behavior.skills)
        copy = published / f"{behavior.model}.onnx"
        assert not copy.exists()
        shutil.copyfile(raw, copy)
        assert sha256(raw.read_bytes()).digest() == sha256(copy.read_bytes()).digest()
        check_model(copy, copy.stem, behavior.skills)
        metrics[name] = read_metrics(run_id, name, run_dir)

    if run_id == "smoke_c":
        check_c_limits(metrics["Fighter"])
    if run_id == "smoke_d":
        skill, phys = finals["FighterSkill"], finals["FighterPhys"]
        print(f"DUEL_STEPS skill={skill} phys={phys} ratio={skill / phys:.9f} diff={skill - phys}")
        assert summaries["FighterSkill"] == summaries["FighterPhys"] and skill == phys, "D smoke steps are not 1:1"
        assert metrics["FighterSkill"] == metrics["FighterPhys"], "D's environment stats differ between TensorBoard streams"
    print(f"SMOKE_GATE=PASS run={run_id}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("run_id", choices=RUNS)
    verify(parser.parse_args().run_id)
