#!/usr/bin/env bash
# 5-way Non-Temporal Tabular Architecture Comparison under Win-Mapped Wall Curriculum
# (Win [0%, 50%] -> wall_scale [0.0, 1.0], 1M steps, seed 1, separate Actor/Critic, flat-IID PPO)
# Models: mlp, bro_resnet, ft_transformer, tabnet, saint
set -euo pipefail

BASE=~/remote/rf-proto
PY=~/remote/ragdollfight/ml/.venv/bin/python
ENV="$BASE/env/ProtoTrain.x86_64"
RES="$BASE/ml_results"
SCRIPT="$BASE/tools/proto/ppo_custom.py"
LOG="$BASE/queue_tabular5_wincur.log"

log() { echo "[$(date '+%F %T')] $*" | tee -a "$LOG"; }

pkill -9 -f "ppo_custom.py" 2>/dev/null || true
pkill -9 -f "ProtoTrain.x86_64" 2>/dev/null || true
sleep 2

RUNS=(
  "tab_mlp_s1:mlp:5100"
  "tab_bro_resnet_s1:bro_resnet:5110"
  "tab_ft_transformer_s1:ft_transformer:5120"
  "tab_tabnet_s1:tabnet:5130"
  "tab_saint_s1:saint:5140"
)

log "START 5-way Tabular Win-Curriculum (2x30=60 arenas/run, 300 total, Win [0,50%]->wall [0,1], 1M)"
PIDS=()
for spec in "${RUNS[@]}"; do
  IFS=: read -r run_id backbone port <<< "$spec"
  rm -rf "$RES/$run_id" "$BASE/log_${run_id}.txt"
  log "LAUNCH $run_id (backbone=$backbone port=$port)"
  "$PY" "$SCRIPT" \
    --run-id="$run_id" \
    --backbone="$backbone" \
    --separate-critic=1 \
    --beta-schedule=linear \
    --wall-mode=win \
    --win-wall-max=0.50 \
    --env-path="$ENV" \
    --results-dir="$RES" \
    --num-envs=2 --arenas=30 --time-scale=35 \
    --base-port="$port" --seed=1 \
    --wallCur=1 --goalObs=0 --pbrs=0 \
    --max-steps=1000000 \
    --buffer-size=20480 --batch-size=2048 --num-epochs=3 \
    --lr=3e-4 --beta=1.5e-3 --gamma=0.995 --gae-lambda=0.95 \
    --summary-freq=20000 \
    > "$BASE/log_${run_id}.txt" 2>&1 &
  PIDS+=($!)
done

FAIL=0
for pid in "${PIDS[@]}"; do
  wait "$pid" || FAIL=1
done
log "ALL DONE fail=$FAIL"
exit "$FAIL"
