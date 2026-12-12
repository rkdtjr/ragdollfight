import argparse
import csv
from dataclasses import astuple, dataclass
from itertools import product
import math
from pathlib import Path
import re
import subprocess
from time import sleep

from stage0_eval import BASE_FLAGS, DANGEROUS_LOG, Outcome


EXP = Path.cwd()
X0, P0 = "AI_SkillExp2", "AI_DefendP1"
A, B, C = "AI_SkillCrackA1", "AI_PhysDodgeB1", "AI_SkillUnlockC1"
HOLDOUTS = ("AI_SkillDef2", "AI_SkillBase1", "AI_BaseBS1", "AI_ExploitL1")
BOTS = ("Rush", "Grab", "Random", "Fsm")
GENERATIONS = ("500k", "1M", "1.5M", "2M")
DUEL_SKILL = tuple(f"AI_SkillDuelD1_{generation}" for generation in GENERATIONS)
DUEL_PHYS = tuple(f"AI_PhysDuelD1_{generation}" for generation in GENERATIONS)
NEW_MODELS = (A, B, C, *DUEL_SKILL, *DUEL_PHYS)
OPPONENT_MODELS = (X0, P0, *HOLDOUTS)
FINAL_MODELS = (A, B, C, DUEL_SKILL[-1], DUEL_PHYS[-1])
ACTION_FIELDS = (
    "grabTry", "grabOk", "grabHoldSec", "hbTry", "punchTry", "hbHit", "hbTaken",
    "punchHit", "punchTaken", "stunTaken", "stunDealt",
)
STAT_KEYS = tuple(f"{name}_{period}" for name in ACTION_FIELDS for period in ("perRound", "perSecond"))
Z = 1.959963984540054
RESULT = re.compile(
    r"^\[Eval\] (\d+)/(\d+)\s+win (\d+) \([^)]*\)\s+loss (\d+)\s+draw (\d+) "
    r"\(mutualFall (\d+)\)\s+ringOutWin (\d+)\s+avgLen ([\d.]+)s$",
    re.M,
)


@dataclass(frozen=True)
class Cell:
    index: str
    group: str
    pair: str
    mode: str
    games: int
    p1: str
    p2: str


def generate_cells():
    groups = (
        ("baseline", [(X0, P0), *product((X0, P0), HOLDOUTS)], 9),
        ("cross", [*product((A, B, C), (X0, P0)), (A, B), (A, C), (B, C)], 9),
        ("duel_matrix", list(product(DUEL_SKILL, DUEL_PHYS)), 16),
        ("duel_vs_sources", [*product(DUEL_SKILL, (P0,)), *product(DUEL_PHYS, (X0,))], 8),
        ("duel_lineage", [(DUEL_SKILL[-1], X0), (DUEL_PHYS[-1], P0)], 2),
        ("league", list(product(FINAL_MODELS, HOLDOUTS)), 20),
    )
    cells = []
    ordered_pairs = set()

    def add(group, pair, mode, games, p1, p2):
        cells.append(Cell(f"{len(cells) + 1:03d}", group, pair, mode, games, p1, p2))

    for group, pairs, count in groups:
        assert len(pairs) == count, group
        for i, (a, b) in enumerate(pairs, 1):
            key = tuple(sorted((a, b)))
            assert a != b and key not in ordered_pairs, (group, key)
            ordered_pairs.add(key)
            pair = f"{group}_{i:02d}"
            add(group, pair, "ai", 100, a, b)
            add(group, pair, "ai", 100, b, a)
    assert len(ordered_pairs) == 64
    add("position", "position_01", "self", 200, X0, X0)
    for i, (model, opponent) in enumerate(product((*FINAL_MODELS, X0, P0), BOTS), 1):
        add("bots", f"bots_{i:02d}", "bot", 200, model, opponent)
    assert len(cells) == 157
    return cells


def cell_command(cell, player, log):
    return [
        str(player), "-batchmode", "-nographics", "-arenas", "8", "-eval", str(cell.games),
        "-model", cell.p1, "-bot" if cell.mode == "bot" else "-opponentModel", cell.p2,
        *BASE_FLAGS, "-timescale", "20", "-logFile", str(log),
    ]


def validate_command(command, cell):
    keys = ("-rules", "-skills", "-botSkills", "-shaping", "-mutualFall")
    for key, value in zip(keys, ("stamina", "1", "1", "1", "-0.5")):
        assert command.count(key) == 1 and command[command.index(key) + 1] == value, command
    assert not {"-learnerSkills", "-duel", "-recordDir", "-recordFrames"}.intersection(command)
    assert command.count("-nographics") == 1
    assert command[command.index("-eval") + 1] == str(cell.games)


def write_cells(path):
    with path.open("x", encoding="utf-8", newline="") as out:
        writer = csv.writer(out, delimiter="\t", lineterminator="\n")
        writer.writerows(astuple(cell) for cell in generate_cells())


def read_cells(path):
    with path.open(encoding="utf-8-sig", newline="") as stream:
        cells = [Cell(index, group, pair, mode, int(games), a, b)
                 for index, group, pair, mode, games, a, b in csv.reader(stream, delimiter="\t")]
    assert cells == generate_cells(), f"Unexpected cell contents: {path}"
    return cells


def validate_all(path, builds):
    cells = read_cells(path)
    ai = [cell for cell in cells if cell.mode == "ai"]
    for first, second in zip(ai[::2], ai[1::2]):
        assert first.pair == second.pair and (first.p1, first.p2) == (second.p2, second.p1)
    self_games = [cell for cell in cells if cell.mode == "self"]
    bots = [cell for cell in cells if cell.mode == "bot"]
    assert len(ai) == 128 and all(cell.games == 100 for cell in ai)
    assert len(self_games) == 1 and self_games[0].games == 200
    assert len(bots) == 28 and all(cell.games == 200 for cell in bots)
    assert len({(cell.p1, cell.p2) for cell in cells}) == len(cells)
    assert {cell.p1 for cell in cells} | {cell.p2 for cell in cells if cell.mode != "bot"} == set(NEW_MODELS + OPPONENT_MODELS)
    for cell in cells:
        command = cell_command(cell, builds, Path("raw") / f"{cell.index}.log")
        validate_command(command, cell)
        print(f"COMMAND_GATE cell={cell.index} PASS {subprocess.list2cmdline(command)}")
    print("CELL_GATE=PASS rows=157 ai_pairs=64 seat_runs=128 ai_games_per_run=100 "
          "self_runs=1 bot_runs=28 self_and_bot_games_per_run=200 "
          f"total_games={sum(cell.games for cell in cells)}")
    print("NEW_MODELS=" + ",".join(NEW_MODELS))
    print("OPPONENT_MODELS=" + ",".join(OPPONENT_MODELS))
    return cells


def wilson(wins, n):
    p = wins / n
    denom = 1 + Z * Z / n
    radius = Z * math.sqrt((p * (1 - p) + Z * Z / (4 * n)) / n)
    center = p + Z * Z / (2 * n)
    return max(0.0, (center - radius) / denom), min(1.0, (center + radius) / denom)


def seat_metrics(w, l, d, prefix):
    result = Outcome(w, l, d)
    s, se = result.score, result.se
    low, high = wilson(w, result.n)
    return {
        f"{prefix}_W": w, f"{prefix}_L": l, f"{prefix}_D": d,
        f"{prefix}_S_pct": f"{100 * s:.8f}", f"{prefix}_SE_pp": f"{100 * se:.8f}",
        f"{prefix}_CI95_low_pct": f"{100 * max(-1, s - Z * se):.8f}",
        f"{prefix}_CI95_high_pct": f"{100 * min(1, s + Z * se):.8f}",
        f"{prefix}_wilson_W_over_N_low_pct": f"{100 * low:.8f}",
        f"{prefix}_wilson_W_over_N_high_pct": f"{100 * high:.8f}",
        f"{prefix}_decided_N": w + l,
        f"{prefix}_decided_W_pct": f"{100 * w / (w + l):.8f}" if w + l else "",
    }


def parse_log(cell, raw):
    error = DANGEROUS_LOG.search(raw)
    assert not error, error.group(0) if error else ""
    opponent = cell.p2 if cell.mode == "bot" else f"AI {cell.p2}"
    header = re.compile(
        r"^\[Eval\] " + re.escape(f"{cell.games} games, {cell.p1} vs {opponent},")
        + r" .*rules=Stamina .*bot\[.*\]$", re.M,
    )
    assert len(header.findall(raw)) == 1, f"No unique evaluation header for {cell.index}"
    completed = list(RESULT.finditer(raw))
    assert [(int(m[1]), int(m[2])) for m in completed] == [
        (step, cell.games) for step in range(50, cell.games + 1, 50)
    ]
    final = completed[-1]
    _, n, w, l, d, mutual, ringout = map(int, final.groups()[:7])
    assert w + l + d == n and 0 <= mutual <= d and ringout <= w
    row = {
        "cell": cell.index, "group": cell.group, "pair": cell.pair,
        "mode": cell.mode, "N": n, "P1_model": cell.p1, "P2_model_or_bot": cell.p2,
        "timeout": d - mutual, "timeout_pct": f"{100 * (d - mutual) / n:.8f}",
        "mutualFall": mutual, "mutualFall_pct": f"{100 * mutual / n:.8f}",
        "avgLen_s": final[8], "P1_ringOutWin": ringout,
    }
    row.update(seat_metrics(w, l, d, "P1"))
    row.update(seat_metrics(l, w, d, "P2"))
    print(final.group())
    print(f"OUTCOME cell={cell.index} group={cell.group} pair={cell.pair} "
          f"P1={cell.p1} P2={cell.p2} W/L/D={w}/{l}/{d} S_pct={row['P1_S_pct']}")
    lines = raw[final.end():].splitlines()[1:3]
    assert len(lines) == 2
    for side, line in zip(("P1", "P2"), lines):
        prefix = f"[EvalStats] side={side} played={n} "
        assert line.startswith(prefix), f"Unexpected {side} stats: {line}"
        stats = dict(value.split("=") for value in line[len(prefix):].split())
        assert set(stats) == set(STAT_KEYS), (cell.index, side, stats.keys())
        assert all(math.isfinite(float(numeric)) for numeric in stats.values())
        for key in STAT_KEYS:
            row[f"{side}_{key}"] = stats[key]
        print(f"CELL={cell.index} {line}")
    return row


def check_gpu(process, directory, cell, gpu_script):
    # WDDM counters identify the Unity child PID without attributing other services to it.
    sleep(1)
    ps = EXP / "cache" / "tmp" / gpu_script
    check = subprocess.run(
        ["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", str(ps),
         "-Mode", "GpuProbe", "-UnityPid", str(process.pid)],
        cwd=EXP, capture_output=True, encoding="utf-8", errors="replace", timeout=25,
    )
    with (directory / "gpu_probe.txt").open("a", encoding="utf-8") as out:
        out.write(f"CELL={cell.index} UNITY_PID={process.pid} PROBE_EXIT={check.returncode}\n")
        out.write(check.stdout)
        out.write(check.stderr)
    print(check.stdout.rstrip())
    if check.stderr:
        print(check.stderr.rstrip())
    if check.returncode == 2:
        process.terminate()
        process.wait(timeout=15)
        raise RuntimeError(f"Unexpected GPU use by evaluation player {process.pid}")
    if check.returncode:
        print(f"GPU_PROBE cell={cell.index} per-PID counters unavailable")


def run(cells_path, directory, player, validator=validate_all, gpu_script="cross_eval_s1.ps1"):
    assert player.is_file(), player
    cells = validator(cells_path, player)
    directory.mkdir()
    raw_dir = directory / "raw"
    raw_dir.mkdir()
    with (directory / "eval_summary.csv").open("x", encoding="utf-8", newline="") as out:
        writer = None
        for i, cell in enumerate(cells):
            path = raw_dir / f"{cell.index}_{cell.p1}_vs_{cell.p2}.log"
            args = cell_command(cell, player, path)
            validate_command(args, cell)
            print(f"COMMAND cell={cell.index} {subprocess.list2cmdline(args)}")
            with subprocess.Popen(args, cwd=EXP, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL) as proc:
                if i < 3:
                    check_gpu(proc, directory, cell, gpu_script)
                try:
                    code = proc.wait(timeout=600)
                except subprocess.TimeoutExpired:
                    proc.kill()
                    proc.wait()
                    raise
            print(f"PLAYER_EXIT cell={cell.index} exit={code}")
            if code:
                raise RuntimeError(f"Player failed in cell {cell.index}: exit {code}; {path}")
            raw = path.read_text(encoding="utf-8", errors="replace")
            if i < 3:
                gfx = re.findall(r"^.*(?:NullGfxDevice|Renderer:\s*Null Device).*$", raw, re.M)
                print(f"GRAPHICS cell={cell.index} {gfx}")
            row = parse_log(cell, raw)
            if writer is None:
                writer = csv.DictWriter(out, fieldnames=list(row))
                writer.writeheader()
            writer.writerow(row)
            out.flush()
            print(f"CELL_COMPLETE={cell.index}")
    print(f"EVAL_GATE=PASS completed={len(cells)} summary={directory / 'eval_summary.csv'}")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("mode", choices=("cells", "validate", "run"))
    parser.add_argument("--cells", type=Path, required=True)
    parser.add_argument("--player", type=Path, default=EXP / "builds" / "env_cross_final_s1" / "RagdollTrain.exe")
    parser.add_argument("--output", type=Path, default=EXP / "logs" / "stage2_s1")
    args = parser.parse_args()
    if args.mode == "cells":
        write_cells(args.cells)
    if args.mode == "run":
        run(args.cells, args.output, args.player)
    else:
        validate_all(args.cells, args.player)


if __name__ == "__main__":
    main()
