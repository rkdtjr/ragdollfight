#!/bin/bash
# 새 순수 신체(6de5621) 나머지 4종 (0:Baseline, 3:PBRS, 1+2:WallCur+GoalObs, 3+2:PBRS+GoalObs)
# par4_3x25_cuda (CPU 93% 포화, 4x1M ≈ 16분) 동시 병렬 실행
set -e
source "$(dirname "$0")/env.sh"
MLAGENTS="$HOME/remote/ragdollfight/ml/.venv/bin/mlagents-learn"
RESULTS="$PROJ/ml_results"
PARCFG="$PROJ/tools/proto/par4_cfgs"
mkdir -p "$RESULTS" "$PARCFG"
export PYTHONUTF8=1

pkill -9 -f "ProtoTrain.x86_64" 2>/dev/null || true
sleep 1

make_par_cfg() {
  local src=$1 dst=$2
  sed -e 's/num_envs: [0-9]\+/num_envs: 3/' \
      -e 's/"-arenas", "[0-9]\+"/"-arenas", "25"/' \
      -e 's/time_scale: [0-9]\+/time_scale: 30/' \
      "$src" > "$dst"
}

launch() {
  local src_cfg=$1 run_id=$2 port=$3
  local cfg="$PARCFG/${run_id}.yaml"
  make_par_cfg "$PROJ/tools/proto/$src_cfg" "$cfg"
  echo "[$(date '+%F %T')] LAUNCH $run_id (port=$port)"
  "$MLAGENTS" "$cfg" --run-id="$run_id" --seed=1 --results-dir="$RESULTS" \
    --torch-device=cuda --base-port="$port" --force > "$PROJ/log_${run_id}.txt" 2>&1 &
  PIDS+=($!)
}

PIDS=()
launch proto_exp_0_baseline.yaml     pb_0_baseline_s1     5040
launch proto_exp_3_pbrs.yaml         pb_3_pbrs_s1         5060
launch proto_exp_12_wallcur_obs.yaml pb_12_wallcur_obs_s1 5080
launch proto_exp_32_pbrs_obs.yaml    pb_32_pbrs_obs_s1    5100

for p in "${PIDS[@]}"; do wait "$p"; done
pkill -9 -f "ProtoTrain.x86_64" 2>/dev/null || true
echo "[$(date '+%F %T')] ALL 4 PURE-BODY PARALLEL ARMS DONE"
