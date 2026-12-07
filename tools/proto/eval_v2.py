#!/usr/bin/env python3
"""
v2 모델 정량 평가 스크립트 (고정 봇 4종 + AI vs AI 맞대결).
- .onnx (ML-Agents) 및 .pt (CustomPPO, Mamba 등 recurrent 포함) 모두 지원
- 다중 경기장(-arenas 25) 병렬 실행으로 100판 ~5-10초 컷
"""
import argparse, os, sys, time
import numpy as np
from mlagents_envs.environment import UnityEnvironment
from mlagents_envs.base_env import ActionTuple
from mlagents_envs.side_channel.engine_configuration_channel import EngineConfigurationChannel
from mlagents_envs.side_channel.stats_side_channel import StatsSideChannel

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))


class OnnxPolicy:
    def __init__(self, path, det):
        import onnxruntime as ort
        self.sess = ort.InferenceSession(path, providers=["CPUExecutionProvider"])
        self.mask_dim = self.sess.get_inputs()[1].shape[1]
        self.out_name = "deterministic_discrete_actions" if det else "discrete_actions"
        self.uses_moves = False

    def reset_agents(self, agent_ids):
        pass

    def act(self, agent_ids, obs_np):
        if len(agent_ids) == 0:
            return np.zeros((0, 0), dtype=np.int32)
        masks = np.ones((obs_np.shape[0], self.mask_dim), dtype=np.float32)
        return self.sess.run([self.out_name], {"obs_0": obs_np, "action_masks": masks})[0].astype(np.int32)


class TorchPolicy:
    def __init__(self, path, det):
        import torch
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
        self.is_recurrent = getattr(self.model, "is_recurrent", False)
        self.state_by_id = {}

    def reset_agents(self, agent_ids):
        if not self.is_recurrent:
            return
        for aid in agent_ids:
            self.state_by_id.pop(int(aid), None)

    def act(self, agent_ids, obs_np):
        if len(agent_ids) == 0:
            return np.zeros((0, 0), dtype=np.int32)
        torch = self.torch
        obs_norm = self.obs_rms.normalize(obs_np)
        obs_t = torch.from_numpy(obs_norm).to(self.device)
        n = obs_t.shape[0]
        if self.is_recurrent:
            zero_one = self.model.init_state(1, self.device)
            states = [self.state_by_id.get(int(aid), zero_one) for aid in agent_ids]
            st = torch.cat(states, dim=0)
        else:
            st = self.model.init_state(n, self.device)
        with torch.no_grad():
            acts_t, _, _, new_st = self.model.act_step(obs_t, st, deterministic=self.det)
        if self.is_recurrent and new_st is not None:
            for i, aid in enumerate(agent_ids):
                self.state_by_id[int(aid)] = new_st[i:i+1].detach()
        return acts_t.cpu().numpy().astype(np.int32)


def load_policy(path, det):
    return TorchPolicy(path, det) if path.endswith(".pt") else OnnxPolicy(path, det)


def run_eval(env_path, model_a_path, opp_spec, episodes, arenas, goal_obs, moves, port, det, seed):
    pol_a = load_policy(model_a_path, det)
    is_pvp = os.path.exists(opp_spec)
    pol_b = load_policy(opp_spec, det) if is_pvp else None
    uses_moves = (1 if pol_a.uses_moves else 0) if moves < 0 else moves

    eng_ch = EngineConfigurationChannel()
    stats_ch = StatsSideChannel()
    extra = [
        "-arenas", str(arenas), "-stage", "rooftop",
        "-shaping", "0", "-pbrs", "0", "-wallCur", "0",
        "-goalObs", str(goal_obs), "-moves", str(uses_moves), "-mutualFall", "-0.5",
        "-selfplay", "1.0" if is_pvp else "0",
    ]
    if not is_pvp and opp_spec.lower() != "mix":
        extra += ["-bot", opp_spec]

    env = UnityEnvironment(
        file_name=env_path, base_port=port, seed=seed,
        no_graphics=True, side_channels=[eng_ch, stats_ch], additional_args=extra,
        log_folder="/tmp/mlagents_eval_logs",
    )
    eng_ch.set_configuration_parameters(time_scale=30.0, target_frame_rate=-1)
    env.reset()

    bnames = sorted(env.behavior_specs.keys())
    b0 = [b for b in bnames if "team=0" in b][0] if any("team=0" in b for b in bnames) else bnames[0]
    b1 = [b for b in bnames if "team=1" in b][0] if is_pvp else None

    ep = 0
    wins = losses = mutuals = timeouts = 0
    step_counts = {}
    ep_lens = []
    t0 = time.time()

    try:
        while ep < episodes:
            dec0, term0 = env.get_steps(b0)
            if len(term0) > 0:
                pol_a.reset_agents(term0.agent_id)
                for idx, aid in enumerate(term0.agent_id):
                    if ep >= episodes:
                        break
                    r = float(term0.reward[idx])
                    ep += 1
                    ep_lens.append(step_counts.pop(int(aid), 0) * 0.05)
                    if r > 0.5:
                        wins += 1
                    elif r < -0.7:
                        losses += 1
                    elif r < -0.3:
                        mutuals += 1
                    else:
                        timeouts += 1
            if len(dec0) > 0:
                for aid in dec0.agent_id:
                    step_counts[int(aid)] = step_counts.get(int(aid), 0) + 1
                obs0 = dec0.obs[0].astype(np.float32)
                act0 = pol_a.act(dec0.agent_id, obs0)
                env.set_actions(b0, ActionTuple(discrete=act0))

            if b1 is not None:
                dec1, term1 = env.get_steps(b1)
                if len(term1) > 0:
                    pol_b.reset_agents(term1.agent_id)
                if len(dec1) > 0:
                    obs1 = dec1.obs[0].astype(np.float32)
                    act1 = pol_b.act(dec1.agent_id, obs1)
                    env.set_actions(b1, ActionTuple(discrete=act1))

            env.step()
    finally:
        env.close()

    dt = time.time() - t0
    avg_len = float(np.mean(ep_lens)) if ep_lens else 0.0
    return {
        "n": ep, "win": wins, "loss": losses, "mutual": mutuals, "timeout": timeouts,
        "win_pct": 100.0 * wins / max(ep, 1),
        "loss_pct": 100.0 * losses / max(ep, 1),
        "mut_pct": 100.0 * mutuals / max(ep, 1),
        "to_pct": 100.0 * timeouts / max(ep, 1),
        "avg_len": avg_len, "sec": dt,
    }


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--env", default=os.path.expanduser("~/remote/rf-proto/env_v2/ProtoTrain_v2.x86_64"))
    ap.add_argument("--model", required=True)
    ap.add_argument("--opp", required=True, help="Fsm|Spam|Grab|Random|mix or path to opponent model")
    ap.add_argument("--episodes", type=int, default=100)
    ap.add_argument("--arenas", type=int, default=25)
    ap.add_argument("--goalObs", type=int, default=1)
    ap.add_argument("--moves", type=int, default=-1)
    ap.add_argument("--port", type=int, default=5300)
    ap.add_argument("--seed", type=int, default=100)
    ap.add_argument("--det", action="store_true")
    ap.add_argument("--label", default="")
    args = ap.parse_args()

    res = run_eval(args.env, args.model, args.opp, args.episodes, args.arenas,
                   args.goalObs, args.moves, args.port, args.det, args.seed)
    lbl = args.label or f"{os.path.basename(os.path.dirname(args.model))} vs {args.opp}"
    print(f"{lbl:<42} | W={res['win']:3d} ({res['win_pct']:5.1f}%) | L={res['loss']:3d} ({res['loss_pct']:5.1f}%) | Mut={res['mutual']:2d} | TO={res['timeout']:2d} | len={res['avg_len']:4.1f}s ({res['sec']:.1f}s)", flush=True)


if __name__ == "__main__":
    main()
