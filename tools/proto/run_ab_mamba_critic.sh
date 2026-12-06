#!/bin/bash
# Mamba A/B 테스트 (환경 1: WallCur, beta 선형 감쇠):
#   A: ab_mamba_shared_s1 (Actor/Critic 백본 공유)
#   B: ab_mamba_sep_s1    (Actor/Critic 백본 완전 분리)
# variant가 2개뿐이므로 각 런에 5워커 x 30경기장 = 150경기장 집중 배치 (총 300경기장, CPU/GPU 풀 가동)
set -e
source "$(dirname "$0")/env.sh"
PY="$HOME/remote/ragdollfight/ml/.venv/bin/python"
SCRIPT="$PROJ/tools/proto/ppo_custom.py"
RESULTS="$PROJ/ml_results"
mkdir -p "$RESULTS"
export PYTHONUTF8=1

pkill -9 -f "ProtoTrain.x86_64" 2>/dev/null || true
sleep 1

launch() {
  local run_id=$1 sep=$2 port=$3
  echo "[$(date '+%F %T')] LAUNCH $run_id (sepCritic=$sep port=$port)"
  "$PY" "$SCRIPT" \
    --run-id="$run_id" --backbone=deep_mamba --separate-critic="$sep" --beta-schedule=linear \
    --env-path="$PROJ/env/ProtoTrain.x86_64" --results-dir="$RESULTS" \
    --num-envs=5 --arenas=30 --time-scale=35 --base-port="$port" \
    --seed=1 --wallCur=1 --goalObs=0 --pbrs=0 \
    --max-steps=1000000 --buffer-size=20480 --batch-size=2048 --seq-len=32 \
    --num-epochs=3 --lr=3e-4 --beta=1.5e-3 --gamma=0.995 --gae-lambda=0.95 \
    --summary-freq=20000 > "$PROJ/log_${run_id}.txt" 2>&1 &
  PIDS+=($!)
}

PIDS=()
launch ab_mamba_shared_s1 0 5140
launch ab_mamba_sep_s1    1 5160

for p in "${PIDS[@]}"; do wait "$p"; done
pkill -9 -f "ProtoTrain.x86_64" 2>/dev/null || true
echo "[$(date '+%F %T')] MAMBA SHARED vs SEPARATE A/B DONE"
