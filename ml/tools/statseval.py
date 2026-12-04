"""행동 통계 + (선택) 녹화. 사용: statseval.py name model bot rules games exe [추가 인자...]
40차원 숫자 입력 모델의 관측 값으로 매 판단마다 행동을 센다 (관측 순서는 FighterAgent.CollectObservations).
"""
import json, os, sys
import numpy as np
import onnxruntime as ort
from mlagents_envs.base_env import ActionTuple
from mlagents_envs.environment import UnityEnvironment
from mlagents_envs.side_channel.engine_configuration_channel import EngineConfigurationChannel
from mlagents_envs.side_channel.stats_side_channel import StatsSideChannel

name, model, bot, rules, N, exe = sys.argv[1], sys.argv[2], sys.argv[3], sys.argv[4], int(sys.argv[5]), sys.argv[6]
extra = sys.argv[7:]
graphics = any(x in extra for x in ('-vision', '-recordDir'))
sess = ort.InferenceSession(model, providers=['CPUExecutionProvider'])
obs_names = sorted(i.name for i in sess.get_inputs() if i.name.startswith('obs_'))
eng, stats = EngineConfigurationChannel(), StatsSideChannel()
env = UnityEnvironment(os.path.join(os.environ.get('RAGDOLL_BUILD_DIR', os.path.join(os.environ['LOCALAPPDATA'], 'ragdollfight')), exe, 'RagdollTrain'), worker_id=0, base_port=5065, seed=505,
                       no_graphics=not graphics, side_channels=[eng, stats], timeout_wait=120,
                       additional_args=['-arenas', '8', '-rules', rules, '-bot', bot] + extra)
eng.set_configuration_parameters(time_scale=20)
rec = {k: [] for k in ('Match/Win', 'Match/Loss', 'Match/MutualFall', 'Match/Length')}
prev_hold = {}
acc = {k: 0.0 for k in ('oppHigh', 'holdOppHigh', 'grabStartsOppHigh', 'oppJumpAir', 'holdOppJumpAir', 'grabStartsOppJumpAir', 'oppAir', 'holdOppAir', 'grabStarts', 'grabStartsOppAir', 'n', 'holding', 'held', 'oppLifted', 'meLifted', 'jump', 'armUp', 'armDown', 'aimOpp', 'still', 'hanging', 'dist', 'myEdge', 'oppEdge', 'stamina', 'airborne')}
try:
    env.reset()
    beh = list(env.behavior_specs)[0]
    spec = env.behavior_specs[beh]
    while len(rec['Match/Win']) < N:
        dec, _ = env.get_steps(beh)
        if len(dec):
            masks = np.ones((len(dec), sum(spec.action_spec.discrete_branches)), dtype=np.float32)
            feed = {'action_masks': masks}
            for k, o in zip(obs_names, dec.obs):
                feed[k] = o.astype(np.float32)
            a = sess.run(['discrete_actions'], feed)[0].astype(np.int32)
            env.set_actions(beh, ActionTuple(discrete=a))
            o = dec.obs[0]
            if o.shape[1] == 40:
                acc['n'] += len(o)
                hold = (o[:, 15] > .5) | (o[:, 17] > .5)
                oppAir = o[:, 33] < .5
                oppJumpAir = oppAir & (o[:, 36] < .5)   # 공중이지만 들린 상태는 아님 (점프·튕겨 오름)
                acc['oppJumpAir'] += float(oppJumpAir.sum())
                oppHigh = (o[:, 20] * 5 > 0.3) & (o[:, 36] < .5)   # 상대 엉덩이가 내 엉덩이보다 0.3 m 이상 높고 들린 상태는 아님
                acc['oppHigh'] += float(oppHigh.sum())
                acc['holdOppHigh'] += float((hold & oppHigh).sum())
                acc['holdOppJumpAir'] += float((hold & oppJumpAir).sum())
                acc['oppAir'] += float(oppAir.sum())
                acc['holdOppAir'] += float((hold & oppAir).sum())
                for k, aid in enumerate(dec.agent_id):
                    if hold[k] and not prev_hold.get(aid, False):
                        acc['grabStarts'] += 1
                        acc['grabStartsOppAir'] += float(oppAir[k])
                        acc['grabStartsOppJumpAir'] += float(oppJumpAir[k])
                        acc['grabStartsOppHigh'] += float(oppHigh[k])
                    prev_hold[aid] = bool(hold[k])
                acc['holding'] += float(((o[:, 15] > .5) | (o[:, 17] > .5)).sum())
                acc['held'] += float((o[:, 37] > .5).sum())
                acc['oppLifted'] += float((o[:, 36] > .5).sum())
                acc['meLifted'] += float((o[:, 13] > .5).sum())
                acc['hanging'] += float((o[:, 14] > .5).sum())
                acc['airborne'] += float((o[:, 10] < .5).sum())
                acc['stamina'] += float(o[:, 12].sum())
                acc['dist'] += float((np.linalg.norm(o[:, 19:22], axis=1) * 5).sum())
                acc['myEdge'] += float((o[:, 2] * 5).sum())
                acc['oppEdge'] += float((o[:, 24] * 5).sum())
                acc['jump'] += float((a[:, 3] == 1).sum())
                acc['armUp'] += float((a[:, 5] == 2).sum())
                acc['armDown'] += float((a[:, 5] == 0).sum())
                acc['aimOpp'] += float((a[:, 4] == 1).sum())
                acc['still'] += float((a[:, 0] == 0).sum())
        env.step()
        for k, v in stats.get_and_reset_stats().items():
            if k in rec:
                rec[k] += [x[0] for x in v]
finally:
    env.close()
w, l, m, t = (np.array(rec[k][:N]) for k in ('Match/Win', 'Match/Loss', 'Match/MutualFall', 'Match/Length'))
n = max(acc['n'], 1)
out = {'name': name, 'bot': bot, 'rules': rules, 'games': int(len(w)), 'win': float(w.mean()), 'loss': float(l.mean()), 'mutual': float(m.mean()),
       'timeout': float(1 - w.mean() - l.mean() - m.mean()), 'len': float(t.mean()),
       # 판단 비율 (0~1) / 평균 거리 (m) / 점프는 초당 횟수(판단 0.05초)
       'oppAir': acc['oppAir'] / n, 'holdOppAir': acc['holdOppAir'] / n, 'grabStarts': acc['grabStarts'],
       'oppHigh': acc['oppHigh'] / n, 'holdOppHigh': acc['holdOppHigh'] / n, 'grabStartsOppHigh': acc['grabStartsOppHigh'],
       'oppJumpAir': acc['oppJumpAir'] / n, 'holdOppJumpAir': acc['holdOppJumpAir'] / n,
       'grabStartOppJumpAirFrac': acc['grabStartsOppJumpAir'] / max(acc['grabStarts'], 1),
       'grabStartOppAirFrac': acc['grabStartsOppAir'] / max(acc['grabStarts'], 1),
       'holding': acc['holding'] / n, 'held': acc['held'] / n, 'oppLifted': acc['oppLifted'] / n, 'meLifted': acc['meLifted'] / n,
       'hanging': acc['hanging'] / n, 'airborne': acc['airborne'] / n, 'stamina': acc['stamina'] / n,
       'dist': acc['dist'] / n, 'myEdge': acc['myEdge'] / n, 'oppEdge': acc['oppEdge'] / n,
       'jumpPress': acc['jump'] / n, 'armUp': acc['armUp'] / n, 'armDown': acc['armDown'] / n, 'aimOpp': acc['aimOpp'] / n, 'still': acc['still'] / n}
print('STATS ' + json.dumps(out), flush=True)
