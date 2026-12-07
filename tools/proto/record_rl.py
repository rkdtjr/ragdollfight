#!/usr/bin/env python3
"""
ProtoFighter ONNX 또는 Custom PyTorch(.pt) 모델을 풀 옥상(-stage rooftop)에서 N판 실행·녹화하고 MP4로 인코딩한다.
사용:
  xvfb-run -a python record_rl.py --model ~/remote/rf-proto/ml_results/exp_1_wallcur_s1/ProtoFighter.onnx \
    --out ~/remote/rf-proto/rl_exp1_5ep.mp4 --episodes 5 --bot Fsm --goalObs 0 --port 5095
  xvfb-run -a python record_rl.py --model ~/remote/rf-proto/ml_results/ab_mamba_sep_s1/ProtoFighter.pt \
    --out ~/remote/rf-proto/rl_mamba_sep_5ep.mp4 --episodes 5 --bot Fsm --goalObs 0 --port 5096
"""
import argparse, os, shutil, subprocess, sys
import numpy as np
from mlagents_envs.environment import UnityEnvironment
from mlagents_envs.base_env import ActionTuple
from mlagents_envs.side_channel.engine_configuration_channel import EngineConfigurationChannel
from mlagents_envs.side_channel.stats_side_channel import StatsSideChannel


class OnnxPolicy:
    def __init__(self, path, det):
        import onnxruntime as ort
        self.sess = ort.InferenceSession(path, providers=["CPUExecutionProvider"])
        self.mask_dim = self.sess.get_inputs()[1].shape[1]
        self.out_name = "deterministic_discrete_actions" if det else "discrete_actions"

    def reset(self):
        pass

    def act(self, obs_np):
        masks = np.ones((obs_np.shape[0], self.mask_dim), dtype=np.float32)
        return self.sess.run([self.out_name], {"obs_0": obs_np, "action_masks": masks})[0].astype(np.int32)


class TorchPolicy:
    def __init__(self, path, det):
        import torch
        sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
        from ppo_custom import ProtoActorCritic, RunningMeanStd, OBS_DIM, ACTION_BRANCHES_BASE, ACTION_BRANCHES_MOVES
        self.torch = torch
        self.det = det
        self.device = torch.device("cuda" if torch.cuda.is_available() else "cpu")
        ckpt = torch.load(path, map_location=self.device, weights_only=False)
        saved_args = ckpt.get("args", {})
        backbone = ckpt.get("backbone", saved_args.get("backbone", "mlp"))
        d_model = int(saved_args.get("d_model", ckpt.get("d_model", 256)))
        sep_critic = bool(
            ckpt.get("separate_critic", saved_args.get("separate_critic", False))
            or any(k.startswith("critic_backbone.") for k in ckpt["model"])
        )
        self.uses_moves = bool(ckpt.get("moves", False))
        act_branches = ckpt.get("action_branches", ACTION_BRANCHES_MOVES if self.uses_moves else ACTION_BRANCHES_BASE)
        self.model = ProtoActorCritic(
            backbone, OBS_DIM, d_model, separate_critic=sep_critic, action_branches=act_branches
        ).to(self.device)
        self.model.load_state_dict(ckpt["model"])
        self.model.eval()
        self.obs_rms = RunningMeanStd((OBS_DIM,))
        if "obs_rms" in ckpt:
            self.obs_rms.load_state_dict(ckpt["obs_rms"])
        self.state = None
        print(f"[RecordRL] Loaded Torch checkpoint: backbone={backbone} d_model={d_model} sepCritic={sep_critic} moves={self.uses_moves} device={self.device}")

    def reset(self):
        self.state = None

    def act(self, obs_np):
        torch = self.torch
        obs_norm = self.obs_rms.normalize(obs_np)
        obs_t = torch.from_numpy(obs_norm).to(self.device)
        if self.state is None or self.state.shape[0] != obs_t.shape[0]:
            self.state = self.model.init_state(obs_t.shape[0], self.device)
        with torch.no_grad():
            acts_t, _, _, self.state = self.model.act_step(obs_t, self.state, deterministic=self.det)
        return acts_t.cpu().numpy().astype(np.int32)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--env", default=os.path.expanduser("~/remote/rf-proto/env/ProtoTrain.x86_64"))
    ap.add_argument("--model", required=True)
    ap.add_argument("--opp", default="", help="optional opponent model (.pt/.onnx) for AI vs AI recording")
    ap.add_argument("--out", required=True)
    ap.add_argument("--episodes", type=int, default=5)
    ap.add_argument("--bot", default="mix", help="Fsm|Spam|Grab|Random|mix")
    ap.add_argument("--goalObs", type=int, default=0)
    ap.add_argument("--moves", type=int, default=-1, help="-1: auto from .pt checkpoint (0 for .onnx)")
    ap.add_argument("--port", type=int, default=5095)
    ap.add_argument("--seed", type=int, default=42)
    ap.add_argument("--det", action="store_true", help="use deterministic actions")
    args = ap.parse_args()

    rec_dir = os.path.splitext(args.out)[0] + "_frames"
    if os.path.exists(rec_dir):
        shutil.rmtree(rec_dir)
    os.makedirs(rec_dir, exist_ok=True)

    policy = TorchPolicy(args.model, args.det) if args.model.endswith(".pt") else OnnxPolicy(args.model, args.det)
    is_pvp = bool(args.opp)
    opp_policy = (TorchPolicy(args.opp, args.det) if args.opp.endswith(".pt") else OnnxPolicy(args.opp, args.det)) if is_pvp else None
    uses_moves = (1 if getattr(policy, "uses_moves", False) else 0) if args.moves < 0 else args.moves

    eng_ch = EngineConfigurationChannel()
    stats_ch = StatsSideChannel()
    extra = [
        "-arenas", "1", "-stage", "rooftop",
        "-shaping", "0", "-pbrs", "0", "-wallCur", "0",
        "-goalObs", str(args.goalObs), "-moves", str(uses_moves), "-mutualFall", "-0.5",
        "-selfplay", "1.0" if is_pvp else "0",
        "-skin", "1", "-recordDir", rec_dir, "-recordFrames", "10000",
    ]
    if not is_pvp and args.bot.lower() != "mix":
        extra += ["-bot", args.bot]

    env = UnityEnvironment(
        file_name=args.env,
        base_port=args.port,
        seed=args.seed,
        no_graphics=False,
        side_channels=[eng_ch, stats_ch],
        additional_args=extra,
    )
    eng_ch.set_configuration_parameters(time_scale=10.0, target_frame_rate=-1)
    env.reset()

    bnames = sorted(env.behavior_specs.keys())
    bname = [b for b in bnames if "team=0" in b][0] if any("team=0" in b for b in bnames) else bnames[0]
    bname_opp = [b for b in bnames if "team=1" in b][0] if is_pvp else None
    ep = 0
    ep_steps = 0
    ep_rew = 0.0
    total_steps = 0
    wins = losses = draws = 0
    opp_lbl = os.path.basename(os.path.dirname(args.opp)) if is_pvp else args.bot
    print(f"[RecordRL] model={os.path.basename(os.path.dirname(args.model))} vs {opp_lbl} goalObs={args.goalObs} det={args.det}")

    try:
        while ep < args.episodes:
            dec, term = env.get_steps(bname)
            if len(term) > 0:
                r = float(term.reward[0])
                ep_rew += r
                ep += 1
                sec = ep_steps * 0.05
                # 순수 승패: +1 근처 = Win, -1 근처 = Loss, -0.5 근처 = Mutual, 0 근처 = Timeout
                if r > 0.5:
                    res = "WIN"; wins += 1
                elif r < -0.7:
                    res = "LOSS"; losses += 1
                elif r < -0.3:
                    res = "MUTUAL"; draws += 1
                else:
                    res = "TIMEOUT"; draws += 1
                print(f"  Ep #{ep}: {res:7s} len={sec:5.2f}s termR={r:+.2f} cumR={ep_rew:+.2f} (t_vid={total_steps*0.05:5.1f}s)")
                ep_steps = 0
                ep_rew = 0.0
                policy.reset()
                if opp_policy is not None:
                    opp_policy.reset()
                if ep >= args.episodes:
                    break
            if len(dec) > 0:
                obs = dec.obs[0].astype(np.float32)
                ep_rew += float(dec.reward[0])
                act = policy.act(obs)
                env.set_actions(bname, ActionTuple(discrete=act))
                ep_steps += 1
                total_steps += 1
            if bname_opp is not None:
                dec1, term1 = env.get_steps(bname_opp)
                if len(term1) > 0:
                    opp_policy.reset()
                if len(dec1) > 0:
                    obs1 = dec1.obs[0].astype(np.float32)
                    act1 = opp_policy.act(obs1)
                    env.set_actions(bname_opp, ActionTuple(discrete=act1))
            env.step()
    finally:
        env.close()

    n_frames = len([f for f in os.listdir(rec_dir) if f.endswith(".png")])
    print(f"[RecordRL] Summary: {wins}W / {losses}L / {draws}D over {ep} eps, frames={n_frames}")
    cmd = [
        "ffmpeg", "-loglevel", "error", "-y", "-framerate", "25",
        "-i", os.path.join(rec_dir, "f%04d.png"),
        "-c:v", "libx264", "-profile:v", "main", "-pix_fmt", "yuv420p",
        "-movflags", "+faststart", args.out,
    ]
    subprocess.run(cmd, check=True)
    print(f"[RecordRL] Saved -> {args.out}")

if __name__ == "__main__":
    main()
