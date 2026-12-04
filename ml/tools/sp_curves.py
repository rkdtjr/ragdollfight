"""셀프 플레이 학습 기록: 봇 상대 승률과 AI vs AI 경기 결과를 50만 스텝 구간별로."""
import glob, os
import numpy as np
from tensorboard.backend.event_processing.event_accumulator import EventAccumulator

root = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'results')
tags = ['Match/Win_vs_Rush', 'Match/Win_vs_Grab', 'Match/Win_vs_Random', 'Match/MutualFall', 'Match/Length',
        'SelfPlay/Decisive', 'SelfPlay/MutualFall', 'SelfPlay/Timeout', 'SelfPlay/Length', 'Self-play/ELO', 'Environment/Cumulative Reward']
bins = [(0, 500000), (500000, 1000000), (1000000, 1500000), (1500000, 2000000), (2000000, 2500000), (2500000, 3000001)]
for c in ('A_stamina', 'B_stamina', 'A_physics', 'B_physics'):
    data = {}
    for f in glob.glob(os.path.join(root, 'x2sp_%s_s1' % c, 'Fighter', 'events.out.tfevents.*')):
        ea = EventAccumulator(f, size_guidance={'scalars': 0})
        ea.Reload()
        for t in tags:
            if t in ea.Tags()['scalars']:
                data.setdefault(t, []).extend((e.step, e.value) for e in ea.Scalars(t))
    print('==', c, '(구간: 0-50만, 50-100만, ..., 250-300만)')
    for t in tags:
        if t not in data:
            continue
        a = np.array(data[t])
        row = []
        for lo, hi in bins:
            v = a[(a[:, 0] > lo) & (a[:, 0] <= hi), 1]
            row.append('%7.2f' % v.mean() if len(v) else '      -')
        print('  %-28s %s' % (t, ' '.join(row)))
