"""빌드된 학습용 실행 파일 + ONNX 모델로 N판 평가 (Unity 에디터 불필요)."""
import os, sys
import numpy as np
import onnxruntime as ort
from mlagents_envs.base_env import ActionTuple
from mlagents_envs.environment import UnityEnvironment
from mlagents_envs.side_channel.engine_configuration_channel import EngineConfigurationChannel
from mlagents_envs.side_channel.stats_side_channel import StatsSideChannel

name, model, bot, sees, seed = sys.argv[1], sys.argv[2], sys.argv[3], sys.argv[4], int(sys.argv[5])
N = int(sys.argv[6]) if len(sys.argv) > 6 else 200
exe = sys.argv[7] if len(sys.argv) > 7 else 'env_bar'
extra = sys.argv[8:]  # 추가 실행 인자 (예: -vision 1, -spinner 1). 막대는 여기서 켠다
sess = ort.InferenceSession(model, providers=['CPUExecutionProvider'])
obs_names = sorted(i.name for i in sess.get_inputs() if i.name.startswith('obs_'))
dim = {i.name: tuple(i.shape[1:]) for i in sess.get_inputs()}
eng, stats = EngineConfigurationChannel(), StatsSideChannel()
env = UnityEnvironment(os.path.join(os.environ.get('RAGDOLL_BUILD_DIR', os.path.join(os.environ['LOCALAPPDATA'], 'ragdollfight')), exe, 'RagdollTrain'), worker_id=int(os.environ.get('EVAL_WORKER', '0')), base_port=5055, seed=seed,
                       no_graphics='-vision' not in extra, side_channels=[eng, stats], timeout_wait=120,
                       additional_args=['-arenas', '8', '-rules', 'stamina', '-spinnerObs', sees, '-bot', bot] + extra)
eng.set_configuration_parameters(time_scale=20)
rec = {k: [] for k in ('Match/Win', 'Match/Loss', 'Match/MutualFall', 'Match/Length')}
try:
    env.reset()
    beh = list(env.behavior_specs)[0]
    spec = env.behavior_specs[beh]
    got = [tuple(o.shape) for o in spec.observation_specs]
    print('env obs', got, 'model obs', [dim[k] for k in obs_names], flush=True)
    assert len(got) == len(obs_names)
    while len(rec['Match/Win']) < N:
        dec, _ = env.get_steps(beh)
        if len(dec):
            masks = np.ones((len(dec), sum(spec.action_spec.discrete_branches)), dtype=np.float32)
            feed = {'action_masks': masks}
            for k, o in zip(obs_names, dec.obs):
                o = o.astype(np.float32)
                assert o.shape[1:] == dim[k], (k, o.shape, dim[k])
                feed[k] = o
            out = sess.run(['discrete_actions'], feed)[0]
            env.set_actions(beh, ActionTuple(discrete=out.astype(np.int32)))
        env.step()
        for k, v in stats.get_and_reset_stats().items():
            if k in rec:
                rec[k] += [x[0] for x in v]
finally:
    env.close()
w, l, m, t = (np.array(rec[k][:N]) for k in ('Match/Win', 'Match/Loss', 'Match/MutualFall', 'Match/Length'))
print(f'RESULT {name} vs {bot}: win {int(w.sum())} ({100 * w.mean():.1f}%) loss {int(l.sum())} mutual {int(m.sum())} timeout {int(N - w.sum() - l.sum() - m.sum())} len {t.mean():.1f}s n={len(w)}', flush=True)
