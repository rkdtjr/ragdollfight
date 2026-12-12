import argparse
from dataclasses import dataclass
from decimal import Decimal
from itertools import product
import math
from pathlib import Path
import re
import subprocess
import sys


EXP = Path.cwd()
PLAYER = EXP / "builds" / "env_cross" / "RagdollTrain.exe"
BASE_FLAGS = ["-shaping", "1", "-mutualFall", "-0.5", "-rules", "stamina", "-skills", "1", "-botSkills", "1"]
BOTS = ("Rush", "Grab", "Random", "Fsm")
X0 = "AI_SkillExp2"
P0 = "AI_DefendP1"
DANGEROUS_LOG = re.compile(
    r"^.*(?:Exception:|failed to load model|model not found in Resources|"
    r"input shape mismatch|observation size mismatch|(?:expected|requires).*(?:observations|action branch)).*$",
    re.I | re.M,
)


@dataclass(frozen=True)
class Match:
    a: str
    b: str
    games: int = 200

    @property
    def label(self):
        return f"{self.a}_vs_{self.b}"

    @property
    def bot(self):
        return self.b in BOTS


@dataclass(frozen=True)
class Outcome:
    wins: int
    losses: int
    draws: int

    @property
    def n(self):
        return self.wins + self.losses + self.draws

    @property
    def score(self):
        return (self.wins - self.losses) / self.n

    @property
    def se(self):
        return math.sqrt(max(0, (self.wins + self.losses) / self.n - self.score**2) / (self.n - 1))

    def text(self):
        return f"W/L/D={self.wins}/{self.losses}/{self.draws} S={100 * self.score:+.3f}pp SE={100 * self.se:.3f}pp"


def evaluate(match, directory, frames=None):
    log = directory / f"{match.label}.log"
    if log.exists():
        raise FileExistsError(log)
    command = [
        str(PLAYER), "-batchmode", "-arenas", "1" if frames else "8",
        "-eval", str(match.games), "-model", match.a,
        "-bot" if match.bot else "-opponentModel", match.b,
        *BASE_FLAGS, "-timescale", "5" if frames else "20", "-logFile", str(log),
    ]
    if frames:
        command.extend(("-recordDir", str(frames), "-recordFrames", "30"))
    else:
        command.insert(2, "-nographics")
    for flag, expected in zip(BASE_FLAGS[::2], BASE_FLAGS[1::2]):
        assert command.count(flag) == 1 and command[command.index(flag) + 1] == expected
    assert "-learnerSkills" not in command and "-duel" not in command

    print("COMMAND", subprocess.list2cmdline(command))
    rc = subprocess.run(command, cwd=EXP, timeout=600).returncode
    print(f"PLAYER_EXIT={rc} MATCH={match.label}")
    if rc:
        if log.exists():
            print(log.read_text(encoding="utf-8", errors="replace")[-5000:])
        raise RuntimeError(f"Player exit {rc} for {match.label}")

    raw = log.read_text(encoding="utf-8", errors="replace")
    error = DANGEROUS_LOG.search(raw)
    assert not error, error.group() if error else None
    vs = match.b if match.bot else f"AI {match.b}"
    headers = re.findall(r"^\[Eval\] " + re.escape(f"{match.games} games, {match.a} vs {vs},")
                         + r" .*rules=Stamina .*bot\[.*\]$", raw, re.M)
    finals = list(re.finditer(
        rf"^\[Eval\] {match.games}/{match.games}\s+win (\d+) \([^)]*\)\s+loss (\d+)\s+draw (\d+) "
        r"\(mutualFall (\d+)\)\s+ringOutWin \d+\s+avgLen ([\d.]+)s$", raw, re.M,
    ))
    assert len(headers) == len(finals) == 1, f"Expected one header and final line in {log}"
    final = finals[0]
    round_result = Outcome(*map(int, final.groups()[:3]))
    assert round_result.n == match.games and int(final[4]) <= round_result.draws
    print(headers[0])
    print(final.group())
    lines = raw[final.end():].splitlines()[1:3]
    assert len(lines) == 2
    stats = []
    for side, line in enumerate(lines, 1):
        prefix = f"[EvalStats] side=P{side} played={match.games} "
        assert line.startswith(prefix), f"Expected {prefix}: {line}"
        values = dict(value.split("=") for value in line[len(prefix):].split())
        assert len(values) == 22
        stats.append({key: Decimal(value) for key, value in values.items()})
        print(line)
    print(f"OUTCOME {match.label} {round_result.text()}")
    return round_result, raw, stats


def compare(label, measured, reference, measured_se=None, reference_se=None):
    se1 = measured.se if measured_se is None else measured_se
    se0 = reference.se if reference_se is None else reference_se
    limit = 1.96 * math.hypot(se1, se0)
    delta = abs(measured.score - reference.score)
    passed = delta <= limit
    print(f"REGRESSION {label} measured {measured.text()} reference {reference.text()} "
          f"abs_delta={100 * delta:.3f}pp limit={100 * limit:.3f}pp "
          f"measured_SE={100 * se1:.3f}pp reference_SE={100 * se0:.3f}pp "
          f"{'PASS' if passed else 'FAIL'}")
    assert passed, f"Regression failed: {label}"


def verify_eval_stats(stats, raw):
    for dealt, taken in (("hbHit", "hbTaken"), ("punchHit", "punchTaken"), ("stunDealt", "stunTaken")):
        for suffix in ("perRound", "perSecond"):
            a, b = stats[0][f"{dealt}_{suffix}"], stats[1][f"{taken}_{suffix}"]
            print(f"IDENTITY P1.{dealt}_{suffix}={a} P2.{taken}_{suffix}={b} match={a == b}")
            assert a == b

    sys.path.insert(0, str(EXP.parent / "exp_1206" / "cache" / "tmp"))
    from stage234_eval import Match as LegacyMatch, result_row
    before = "\n".join(line for line in raw.splitlines() if not line.startswith("[EvalStats]"))
    match = LegacyMatch(2, "own_vs_base", X0, "AI_SkillBase2")
    with_stats = result_row(raw, match)
    without_stats = result_row(before, match)
    same = with_stats == without_stats
    print(f"LEGACY_PARSER unchanged={same} W={with_stats[2]['W']} L={with_stats[2]['L']} "
          f"D={with_stats[2]['D']} S={with_stats[2]['S_pct']}")
    assert same


def regression(directory):
    first, raw, stats = evaluate(Match(X0, "AI_SkillBase2"), directory)
    compare("X0_vs_SkillBase2", first, Outcome(156, 30, 14))
    verify_eval_stats(stats, raw)
    first, *_ = evaluate(Match(X0, P0, 100), directory)
    second, *_ = evaluate(Match(P0, X0, 100), directory)
    measured = Outcome(first.wins + second.losses, first.losses + second.wins, first.draws + second.draws)
    ref_a, ref_b = Outcome(28, 48, 24), Outcome(43, 35, 22)
    ref = Outcome(ref_a.wins + ref_b.losses, ref_a.losses + ref_b.wins, ref_a.draws + ref_b.draws)
    compare("X0_vs_P0_swapped", measured, ref, math.hypot(first.se, second.se) / 2,
            math.hypot(ref_a.se, ref_b.se) / 2)
    third, *_ = evaluate(Match("AI_SkillBase2", "Grab"), directory)
    compare("SkillBase2_vs_Grab", third, Outcome(193, 5, 2))
    print("REGRESSION_GATE=PASS")


def baselines(directory):
    for model in (X0, P0):
        scores = []
        for bot in BOTS:
            outcome, *_ = evaluate(Match(model, bot), directory)
            scores.append(outcome.score)
        print(f"BASELINE {model} 4bot_mean_S={100 * sum(scores) / len(scores):+.3f}pp")
    print("BASELINE_GATE=PASS")


def recording(directory):
    frames = EXP / "videos" / "stage0_frames"
    if frames.exists():
        raise FileExistsError(frames)
    evaluate(Match(X0, P0, 3), directory, frames=frames)
    # Unity writes RGB24 PNG; Pillow decodes the actual pixels rather than relying on file sizes.
    from PIL import Image, ImageStat
    pngs = sorted(frames.glob("*.png"))
    assert len(pngs) == 30, f"Expected 30 frames at {frames}, found {len(pngs)}"
    nonuniform = []
    for png in pngs:
        with Image.open(png) as image:
            # Per-channel variance detects a uniform frame regardless of its color.
            var = ImageStat.Stat(image.convert("RGB")).var
            good = max(var) > 0
            print(f"PNG {png.name} {image.width}x{image.height} rgb_pixel_variance={var} nonuniform={good}")
            nonuniform.append(good)
    print(f"PNG_GATE frames={len(pngs)} nonuniform={sum(nonuniform)}")
    assert all(nonuniform), "At least one recording frame was uniform"


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("mode", choices=("regression", "baselines", "recording"))
    args = parser.parse_args()
    directory = EXP / "logs" / args.mode
    directory.mkdir()
    {"regression": regression, "baselines": baselines, "recording": recording}[args.mode](directory)


if __name__ == "__main__":
    main()
