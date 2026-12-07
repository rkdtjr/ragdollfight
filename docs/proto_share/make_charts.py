#!/usr/bin/env python3
"""14장 개조식 공유 자료용 실측 차트 6종 생성 (자가대련 제외, 일반 한국어 라벨)."""
import json, os
import numpy as np
import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt
import matplotlib.font_manager as fm

FONT_CANDIDATES = ["NanumBarunGothic", "NanumGothic", "DejaVu Sans"]
avail = {f.name for f in fm.fontManager.ttflist}
font_name = next((c for c in FONT_CANDIDATES if c in avail), "DejaVu Sans")
plt.rcParams.update({
    "font.family": font_name,
    "axes.unicode_minus": False,
    "axes.spines.top": False,
    "axes.spines.right": False,
    "axes.edgecolor": "#CBD5E1",
    "axes.linewidth": 0.9,
    "grid.color": "#E2E8F0",
    "grid.linewidth": 0.7,
    "figure.facecolor": "white",
    "axes.facecolor": "white",
    "savefig.dpi": 260,
    "savefig.bbox": "tight",
    "savefig.pad_inches": 0.14,
})

DATA = json.load(open("/home/noah0/.gemini/antigravity-cli/brain/18966e91-9ac6-4f6b-8ed4-ad15e416b07b/scratch/v2_tb_curves.json"))
OUT_DIR = "/home/noah0/workbench/ragdollfight/docs/proto_share/fig"
os.makedirs(OUT_DIR, exist_ok=True)

C_GRAY  = "#64748B"
C_AMBER = "#D97706"
C_BLUE  = "#2563EB"
C_TEAL  = "#0D9488"
C_RED   = "#DC2626"
C_PURP  = "#7C3AED"
C_NAVY  = "#0F172A"


def smooth(y, w=5):
    y = np.asarray(y, dtype=float)
    if len(y) < w:
        return y
    out = np.empty_like(y)
    for i in range(len(y)):
        out[i] = y[max(0, i - w + 1):i + 1].mean()
    return out


def interp_group(run_names, tag, grid):
    curves = []
    for r in run_names:
        pts = DATA.get(r, {}).get(tag, [])
        if not pts:
            continue
        xs = np.array([p[0] for p in pts], dtype=float)
        ys = smooth([p[1] for p in pts], w=5)
        curves.append(np.interp(grid, xs, ys))
    return np.array(curves)


# 1. 실력에 맞춰 턱과 난간 높이를 올리는 과정
def make_chart_curriculum():
    grid = np.linspace(0, 1_500_000, 120)
    gx = grid / 1e4
    fig, ax = plt.subplots(figsize=(9.2, 3.6))
    ax.axhline(100, color=C_GRAY, linestyle="--", linewidth=1.7, label="처음부터 원래 높이 그대로")
    for lbl, runs, col in [
        ("턱 높이만 천천히 올림 (시드 3개)",              ["v2_1_win_s1", "v2_1_win_s2", "v2_1_win_s3"],   C_BLUE),
        ("턱 높이 조절 + 떨어뜨릴 방향 정보 (시드 3개)",    ["v2_12_win_s1", "v2_12_win_s2", "v2_12_win_s3"], C_TEAL),
    ]:
        arr = interp_group(runs, "Proto/WallScale", grid) * 100.0
        ax.plot(gx, arr.mean(axis=0), color=col, linewidth=2.6, label=lbl)
        ax.fill_between(gx, arr.min(axis=0), arr.max(axis=0), color=col, alpha=0.14)
    ax.annotate("약 70만 스텝쯤\n원래 높이(100%) 도달", xy=(70, 99), xytext=(88, 60),
                fontsize=9.5, color=C_TEAL, fontweight="bold",
                arrowprops=dict(arrowstyle="->", color=C_TEAL, lw=1.3))
    ax.set_xlabel("학습 진행량 (만 스텝)", fontsize=10.5)
    ax.set_ylabel("턱·난간 높이 (원래 높이 대비 %)", fontsize=10.2)
    ax.set_xlim(0, 150); ax.set_ylim(-4, 110)
    ax.grid(True, axis="y")
    ax.legend(loc="lower right", frameon=True, facecolor="white", edgecolor="#E2E8F0", fontsize=9.2)
    fig.savefig(os.path.join(OUT_DIR, "chart_curriculum.png"))
    plt.close(fig)


# 2. 4가지 학습 조건 승률 비교 (300만 스텝)
def make_chart_ablation_win():
    grid = np.linspace(0, 3_000_000, 150)
    gx = grid / 1e4
    groups = [
        ("보조 없이 그대로 학습 (시드 2개)",                ["v2_0_base_s1", "v2_0_base_s2"],               C_GRAY,  "--", 1.9),
        ("떨어뜨릴 방향 정보만 추가 (시드 2개)",            ["v2_2_obs_s1", "v2_2_obs_s2"],                 C_AMBER, "-.", 2.2),
        ("턱 높이만 천천히 올림 (시드 3개)",                ["v2_1_win_s1", "v2_1_win_s2", "v2_1_win_s3"],  C_BLUE,  "-",  2.4),
        ("턱 높이 조절 + 방향 정보 함께 적용 (시드 3개)",   ["v2_12_win_s1", "v2_12_win_s2", "v2_12_win_s3"], C_TEAL, "-", 3.0),
    ]
    fig, ax = plt.subplots(figsize=(9.4, 3.7))
    for label, runs, col, ls, lw in groups:
        arr = interp_group(runs, "Proto/Win", grid) * 100.0
        ax.plot(gx, arr.mean(axis=0), color=col, linestyle=ls, linewidth=lw, label=label)
        ax.fill_between(gx, arr.min(axis=0), arr.max(axis=0), color=col, alpha=0.13)
        if "보조 없이" in label:
            for r_arr in arr:
                ax.plot(gx, r_arr, color=col, linestyle=":", linewidth=1.1, alpha=0.65)
            ax.annotate("두 번째 시도: 끝까지 승률 0%\n(시간 종료 88.6%)", xy=(260, 2.5), xytext=(200, 22),
                        fontsize=9.2, color=C_RED, fontweight="bold",
                        arrowprops=dict(arrowstyle="->", color=C_RED, lw=1.2))
    ax.set_xlabel("학습 진행량 (만 스텝)", fontsize=10.5)
    ax.set_ylabel("승률 (%)", fontsize=10.5)
    ax.set_xlim(0, 305); ax.set_ylim(-3, 103)
    ax.grid(True, axis="y")
    ax.legend(loc="upper left", frameon=True, facecolor="white", edgecolor="#E2E8F0", fontsize=8.9)
    fig.savefig(os.path.join(OUT_DIR, "chart_ablation_win.png"))
    plt.close(fig)


# 3. 점프·발차기·박치기 시작 확률 비교 (동일 경기장 100만 스텝 예비 비교)
def make_chart_moves_bias():
    g1 = np.linspace(0, 1_000_000, 90)
    gx1 = g1 / 1e4
    fig, ax = plt.subplots(figsize=(9.2, 3.6))
    for lbl, run, col, ls in [
        ("처음부터 50% 확률로 버튼 열기 (100만 스텝)", "v2_12_moves_1M",      C_RED,  "--"),
        ("초반에 7.6%로 낮춰 시작하기 (100만 스텝)",    "v2_12_moves_bias_1M", C_TEAL, "-"),
    ]:
        arr = interp_group([run], "Proto/Win", g1)[0] * 100.0
        ax.plot(gx1, arr, color=col, linestyle=ls, linewidth=2.8, label=lbl)
    ax.annotate("공중에서 뒤집혀 스스로 기절\n(판당 평균 1.18회)", xy=(72, 8.5), xytext=(45, 28),
                fontsize=9.2, color=C_RED, fontweight="bold",
                arrowprops=dict(arrowstyle="->", color=C_RED, lw=1.2))
    ax.annotate("필요한 때만 골라 쓰며\n81.8%까지 상승", xy=(94, 80.5), xytext=(56, 52),
                fontsize=9.2, color=C_TEAL, fontweight="bold",
                arrowprops=dict(arrowstyle="->", color=C_TEAL, lw=1.2))
    ax.set_xlabel("학습 진행량 (만 스텝, 동일 경기장 시드 1개 비교)", fontsize=10.2)
    ax.set_ylabel("승률 (%)", fontsize=10.5)
    ax.set_xlim(0, 102); ax.set_ylim(-3, 98)
    ax.grid(True, axis="y")
    ax.legend(loc="upper left", frameon=True, facecolor="white", edgecolor="#E2E8F0", fontsize=9.2)
    fig.savefig(os.path.join(OUT_DIR, "chart_moves_bias.png"))
    plt.close(fig)


# 4. 확장 기술 본 실험 300만 스텝 효과 (상대 기절 횟수 + 기술 사용 비율)
def make_chart_moves_effect():
    fig, (ax1, ax2) = plt.subplots(1, 2, figsize=(9.4, 3.55), gridspec_kw={"width_ratios": [1.0, 1.25]})
    labels = ["기본 동작만\n(시드 3개)", "확장 기술 추가\n(시드 3개)"]
    kos = [0.44, 0.65]
    b1 = ax1.bar([0, 1], [44, 65], width=0.46, color=[C_GRAY, C_TEAL], alpha=0.92)
    for bar, v in zip(b1, kos):
        ax1.text(bar.get_x() + bar.get_width()/2, bar.get_height() + 2.0, f"판당 {v:.2f}회",
                 ha="center", va="bottom", fontsize=10, fontweight="bold", color=C_NAVY)
    ax1.annotate("+48% 상승", xy=(1, 65), xytext=(0.45, 80),
                 fontsize=9.8, fontweight="bold", color=C_TEAL, ha="center",
                 arrowprops=dict(arrowstyle="->", color=C_TEAL, lw=1.3))
    ax1.set_title("판당 상대 기절 횟수 (300만 스텝)", fontsize=10.8, fontweight="bold", pad=8, color=C_NAVY)
    ax1.set_xticks([0, 1]); ax1.set_xticklabels(labels, fontsize=9.5)
    ax1.set_ylabel("상대 기절 횟수 (×100)", fontsize=9.5)
    ax1.set_ylim(0, 92); ax1.grid(True, axis="y")

    techs = ["발차기", "점프", "박치기"]
    rates = [11.7, 3.5, 2.2]
    b2 = ax2.bar(techs, rates, width=0.46, color=[C_TEAL, C_BLUE, C_AMBER], alpha=0.92)
    for bar, v in zip(b2, rates):
        ax2.text(bar.get_x() + bar.get_width()/2, v + 0.35, f"{v:.1f}%",
                 ha="center", va="bottom", fontsize=10, fontweight="bold", color=C_NAVY)
    ax2.set_title("확장 기술 실제 사용 비율 (시드 3개 평균)", fontsize=10.8, fontweight="bold", pad=8, color=C_NAVY)
    ax2.set_ylabel("전체 행동 중 비율 (%)", fontsize=9.5)
    ax2.set_ylim(0, 15.5); ax2.grid(True, axis="y")

    fig.tight_layout(w_pad=2.4)
    fig.savefig(os.path.join(OUT_DIR, "chart_moves_effect.png"))
    plt.close(fig)


# 5. 고정 봇 4종 100판 평가 (자가대련 제외, 깔끔한 3종 비교)
def make_chart_eval_bots_clean():
    fig, ax = plt.subplots(figsize=(9.4, 3.85))
    bots = ["만능 봇\n(때리고 기절시켜 던짐\n들리면 반격)", "잡기 특화 봇\n(다가가서 먼저\n붙잡아 들기)", "연타 봇\n(붙어서 주먹\n계속 휘두름)", "무작위 봇\n(아무 버튼이나\n무작위 입력)"]
    models = [
        ("2-layer MLP · 기본 동작 (평균 88.8%)",   [96, 65, 98, 96], C_TEAL),
        ("2-layer MLP · 확장 기술 (평균 90.0%)",   [94, 73, 97, 96], C_BLUE),
        ("4-layer Mamba · 기본 동작 (평균 88.3%)", [91, 70, 97, 95], C_PURP),
    ]
    x = np.arange(len(bots))
    w = 0.24
    for idx, (lbl, vals, col) in enumerate(models):
        bars = ax.bar(x + (idx - 1)*w, vals, w, color=col, label=lbl)
        for b, v in zip(bars, vals):
            ax.text(b.get_x() + b.get_width()/2, v + 1.4, f"{v}%", ha="center", va="bottom", fontsize=9.0, fontweight="bold", color=C_NAVY)
    ax.set_xticks(x); ax.set_xticklabels(bots, fontsize=9.2)
    ax.set_ylabel("승률 (%, 각 100판)", fontsize=10.2)
    ax.set_ylim(0, 112); ax.grid(True, axis="y")
    ax.legend(loc="lower center", bbox_to_anchor=(0.5, -0.34), ncol=3, frameon=False, fontsize=9.0)
    fig.savefig(os.path.join(OUT_DIR, "chart_eval_bots_clean.png"))
    plt.close(fig)


# 6. 부록: 작은 기본 신경망 vs 큰 신경망 3종 (300만 스텝)
def make_chart_backbones():
    grid = np.linspace(0, 3_000_000, 150)
    gx = grid / 1e4
    fig, ax = plt.subplots(figsize=(9.2, 3.65))
    mlp_arr = interp_group(["v2_12_win_s1", "v2_12_win_s2", "v2_12_win_s3"], "Proto/Win", grid) * 100.0
    ax.plot(gx, mlp_arr.mean(axis=0), color=C_TEAL, linewidth=3.0, label="2-layer MLP (0.16M, 시드 3개): 92.7% ± 1.4%, 35분")
    ax.fill_between(gx, mlp_arr.min(axis=0), mlp_arr.max(axis=0), color=C_TEAL, alpha=0.14)
    for lbl, run, col, ls in [
        ("4-layer Mamba (3.54M, 시드 1개): 88.7%, 73분",    "v2_arch_mamba_3M",          C_PURP,  "-"),
        ("FT-Transformer (0.63M, 시드 1개): 88.1%, 36분",   "v2_arch_ft_transformer_3M", C_BLUE,  "--"),
        ("BroResNet (1.22M, 시드 1개): 87.3%, 30분",        "v2_arch_bro_resnet_3M",     C_AMBER, "-."),
    ]:
        arr = interp_group([run], "Proto/Win", grid)[0] * 100.0
        ax.plot(gx, arr, color=col, linestyle=ls, linewidth=2.2, label=lbl)
    ax.set_xlabel("학습 진행량 (만 스텝)", fontsize=10.5)
    ax.set_ylabel("승률 (%)", fontsize=10.5)
    ax.set_xlim(0, 305); ax.set_ylim(-3, 103)
    ax.grid(True, axis="y")
    ax.legend(loc="lower right", frameon=True, facecolor="white", edgecolor="#E2E8F0", fontsize=8.8)
    fig.savefig(os.path.join(OUT_DIR, "chart_backbones.png"))
    plt.close(fig)


# 7. 확장 기술 세부 분석: 지상 vs 공중 발동 실측 (시드 3개 x 100판 vs 만능 봇)
def make_chart_air_vs_ground():
    fig, (ax1, ax2) = plt.subplots(1, 2, figsize=(9.4, 3.55), gridspec_kw={"width_ratios": [1.15, 1.0]})

    cats = ["지상 발차기", "공중 발차기\n(들림·넘어짐 포함)", "지상 박치기", "공중 박치기\n(들림·넘어짐 포함)"]
    means = [4.62, 0.34, 0.70, 0.22]
    cols  = [C_TEAL, "#94A3B8", C_BLUE, "#CBD5E1"]
    b1 = ax1.bar(cats, means, width=0.52, color=cols)
    for bar, v in zip(b1, means):
        ax1.text(bar.get_x() + bar.get_width()/2, v + 0.14, f"{v:.2f}회",
                 ha="center", va="bottom", fontsize=9.5, fontweight="bold", color=C_NAVY)
    ax1.set_title("판당 실제 기술 발동 횟수 (시드 3개 평균, 각 100판)", fontsize=10.4, fontweight="bold", pad=8, color=C_NAVY)
    ax1.set_ylabel("판당 발동 횟수", fontsize=9.5)
    ax1.set_xticks(range(len(cats)))
    ax1.set_xticklabels(cats, fontsize=8.5)
    ax1.set_ylim(0, 5.6); ax1.grid(True, axis="y")

    # 우: 점프 직후(0.6초 이내) 진짜 공중 드롭킥이 나온 판 비율 (시드별)
    seeds = ["시드 1", "시드 2", "시드 3", "3시드 평균"]
    dk_pct = [2.0, 3.0, 14.0, 6.3]
    b2 = ax2.bar(seeds, dk_pct, width=0.5, color=[C_AMBER, C_AMBER, C_AMBER, C_RED])
    for bar, v in zip(b2, dk_pct):
        ax2.text(bar.get_x() + bar.get_width()/2, v + 0.45, f"{v:.1f}%",
                 ha="center", va="bottom", fontsize=9.5, fontweight="bold", color=C_NAVY)
    ax2.set_title("점프 후 드롭킥이 나온 판 비율 (100판 중)", fontsize=10.4, fontweight="bold", pad=8, color=C_NAVY)
    ax2.set_ylabel("해당 판 비율 (%)", fontsize=9.5)
    ax2.set_ylim(0, 20); ax2.grid(True, axis="y")

    fig.tight_layout(w_pad=2.2)
    fig.savefig(os.path.join(OUT_DIR, "chart_air_vs_ground.png"))
    plt.close(fig)


if __name__ == "__main__":
    make_chart_curriculum()
    make_chart_ablation_win()
    make_chart_moves_bias()
    make_chart_moves_effect()
    make_chart_eval_bots_clean()
    make_chart_backbones()
    make_chart_air_vs_ground()
    print("Generated 7 charts for 15-slide deck")
