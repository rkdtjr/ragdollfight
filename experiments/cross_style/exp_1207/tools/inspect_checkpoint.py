from pathlib import Path

import onnx
import torch

for name, obs, expected_branches, steps_expected in (
    ("src_defend_pure", 40, (9, 2, 2, 2, 2, 3), 4_000_060),
    ("src_skill_exploit_s2", 45, (9, 2, 2, 2, 2, 3, 2, 2), 4_000_110),
):
    folder = Path("results") / name
    checkpoint = torch.load(folder / "Fighter" / "checkpoint.pt", map_location="cpu", weights_only=False)
    print(f"{name}: top-level {list(checkpoint)}; global_step={checkpoint['global_step']}")
    assert set(checkpoint) == {"Policy", "global_step", "Optimizer:value_optimizer", "Optimizer:critic"}
    graph = onnx.load(folder / "Fighter.onnx").graph
    dimensions = lambda item: [d.dim_value for d in item.type.tensor_type.shape.dim]
    in_shapes = {x.name: dimensions(x) for x in graph.input}
    out_shapes = {x.name: dimensions(x) for x in graph.output}
    print(f"  ONNX inputs={in_shapes} outputs={out_shapes}")
    vector_shapes = [value[-1] for key, value in in_shapes.items() if key.startswith("obs_")]
    assert vector_shapes == [obs] and out_shapes["discrete_actions"][-1] == len(expected_branches)
    for module in ("Policy", "Optimizer:critic"):
        state = checkpoint[module]
        for key, value in state.items():
            print(f"  {module}.{key} shape={tuple(value.shape)}")
        weights, = [key for key in state if key.endswith("seq_layers.0.weight")]
        assert state[weights].shape == (256, obs)
        normers = sorted(key.removesuffix(".normalization_steps") for key in state
                         if key.endswith(".normalization_steps"))
        assert len(normers) == 2, normers
        for field in ("running_mean", "running_variance", "normalization_steps"):
            assert torch.equal(*(state[f"{norm}.{field}"] for norm in normers)), field
        norm = normers[0]
        mean = state[f"{norm}.running_mean"]
        variance = state[f"{norm}.running_variance"]
        assert mean.shape == variance.shape == (obs,)
        normalization_steps = state[f"{norm}.normalization_steps"].item()
        print(f"  {module} normalization_steps={normalization_steps} alias_equal=True")
        if module == "Policy":
            assert normalization_steps == steps_expected
        if obs == 45:
            print(f"  {module} mean[40:45]={mean[40:].tolist()}")
            print(f"  {module} variance_sum[40:45]={variance[40:].tolist()}")
            print(f"  {module} std[40:45]={(variance[40:] / normalization_steps).sqrt().tolist()}")
        if module == "Policy":
            branches = tuple(state[key].shape[0] for key in sorted(state)
                             if ".branches." in key and key.endswith(".bias"))
            print(f"  Policy branches={branches}")
            assert branches == expected_branches
print("CHECKPOINT_INVENTORY=PASS")
