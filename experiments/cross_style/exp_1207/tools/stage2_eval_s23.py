import argparse
from dataclasses import astuple
from itertools import product
from pathlib import Path
from subprocess import list2cmdline
import csv

from stage2_eval_s1 import BOTS, EXP, GENERATIONS, P0, X0, Cell, cell_command, run, validate_command


def make_cells():
    cells = []

    def add(group, pair, mode, games, p1, p2):
        cells.append(Cell(f"{len(cells) + 1:03d}", group, pair, mode, games, p1, p2))

    def swapped(group, pairs):
        for i, (a, b) in enumerate(pairs, 1):
            label = f"{group}_{i:02d}"
            add(group, label, "ai", 100, a, b)
            add(group, label, "ai", 100, b, a)

    swapped("shared_baseline", [(X0, P0)])
    bot_models = {}
    for seed in (2, 3):
        a, b, c = f"AI_SkillCrackA{seed}", f"AI_PhysDodgeB{seed}", f"AI_SkillUnlockC{seed}"
        skill = tuple(f"AI_SkillDuelD{seed}_{generation}" for generation in GENERATIONS)
        phys = tuple(f"AI_PhysDuelD{seed}_{generation}" for generation in GENERATIONS)
        swapped(f"s{seed}_cross", [(a, P0), (b, X0), (c, P0), (c, X0)])
        swapped(f"s{seed}_duel_matrix", product(skill, phys))
        swapped(f"s{seed}_duel_vs_sources", [*product(skill, (P0,)), *product(phys, (X0,))])
        swapped(f"s{seed}_duel_lineage", [(skill[-1], X0), (phys[-1], P0)])
        bot_models[seed] = (a, b, c, skill[-1], phys[-1])

    for group, models in (("shared_bots", (X0, P0)), *(
        (f"s{seed}_bots", models) for seed, models in bot_models.items()
    )):
        for i, (model, bot) in enumerate(product(models, BOTS), 1):
            add(group, f"{group}_{i:02d}", "bot", 200, model, bot)
    return cells


def write_cells(path):
    with path.open("x", encoding="utf-8", newline="") as stream:
        csv.writer(stream, delimiter="\t", lineterminator="\n").writerows(
            astuple(cell) for cell in make_cells()
        )


def validate_all(path, player):
    with path.open(encoding="utf-8-sig", newline="") as stream:
        cells = [Cell(index, group, pair, mode, int(games), a, b)
                 for index, group, pair, mode, games, a, b in csv.reader(stream, delimiter="\t")]
    assert cells == make_cells(), path
    ai = [cell for cell in cells if cell.mode == "ai"]
    bots = [cell for cell in cells if cell.mode == "bot"]
    assert len(cells) == 170 and len(ai) == 122 and len(bots) == 48
    assert len({(cell.p1, cell.p2) for cell in cells}) == len(cells)
    for first, second in zip(ai[::2], ai[1::2]):
        assert first.pair == second.pair and (first.p1, first.p2) == (second.p2, second.p1)
        assert first.games == second.games == 100 and first.p1 != first.p2
    assert all(cell.games == 200 for cell in bots)
    for cell in cells:
        command = cell_command(cell, player, Path("raw") / f"{cell.index}.log")
        validate_command(command, cell)
        print(f"COMMAND_GATE cell={cell.index} PASS {list2cmdline(command)}")
    print("CELL_GATE=PASS rows=170 ai_pairs=61 seat_runs=122 bot_runs=48 total_games=21800 "
          "seed2_ai_pairs=30 seed3_ai_pairs=30 shared_ai_pairs=1 seed2_bots=20 seed3_bots=20 shared_bots=8")
    return cells


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("mode", choices=("cells", "validate", "run"))
    parser.add_argument("--cells", type=Path, required=True)
    parser.add_argument("--player", type=Path, default=EXP / "builds" / "env_cross_final_s23" / "RagdollTrain.exe")
    parser.add_argument("--output", type=Path, default=EXP / "logs" / "stage2_s23")
    args = parser.parse_args()
    if args.mode == "cells":
        write_cells(args.cells)
    if args.mode == "run":
        run(args.cells, args.output, args.player, validator=validate_all, gpu_script="cross_eval_s23.ps1")
    else:
        validate_all(args.cells, args.player)


if __name__ == "__main__":
    main()
