#!/bin/bash
# 옥상 Inductive Bias 4종 (1, 3, 1+2, 3+2) 순차 학습 큐 (셀프플레이 OFF, 각 100만 스텝)
set -e
source "$(dirname "$0")/env.sh"
MLAGENTS="$HOME/remote/ragdollfight/ml/.venv/bin/mlagents-learn"
RESULTS="$PROJ/ml_results"
mkdir -p "$RESULTS"
export PYTHONUTF8=1

run_arm() {
  local cfg=$1
  local run_id=$2
  local port=$3
  echo "============================================================"
  echo "[$(date '+%F %T')] START $run_id ($cfg, port=$port)"
  echo "============================================================"
  pkill -9 -x ProtoTrain.x86_64 2>/dev/null || true
  sleep 1
  "$MLAGENTS" "$PROJ/tools/proto/$cfg" \
    --run-id="$run_id" --seed=1 --results-dir="$RESULTS" \
    --torch-device=cuda --base-port="$port" --force
  pkill -9 -x ProtoTrain.x86_64 2>/dev/null || true
  echo "[$(date '+%F %T')] DONE $run_id"
}

run_arm proto_exp_1_wallcur.yaml      exp_1_wallcur_s1      5040
run_arm proto_exp_3_pbrs.yaml         exp_3_pbrs_s1         5050
run_arm proto_exp_12_wallcur_obs.yaml exp_12_wallcur_obs_s1 5060
run_arm proto_exp_32_pbrs_obs.yaml    exp_32_pbrs_obs_s1    5070

echo "[$(date '+%F %T')] ALL 4 ARMS COMPLETED"
