from argparse import ArgumentParser
from copy import deepcopy
from itertools import product
from pathlib import Path

import torch
from mlagents.trainers.settings import NetworkSettings
from mlagents.trainers.torch_entities.networks import SimpleActor, ValueNetwork
from mlagents_envs.base_env import ActionSpec, DimensionProperty, ObservationSpec, ObservationType


POLICY = "Policy"
CRITIC = "Optimizer:critic"
OPTIMIZER = "Optimizer:value_optimizer"
BASE_OBS = 40
SKILL_OBS = 45
BASE_BRANCHES = (9, 2, 2, 2, 2, 3)
SKILL_BRANCHES = BASE_BRANCHES + (2, 2)
FIRST_WEIGHT = "network_body._body_endoder.seq_layers.0.weight"
NORMALIZER = "network_body.observation_encoder.processors.0.normalizer"
METADATA = {
    "version_number",
    "is_continuous_int_deprecated",
    "continuous_act_size_vector",
    "discrete_act_size_vector",
    "act_size_vector_deprecated",
    "memory_size_vector",
}
SKILLS = ("self_stun", "opponent_stun", "opponent_headbutting", "headbutt_ready", "punch_ready")


def load(path):
    return torch.load(path, map_location="cpu", weights_only=True)


def graft_module(base, template, bias):
    graft = deepcopy(template)
    for key, target in graft.items():
        if key in METADATA:
            continue
        if ".branches.6." in key or ".branches.7." in key:
            target.zero_()
            if key.endswith(".bias"):
                target[1] = bias
            continue
        source = base[key]
        if key == FIRST_WEIGHT:
            target[:, :BASE_OBS].copy_(source)
            target[:, BASE_OBS:].zero_()
        elif key.endswith(".running_mean"):
            target[:BASE_OBS].copy_(source)
        elif key.endswith(".running_variance"):
            steps_key = key.removesuffix(".running_variance") + ".normalization_steps"
            target[:BASE_OBS].copy_(source)
            target[BASE_OBS:].copy_(
                template[key][BASE_OBS:] / template[steps_key] * base[steps_key]
            )
        else:
            target.copy_(source)
    return graft


def make_networks(checkpoint, observation_count, branches):
    spec = ObservationSpec(
        shape=(observation_count,),
        dimension_property=(DimensionProperty.NONE,),
        observation_type=ObservationType.DEFAULT,
        name="VectorSensor",
    )
    settings = NetworkSettings(hidden_units=256, num_layers=2, normalize=True)
    policy = SimpleActor([spec], settings, ActionSpec.create_discrete(branches)).cpu().eval()
    critic = ValueNetwork(["extrinsic"], [spec], settings).cpu().eval()
    policy.load_state_dict(checkpoint[POLICY], strict=True)
    critic.load_state_dict(checkpoint[CRITIC], strict=True)
    return policy, critic


def branch_logits(actor, obs):
    encoding, _ = actor.network_body([obs])
    return [branch(encoding) for branch in actor.action_model._discrete_distribution.branches]


def verify(base, template, graft, bias):
    p0, c0 = make_networks(base, BASE_OBS, BASE_BRANCHES)
    p1, c1 = make_networks(graft, SKILL_OBS, SKILL_BRANCHES)
    px, cx = make_networks(template, SKILL_OBS, SKILL_BRANCHES)
    gen = torch.Generator().manual_seed(1207)
    state = base[POLICY]
    mean = state[f"{NORMALIZER}.running_mean"]
    std = (state[f"{NORMALIZER}.running_variance"] / state[f"{NORMALIZER}.normalization_steps"]).sqrt()
    obs = mean + torch.empty(256, BASE_OBS, device="cpu").uniform_(-3.0, 3.0, generator=gen) * std
    extras = torch.tensor(list(product((0.0, 1.0), repeat=5)), device="cpu").repeat(8, 1)
    grown = torch.cat((obs, extras), dim=1)
    logits0 = branch_logits(p0, obs)
    logits1 = branch_logits(p1, grown)
    errors = [(a - b).abs().max().item() for a, b in zip(logits0, logits1)]
    values0, _ = c0([obs])
    values1, _ = c1([grown])
    value_error = (values0["extrinsic"] - values1["extrinsic"]).abs().max().item()
    print(f"LOGITS max_abs_diff={errors} samples={len(obs)} tolerance=1e-5")
    print(f"VALUE max_abs_diff={value_error:.10g} samples={len(obs)} tolerance=1e-5")
    print(f"NEW_BRANCHES b={bias} logits6={logits1[6][0].tolist()} "
          f"logits7={logits1[7][0].tolist()} p_press={logits1[6][0].softmax(0)[1].item():.9f}")
    assert max(*errors, value_error) <= 1e-5, "P0 outputs changed"

    gauge_values = (0.0, 0.5, 0.95, 1.0)
    skill_inputs = torch.tensor(
        list(product(gauge_values, gauge_values, (0.0, 1.0), (0.0, 1.0), (0.0, 1.0))),
        device="cpu",
    )
    sample = torch.zeros(len(skill_inputs), SKILL_OBS, device="cpu")
    sample[:, BASE_OBS:] = skill_inputs
    midrange = (skill_inputs[:, :2] <= 0.5).all(dim=1)
    high_probe = (skill_inputs == skill_inputs.new_tensor([0.95, 0.95, 0, 0, 0])).all(dim=1)
    for label, network, reference in ((POLICY, p1, px), (CRITIC, c1, cx)):
        graft_norm = network.network_body.observation_encoder.processors[0].normalizer
        source_norm = reference.network_body.observation_encoder.processors[0].normalizer
        actual = graft_norm(sample)[:, BASE_OBS:]
        expected = source_norm(sample)[:, BASE_OBS:]
        max_diff = (actual - expected).abs().max().item()
        clipped = (actual[midrange].abs() >= 5).sum(dim=0).tolist()
        print(f"NORMALIZATION {label} X0_max_abs_diff={max_diff:.10g} "
              f"samples={len(sample)} tolerance=1e-5")
        print(f"NORMALIZATION {label} 0_or_0.5_rows={int(midrange.sum())} "
              f"max_abs={actual[midrange].abs().max().item():.9f} "
              f"saturation_by_field={dict(zip(SKILLS, clipped))}")
        print(f"NORMALIZATION {label} gauge=0.95 flags=0 "
              f"graft={actual[high_probe][0].tolist()} X0={expected[high_probe][0].tolist()}")
        assert max_diff <= 1e-5, f"{label}: normalization differs from X0"
        assert not any(clipped), f"{label}: normalization saturates at gauge 0 or 0.5"


def main():
    parser = ArgumentParser()
    parser.add_argument("--results", type=Path, default=Path("results"))
    args = parser.parse_args()
    base = load(args.results / "src_defend_pure" / "Fighter" / "checkpoint.pt")
    template = load(args.results / "src_skill_exploit_s2" / "Fighter" / "checkpoint.pt")
    graft = deepcopy(template)
    del graft[OPTIMIZER]
    bias = -3.0
    for name in (POLICY, CRITIC):
        graft[name] = graft_module(base[name], template[name], bias)

    with torch.inference_mode():
        verify(base, template, graft, bias)
    output = args.results / "graft_c" / "Fighter" / "checkpoint.pt"
    output.parent.mkdir(parents=True, exist_ok=True)
    with output.open("xb") as stream:
        torch.save(graft, stream)
    print(f"GRAFT_VERIFICATION=PASS output={output} keys={list(graft)}")


if __name__ == "__main__":
    main()
