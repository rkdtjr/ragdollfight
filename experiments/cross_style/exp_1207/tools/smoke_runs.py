from dataclasses import dataclass
from pathlib import Path

EXP = Path.cwd()
BASE_FLAGS = ("-arenas", "8", "-shaping", "1", "-mutualFall", "-0.5", "-rules", "stamina", "-skills", "1", "-botSkills", "1")
PLAYER = EXP / "builds" / "env_cross" / "RagdollTrain"
BRANCHES = (9, 2, 2, 2, 2, 3)


@dataclass(frozen=True)
class Behavior:
    name: str
    model: str
    skills: bool


@dataclass(frozen=True)
class Run:
    source: str
    args: tuple
    behaviors: tuple


RUNS = {
    "smoke_a": Run("src_skill_exploit_s2", ("-opponentModel", "AI_DefendP1"),
                   (Behavior("Fighter", "AI_SkillSmokeA1", True),)),
    "smoke_b": Run("src_defend_pure", ("-opponentModel", "AI_SkillExp2", "-learnerSkills", "0"),
                   (Behavior("Fighter", "AI_PhysSmokeB1", False),)),
    "smoke_c": Run("graft_c", ("-opponentModel", "AI_SkillExp2"),
                   (Behavior("Fighter", "AI_SkillSmokeC1", True),)),
    "smoke_d": Run("duel_init", ("-duel", "1"),
                   (Behavior("FighterSkill", "AI_SkillSmokeD1", True), Behavior("FighterPhys", "AI_PhysSmokeD1", False))),
    "smoke_bot": Run("", (), (Behavior("Fighter", "AI_SkillSmokeBot1", True),)),
}


def verify_flags(flags, run_id):
    assert len(flags) % 2 == 0
    parsed = dict(zip(flags[::2], flags[1::2]))
    assert len(parsed) * 2 == len(flags), f"Duplicate flags: {flags}"
    required_args = BASE_FLAGS + RUNS[run_id].args
    assert parsed == dict(zip(required_args[::2], required_args[1::2])), (run_id, flags)
