"""2x2 실험 결과 공유용 PPT (v2: 측정값·설정값만, 조건별로 따로).
실행 (ml 폴더에서): uv run --with python-pptx --with pillow python ../docs/build_deck_v2.py <evalall.txt> <stats.jsonl> <curves.json> [<selfplay_eval.txt> <selfplay_elo.json>]
12번째 인자(results/cross_style_slide_data.json)를 주면 8장 스킬 vs 비스킬을 넣고 비전은 9장이 된다.
DECK_MEDIA·DECK_OUT 환경 변수로 media 폴더와 저장 경로를 바꿀 수 있다(없으면 원래 경로).
"""
import collections, json, re, sys
from pptx import Presentation
from pptx.chart.data import CategoryChartData
from pptx.dml.color import RGBColor
from pptx.enum.chart import XL_CHART_TYPE, XL_LEGEND_POSITION, XL_LABEL_POSITION, XL_MARKER_STYLE
from pptx.enum.shapes import MSO_SHAPE
from pptx.enum.text import PP_ALIGN, MSO_ANCHOR
from pptx.util import Inches, Pt

EVAL, STATS, CURVES = sys.argv[1], sys.argv[2], sys.argv[3]
SPEVAL = sys.argv[4] if len(sys.argv) > 4 else None
SPELO = sys.argv[5] if len(sys.argv) > 5 else None
JREVAL = sys.argv[6] if len(sys.argv) > 6 else None
SKEVAL = sys.argv[7] if len(sys.argv) > 7 else None      # ml/results/eval_skill.txt
SKSTAT = sys.argv[8] if len(sys.argv) > 8 else None      # ml/results/skill_train_stats.json
BPEVAL = sys.argv[9] if len(sys.argv) > 9 else None      # ml/results/eval_botphysique.txt
EXEVAL = sys.argv[10] if len(sys.argv) > 10 else None    # ml/results/eval_exploit.txt
FFAEVAL = sys.argv[11] if len(sys.argv) > 11 else None   # ml/results/eval_ffa.txt
CROSS = sys.argv[12] if len(sys.argv) > 12 else None     # ml/results/cross_style_slide_data.json
import re as _re, json as _json
skev = {}
if SKEVAL:
    for ln in open(SKEVAL, encoding='utf-8'):
        m = _re.match(r'(skill_[AB]_stamina_s\d) (\w+) \| RESULT .*win (\d+) .*loss (\d+) mutual (\d+) timeout (\d+) len ([\d.]+)s n=(\d+)', ln)
        if m: skev[(m[1], m[2])] = dict(win=int(m[3]), loss=int(m[4]), mutual=int(m[5]), timeout=int(m[6]), len=float(m[7]), n=int(m[8]))
skst = _json.load(open(SKSTAT, encoding='utf-8')) if SKSTAT else {}
bpev = {}
if BPEVAL:
    for ln in open(BPEVAL, encoding='utf-8'):
        m = _re.match(r'(\S+) x2_([AB])_stamina_s\d (\w+) \| RESULT .*win \d+ \(([\d.]+)%\)', ln)
        if m: bpev.setdefault((m[1], m[2], m[3]), []).append(float(m[4]))
import os
MEDIA = os.environ.get('DECK_MEDIA') or 'C:/Users/m0105/Desktop/3-2 수업/강화학습/ragdollfight/docs/media/'
OUT = os.environ.get('DECK_OUT') or 'C:/Users/m0105/Desktop/3-2 수업/강화학습/ragdollfight/docs/래그돌격투_2x2_실험결과.pptx'

NAVY = RGBColor(0x1F, 0x22, 0x29)
INK = RGBColor(0x22, 0x26, 0x30)
MUTED = RGBColor(0x6B, 0x72, 0x80)
CARD = RGBColor(0xEE, 0xF1, 0xF8)
GRID = RGBColor(0xDD, 0xE1, 0xE8)
AI_BLUE = RGBColor(0x3B, 0x8F, 0xD9)
BOT_RED = RGBColor(0xE0, 0x6A, 0x50)
GOLD = RGBColor(0xE8, 0xB9, 0x2E)
GRAY = RGBColor(0x9A, 0xA3, 0xB5)
WHITE = RGBColor(0xFF, 0xFF, 0xFF)
COND = {'A_stamina': RGBColor(0x1F, 0x5F, 0xA8), 'B_stamina': RGBColor(0x6F, 0xB3, 0xEE),
        'A_physics': RGBColor(0x2E, 0x8B, 0x6E), 'B_physics': RGBColor(0x7F, 0xC8, 0xA9)}
LABEL = {'A_stamina': '보상 A · 스태미나 O', 'B_stamina': '보상 B · 스태미나 O', 'A_physics': '보상 A · 스태미나 X', 'B_physics': '보상 B · 스태미나 X'}
SHORT = {'A_stamina': 'A · 스태미나 O', 'B_stamina': 'B · 스태미나 O', 'A_physics': 'A · 스태미나 X', 'B_physics': 'B · 스태미나 X'}
CONDS = ['A_stamina', 'B_stamina', 'A_physics', 'B_physics']
BOTS = [('Rush', '돌진 봇'), ('Grab', '밀어내기 봇'), ('Random', '무작위 봇'), ('Fsm', '만능 봇')]
FONT = '맑은 고딕'

# ── 데이터 ──
ev = collections.defaultdict(list)
extra = {}
for line in open(EVAL, encoding='utf-8'):
    m = re.search(r'RESULT (\S+) vs (\w+): win (\d+) .*?loss (\d+) mutual (\d+) timeout (\d+) len ([\d.]+)s', line)
    if not m:
        continue
    name, bot = m.group(1), m.group(2)
    rec = tuple(int(m.group(k)) for k in (3, 4, 5, 6)) + (float(m.group(7)),)
    mm = re.match(r'x2_(\w+)_s\d', name)
    if mm:
        ev[(mm.group(1), bot)].append(rec)
    else:
        extra[(name, bot)] = rec
def mean(xs): return sum(xs) / len(xs)
def pct(c, b, i=0): return [r[i] / 2.0 for r in ev[(c, b)]]   # 200판 -> %
def win(c, b): return mean(pct(c, b))
avg = {c: mean([win(c, b) for b, _ in BOTS]) for c in CONDS}
st = collections.defaultdict(list)
for line in open(STATS, encoding='utf-8'):
    r = json.loads(line)
    st[(r['name'].rsplit('_s', 1)[0].replace('x2_', ''), r['bot'])].append(r)
def stat(c, b, k): return mean([r[k] for r in st[(c, b)]])
curves = json.load(open(CURVES, encoding='utf-8'))
# 셀프 플레이 평가: tag -> (승, 패, 무, 동시 낙하, 판 길이), 모델 쪽 기준 200판
sp = {}
if SPEVAL:
    for line in open(SPEVAL, encoding='utf-8'):
        m = re.search(r'^SPE (\S+) .*?\|\| win (\d+) .*?loss (\d+)\s+draw (\d+) \(mutualFall (\d+)\).*?avgLen ([\d.]+)s', line)
        if m:
            sp[m.group(1)] = tuple(int(m.group(k)) for k in (2, 3, 4, 5)) + (float(m.group(6)),)
spelo = json.load(open(SPELO, encoding='utf-8')) if SPELO else {}
STAGES = [('15', '150만'), ('20', '200만'), ('25', '250만'), ('30', '300만')]
# 점프 돌진 봇 실험: (모델, 봇) -> 통계
jr = {}
if JREVAL:
    for line in open(JREVAL, encoding='utf-8'):
        r = json.loads(line)
        jr[(r['name'], r['bot'])] = r
JR_GROUPS = [('base', '추가 학습 없음 (1장 모델)', ['x2_B_stamina_s1', 'x2_B_stamina_s2', 'x2_B_stamina_s3']),
             ('control', '대조군: 학습 상대 그대로 +100만', ['jr_control_s1', 'jr_control_s2', 'jr_control_s3']),
             ('mix', '실험군: 점프 돌진 봇 25% +100만', ['pilot_jumprush_B_stamina', 'jr_mix_s2', 'jr_mix_s3'])]
JR_BOTS = [('JumpRush', '점프 돌진 봇')] + BOTS
def jrvals(models, bot, key):
    return [jr[(m, bot)][key] for m in models if (m, bot) in jr]
def spc(tag, fmt):
    r = sp.get(tag)
    if r is None:
        return '–'
    w, l, d, mf, ln = r
    return fmt.format(w=w / 2, l=l / 2, mf=mf / 2, to=(d - mf) / 2, ln=ln)
def first80(c):
    out = []
    for sd in curves[c]['seeds']:
        hit = [curves[c]['steps'][i] for i, x in enumerate(sd) if x >= 0.8]
        out.append(f'{hit[0] // 10000}만' if hit else '없음')
    return out

# ── 도우미 ──
prs = Presentation()
prs.slide_width, prs.slide_height = Inches(13.333), Inches(7.5)
BLANK = prs.slide_layouts[6]

def runs_of(ln):
    return ln if isinstance(ln, list) else [(ln, {})]

def text(slide, x, y, w, h, s, size=16, color=INK, bold=False, align=PP_ALIGN.LEFT, anchor=MSO_ANCHOR.TOP, gap=6):
    tb = slide.shapes.add_textbox(Inches(x), Inches(y), Inches(w), Inches(h))
    tf = tb.text_frame
    tf.word_wrap = True
    tf.vertical_anchor = anchor
    tf.margin_left = tf.margin_right = tf.margin_top = tf.margin_bottom = 0
    for i, ln in enumerate(s if isinstance(s, list) and s and not isinstance(s[0], tuple) else [s]):
        p = tf.paragraphs[0] if i == 0 else tf.add_paragraph()
        p.alignment = align
        p.space_after = Pt(gap)
        for t, o in runs_of(ln):
            r = p.add_run()
            r.text = t
            r.font.name = FONT
            r.font.size = Pt(o.get('size', size))
            r.font.bold = o.get('bold', bold)
            r.font.color.rgb = o.get('color', color)
    return tb

def bullets(slide, x, y, w, h, items, size=15, color=INK, gap=8):
    tb = slide.shapes.add_textbox(Inches(x), Inches(y), Inches(w), Inches(h))
    tf = tb.text_frame
    tf.word_wrap = True
    tf.margin_left = tf.margin_right = tf.margin_top = tf.margin_bottom = 0
    for i, it in enumerate(items):
        p = tf.paragraphs[0] if i == 0 else tf.add_paragraph()
        p.space_after = Pt(gap)
        for t, o in [('•  ', {'color': MUTED})] + runs_of(it):
            r = p.add_run()
            r.text = t
            r.font.name = FONT
            r.font.size = Pt(o.get('size', size))
            r.font.bold = o.get('bold', False)
            r.font.color.rgb = o.get('color', color)
    return tb

def title(slide, s, sub=None, dark=False):
    text(slide, 0.6, 0.4, 12.1, 0.7, s, size=30, bold=True, color=WHITE if dark else INK)
    if sub:
        text(slide, 0.6, 1.08, 12.1, 0.45, sub, size=15, color=MUTED)

def card(slide, x, y, w, h, fill=CARD):
    s = slide.shapes.add_shape(MSO_SHAPE.ROUNDED_RECTANGLE, Inches(x), Inches(y), Inches(w), Inches(h))
    s.adjustments[0] = 0.05
    s.fill.solid()
    s.fill.fore_color.rgb = fill
    s.line.fill.background()
    s.shadow.inherit = False
    return s

def table(slide, x, y, rows, col_w, size=13, row_h=0.42, bold_first_col=False, color_cells=None, header_fill=NAVY):
    gt = slide.shapes.add_table(len(rows), len(rows[0]), Inches(x), Inches(y), Inches(sum(col_w)), Inches(row_h * len(rows)))
    t = gt.table
    for j, cw in enumerate(col_w):
        t.columns[j].width = Inches(cw)
    for i, row in enumerate(rows):
        t.rows[i].height = Inches(row_h)
        for j, val in enumerate(row):
            cell = t.cell(i, j)
            cell.margin_left = cell.margin_right = Inches(0.08)
            cell.margin_top = cell.margin_bottom = Inches(0.03)
            cell.vertical_anchor = MSO_ANCHOR.MIDDLE
            tf = cell.text_frame
            tf.word_wrap = True
            tf.text = ''
            p = tf.paragraphs[0]
            p.alignment = PP_ALIGN.LEFT if j == 0 else PP_ALIGN.CENTER
            r = p.add_run()
            r.text = str(val)
            r.font.name = FONT
            r.font.size = Pt(size)
            cell.fill.solid()
            if i == 0:
                cell.fill.fore_color.rgb = header_fill
                r.font.color.rgb = WHITE
                r.font.bold = True
            else:
                cell.fill.fore_color.rgb = WHITE if i % 2 else CARD
                r.font.color.rgb = INK
                r.font.bold = bold_first_col and j == 0
            if color_cells and (i, j) in color_cells:
                cell.fill.fore_color.rgb = color_cells[(i, j)]
                r.font.color.rgb = WHITE
                r.font.bold = True
    return gt

def chart_style(ch, legend=True):
    ch.font.name = FONT
    ch.font.size = Pt(12)
    ch.font.color.rgb = INK
    ch.has_title = False
    ch.has_legend = legend
    if legend:
        ch.legend.position = XL_LEGEND_POSITION.BOTTOM
        ch.legend.include_in_layout = False
    ch.value_axis.major_gridlines.format.line.color.rgb = GRID
    ch.value_axis.tick_labels.font.color.rgb = MUTED
    ch.value_axis.format.line.fill.background()

n = 0
def new(dark=False):
    global n
    n += 1
    s = prs.slides.add_slide(BLANK)
    f = s.background.fill
    f.solid()
    f.fore_color.rgb = NAVY if dark else WHITE
    if not dark:
        text(s, 0.6, 7.02, 8, 0.3, '래그돌 격투 강화학습 · 1조 · 2026-12-07', size=10, color=MUTED)
        text(s, 11.73, 7.02, 1.0, 0.3, str(n), size=10, color=MUTED, align=PP_ALIGN.RIGHT)
    return s

def chapter(num, name, desc):
    s = new(dark=True)
    text(s, 0.9, 2.55, 11.5, 0.6, f'{num}장', size=22, bold=True, color=GOLD)
    text(s, 0.9, 3.15, 11.5, 1.0, name, size=40, bold=True, color=WHITE)
    text(s, 0.9, 4.35, 11.5, 1.2, desc, size=16, color=RGBColor(0xB8, 0xC0, 0xD0))
    return s

# 1. 표지
s = new(dark=True)
s.shapes.add_picture(MEDIA + 'B_stamina_Rush_poster.png', Inches(7.4), Inches(1.6), height=Inches(4.3))
text(s, 0.7, 2.0, 6.5, 1.6, ['래그돌 격투 AI', '2×2 실험 결과'], size=40, bold=True, color=WHITE, gap=0)
text(s, 0.7, 3.95, 6.4, 0.5, '보상 A / B  ×  스태미나 O / 스태미나 X  ·  시드 3개', size=18, color=RGBColor(0xB8, 0xC0, 0xD0))
text(s, 0.7, 5.3, 6.4, 0.5, '강화학습 (GA3032/AK0028) 1조 · 팀 공유용 · 2026-12-07', size=14, color=MUTED)

chapter(0, '게임과 학습 설정', '실험 개요 · 보상 함수 A/B · 게임 규칙 (스태미나 O/X) · 평가 상대 봇')

# 2. 실험 개요 (위에서 아래로)
s = new()
title(s, '실험 개요', '위에서 아래 순서로: 바꾼 것 → 조건 4개 → 고정한 것 → 평가 방법')
text(s, 0.6, 1.75, 12.1, 0.4, '① 바꾼 것 (2가지)', size=17, bold=True)
bullets(s, 0.85, 2.2, 11.8, 0.8, [
    [('보상 함수', {'bold': True}), (': 보상 A / 보상 B  (다음 슬라이드)', {})],
    [('게임 규칙', {'bold': True}), (': 스태미나 O / 스태미나 X', {})]], size=15, gap=4)
text(s, 0.6, 3.05, 12.1, 0.4, '② 조건 4개 (조건마다 시드 1·2·3으로 3번 학습 = 모델 12개)', size=17, bold=True)
for k, c in enumerate(CONDS):
    x = 0.85 + k * 3.0
    card(s, x, 3.5, 2.8, 0.7, fill=COND[c])
    text(s, x, 3.5, 2.8, 0.7, LABEL[c], size=15, bold=True, color=WHITE, align=PP_ALIGN.CENTER, anchor=MSO_ANCHOR.MIDDLE)
text(s, 0.6, 4.45, 12.1, 0.4, '③ 고정한 것', size=17, bold=True)
bullets(s, 0.85, 4.9, 11.8, 0.9, [
    '같은 코드·같은 빌드, 입력 40개, PPO (은닉층 256 × 2), 300만 스텝, 판단 0.05초마다',
    '학습 상대: 돌진 봇 40% · 밀어내기 봇 40% · 무작위 봇 20% (판마다 무작위), 라운드 30초'], size=15, gap=4)
text(s, 0.6, 5.85, 12.1, 0.4, '④ 평가 방법', size=17, bold=True)
bullets(s, 0.85, 6.3, 11.8, 0.6, [
    '각 모델을 배운 규칙 그대로, 봇 4종과 200판씩. 만능 봇은 학습 때 나오지 않음'], size=15, gap=4)

# 3. 보상 함수
s = new()
title(s, '보상 함수 A / B', '두 보상의 차이는 아래 표의 B 전용 항목 4개. 거리는 미터, 시간은 초')
rows = [['항목', '언제', '값', '보상 A', '보상 B'],
        ['링아웃 승 / 패', '상대만 떨어졌을 때 / 나만 떨어졌을 때 (판 끝)', '+1 / −1', '○', '○'],
        ['동시 낙하', '한 명이 떨어진 뒤 1초 안에 둘 다 떨어졌을 때 (판 끝)', '−0.5', '○', '○'],
        ['시간 종료', '30초 동안 아무도 안 떨어졌을 때 (판 끝)', '0', '○', '○'],
        ['시간 벌점', '매 물리 스텝 (0.01초)', '−0.01 × 경과 초', '○', '○'],
        ['접근', '매 스텝, 상대와 거리가 0.8 m보다 멀 때', '0.01 × (줄어든 거리)', '', '○'],
        ['첫 잡기', '한 판에 처음 상대를 잡았을 때 1번', '+0.05', '', '○'],
        ['밀어내기', '매 스텝, 상대를 잡고 있을 때', '0.02 × (상대–가장자리 거리 줄어든 양)', '', '○'],
        ['안전 영역 복귀', '가장자리 위험 영역(반지름의 20% 이내)에 들어갔다가 안전 영역(40% 밖)으로 돌아왔을 때, 한 판에 1번', '+0.05', '', '○']]
table(s, 0.6, 1.75, rows, [1.75, 5.65, 3.0, 0.85, 0.85], size=13, row_h=0.52, bold_first_col=True)
text(s, 0.6, 6.55, 12.1, 0.4, '접근·밀어내기는 스텝마다 변화량을 −0.5~+0.5 m로 자른 뒤 곱한다. 거리가 늘면 음수가 된다.', size=12, color=MUTED)

# 4. 게임 규칙
s = new()
title(s, '게임 규칙: 스태미나 O / 스태미나 X', '두 규칙 모두 같은 래그돌·같은 경기장. 스태미나 X는 스태미나 외에 팔 힘·들어올리기·손 빠짐·기어오르기도 다름')
for k, (c_head, col, items) in enumerate((
        ('스태미나 O', COND['A_stamina'], [
            '스태미나 0~1. 손 하나로 잡고 있으면 초당 0.12 줄고(양손 0.24), 안 잡으면 초당 0.35 회복',
            '스태미나가 0이 되면 손이 풀리고, 0.35까지 회복해야 다시 잡을 수 있음',
            '점프 1번에 스태미나 0.15, 기어오르기 1번에 0.3 사용',
            '잡고 팔을 위로 하면 들어올리기: 상대 몸무게의 45%(손 하나당)만큼 위로 받쳐 주고, 들린 쪽은 버티는 힘 15%',
            '가장자리에 매달린 채 점프 → 위로 튕겨 올라감',
            '손이 빠지는 힘 6000 N']),
        ('스태미나 X', COND['A_physics'], [
            '스태미나 없음 (잡기·점프 횟수 제한 없음, 점프 쿨다운 1.2초는 공통)',
            '아래 항목도 스태미나 O와 다름 (함께 바뀐 설정):',
            '무언가를 잡고 있는 팔의 관절 힘 배율 8 (스태미나 O는 1.6). 들어올리기 보조 힘 없음',
            '"들림" = 상대에게 잡혀 있고 발이 땅에서 떨어진 상태 (판정만, 힘 약화 없음)',
            '매달린 채 팔을 내리면 턱걸이, 다리가 벽에 닿은 상태에서 점프하면 손을 놓고 뛰어오름',
            '손이 빠지는 힘 1500 N']))):
    y = 1.75 + k * 2.6
    card(s, 0.6, y, 12.13, 2.4)
    text(s, 0.9, y + 0.2, 3.0, 0.45, c_head, size=18, bold=True, color=col)
    bullets(s, 0.9, y + 0.7, 11.5, 1.65, items, size=13, gap=3)

# 5. 봇
s = new()
title(s, '평가 상대 봇 4종', '모두 규칙으로 움직이는 봇 (학습하지 않음). 이름은 이번 발표용, 괄호는 코드 이름')
bots = [('돌진 봇 (Rush)', '학습 40% · 평가', ['0.2초마다 상대 가슴 쪽으로 곧장 이동 (속도 0.85배)', '1.3 m 안에 들어오면 양손으로 잡고 계속 밀기', '자기가 경기장 아래로 떨어지면 손을 놓음']),
        ('밀어내기 봇 (Grab)', '학습 40% · 평가', ['0.2초마다 판단, 다가가서 1.3 m 안이면 잡기', '잡은 채 상대를 가장자리 쪽으로 밀기', '상대가 가장자리 0.9 m 안에 오면 놓고 0.7초 동안 가운데로 물러남']),
        ('무작위 봇 (Random)', '학습 20% · 평가', ['0.3~0.8초마다 행동을 무작위로 고름', '이동 9방향 중 하나, 40% 확률로 잡기', '점프 5%, 팔 높이 3단계 중 하나']),
        ('만능 봇 (Fsm)', '평가 전용 (학습 때 안 나옴)', ['0.15초마다 9가지 상태 중 하나로 전환', '접근 · 견제 · 잡기 · 밀기 · 들어올리기 · 놓고 물러나기 · 피하기 · 탈출 · 복귀', '떨어지는 중이면 손을 놓음'])]
for k, (nm, use, items) in enumerate(bots):
    x, y = 0.6 + (k % 2) * 6.17, 1.75 + (k // 2) * 2.6
    card(s, x, y, 5.96, 2.4)
    text(s, x + 0.3, y + 0.2, 3.6, 0.45, nm, size=18, bold=True, color=BOT_RED)
    text(s, x + 3.6, y + 0.27, 2.1, 0.4, use, size=12, color=MUTED, align=PP_ALIGN.RIGHT)
    bullets(s, x + 0.3, y + 0.75, 5.4, 1.6, items, size=13, gap=3)

chapter(1, '봇 상대 학습', '보상 A/B × 스태미나 O/X, 조건마다 시드 3개 · 300만 스텝. 학습 상대: 돌진·밀어내기·무작위 봇')

# 6. 전체 승률 표
s = new()
title(s, '전체 승률', '각 칸: 시드 3개 평균 (최저–최고), 봇마다 200판 × 시드 3개')
rows = [['조건', '돌진 봇', '밀어내기 봇', '무작위 봇', '만능 봇', '4종 평균']]
for c in CONDS:
    cells = [LABEL[c]]
    for b, _ in BOTS:
        v = pct(c, b)
        cells.append(f'{mean(v):.1f}%  ({min(v):.0f}–{max(v):.0f})')
    cells.append(f'{avg[c]:.1f}%')
    rows.append(cells)
table(s, 0.6, 1.7, rows, [2.45, 2.0, 2.0, 2.0, 2.0, 1.68], size=14, row_h=0.55, bold_first_col=True)
text(s, 0.6, 4.6, 12.1, 0.4, '같은 표의 결과별 판 수 (승 / 동시 낙하 / 시간 종료 / 패, 시드 3개 평균)', size=15, bold=True)
rows = [['조건', '돌진 봇', '밀어내기 봇', '무작위 봇', '만능 봇']]
for c in CONDS:
    cells = [LABEL[c]]
    for b, _ in BOTS:
        rs = ev[(c, b)]
        cells.append(' / '.join(f'{mean([r[i] for r in rs]):.0f}' for i in (0, 2, 3, 1)))
    rows.append(cells)
table(s, 0.6, 5.0, rows, [2.45, 2.42, 2.42, 2.42, 2.42], size=12, row_h=0.32, bold_first_col=True)

# 7~10. 조건별
for c in CONDS:
    s = new()
    title(s, LABEL[c], f'모델 3개(시드 1·2·3), 각자 배운 규칙에서 평가. 4종 평균 승률 {avg[c]:.1f}%')
    cd = CategoryChartData()
    cd.categories = [lab for _, lab in BOTS]
    for sd in range(3):
        cd.add_series(f'시드 {sd + 1}', [pct(c, b)[sd] for b, _ in BOTS])
    gf = s.shapes.add_chart(XL_CHART_TYPE.COLUMN_CLUSTERED, Inches(0.6), Inches(1.7), Inches(6.2), Inches(4.0), cd)
    ch = gf.chart
    chart_style(ch)
    ch.value_axis.maximum_scale, ch.value_axis.minimum_scale = 100, 0
    pl = ch.plots[0]
    pl.gap_width, pl.overlap = 70, -10
    pl.has_data_labels = True
    pl.data_labels.number_format, pl.data_labels.number_format_is_linked = '0', False
    pl.data_labels.position = XL_LABEL_POSITION.OUTSIDE_END
    pl.data_labels.font.size = Pt(9)
    pl.data_labels.font.color.rgb = MUTED
    base = COND[c]
    sh = lambda d: RGBColor(*[max(0, min(255, v + d)) for v in base])
    shades = [sh(-45), base, sh(45)]
    for k in range(3):
        pl.series[k].format.fill.solid()
        pl.series[k].format.fill.fore_color.rgb = shades[k]
    text(s, 0.6, 5.85, 6.2, 0.3, '봇별 승률 (%)', size=12, color=MUTED)
    rows = [['상대 (시드 3개 평균)', '승', '동시 낙하', '시간 종료', '패', '판 길이']]
    for b, lab in BOTS:
        rs = ev[(c, b)]
        rows.append([lab] + [f'{mean([r[i] for r in rs]) / 2:.1f}%' for i in (0, 2, 3, 1)] + [f'{mean([r[4] for r in rs]):.1f}초'])
    table(s, 7.1, 1.75, rows, [1.75, 0.7, 0.9, 0.9, 0.55, 0.83], size=12, row_h=0.45, bold_first_col=True)
    f80 = first80(c)
    rows = [['행동 (판단 중 비율)', '돌진 봇', '만능 봇']]
    for k, lab, unit in (('holding', '상대를 잡고 있음', '%'), ('held', '상대에게 잡혀 있음', '%'), ('oppLifted', '상대를 들어 올림', '%'),
                         ('meLifted', '내가 들림', '%'), ('dist', '상대와 평균 거리', 'm')):
        rows.append([lab] + [f'{stat(c, b, k) * 100:.0f}%' if unit == '%' else f'{stat(c, b, k):.1f} m' for b in ('Rush', 'Fsm')])
    table(s, 7.1, 4.25, rows, [2.7, 1.4, 1.4], size=12, row_h=0.37, bold_first_col=True)
    text(s, 7.1, 6.55, 5.6, 0.35, f'학습 중 승률 80% 첫 도달: 시드1 {f80[0]} · 시드2 {f80[1]} · 시드3 {f80[2]} 스텝', size=12, color=MUTED)

# 11. 학습 곡선
s = new()
title(s, '학습 곡선', '학습 중 봇 상대 승률 (학습 상대 3종), 10만 스텝 구간 평균, 시드 3개 평균')
cd = CategoryChartData()
cd.categories = [('%.1f' % (x / 1e6)).rstrip('0').rstrip('.') + 'M' if x % 500000 == 0 else ' ' for x in curves['A_stamina']['steps']]
for c in CONDS:
    cd.add_series(LABEL[c], [round(v * 100, 1) for v in curves[c]['mean']])
gf = s.shapes.add_chart(XL_CHART_TYPE.LINE, Inches(0.6), Inches(1.7), Inches(7.9), Inches(5.1), cd)
ch = gf.chart
chart_style(ch)
ch.value_axis.maximum_scale, ch.value_axis.minimum_scale = 100, 0
ch.category_axis.tick_labels.font.color.rgb = MUTED
for k, c in enumerate(CONDS):
    sr = ch.plots[0].series[k]
    sr.format.line.color.rgb = COND[c]
    sr.format.line.width = Pt(2.75)
    sr.smooth = False
    sr.marker.style = XL_MARKER_STYLE.NONE
rows = [['80% 첫 도달', '시드 1', '시드 2', '시드 3']]
for c in CONDS:
    rows.append([SHORT[c]] + first80(c))
table(s, 8.8, 1.85, rows, [1.6, 0.8, 0.8, 0.8], size=12, row_h=0.45)
rows = [['300만 스텝 시점', '학습 중 승률']]
for c in CONDS:
    rows.append([SHORT[c], f"{curves[c]['mean'][-1] * 100:.0f}%"])
table(s, 8.8, 4.35, rows, [2.2, 1.8], size=12, row_h=0.42)
text(s, 8.8, 6.55, 4.0, 0.3, '"없음" = 300만 스텝까지 80%에 닿지 않음', size=11, color=MUTED)

chapter(2, '다른 환경', '재학습 없이 새 환경에서 평가: 가운데 회전 막대 · 가장자리 왕복 막대 · 기울어지는 바닥')

# 13. 환경 변화
s = new()
title(s, '환경 변화 평가 (재학습 없음)', '보상 B · 스태미나 O 모델(rewardB, 이전 학습)을 새 환경에 그대로 넣어 평가')
rows = [['환경', '판 수 (봇마다)', '돌진 봇', '밀어내기 봇', '만능 봇', '3종 평균'],
        ['평평한 경기장', '200', '99.0%', '100%', '97.0%', '98.7%'],
        ['가운데 회전 막대 (높이 0.8 m, 1 rad/s)', '600', '88.0%', '97.3%', '86.8%', '90.7%'],
        ['가장자리 왕복 막대 2개 (반지름의 절반 길이, 5초 주기)', '200', '86.0%', '91.5%', '92.5%', '90.0%'],
        ['기울어지는 바닥 (최대 20°, 스프링 12000)', '200', '97.5%', '100%', '95.5%', '97.7%']]
table(s, 0.6, 1.8, rows, [4.9, 1.5, 1.4, 1.5, 1.4, 1.43], size=13, row_h=0.62, bold_first_col=True)
bullets(s, 0.6, 5.1, 12.1, 1.6, [
    '이기지 못한 판은 대부분 동시 낙하 (막대 환경에서 패는 판 수 기준 0~3)',
    '가운데 막대 환경에서 새로 학습한 모델 (시드 1, 막대 관측 없음/있음): 같은 환경 600판 평균 승률 93.4% / 95.0%',
    '평평한 경기장 값은 Unity 평가, 나머지 600판 값은 파이썬 평가 스크립트로 측정'], size=13, gap=5)

# 2-2. 봇 피지컬
if bpev:
    s = new()
    title(s, '2-2. 봇 피지컬을 올렸을 때', '1장 스태미나 O 모델(보상 A·B × 시드 3), 재학습 없음. 각 칸: 시드 3개 평균 승률, 200판씩')
    BP = [('L0_기본', '기본 (판단 0.2초, 입력 0.85)'), ('L1_반응0.05s', '판단 0.05초'), ('L2_반응+입력1.0', '판단 0.05초 + 입력 1.0'),
          ('L3_L2+속도1.2배', '+ 이동 속도 1.2배'), ('L4_L2+몸무게1.5배', '+ 몸무게 1.5배'), ('L5_L2+팔힘1.5배', '+ 팔 힘 1.5배'), ('L6_전부', '+ 속도·몸무게·팔 힘 모두')]
    rows = [['봇 조건', 'A · 돌진', 'A · 밀어내기', 'A · 만능', 'B · 돌진', 'B · 밀어내기', 'B · 만능']]
    for tag, lab in BP:
        rows.append([lab] + [f"{mean(bpev[(tag, rw, b)]):.1f}%" if (tag, rw, b) in bpev else '–' for rw in 'AB' for b in ('Rush', 'Grab', 'Fsm')])
    table(s, 0.6, 1.75, rows, [3.4, 1.45, 1.45, 1.45, 1.45, 1.45, 1.48], size=12, row_h=0.5, bold_first_col=True)
    text(s, 0.6, 6.0, 12.1, 0.6, '"+"는 바로 위 "판단 0.05초 + 입력 1.0"에 더한 것. 몸무게 배율은 관절 힘도 같은 배율로 키움. 봇에게만 적용', size=11, color=MUTED)

chapter(3, '셀프 플레이', '1장의 시드 1 모델 4개에서 이어서, 자기 자신(과거 버전 포함)과 대결하며 300만 스텝')

# 3-0. 셀프 플레이 설정
s = new()
title(s, '셀프 플레이 설정', '조건 4개 각각 따로 진행. 다른 조건의 모델과는 섞지 않음')
bullets(s, 0.6, 1.8, 12.1, 2.6, [
    '시작: 1장의 시드 1 모델 (조건마다 1개), 이어서 300만 스텝. 보상·스태미나 규칙은 1장과 같음',
    '경기장 8개 중 4개는 AI vs AI (자기 자신), 4개는 봇 상대 (돌진 40% · 밀어내기 40% · 무작위 20%)',
    'AI 상대 고르기: 5만 스텝마다 현재 모델 저장, 최근 저장본 10개에서 고름 (최신 버전 50%, 나머지는 과거 저장본 중 무작위), 2.5만 스텝마다 교체',
    '저장본은 최근 5개만 남음 → 평가에 쓴 단계: 150만 · 200만 · 250만 · 300만 스텝',
    '평가: Unity 평가 모드, 판마다 시작 위치 무작위, 200판. 결과는 표의 왼쪽 모델 기준'], size=14, gap=8)
rows = [['조건', 'ELO 시작', 'ELO 300만 스텝', '학습 시간']]
for c in CONDS:
    e = spelo.get(c, {})
    rows.append([LABEL[c], f"{e['start']:.0f}" if 'start' in e else '–', f"{e['end']:.0f}" if 'end' in e else '–', e.get('time', '–')])
table(s, 0.6, 4.55, rows, [3.4, 2.4, 2.4, 2.4], size=13, row_h=0.42, bold_first_col=True)
text(s, 0.6, 6.62, 12.1, 0.4, 'ELO: ML-Agents가 판의 마지막 스텝 보상 부호로 승(+)·무(0)·패(−)를 정해 계산. 동시 낙하(−0.5)와 시간 종료(마지막 스텝 시간 벌점 −)는 패로 계산됨. 봇 상대 판도 포함', size=11, color=MUTED)

# 3-1. 단계별 vs 시작 모델
s = new()
title(s, '3-1. 셀프 플레이 단계별 성적', '왼쪽: 각 단계 모델 vs 셀프 플레이 전 모델, 오른쪽: 이웃 단계끼리. 칸 = 승률 (패), 200판')
rows = [['조건 (vs 시작 모델)'] + [nm for _, nm in STAGES]]
for c in CONDS:
    rows.append([SHORT[c]] + [spc(f'{c}_{k}_vs_0', '{w:.0f}% ({l:.0f}%)') for k, _ in STAGES])
table(s, 0.6, 1.8, rows, [2.2, 1.05, 1.05, 1.05, 1.05], size=13, row_h=0.55, bold_first_col=True)
rows = [['조건 (이웃 단계)', '200 vs 150만', '250 vs 200만', '300 vs 250만']]
for c in CONDS:
    rows.append([SHORT[c]] + [spc(f'{c}_{a}_vs_{b}', '{w:.0f}% ({l:.0f}%)') for a, b in (('20', '15'), ('25', '20'), ('30', '25'))])
table(s, 7.25, 1.8, rows, [2.0, 1.16, 1.16, 1.16], size=12, row_h=0.55, bold_first_col=True)
rows = [['조건', '동시 낙하', '시간 종료', '판 길이']]
for c in CONDS:
    rows.append([SHORT[c], spc(f'{c}_30_vs_0', '{mf:.0f}%'), spc(f'{c}_30_vs_0', '{to:.0f}%'), spc(f'{c}_30_vs_0', '{ln:.1f}초')])
text(s, 0.6, 4.6, 12.1, 0.35, '300만 vs 시작 모델 경기의 나머지 결과', size=14, bold=True)
table(s, 0.6, 4.98, rows, [2.2, 1.4, 1.4, 1.4], size=12, row_h=0.34, bold_first_col=True)

# 3-2. 보상 A vs B (셀프 플레이 300만끼리)
s = new()
title(s, '3-2. 보상 A vs 보상 B (셀프 플레이 300만 스텝 모델끼리)', '같은 스태미나 규칙끼리만 대결, 200판. 승·패는 보상 A 모델 기준')
rows = [['규칙', '보상 A 승', '보상 B 승', '동시 낙하', '시간 종료', '판 길이']]
for rule, lab in (('stamina', '스태미나 O'), ('physics', '스태미나 X')):
    t = f'AvsB_{rule}_30'
    rows.append([lab, spc(t, '{w:.1f}%'), spc(t, '{l:.1f}%'), spc(t, '{mf:.1f}%'), spc(t, '{to:.1f}%'), spc(t, '{ln:.1f}초')])
table(s, 0.6, 1.8, rows, [2.3, 1.9, 1.9, 1.9, 1.9, 1.9], size=14, row_h=0.6, bold_first_col=True)
text(s, 0.6, 3.85, 12.1, 0.35, '참고: 같은 모델끼리 (300만 vs 300만, 미러)', size=14, bold=True)
rows = [['조건', '한쪽 승', '다른 쪽 승', '동시 낙하', '시간 종료', '판 길이']]
for c in CONDS:
    t = f'{c}_30_mirror'
    rows.append([LABEL[c], spc(t, '{w:.1f}%'), spc(t, '{l:.1f}%'), spc(t, '{mf:.1f}%'), spc(t, '{to:.1f}%'), spc(t, '{ln:.1f}초')])
table(s, 0.6, 4.25, rows, [2.8, 1.8, 1.8, 1.8, 1.8, 1.8], size=12, row_h=0.42, bold_first_col=True)
text(s, 0.6, 6.5, 12.1, 0.3, '모델 쌍이 규칙마다 1개 (시드 1에서 시작한 모델끼리)', size=11, color=MUTED)

# 3-3. 봇 상대 성적
s = new()
title(s, '3-3. 봇 상대 승률: 셀프 플레이 전 / 후', '같은 시드 1 모델. 전 = 1장 평가 (200판), 후 = 셀프 플레이 300만 스텝 (200판)')
rows = [['조건'] + [lab for _, lab in BOTS]]
for c in CONDS:
    cells = [LABEL[c]]
    for b, _ in BOTS:
        before = ev[(c, b)][0][0] / 2 if ev[(c, b)] else None
        after = sp.get(f'{c}_30_{b}')
        cells.append(f"{before:.1f}% → {after[0] / 2:.1f}%" if before is not None and after else (f"{before:.1f}% → –" if before is not None else '–'))
    rows.append(cells)
table(s, 0.6, 1.8, rows, [2.9, 2.3, 2.3, 2.3, 2.33], size=14, row_h=0.55, bold_first_col=True)
rows = [['조건 (셀프 플레이 후)'] + [lab for _, lab in BOTS]]
for c in CONDS:
    rows.append([LABEL[c]] + [spc(f'{c}_30_{b}', '{mf:.0f} / {to:.0f} / {l:.0f}%') for b, _ in BOTS])
text(s, 0.6, 4.65, 12.1, 0.35, '셀프 플레이 후 결과 비율: 동시 낙하 / 시간 종료 / 패', size=14, bold=True)
table(s, 0.6, 5.03, rows, [2.9, 2.3, 2.3, 2.3, 2.33], size=12, row_h=0.32, bold_first_col=True)

chapter(4, '학습 상대 바꾸기: 점프 돌진 봇', '1장 모델(보상 B · 스태미나 O, 시드 1~3)에서 이어서, 학습 상대에 점프 돌진 봇을 섞어 100만 스텝')

# 4-1. 설정
s = new()
title(s, '4-1. 점프 돌진 봇과 실험 설계', '모두 보상 B · 스태미나 O. 1장 모델에서 이어서 학습했으므로 시드 1~3이 각각 짝을 이룸')
card(s, 0.6, 1.75, 12.13, 1.45)
text(s, 0.9, 1.9, 4.0, 0.4, '점프 돌진 봇 (JumpRush)', size=17, bold=True, color=BOT_RED)
bullets(s, 0.9, 2.35, 11.6, 0.85, [
    '돌진 봇과 같이 곧장 다가가 잡고 밀기. 상대와 거리가 1.2~2.6 m이고 땅에 서 있으면 점프하며 달려듦',
    '점프 쿨다운 1.2초, 점프마다 스태미나 0.15 (공통 규칙). 공중에서는 엉덩이를 띄우는 힘이 없고 이동 힘이 30%'], size=13, gap=3)
rows = [['모델 묶음', '시작', '추가 학습', '학습 상대 비율 (돌진 / 밀어내기 / 무작위 / 점프 돌진)']]
rows.append(['추가 학습 없음', '1장 모델', '없음', '40 / 40 / 20 / 0 %'])
rows.append(['대조군', '1장 모델', '100만 스텝', '40 / 40 / 20 / 0 %'])
rows.append(['실험군', '1장 모델', '100만 스텝', '30 / 30 / 15 / 25 %'])
table(s, 0.6, 3.4, rows, [2.2, 1.8, 1.8, 6.33], size=13, row_h=0.45, bold_first_col=True)
bullets(s, 0.6, 5.35, 12.1, 1.5, [
    '평가: 모델마다 봇 5종 × 200판, 파이썬 평가 스크립트 (같은 빌드, 같은 평가 시드)',
    '"상대가 점프해 떠 있음" = 상대 엉덩이가 내 엉덩이보다 0.3 m 이상 높고, 내가 들어 올린 상태는 아님 (점프하지 않는 밀어내기 봇 상대 0.6%, 무작위 봇 3.0%, 점프 돌진 봇 12.3%로 확인)'], size=13, gap=5)

# 4-2. 승률
s = new()
title(s, '4-2. 봇 상대 승률', '각 칸: 시드 평균 (최저–최고), 봇마다 200판')
rows = [['모델 묶음'] + [lab for _, lab in JR_BOTS]]
for key, lab, models in JR_GROUPS:
    cells = [lab]
    for b, _ in JR_BOTS:
        v = [x * 100 for x in jrvals(models, b, 'win')]
        cells.append((f'{mean(v):.1f}% ({min(v):.0f}–{max(v):.0f})' if len(v) > 1 else f'{v[0]:.1f}% (시드 1개)') if v else '–')
    rows.append(cells)
table(s, 0.6, 1.75, rows, [3.3, 1.77, 1.77, 1.77, 1.77, 1.75], size=12, row_h=0.6, bold_first_col=True)
rows = [['점프 돌진 봇 상대 (시드 평균)', '동시 낙하', '시간 종료', '패', '판 길이']]
for key, lab, models in JR_GROUPS:
    def m_(k, scale=100, fmt='{:.1f}%'):
        v = jrvals(models, 'JumpRush', k)
        return fmt.format(mean(v) * scale) if v else '–'
    rows.append([lab, m_('mutual'), m_('timeout'), m_('loss'), m_('len', 1, '{:.1f}초')])
table(s, 0.6, 4.4, rows, [4.3, 1.95, 1.95, 1.95, 1.98], size=12, row_h=0.45, bold_first_col=True)

# 4-3. 행동 (점프 돌진 봇 상대)
s = new()
title(s, '4-3. 점프 돌진 봇 상대 행동', '200판 × 시드별. "떠 있음" = 상대가 점프해 0.3 m 이상 높이 있음 (4-1 정의)')
rows = [['모델 (시드)', '잡기 시작 횟수', '그중 상대가 떠 있을 때', '비율', '떠 있는 상대 잡은 시간', '상대가 떠 있던 시간']]
for key, lab, models in JR_GROUPS:
    for sd, m in enumerate(models, 1):
        r = jr.get((m, 'JumpRush'))
        if not r:
            rows.append([f'{lab.split(":")[0].split(" (")[0]} · 시드 {sd}', '–', '–', '–', '–', '–'])
            continue
        g, gh = int(r['grabStarts']), int(r['grabStartsOppHigh'])
        rows.append([f'{lab.split(":")[0].split(" (")[0]} · 시드 {sd}', f'{g}', f'{gh}', f'{100 * gh / max(g, 1):.1f}%', f"{r['holdOppHigh'] * 100:.1f}%", f"{r['oppHigh'] * 100:.1f}%"])
table(s, 0.6, 1.75, rows, [2.9, 1.7, 2.0, 1.2, 2.3, 2.03], size=12, row_h=0.46, bold_first_col=True)
text(s, 0.6, 6.5, 12.1, 0.35, '시간 비율 = AI의 판단 시점(0.05초마다) 중 해당 상태였던 비율', size=11, color=MUTED)

chapter(5, '스킬: 박치기 · 펀치 · 기절 게이지', '새 행동 2개(박치기, 펀치)와 기절 게이지를 넣고, 보상 A vs 보상 B(스킬 사건 보상 포함)를 시드 3개씩 300만 스텝 학습')

# 5-1. 스킬 설정
s = new()
title(s, '5-1. 스킬과 학습 설정', '모두 스태미나 O. 스킬 모드에서는 스태미나 회복이 절반')
rows = [['스킬', '동작', '맞히면', '쿨다운 · 스태미나']]
rows.append(['박치기', '준비 자세 0.25초(머리를 뒤로) → 몸 전체 돌진. 서로 2 m 떨어져도 닿음', '상대 1초 기절(잡은 손 풀림) + 약 3 m 밀려남', '2초 · 0.2'])
rows.append(['펀치', '양팔을 번갈아 앞으로 뻗음', '상대 기절 게이지 +0.35, 조금 밀려남', '0.5초 · 0.08'])
rows.append(['기절 게이지', '초당 0.15씩 줄어듦', '1이 되면 1.5초 기절(잡은 손 풀림)', '–'])
table(s, 0.6, 1.75, rows, [1.6, 5.0, 3.6, 1.93], size=12, row_h=0.55, bold_first_col=True)
rows = [['보상 항목 (사건마다 1번)', '보상 A', '보상 B']]
rows.append(['승 / 패 / 동시 낙하 / 시간 벌점', '같음', '같음'])
rows.append(['1장 보상 B의 유도 보상 (접근·잡기·밀기·안전 복귀)', '없음', '있음'])
rows.append(['박치기 맞힘 / 맞음', '없음', '+0.1 / −0.1'])
rows.append(['펀치 맞힘 / 맞음', '없음', '+0.03 / −0.03'])
rows.append(['상대 기절시킴 / 내가 기절', '없음', '+0.15 / −0.15'])
rows.append(['기절한 상대를 링아웃', '없음', '+0.2'])
table(s, 0.6, 3.95, rows, [6.5, 2.8, 2.83], size=12, row_h=0.33, bold_first_col=True)
text(s, 0.6, 6.4, 12.1, 0.4, '행동 8가지 (1장 6가지 + 박치기 + 펀치) · 관측 45개 (1장 40개 + 내·상대 기절 게이지, 상대 박치기 중, 내 박치기·펀치 준비됨) · 학습 상대 봇 중 돌진·밀어내기 봇도 가까우면 박치기·펀치 사용', size=11, color=MUTED)

# 5-2. 봇 상대 승률
s = new()
title(s, '5-2. 봇 상대 승률', '각 칸: 시드 3개 평균 (최저–최고), 봇마다 200판. 돌진·밀어내기 봇은 스킬 사용, 무작위·만능 봇은 사용 안 함')
SK_BOTS = [('Rush', '돌진'), ('Grab', '밀어내기'), ('Random', '무작위'), ('Fsm', '만능 (학습 때 안 만남)')]
rows = [['보상'] + [lab for _, lab in SK_BOTS]]
for rw in 'AB':
    cells = [f'보상 {rw}']
    for b, _ in SK_BOTS:
        v = [skev[(f'skill_{rw}_stamina_s{sd}', b)]['win'] / skev[(f'skill_{rw}_stamina_s{sd}', b)]['n'] * 100 for sd in (1, 2, 3) if (f'skill_{rw}_stamina_s{sd}', b) in skev]
        cells.append(f'{mean(v):.1f}% ({min(v):.0f}–{max(v):.0f})' if v else '–')
    rows.append(cells)
table(s, 0.6, 1.75, rows, [1.8, 2.6, 2.6, 2.6, 2.53], size=13, row_h=0.5, bold_first_col=True)
rows = [['보상 · 봇 (시드 3개 합계 600판)', '승', '동시 낙하', '시간 종료', '패', '판 길이']]
for rw in 'AB':
    for b, lab in SK_BOTS:
        rs = [skev[(f'skill_{rw}_stamina_s{sd}', b)] for sd in (1, 2, 3) if (f'skill_{rw}_stamina_s{sd}', b) in skev]
        if not rs:
            rows.append([f'보상 {rw} · {lab.split(" (")[0]}', '–', '–', '–', '–', '–']); continue
        rows.append([f'보상 {rw} · {lab.split(" (")[0]}'] + [str(sum(x[k] for x in rs)) for k in ('win', 'mutual', 'timeout', 'loss')] + [f'{mean([x["len"] for x in rs]):.1f}초'])
table(s, 0.6, 3.6, rows, [4.2, 1.5, 1.6, 1.6, 1.5, 1.73], size=11, row_h=0.34, bold_first_col=True)

# 5-3. 스킬 사용 (학습 기록)
s = new()
title(s, '5-3. 스킬 사용 (학습 기록)', '학습 마지막 50만 스텝 평균, 한 판당 횟수. 학습 중 행동(무작위성 포함) 기준')
rows = [['모델', '박치기 사용', '박치기 맞힘', '봇 박치기에 맞음', '펀치 사용', '펀치 맞힘', '기절시킴', '기절당함', '기절 상대 링아웃']]
for rw in 'AB':
    for sd in (1, 2, 3):
        d = skst.get(f'skill_{rw}_stamina_s{sd}')
        if not d:
            rows.append([f'보상 {rw} · 시드 {sd}'] + ['–'] * 8); continue
        rows.append([f'보상 {rw} · 시드 {sd}'] + [f'{d[k]:.2f}' for k in ('Skill/Headbutts', 'Skill/HeadbuttHits', 'Skill/OpponentHeadbuttHits', 'Skill/Punches', 'Skill/PunchHits', 'Skill/StunKOsDealt', 'Skill/StunKOsTaken')] + [f"{d['Skill/StunnedRingOut'] * 100:.0f}%"])
table(s, 0.6, 1.75, rows, [1.85, 1.3, 1.3, 1.55, 1.25, 1.25, 1.2, 1.2, 1.23], size=11, row_h=0.5, bold_first_col=True)
text(s, 0.6, 5.5, 12.1, 0.4, '"봇 박치기에 맞음" = 학습 상대 봇(돌진·밀어내기)의 박치기에 맞은 횟수. "기절 상대 링아웃" = 전체 판 중, 상대가 기절한 상태로 떨어져 AI가 이긴 판의 비율', size=11, color=MUTED)

# ── 6장 공략 AI ──
import re as _re2
exev = {}
if EXEVAL:
    for ln in open(EXEVAL, encoding='utf-8'):
        m = _re2.match(r'(\w+) \| RESULT .*win (\d+) .*loss (\d+) mutual (\d+) timeout (\d+) len ([\d.]+)s n=(\d+)', ln)
        if m: exev[m[1]] = dict(win=int(m[2]), loss=int(m[3]), mutual=int(m[4]), timeout=int(m[5]), len=float(m[6]), n=int(m[7]))
if exev:
    chapter(6, '공략 AI', '1장 보상 B · 스태미나 O 시드 1 모델(대상)을 고정해 두고, 그 모델만 상대로 100만 스텝 학습한 AI')
    s = new()
    title(s, '6-1. 공략 AI vs 대상 모델', '200판씩. 공략 AI는 대상 모델에서 시작해 대상 모델만 상대로 학습')
    pct = lambda d, k: f"{d[k] / d['n'] * 100:.1f}%"
    rows = [['대결', '승', '패', '동시 낙하', '시간 종료', '판 길이']]
    for key, lab in [('exploit_vs_target', '공략 AI vs 대상 모델'), ('target_vs_target', '대상 모델 vs 대상 모델 (기준)'), ('seed2_vs_target', '보상 B 시드 2 vs 대상 모델')]:
        if key in exev:
            d = exev[key]; rows.append([lab, pct(d, 'win'), pct(d, 'loss'), pct(d, 'mutual'), pct(d, 'timeout'), f"{d['len']:.1f}초"])
    table(s, 0.6, 1.75, rows, [4.6, 1.5, 1.5, 1.5, 1.5, 1.53], size=14, row_h=0.6, bold_first_col=True)
    rows = [['공략 AI vs 봇', '돌진', '밀어내기', '무작위', '만능']]
    rows.append(['승률'] + [pct(exev[f'exploit_vs_{b}'], 'win') if f'exploit_vs_{b}' in exev else '–' for b in ('Rush', 'Grab', 'Random', 'Fsm')])
    table(s, 0.6, 4.6, rows, [3.0, 2.28, 2.28, 2.28, 2.29], size=14, row_h=0.55, bold_first_col=True)
    text(s, 0.6, 6.0, 12.1, 0.5, '대상 모델의 봇 상대 승률(1장): 돌진 98.0% · 밀어내기 99.5% · 무작위 95.5% · 만능 97.5%', size=12, color=MUTED)

# ── 7장 3인 난투 ──
ffev = {}
if FFAEVAL:
    for ln in open(FFAEVAL, encoding='utf-8'):
        m = _re2.match(r'(ffa_[AB]_stamina_s\d) (\w+) \| RESULT .*win (\d+) .*loss (\d+) mutual (\d+) timeout (\d+) len ([\d.]+)s n=(\d+)', ln)
        if m: ffev[(m[1], m[2])] = dict(win=int(m[3]), loss=int(m[4]), mutual=int(m[5]), timeout=int(m[6]), len=float(m[7]), n=int(m[8]))
if ffev:
    chapter(7, '3인 난투', 'AI 1명 + 봇 2명, 마지막까지 남으면 승. 보상 A vs B, 시드 3개 · 300만 스텝 (스태미나 O)')
    s = new()
    title(s, '7-1. 3인 난투 설정', '스태미나 O. 1:1과 같은 경기장·규칙, 시작 위치는 원 위 120도 간격 무작위')
    rows = [['항목', '내용']]
    rows.append(['승패', '봇 2명이 모두 떨어지고 AI가 남으면 승 · AI가 떨어지면 패 · 셋 다 떨어지면 동시 낙하 · 30초가 지나면 시간 종료'])
    rows.append(['봇', '0.5초마다 가장 가까운 상대(AI든 다른 봇이든)를 목표로 정함. 학습 때 봇 종류는 1:1과 같은 비율(돌진 40 · 밀어내기 40 · 무작위 20%)로 봇마다 따로 뽑음'])
    rows.append(['관측 60개', '1장 40개(나 19 · 가까운 봇 19 · 경기 2) + 먼 봇 20개(가까운 봇과 같은 19개 + 남아 있음). 칸은 거리순'])
    rows.append(['행동', '1장과 같음 (6가지)'])
    rows.append(['보상 A', '승 +1 · 패 −1 · 동시 낙하 −0.5 · 시간 벌점'])
    rows.append(['보상 B', '보상 A + 1장 유도 보상(가까운 봇 기준) + 내가 남아 있는 동안 봇이 떨어질 때마다 +0.3'])
    table(s, 0.6, 1.75, rows, [2.2, 9.93], size=13, row_h=0.62, bold_first_col=True)
    s = new()
    title(s, '7-2. 3인 난투 승률', '평가: 두 봇을 같은 종류로 고정, 200판씩. 각 칸: 시드 평균 (최저–최고)')
    FB = [('Rush', '돌진 ×2'), ('Grab', '밀어내기 ×2'), ('Random', '무작위 ×2'), ('Fsm', '만능 ×2 (학습 때 안 만남)')]
    rows = [['보상'] + [lab for _, lab in FB]]
    for rw in 'AB':
        cells = [f'보상 {rw}']
        for b, _ in FB:
            v = [ffev[(f'ffa_{rw}_stamina_s{sd}', b)]['win'] / 2 for sd in (1, 2, 3) if (f'ffa_{rw}_stamina_s{sd}', b) in ffev]
            cells.append((f'{mean(v):.1f}% ({min(v):.0f}–{max(v):.0f})' if len(v) > 1 else f'{v[0]:.1f}%') if v else '–')
        rows.append(cells)
    table(s, 0.6, 1.75, rows, [1.8, 2.6, 2.6, 2.6, 2.53], size=13, row_h=0.5, bold_first_col=True)
    rows = [['보상 · 봇 (시드 합계)', '판 수', '승', '패', '동시 낙하', '시간 종료', '판 길이']]
    for rw in 'AB':
        for b, lab in FB:
            rs = [ffev[(f'ffa_{rw}_stamina_s{sd}', b)] for sd in (1, 2, 3) if (f'ffa_{rw}_stamina_s{sd}', b) in ffev]
            if not rs: continue
            rows.append([f'보상 {rw} · {lab.split(" (")[0]}', str(sum(x['n'] for x in rs))] + [str(sum(x[k] for x in rs)) for k in ('win', 'loss', 'mutual', 'timeout')] + [f'{mean([x["len"] for x in rs]):.1f}초'])
    table(s, 0.6, 3.4, rows, [3.6, 1.3, 1.4, 1.4, 1.5, 1.5, 1.43], size=11, row_h=0.34, bold_first_col=True)

# ── 8장 스킬 vs 비스킬, 서로를 상대로 학습 (results/cross_style_slide_data.json) ──
def cross_chapter(D, num):
    SEEDS = ['1', '2', '3']
    LIGHT_BLUE = RGBColor(0x8F, 0xC1, 0xEC); DEEP_BLUE = RGBColor(0x1F, 0x5F, 0xA8)
    # ---- 숫자 도우미 ----
    S = D['seeds']; B = D['behavior']
    def vals(f):
        return [f(s) for s in SEEDS]
    def rng(xs, d=1, unit=''):
        lo, hi = min(xs), max(xs)
        return f'{lo:.{d}f}{unit}' if round(lo, d) == round(hi, d) else f'{lo:.{d}f}~{hi:.{d}f}{unit}'
    def mean(xs): return sum(xs) / len(xs)
    def win(s, k): return S[s][k]['win']
    def loss(s, k): return 100 * S[s][k]['L'] / S[s][k]['N']
    def draw(s, k): return 100 * S[s][k]['D'] / S[s][k]['N']

    # ================= 8장 표지 =================
    chapter(num, '스킬 vs 비스킬, 서로를 상대로 학습',
            '스킬 모델끼리 학습한 모델과 비스킬 모델끼리 학습한 모델에서 출발해, 상대를 노리게 학습(A·B·C)하거나 둘을 동시에 학습(D)시키고, 25개 모델 리그로 비교 · 시드 3개')

    # ================= 8-1 설계 =================
    s = new()
    title(s, '8-1. 출발 모델과 실험 설계', '공통: 스태미나 O, 스킬을 쓸 수 있는 경기장(5장 규칙). 비스킬 모델은 행동 6가지 그대로. 트랙마다 시드 1·2·3')
    text(s, 0.6, 1.7, 7.4, 0.35, '출발 모델 2개 (이전 실험에서 학습한 모델)', size=15, bold=True)
    table(s, 0.6, 2.1, [
        ['모델', '어떻게 학습했나', '행동 · 관측'],
        ['X0 = 스킬 모델 (SkillExp2)', '스킬 모델(SkillBase2)을 상대로 공략 학습', '8가지 · 45개'],
        ['P0 = 비스킬 모델 (DefendP1)', '공략 모델(ExploitL1)을 상대로 방어 학습, 스킬 없음', '6가지 · 40개'],
    ], [2.75, 3.35, 1.3], size=12, row_h=0.46, bold_first_col=True)
    card(s, 8.35, 1.7, 4.4, 2.05)
    text(s, 8.6, 1.85, 4.0, 0.35, '출발점: X0 대 P0 (200판)', size=15, bold=True)
    x0w = vals(lambda s: win(s, 'X0_vs_P0')); p0w = vals(lambda s: win(s, 'P0_vs_X0')); dr = vals(lambda s: draw(s, 'X0_vs_P0'))
    gx = vals(lambda s: B[s]['X0_vs_P0']['grabOk_perRound']); gp = vals(lambda s: B[s]['P0_vs_X0']['grabOk_perRound'])
    bullets(s, 8.6, 2.3, 4.0, 1.7, [
        [('X0 승 ', {}), (rng(x0w, 1, '%'), {'bold': True}), (' · P0 승 ', {}), (rng(p0w, 1, '%'), {'bold': True})],
        f'무승부(시간 종료·동시 낙하) {rng(dr, 1, "%")}',
        f'판당 잡기 성공 X0 {rng(gx)} · P0 {rng(gp)}회',
    ], size=12, gap=6)
    text(s, 0.6, 3.95, 12.1, 0.35, [[('학습 트랙 4개', {'bold': True}), ('   A·B·C는 6장 공략 AI처럼 상대 모델 하나를 고정해 두고 그 상대만으로 학습', {'size': 12, 'color': MUTED})]], size=15)
    table(s, 0.6, 4.35, [
        ['트랙', '학습하는 쪽', '학습 상대', '길이'],
        ['A', '스킬 모델 X0', '고정된 비스킬 P0', '100만 스텝'],
        ['B', '비스킬 모델 P0', '고정된 스킬 X0', '100만 스텝'],
        ['C', 'P0에 박치기·펀치를 붙인 모델 (행동 6→8, 관측 40→45)', '고정된 스킬 X0', '100만 스텝'],
        ['D', '스킬 모델(X0에서 출발)과 비스킬 모델(P0에서 출발)을 동시에', '서로', '200만 스텝, 50만마다 저장'],
    ], [0.8, 6.3, 2.4, 2.6], size=12, row_h=0.4, bold_first_col=True)
    text(s, 0.6, 6.42, 12.1, 0.5, ['평가: 자리를 바꿔 100+100판 = 200판. 승률 = 이긴 판 / 200판, 나머지는 패·무승부', 'S(%) = 100 × (승 − 패) / 전체 판수(무승부 포함). 유의성은 S 차이의 95% 신뢰구간으로 판정'], size=11, color=MUTED, gap=2)

    # ================= 8-2 A·B·C =================
    s = new()
    title(s, '8-2. 노린 상대에게 이기나 (A · B · C)', '막대·표는 승률(막대: 시드 평균, 표: 시드별, 200판씩), 유의 판정은 시드별 S 차이. 시드 2·3은 같은 기준선')
    cats = ['A: 스킬 → 대 P0', 'B: 비스킬 → 대 X0', 'C: 스킬 해금 → 대 X0']
    before = [mean(vals(lambda s: win(s, 'X0_vs_P0'))), mean(vals(lambda s: win(s, 'P0_vs_X0'))), mean(vals(lambda s: win(s, 'P0_vs_X0')))]
    after = [mean(vals(lambda s: win(s, k))) for k in ('A_vs_P0', 'B_vs_X0', 'C_vs_X0')]
    cd = CategoryChartData(); cd.categories = cats
    cd.add_series('학습 전', [round(v, 1) for v in before]); cd.add_series('학습 후', [round(v, 1) for v in after])
    gf = s.shapes.add_chart(XL_CHART_TYPE.COLUMN_CLUSTERED, Inches(0.6), Inches(1.7), Inches(6.4), Inches(4.6), cd)
    ch = gf.chart; chart_style(ch)
    ch.value_axis.maximum_scale = 100; ch.value_axis.minimum_scale = 0
    ch.value_axis.has_title = False
    for ser, col in zip(ch.series, (GRAY, AI_BLUE)):
        ser.format.fill.solid(); ser.format.fill.fore_color.rgb = col
    pl = ch.plots[0]; pl.gap_width = 60; pl.has_data_labels = True
    pl.data_labels.number_format = '0.0"%"'; pl.data_labels.number_format_is_linked = False
    pl.data_labels.position = XL_LABEL_POSITION.OUTSIDE_END; pl.data_labels.font.size = Pt(12)
    text(s, 0.6, 6.35, 6.4, 0.3, '승률 (%)', size=11, color=MUTED)

    def cell(s, before_k, after_k):
        return f'{win(s, before_k):.1f}→{win(s, after_k):.1f}'
    table(s, 7.35, 1.75, [
        ['승률 % (전→후)', '시드 1', '시드 2', '시드 3'],
        ['A: 대 P0'] + [cell(x, 'X0_vs_P0', 'A_vs_P0') for x in SEEDS],
        ['B: 대 X0'] + [cell(x, 'P0_vs_X0', 'B_vs_X0') for x in SEEDS],
        ['C: 대 X0'] + [cell(x, 'P0_vs_X0', 'C_vs_X0') for x in SEEDS],
    ], [1.65, 1.25, 1.25, 1.25], size=12, row_h=0.45, bold_first_col=True)
    bullets(s, 7.35, 3.85, 5.4, 2.9, [
        [('A·B: 시드 3개 모두 ', {}), ('유의하게 개선', {'bold': True}), ('. 100만 스텝 만에 노린 상대를 크게 이김', {})],
        '시드 평균 승률 상승: A +34.2%p, B +37.8%p, C +13.3%p. B는 스킬 관측·스킬 보상 없이 학습',
        [('C: 망가지지는 않았지만 대 X0 성적이 ', {}), ('3/3 모두 B보다 낮음', {'bold': True})],
        'B와 C는 행동 수·관측·스킬 보상·이식 및 옵티마이저 초기화가 함께 달라서, "스킬을 주면 학습이 늦다"고 단정하지 않음',
    ], size=13, gap=7)

    # ================= 8-3 D 세대 대전표 =================
    s = new()
    title(s, '8-3. 동시 학습(D): 세대 대전표', '행 = 스킬 모델 세대, 열 = 비스킬 모델 세대. 칸 = 스킬 모델 승률 (패율), 시드 3개 평균, 칸마다 200판 × 3')
    G = [('500k', '50만'), ('1M', '100만'), ('1.5M', '150만'), ('2M', '200만')]
    rows = [['스킬 ＼ 비스킬'] + [g[1] for g in G]]
    cc = {}
    for i, (sg, sl) in enumerate(G, start=1):
        row = [f'스킬 {sl}']
        for j, (pg, _) in enumerate(G, start=1):
            cells = [S[x]['duel'][sg][pg] for x in SEEDS]
            w = mean([c['win'] for c in cells]); l = mean([100 * c['L'] / c['N'] for c in cells]); sv = mean([c['S'] for c in cells])
            row.append(f'{w:.1f}% ({l:.1f}%)')
            if sv >= 20: cc[(i, j)] = AI_BLUE
            elif sv <= -20: cc[(i, j)] = BOT_RED
        rows.append(row)
    table(s, 0.6, 1.75, rows, [1.6, 1.5, 1.5, 1.5, 1.5], size=13, row_h=0.62, bold_first_col=True, color_cells=cc)
    text(s, 0.6, 5.0, 7.6, 0.6, [[('파랑', {'bold': True, 'color': AI_BLUE}), (' = 스킬 쪽이 크게 우세 (S ≥ +20)   ', {}),
                                  ('빨강', {'bold': True, 'color': BOT_RED}), (' = 비스킬 쪽이 크게 우세 (S ≤ −20)', {})]], size=12, color=MUTED)
    text(s, 0.6, 5.35, 7.6, 0.6, 'S(%) = 100 × (승 − 패) / 전체 판수. S = 0이면 승수와 패수가 같음', size=12, color=MUTED)
    bullets(s, 8.55, 1.75, 4.2, 5.0, [
        [('상대 세대를 고정하면 ', {}), ('양쪽 모두 대체로 세대마다 나아짐', {'bold': True}), (' (시드 3에 일부 예외)', {})],
        '앞 세대보다 유의하게 나아진 비교: 스킬 20~23/24, 비스킬 17~18/24',
        '150만 → 200만에서는 개선이 둔해짐 (비스킬 1/12)',
        '같은 200만끼리는 시드 3개 모두 스킬 쪽이 유의하게 앞섬 (S +21.0 ~ +39.5)',
        '스킬 적중 보상은 스킬 쪽만 받음 (비스킬 쪽은 스킬 관측·보상 없음)',
        '200만 대전에서 담합·점수 쌓기 의심 기준 미충족 (3/3)',
    ], size=13, gap=8)

    # ================= 8-4 행동 =================
    s = new()
    title(s, '8-4. 무엇이 달라졌나 (행동 통계)', '자리를 바꾼 200판 평균, 판당 횟수. 범위 = 시드 3개. 통계로만 봄 (영상으로 확인하지 않음)')
    def br(model_key, k, d=2):
        return rng(vals(lambda s: B[s][model_key][k]), d)
    text(s, 0.6, 1.7, 5.9, 0.35, '스킬 모델: 방어형 P0 상대', size=15, bold=True)
    table(s, 0.6, 2.1, [
        ['판당', 'X0 (학습 전)', 'A (학습 후)'],
        ['잡기 성공', br('X0_vs_P0', 'grabOk_perRound', 1), br('A_vs_P0', 'grabOk_perRound', 1)],
        ['박치기 사용', br('X0_vs_P0', 'hbTry_perRound', 1), br('A_vs_P0', 'hbTry_perRound', 1)],
        ['펀치 사용', br('X0_vs_P0', 'punchTry_perRound', 1), br('A_vs_P0', 'punchTry_perRound', 1)],
        ['판 길이 (초)', br('X0_vs_P0', 'avgLen_s', 1), br('A_vs_P0', 'avgLen_s', 1)],
    ], [2.1, 1.9, 1.9], size=13, row_h=0.46, bold_first_col=True, color_cells={(1, 2): AI_BLUE})
    text(s, 6.85, 1.7, 5.9, 0.35, '비스킬 모델: 스킬 X0 상대', size=15, bold=True)
    table(s, 6.85, 2.1, [
        ['판당', 'P0 (학습 전)', 'B (학습 후)'],
        ['기절당함', br('P0_vs_X0', 'stunTaken_perRound'), br('B_vs_X0', 'stunTaken_perRound')],
        ['펀치 맞음', br('P0_vs_X0', 'punchTaken_perRound', 1), br('B_vs_X0', 'punchTaken_perRound', 1)],
        ['박치기 맞음', br('P0_vs_X0', 'hbTaken_perRound', 1), br('B_vs_X0', 'hbTaken_perRound', 1)],
        ['판 길이 (초)', br('P0_vs_X0', 'avgLen_s', 1), br('B_vs_X0', 'avgLen_s', 1)],
    ], [2.1, 1.9, 1.9], size=13, row_h=0.46, bold_first_col=True, color_cells={(1, 2): AI_BLUE, (2, 2): AI_BLUE})
    card(s, 0.6, 4.6, 12.15, 1.75)
    bullets(s, 0.85, 4.8, 11.7, 1.5, [
        [('출발점에서 스킬 모델 X0의 잡기 성공은 비스킬 P0의 약 1/4', {'bold': True}),
         (f' (판당 {rng(gx)}회 대 {rng(gp)}회)', {})],
        'A는 판당 펀치 사용이 줄고, 잡기 성공은 판당·초당 모두 늘어남 (판 길이는 약 16초 → 11초)',
        'B는 판 길이 차이를 빼려고 초당으로 봐도 덜 맞음: 기절 48~68% 감소, 펀치 16~24% 감소, 박치기 3~8% 감소',
    ], size=14, gap=9)

    # ================= 8-5 리그 =================
    s = new()
    title(s, '8-5. 25개 모델 리그', '이전 리그 모델 10개 + 이번 모델 15개(시드마다 A·B·C·D 스킬 200만·D 비스킬 200만). 모든 쌍 200판, 모델당 4,800판')
    def short(m):
        m = m.replace('AI_', '')
        table_ = {'SkillCrackA': 'A{} 스킬 공략', 'PhysDodgeB': 'B{} 비스킬 회피', 'SkillUnlockC': 'C{} 스킬 해금'}
        for k, v in table_.items():
            if m.startswith(k): return v.format(m[len(k):])
        if m.startswith('SkillDuelD'): return f'D{m[10]} 스킬 200만'
        if m.startswith('PhysDuelD'): return f'D{m[9]} 비스킬 200만'
        return m + {'SkillExp2': ' (X0, 이전 1위)', 'DefendP1': ' (P0)'}.get(m, '')
    rk = sorted(D['league']['ranking'], key=lambda r: r['rank'])
    labels = [f"{r['rank']}. {short(r['model'])}" for r in rk]
    svals = [round(r['S_pct'], 1) for r in rk]
    cd = CategoryChartData(); cd.categories = list(reversed(labels)); cd.add_series('S', list(reversed(svals)))
    gf = s.shapes.add_chart(XL_CHART_TYPE.BAR_CLUSTERED, Inches(0.6), Inches(1.6), Inches(7.6), Inches(5.35), cd)
    ch = gf.chart; chart_style(ch, legend=False)
    ch.value_axis.maximum_scale = 50; ch.value_axis.minimum_scale = -50
    from pptx.oxml.ns import qn
    from lxml import etree
    cat = ch.category_axis._element
    skip = etree.SubElement(cat, qn('c:tickLblSkip')); skip.set('val', '1')
    nml = cat.find(qn('c:noMultiLvlLbl'))
    if nml is not None: nml.addprevious(skip)
    from pptx.enum.chart import XL_TICK_LABEL_POSITION
    ch.category_axis.tick_label_position = XL_TICK_LABEL_POSITION.LOW
    ch.category_axis.tick_labels.font.size = Pt(9); ch.value_axis.tick_labels.font.size = Pt(10)
    pl = ch.plots[0]; pl.gap_width = 35; pl.has_data_labels = True
    pl.data_labels.number_format = '+0.0;−0.0'; pl.data_labels.number_format_is_linked = False
    pl.data_labels.position = XL_LABEL_POSITION.OUTSIDE_END; pl.data_labels.font.size = Pt(9)
    ser = ch.series[0]; ser.invert_if_negative = False
    for i, r in enumerate(reversed(rk)):
        m = r['model']
        col = DEEP_BLUE if 'Duel' in m and r['rank'] <= 15 else LIGHT_BLUE if r['rank'] <= 15 else GRAY
        pt = ser.points[i]; pt.format.fill.solid(); pt.format.fill.fore_color.rgb = col
    top_old = next(r for r in rk if r['model'] == 'AI_SkillExp2')
    bullets(s, 8.55, 1.75, 4.2, 4.6, [
        [('1~4위가 모두 D(동시 학습) 200만 모델', {'bold': True}), (' (스킬 1·2·4위, 비스킬 3위)', {})],
        '이번 모델 15개가 1~15위, 이전 모델 10개가 16~25위',
        f"이전 리그 1위 SkillExp2(X0)는 {top_old['rank']}위",
        'A 대 B(같은 시드, 서로 상대의 출발 모델을 노린 두 모델): A 기준 유의 승 0/3 · 유의 패 1/3 · 차이 없음 2/3',
        '같은 시드의 A·B·X0·P0 사이에 유의한 승패 순환 없음 (0/3)',
        'D는 정책마다 200만 스텝, A·B·C는 100만 스텝 학습 (학습량 차이)',
    ], size=13, gap=8)
    text(s, 8.55, 6.15, 4.2, 0.8, [[('■ ', {'color': DEEP_BLUE}), ('D 200만  ', {}), ('■ ', {'color': LIGHT_BLUE}), ('A·B·C  ', {}), ('■ ', {'color': GRAY}), ('이전 모델', {})],
                                  '막대 = 리그 S(%) = 100 × (승 − 패) / 4,800판, 이 값으로 순위를 매김'], size=11, color=MUTED, gap=3)

    # ================= 8-6 봇 상대 + 정리 =================
    s = new()
    title(s, '8-6. 봇 상대 승률과 정리', '각 칸: 시드 3개 평균 승률, 봇마다 200판. 돌진·밀어내기 봇은 스킬 사용')
    BOTS = [('Rush', '돌진'), ('Grab', '밀어내기'), ('Random', '무작위'), ('Fsm', '만능')]
    NAMES = [('X0', '스킬 모델 X0 (출발)'), ('P0', '비스킬 모델 P0 (출발)'), ('A', 'A 스킬 공략'), ('B', 'B 비스킬 회피'),
             ('C', 'C 스킬 해금'), ('DS', 'D 스킬 200만'), ('DP', 'D 비스킬 200만')]
    rows = [['모델'] + [b[1] for b in BOTS] + ['4종 평균']]
    for k, lab in NAMES:
        per = [mean([S[x]['bots'][k][b]['win'] for x in SEEDS]) for b, _ in BOTS]
        rows.append([lab] + [f'{v:.1f}%' for v in per] + [f'{mean(per):.1f}%'])
    table(s, 0.6, 1.7, rows, [2.7, 1.25, 1.25, 1.25, 1.25, 1.35], size=12, row_h=0.43, bold_first_col=True)
    cavg = vals(lambda x: mean([S[x]['bots']['C'][b]['win'] for b, _ in BOTS]) - mean([S[x]['bots']['P0'][b]['win'] for b, _ in BOTS]))
    bullets(s, 0.6, 5.3, 9.05, 1.5, [
        '망각 기준(4종 평균 S가 출발 모델보다 10%p 넘게 하락): C 2/3, A·B·D 0/3',
        f"승률로는 C가 출발 모델 P0보다 4종 평균 {rng([-v for v in cavg], 1)}%p 낮음. 봇별로는 떨어진 칸도 있음 (예: D 비스킬 200만의 만능 봇 96.8% → 80.3%)",
    ], size=13, gap=6)
    card(s, 9.95, 1.7, 2.8, 5.05, fill=NAVY)
    text(s, 10.2, 1.9, 2.35, 0.4, '정리', size=18, bold=True, color=GOLD)
    bullets(s, 10.2, 2.45, 2.4, 4.2, [
        '상대를 노려 100만 스텝 더 학습하면 그 상대를 크게 이김 (A·B 3/3)',
        'C는 대 X0 S가 B보다 3/3 낮았고, 봇 망각 기준에는 2/3 해당',
        '둘을 동시에 학습시키면 대체로 세대마다 양쪽 다 나아지고, 리그 1~4위를 차지 (학습량 2배)',
    ], size=13, color=WHITE, gap=10)

VISION_NO = 8 if ffev else (7 if exev else 6)
if CROSS:
    cross_chapter(json.load(open(CROSS, encoding='utf-8')), VISION_NO)
    VISION_NO += 1
chapter(VISION_NO, '번외: 화면 입력 (비전)', '위에서 내려다본 화면을 입력으로 받는 모델')

# 14. 비전
s = new()
title(s, '번외: 화면 입력 모델 (비전)', '위에서 내려다본 64×64 컬러 화면 2장 + 내 몸 감각 17개, 보상 B · 스태미나 O, 100만 스텝, 시드 1')
rows = [['상대 (200판)', '비전 모델 (100만 스텝)', '숫자 입력 모델 (rewardB, 300만 스텝)']]
for b, lab in BOTS:
    v = extra.get(('visionB_1M', b)); r = extra.get(('rewardB_ref', b))
    rows.append([lab, f'승 {v[0] / 2:.0f}% · 패 {v[1] / 2:.0f}% · 동시 낙하 {v[2] / 2:.0f}%', f'승 {r[0] / 2:.0f}% · 패 {r[1] / 2:.0f}% · 동시 낙하 {r[2] / 2:.0f}%'])
table(s, 0.6, 1.8, rows, [2.2, 5.0, 4.93], size=13, row_h=0.55, bold_first_col=True)
bullets(s, 0.6, 4.75, 12.1, 2.1, [
    '학습 중 승률: 50만 스텝 27% → 100만 스텝 16% (숫자 입력 rewardB는 같은 시점 52% → 92%)',
    '비전 학습에 쓴 빌드는 쉐이더 수정 전 설정으로 만들어짐. 같은 설정으로 만든 실행 파일의 화면이 전부 분홍색으로 출력됨',
    '빌드 설정 수정 후(Standard 쉐이더 항상 포함) 화면이 정상 색으로 출력됨. 비전 모델은 수정 후 빌드로 아직 학습하지 않음'], size=13, gap=6)

# 15. 진행 상황
JR_STATUS = '완료 · 평가 완료' if all((m, 'Fsm') in jr for _, _, ms in JR_GROUPS for m in ms) else ('일부 완료' if jr else '안 함')
SP_STATUS = '완료 · 평가 완료' if len(sp) >= 40 else ('평가 일부' if sp else '진행 중')
s = new()
title(s, '진행 상황', '스킬 vs 비스킬 실험 반영 시점 기준' if CROSS else '3인 난투 평가 반영 시점 기준')
rows = [['항목', '상태'],
        ['2×2 학습 (조건 4개 × 시드 3개, 300만 스텝)', '완료 (12개)'],
        ['2×2 평가 (봇 4종 × 200판)', '완료'],
        ['행동 통계 (돌진·만능 봇 × 100판)', '완료'],
        ['셀프 플레이: 조건 4개의 시드 1 모델에서 이어서 300만 스텝 (경기장 절반 AI vs AI)', SP_STATUS],
        ['점프 돌진 봇 실험 (대조군·실험군 × 시드 3개, +100만 스텝)', JR_STATUS],
        ['봇 피지컬 단계별 평가 (재학습 없음)', '완료' if bpev else '안 함'],
        ['스킬 (박치기·펀치) 보상 A vs B, 시드 3개 · 300만 스텝', ('완료 · 평가 완료' if len(skev) >= 24 else '학습 완료 · 평가 일부') if skst else '안 함'],
        ['공략 AI (보상 B 시드 1 모델만 상대로 100만 스텝)', '완료 · 평가 완료' if exev else '학습 완료 · 평가 안 함'],
        ['3인 난투 보상 A vs B, 시드 3개 · 300만 스텝', '완료 · 평가 완료' if len(ffev) >= 24 else (f'평가 {len(ffev)}/24' if ffev else '진행 중')],
] + ([['스킬 vs 비스킬 서로 상대로 학습 (트랙 A·B·C·D × 시드 3개, 25개 모델 리그)', '완료 · 평가 완료']] if CROSS else []) + [
        ['README 정리', '완료'],
        ['비전 모델 재학습 (수정한 빌드)', '안 함 (제외)']]
table(s, 0.6, 1.7, rows, [8.6, 3.53], size=12, row_h=0.39, bold_first_col=False)

prs.save(OUT)
print('saved', OUT, n, 'slides')
