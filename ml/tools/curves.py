"""2x2 학습 곡선: TensorBoard 기록에서 Match/Win(봇 상대 승률)을 10만 스텝 구간 평균으로 뽑아 JSON으로 저장."""
import glob, json, os
import numpy as np
from tensorboard.backend.event_processing.event_accumulator import EventAccumulator

root = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'results')
out = {}
for c in ('A_stamina', 'B_stamina', 'A_physics', 'B_physics'):
    runs = []
    for seed in (1, 2, 3):
        d = os.path.join(root, 'x2_%s_s%d' % (c, seed), 'Fighter')
        steps, vals = [], []
        for f in glob.glob(d + '/events.out.tfevents.*'):
            ea = EventAccumulator(f, size_guidance={'scalars': 0})
            ea.Reload()
            if 'Match/Win' in ea.Tags()['scalars']:
                for e in ea.Scalars('Match/Win'):
                    steps.append(e.step)
                    vals.append(e.value)
        steps, vals = np.array(steps), np.array(vals)
        bins = np.arange(100000, 3000001, 100000)
        runs.append([float(vals[(steps > b - 100000) & (steps <= b)].mean()) for b in bins])
    arr = np.array(runs)
    out[c] = {'steps': [int(b) for b in np.arange(100000, 3000001, 100000)], 'mean': arr.mean(0).tolist(), 'min': arr.min(0).tolist(), 'max': arr.max(0).tolist(), 'seeds': arr.tolist()}
json.dump(out, open(os.path.join(root, 'curves_2x2.json'), 'w'))
for c, v in out.items():
    pick = [0, 2, 4, 9, 19, 29]
    print(c, ' '.join('%dk:%.2f' % (v['steps'][i] // 1000, v['mean'][i]) for i in pick))
    # 80% 승률에 처음 닿는 스텝 (시드별)
    first = []
    for s in v['seeds']:
        hit = [v['steps'][i] for i, x in enumerate(s) if x >= 0.8]
        first.append(hit[0] // 1000 if hit else None)
    print('   first >=80% (k steps) per seed:', first)
