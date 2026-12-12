from copy import deepcopy
import hashlib
from pathlib import Path
import shutil

import yaml

from smoke_runs import EXP, BASE_FLAGS, PLAYER, RUNS, verify_flags


def file_sha(path):
    with path.open("rb") as stream:
        digest = hashlib.sha256()
        for chunk in iter(lambda: stream.read(1 << 20), b""):
            digest.update(chunk)
    return digest.hexdigest()


def main():
    configs = EXP / "configs"
    results = EXP / "results"
    template = EXP.parent / "ragdollfight_exp" / "ml" / "config" / "skill_B_stamina.yaml"
    source = yaml.safe_load(template.read_text(encoding="utf-8-sig"))
    trainer = source["behaviors"]["Fighter"]
    print(f"TEMPLATE {template} SHA256={file_sha(template)}")
    for identity, run in RUNS.items():
        assert not (configs / f"{identity}.yaml").exists() and not (results / identity).exists()
        if identity in ("smoke_a", "smoke_b", "smoke_c"):
            assert (results / run.source / "Fighter" / "checkpoint.pt").is_file()
    for role, source_id in (("FighterSkill", "src_skill_exploit_s2"), ("FighterPhys", "src_defend_pure")):
        source_file = results / source_id / "Fighter" / "checkpoint.pt"
        copied = results / "duel_init" / role / "checkpoint.pt"
        copied.parent.mkdir(parents=True, exist_ok=False)
        shutil.copyfile(source_file, copied)
        sha = file_sha(copied)
        assert sha == file_sha(source_file)
        print(f"DUEL_INIT {source_file} -> {copied} SHA256={sha}")

    for identity, run in RUNS.items():
        config = deepcopy(source)
        config["behaviors"] = {}
        for behavior in run.behaviors:
            behavior_config = deepcopy(trainer)
            behavior_config["max_steps"] = 20000
            if identity == "smoke_d":
                behavior_config.update(checkpoint_interval=500000, keep_checkpoints=10)
            config["behaviors"][behavior.name] = behavior_config
        config["env_settings"]["env_path"] = PLAYER.as_posix()
        env_args = list(BASE_FLAGS + run.args)
        config["env_settings"]["env_args"] = env_args
        verify_flags(env_args, identity)
        config_file = configs / f"{identity}.yaml"
        with config_file.open("x", encoding="utf-8") as stream:
            yaml.safe_dump(config, stream, sort_keys=False)
        print(f"CONFIG {config_file} SHA256={file_sha(config_file)} behaviors={list(config['behaviors'])} env_args={env_args}")
    print("PREPARE_SMOKE=PASS")


if __name__ == "__main__":
    main()
