"""Draft. Requires the approved cell plan, a verified Unity build, and a separate start decision."""

import argparse
import csv
from hashlib import sha256
import json
import subprocess
from itertools import combinations
from pathlib import Path
from subprocess import list2cmdline

from stage2_eval_s1 import EXP, Cell, cell_command, check_gpu, parse_log, validate_command

MODELS = (
    'AI_SkillExp2',
    'AI_SkillDef2',
    'AI_SkillDef1',
    'AI_SkillB2',
    'AI_SkillCtrl3',
    'AI_SkillBase1',
    'AI_BaseBS1',
    'AI_ExploitL1',
    'AI_DefendP1',
    'AI_B',
    'AI_SkillCrackA1',
    'AI_PhysDodgeB1',
    'AI_SkillUnlockC1',
    'AI_SkillDuelD1_2M',
    'AI_PhysDuelD1_2M',
    'AI_SkillCrackA2',
    'AI_PhysDodgeB2',
    'AI_SkillUnlockC2',
    'AI_SkillDuelD2_2M',
    'AI_PhysDuelD2_2M',
    'AI_SkillCrackA3',
    'AI_PhysDodgeB3',
    'AI_SkillUnlockC3',
    'AI_SkillDuelD3_2M',
    'AI_PhysDuelD3_2M',
)


def validate_all(path, player):
    expected = []
    for i, (a, b) in enumerate(combinations(MODELS, 2), 1):
        for p1, p2 in ((a, b), (b, a)):
            expected.append(Cell(f"{len(expected)+1:03d}", "league", f"{i:03d}", "ai", 100, p1, p2))
    with path.open(encoding="utf-8-sig", newline="") as file:
        cells = [Cell(i, group, pair, mode, int(n), a, b)
                 for i, group, pair, mode, n, a, b in csv.reader(file, delimiter="\t")]
    if len(set(MODELS)) != 25 or cells != expected or len(cells) != 600:
        raise ValueError(f"Expected the full 600-seat league plan: {path}")
    for cell in cells:
        command = cell_command(cell, player, Path("raw") / f"{cell.index}.log")
        validate_command(command, cell)
        print(f"COMMAND_GATE cell={cell.index} PASS {list2cmdline(command)}")
    print("CELL_GATE=PASS models=25 pairs=300 seat_runs=600 games=60000 duplicates=0 self_play=0")
    return cells


def digest(path):
    h = sha256()
    with path.open("rb") as file:
        for data in iter(lambda: file.read(1 << 20), b""):
            h.update(data)
    return h.hexdigest()


def write_json(path, data):
    pending = path.with_suffix(".tmp")
    pending.write_text(json.dumps(data, ensure_ascii=False, allow_nan=False) + "\n", encoding="utf-8")
    pending.replace(path)


def assert_provenance(directory, player, cells_path):
    data = player.with_name("RagdollTrain_Data")
    files = [player, data / "globalgamemanagers", data / "resources.assets",
             data / "Managed" / "Assembly-CSharp.dll"]
    settings = {
        "cells_sha256": digest(cells_path), "build_files": {str(p): digest(p) for p in files},
        "evaluation_options": cell_command(Cell("001", "league", "001", "ai", 100, "A", "B"),
                                           player, Path("raw") / "001.log")[1:],
    }
    path = directory / "provenance.json"
    if not path.exists():
        write_json(path, settings)
    elif json.loads(path.read_text(encoding="utf-8")) != settings:
        raise ValueError("Existing league cells belong to a different build or evaluation plan")


def play(cell, player, directory, log, probe):
    command = cell_command(cell, player, log)
    validate_command(command, cell)
    print(f"COMMAND cell={cell.index} {list2cmdline(command)}")
    with subprocess.Popen(command, cwd=EXP, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL) as process:
        if probe:
            check_gpu(process, directory, cell, "cross_eval_league.ps1")
        try:
            code = process.wait(timeout=600)
        except subprocess.TimeoutExpired:
            process.kill()
            process.wait()
            raise
    print(f"PLAYER_EXIT cell={cell.index} exit={code}")
    if code:
        raise RuntimeError(f"Player exit {code} at {cell.index}: {log}")
    raw = log.read_text(encoding="utf-8", errors="replace")
    return parse_log(cell, raw)


def evaluate(cells_path, directory, player):
    cells = validate_all(cells_path, player)
    directory.mkdir(exist_ok=True)
    assert_provenance(directory, player, cells_path)
    completed, raw = directory / "completed", directory / "raw"
    for folder in (completed, raw):
        folder.mkdir(exist_ok=True)
    records = []
    played = skipped = 0
    for cell in cells:
        proof = completed / f"{cell.index}.json"
        if proof.is_file():
            saved = json.loads(proof.read_text(encoding="utf-8"))
            row = saved["row"]
            expected = (cell.index, cell.group, cell.pair, cell.mode, cell.games, cell.p1, cell.p2)
            actual = tuple(row[key] for key in ("cell", "group", "pair", "mode", "N", "P1_model", "P2_model_or_bot"))
            log = raw / saved["log"]
            if actual != expected or log.parent != raw or digest(log) != saved["sha256"]:
                raise ValueError(f"Invalid completion record for {cell.index}")
            print(f"CELL_SKIP={cell.index} verified_log_sha256={saved['sha256']}")
            skipped += 1
        else:
            attempts = sum(1 for _ in raw.glob(f"{cell.index}_attempt*.log"))
            log = raw / f"{cell.index}_attempt{attempts+1:02d}_{cell.p1}_vs_{cell.p2}.log"
            if log.exists():
                raise FileExistsError(log)
            row = play(cell, player, directory, log, probe=played < 3)
            write_json(proof, {"log": log.name, "sha256": digest(log), "row": row})
            print(f"CELL_COMPLETE={cell.index}")
            played += 1
        records.append(row)

    final = directory / "league.csv"
    pending = final.with_suffix(".tmp")
    with pending.open("w", encoding="utf-8", newline="") as file:
        writer = csv.DictWriter(file, fieldnames=list(records[0]))
        writer.writeheader()
        writer.writerows(records)
    pending.replace(final)
    print(f"EVAL_GATE=PASS completed={len(records)} played={played} skipped={skipped} failed=0 summary={final}")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("mode", choices=("validate", "run"))
    parser.add_argument("--cells", type=Path, required=True)
    parser.add_argument("--player", type=Path, required=True)
    parser.add_argument("--output", type=Path, default=EXP / "logs" / "league_1207")
    args = parser.parse_args()
    if args.mode == "validate":
        validate_all(args.cells, args.player)
    else:
        evaluate(args.cells, args.output, args.player)


if __name__ == "__main__":
    main()
