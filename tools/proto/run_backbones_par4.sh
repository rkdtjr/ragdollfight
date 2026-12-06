#!/bin/bash
# 새 순수 신체(6de5621) 위에서 Deep LN-LSTM (3층, 1.60M) + Deep Mamba (4층, 1.77M)
# 1(WallCur) & 1+2(WallCur+GoalObs) 4개 동시 병렬 실행 (각 3워커 x 25경기장 = 75, 총 300경기장)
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
  local run_id=$1 backbone=$2 goal_obs=$3 port=$4
  echo "[$(date '+%F %T')] LAUNCH $run_id (backbone=$backbone goalObs=$goal_obs port=$port)"
  "$PY" "$SCRIPT" \
    --run-id="$run_id" --backbone="$backbone" \
    --env-path="$PROJ/env/ProtoTrain.x86_64" --results-dir="$RESULTS" \
    --num-envs=3 --arenas=25 --time-scale=30 --base-port="$port" \
    --seed=1 --wallCur=1 --goalObs="$goal_obs" --pbrs=0 \
    --max-steps=1000000 --buffer-size=20480 --batch-size=2048 --seq-len=32 \
    --num-epochs=3 --lr=3e-4 --beta=1.5e-3 --gamma=0.995 --gae-lambda=0.95 \
    --summary-freq=20000 > "$PROJ/log_${run_id}.txt" 2>&1 &
  PIDS+=($!)
}

PIDS=()
launch cm_1_deeplstm_s1  deep_lstm  0 5140
launch cm_1_mamba_s1     deep_mamba 0 5160
launch cm_12_deeplstm_s1 deep_lstm  1 5180
launch cm_12_mamba_s1    deep_mamba 1 5200

for p in "${PIDS[@]}"; do wait "$p"; done
pkill -9 -f "ProtoTrain.x86_64" 2>/dev/null || true
echo "[$(date '+%F %T')] ALL 4 BACKBONE RUNS COMPLETED"
