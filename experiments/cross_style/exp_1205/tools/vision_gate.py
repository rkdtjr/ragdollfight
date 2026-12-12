
from importlib.util import find_spec
from pathlib import Path
import sys

import numpy as np
from mlagents_envs.base_env import ActionTuple
from mlagents_envs.environment import UnityEnvironment

def describe(step, frame):
    red, green, blue = np.moveaxis(frame, -1, 0)
    magenta = (red > 0.8) & (green < 0.2) & (blue > 0.8)
    print(
        f"OBS step={step} frame=curr shape={frame.shape} dtype={frame.dtype} "
        f"min={frame.min():.8g} max={frame.max():.8g} mean={frame.mean():.8g} "
        f"std={frame.std():.8g} magenta_ratio={magenta.mean():.8g} "
        f"blue_count={np.count_nonzero(blue > red + 0.15)} "
        f"red_count={np.count_nonzero(red > blue + 0.15)}",
        flush=True,
    )

def save_frame(directory, step, frame):
    rgb = np.rint(np.clip(frame, 0.0, 1.0) * 255).astype(np.uint8)
    if find_spec("PIL") is not None:
        from PIL import Image
        path = directory / f"step{step}_curr.png"
        Image.fromarray(rgb).save(path)
    else:
        path = directory / f"step{step}_curr.ppm"
        with path.open("wb") as stream:
            stream.write(b"P6\n64 64\n255\n")
            stream.write(rgb.tobytes())
    print(f"IMAGE {path}", flush=True)

def describe_delta(label, first, second):
    change = np.abs(second.astype(np.float64) - first)
    print(
        f"FRAME_DELTA {label} L1={change.sum():.10g} "
        f"mean_abs={change.mean():.10g} max_abs={change.max():.10g} "
        f"frozen={change.max() == 0}",
        flush=True,
    )

def main(exe):
    output = Path(__file__).resolve().parent
    rng = np.random.default_rng(1205)
    current_frames = []
    env = UnityEnvironment(
        file_name=exe,
        additional_args=["-arenas", "1", "-vision", "1", "-batchmode"],
        no_graphics=False,
        base_port=5075,
        log_folder=str(output / "player_logs_b1"),
    )
    try:
        env.reset()
        behaviors = list(env.behavior_specs)
        print(f"BEHAVIORS {behaviors!r}", flush=True)
        if len(behaviors) != 1:
            raise RuntimeError(f"Expected one behavior, found {behaviors!r}")
        behavior = behaviors[0]
        spec = env.behavior_specs[behavior]
        print(f"OBS_SPECS {[item.shape for item in spec.observation_specs]}", flush=True)
        if not spec.observation_specs or spec.observation_specs[0].shape != (6, 64, 64):
            raise RuntimeError("obs[0] is not a 6 x 64 x 64 stacked visual observation")
        agent_id = None
        for step in range(5):
            decisions, _ = env.get_steps(behavior)
            if not len(decisions):
                raise RuntimeError(f"No decision agent at step {step}")
            if agent_id is None:
                agent_id = decisions.agent_id[0]
            row = decisions.agent_id_to_index[agent_id]
            frame = decisions.obs[0][row].copy()
            if frame.shape != (6, 64, 64) or not np.isfinite(frame).all():
                raise RuntimeError(f"Invalid frame shape or pixel values at step {step}")
            prev = frame[0:3].transpose(1, 2, 0)
            curr = frame[3:6].transpose(1, 2, 0)
            current_frames.append(curr)
            describe(step, curr)
            if step in (0, 4):
                save_frame(output, step, curr)
            if step == 4:
                describe_delta("step4_prev_vs_step4_curr", prev, curr)
            size = len(decisions)
            action_spec = spec.action_spec
            continuous = rng.uniform(-1, 1, (size, action_spec.continuous_size)).astype(np.float32)
            branches = np.array(action_spec.discrete_branches, dtype=np.int32)
            discrete = rng.integers(0, branches, size=(size, branches.size), dtype=np.int32) if branches.size else None
            env.set_actions(behavior, ActionTuple(continuous=continuous, discrete=discrete))
            env.step()
        describe_delta("step0_curr_vs_step4_curr", current_frames[0], current_frames[4])
    finally:
        env.close()

if __name__ == "__main__":
    main(sys.argv[1])
