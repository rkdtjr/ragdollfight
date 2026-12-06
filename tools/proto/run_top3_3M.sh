#!/usr/bin/env bash
# Top-3 Architecture 3M Convergence Showdown under Win-Mapped Wall Curriculum
# (Win [0%, 50%] -> wall_scale [0.0, 1.0], 3M steps, seed 1, separate Actor/Critic, linear beta)
# Models: mlp (0.16M) vs bro_resnet (1.22M) vs deep_mamba (3.54M, with 1/sqrt(2L) resid scaling)
set -euo pipefail

BASE=~/remote/rf-proto
PY=~/remote/ragdollfight/ml/.venv/bin/python
ENV="$BASE/env/ProtoTrain.x86_64"
RES="$BASE/ml_results"
SCRIPT="$BASE/tools/proto/ppo_custom.py"
LOG="$BASE/queue_top3_3M.log"

log() { echo "[$(date '+%F %T')] $*" | tee -a "$LOG"; }

pkill -9 -f "ppo_custom.py" 2>/dev/null || true
pkill -9 -f "ProtoTrain.x86_64" 2>/dev/null || true
sleep 2

RUNS=(
  "top3_mlp_3M_s1:mlp:5100"
  "top3_bro_resnet_3M_s1:bro_resnet:5115"
  "top3_mamba_3M_s1:deep_mamba:5130"
)

log "START Top-3 3M Convergence Showdown (3x35=105 arenas/run, 315 total, Win [0,50%]->wall [0,1], 3M)"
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
    --num-envs=3 --arenas=35 --time-scale=35 \
    --base-port="$port" --seed=1 \
    --wallCur=1 --goalObs=0 --pbrs=0 \
    --max-steps=3000000 \
    --save-every=1000000 \
    --buffer-size=20480 --batch-size=2048 --seq-len=32 --num-epochs=3 \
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
