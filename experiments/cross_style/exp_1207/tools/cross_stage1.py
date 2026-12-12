import argparse
from copy import deepcopy
from hashlib import sha256
import json
from pathlib import Path
import re
import shutil

import yaml

from smoke_runs import EXP, BASE_FLAGS, RUNS, verify_flags


CONFIGS = EXP / "configs"
RESULTS = EXP / "results"
LOGS = EXP / "logs"
QUEUE = CONFIGS / "cross_pool.json"
TRACK_ORDER = "dabc"
STAGE0_HASHES = {
    "builds/env_cross/RagdollTrain.exe": "8060790B33CF3CA520E289BF961094E2ED5473C7FAD5D6148D8489E96055D27B",
    "results/src_skill_exploit_s2/Fighter/checkpoint.pt": "548451A3AB04F042FC4121B9E0BD58199A8FEA4E9B479E1BDE49C4DCA5812A9D",
    "results/src_defend_pure/Fighter/checkpoint.pt": "C4921279FF6117BB300CCFF7EA02D35677945A72DE5F33699D1CFA5615430D7E",
    "results/graft_c/Fighter/checkpoint.pt": "BB20A7A040A01A46D4AF4F4394F7A7CD30F5476363830AEC0F053A5949AA7D1F",
    "results/duel_init/FighterSkill/checkpoint.pt": "548451A3AB04F042FC4121B9E0BD58199A8FEA4E9B479E1BDE49C4DCA5812A9D",
    "results/duel_init/FighterPhys/checkpoint.pt": "C4921279FF6117BB300CCFF7EA02D35677945A72DE5F33699D1CFA5615430D7E",
}
NAMES = {"a": "AI_SkillCrackA", "b": "AI_PhysDodgeB", "c": "AI_SkillUnlockC"}
MILESTONES = ((500_000, "500k"), (1_000_000, "1M"), (1_500_000, "1.5M"))


def hash_file(path):
    digest = sha256()
    with path.open("rb") as stream:
        for chunk in iter(lambda: stream.read(1 << 20), b""):
            digest.update(chunk)
    return digest.hexdigest().upper()


def config_yaml(path):
    return yaml.safe_load(path.read_text(encoding="utf-8-sig"))


def check_config(config, track):
    run = RUNS[f"smoke_{track}"]
    flags = config["env_settings"]["env_args"]
    verify_flags(flags, f"smoke_{track}")
    assert flags == list(BASE_FLAGS + run.args), flags
    assert config["env_settings"]["num_envs"] == 4
    assert config["engine_settings"]["no_graphics"] is True
    assert set(config["behaviors"]) == {behavior.name for behavior in run.behaviors}
    for behavior in config["behaviors"].values():
        assert behavior["max_steps"] == (2_000_000 if track == "d" else 1_000_000)
        assert behavior["summary_freq"] == 20_000
        assert not behavior.get("self_play")
        if track == "d":
            assert behavior["checkpoint_interval"] == 500_000 and behavior["keep_checkpoints"] == 10


def prepare():
    for name, expected in STAGE0_HASHES.items():
        actual = hash_file(EXP / name)
        assert actual == expected, f"Phase 0 hash mismatch: {name} {actual}"
        print(f"VERIFIED_INPUT {name} SHA256={actual}")
    rows = []
    for seed in range(1, 4):
        for track in TRACK_ORDER:
            run_id = f"cross_{track}_s{seed}"
            run = RUNS[f"smoke_{track}"]
            smoke = config_yaml(CONFIGS / f"smoke_{track}.yaml")
            config = deepcopy(smoke)
            for behavior in config["behaviors"].values():
                behavior["max_steps"] = 2_000_000 if track == "d" else 1_000_000
            check_config(config, track)
            path = CONFIGS / f"{run_id}.yaml"
            if not path.exists():
                with path.open("x", encoding="utf-8") as stream:
                    yaml.safe_dump(config, stream, sort_keys=False)
            actual = config_yaml(path)
            assert actual == config, f"Existing config does not match the approved settings: {path}"
            check_config(actual, track)
            row = {"run_id": run_id, "seed": seed, "track": track,
                   "init": run.source, "config_sha256": hash_file(path)}
            rows.append(row)
            print(f"QUEUE={len(rows):02d} RUN={run_id} SEED={seed} INIT={run.source} "
                  f"BEHAVIORS={','.join(actual['behaviors'])} "
                  f"MAX_STEPS={next(iter(actual['behaviors'].values()))['max_steps']} "
                  f"CONFIG_SHA256={row['config_sha256']} "
                  f"FLAGS_2_3_4=PASS ENV_ARGS={actual['env_settings']['env_args']}")
    data = {"runs": rows}
    if QUEUE.exists():
        assert json.loads(QUEUE.read_text(encoding="utf-8")) == data, f"Existing manifest differs: {QUEUE}"
    else:
        with QUEUE.open("x", encoding="utf-8") as stream:
            json.dump(data, stream, indent=2)
            stream.write("\n")
    print(f"FLAG_GATE=PASS configs={len(rows)} manifest={QUEUE} SHA256={hash_file(QUEUE)}")


def verify_trained_run(run_id, track):
    run_dir = RESULTS / run_id
    original = config_yaml(CONFIGS / f"{run_id}.yaml")
    active = config_yaml(run_dir / "configuration.yaml")
    check_config(active, track)
    assert original["env_settings"]["env_args"] == active["env_settings"]["env_args"]
    stdout = (LOGS / f"{run_id}.stdout.log").read_text(encoding="utf-8", errors="replace")
    stderr = (LOGS / f"{run_id}.stderr.log").read_text(encoding="utf-8", errors="replace")
    failed = re.findall(r"^.*Failed to load.*$", stdout + "\n" + stderr, re.M | re.I)
    print(f"FAILED_TO_LOAD_LINES={len(failed)}")
    for line in failed:
        print(line)
    if track == "c":
        assert len(failed) == 1 and "Failed to load for module Optimizer:value_optimizer. Initializing" in failed[0]
    else:
        assert not failed
    return run_dir, active


def model_exports(run_dir, track, seed, config):
    status = json.loads((run_dir / "run_logs" / "training_status.json").read_text(encoding="utf-8"))
    run = RUNS[f"smoke_{track}"]
    for role in run.behaviors:
        progress = status[role.name]
        final = progress["final_checkpoint"]
        options = config["behaviors"][role.name]
        assert final["steps"] >= options["max_steps"], (role.name, final)
        if track != "d":
            yield role.skills, final, f"{NAMES[track]}{seed}"
            continue

        prefix = f"AI_{'Skill' if role.skills else 'Phys'}DuelD{seed}"
        horizon = options["time_horizon"]
        for target, suffix in MILESTONES:
            # ML-Agents writes the previous trainer step when the next trajectory crosses the milestone.
            matches = [p for p in progress["checkpoints"] if target - horizon <= p["steps"] <= target]
            assert len(matches) == 1, (role.name, target, [p["steps"] for p in progress["checkpoints"]])
            yield role.skills, matches[0], f"{prefix}_{suffix}"
        yield role.skills, final, f"{prefix}_2M"


def publish(run_id):
    from verify_smoke import check_model

    match = re.fullmatch(r"cross_([abcd])_s([123])", run_id)
    assert match, run_id
    track, seed = match.groups()
    run_dir, active = verify_trained_run(run_id, track)
    exports = []
    output = RESULTS / "cross_onnx"
    for skills, checkpoint, name in model_exports(run_dir, track, seed, active):
        source = Path(checkpoint["file_path"]).resolve(strict=True)
        destination = output / f"{name}.onnx"
        assert source.is_relative_to(run_dir.resolve()) and source.suffix == ".onnx", source
        check_model(source, name, skills)
        source_hash = hash_file(source)
        if destination.exists():
            assert hash_file(destination) == source_hash, f"Refusing to overwrite different model: {destination}"
        exports.append((source, destination, source_hash, checkpoint["steps"]))

    output.mkdir(exist_ok=True)
    for source, destination, source_hash, steps in exports:
        if not destination.exists():
            with source.open("rb") as src, destination.open("xb") as dst:
                shutil.copyfileobj(src, dst)
        assert hash_file(destination) == source_hash
        print(f"EXPORTED {destination} SOURCE={source} STEP={steps} SHA256={source_hash}")
    print(f"EXPORT_GATE=PASS run={run_id} models={len(exports)}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("mode", choices=("prepare", "export"))
    parser.add_argument("run_id", nargs="?")
    args = parser.parse_args()
    if args.mode == "prepare":
        prepare()
    else:
        publish(args.run_id)
