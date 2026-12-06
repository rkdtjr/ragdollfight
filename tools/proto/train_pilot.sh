#!/bin/bash
# 서버(home-ts)에서 ProtoFighter 1차 파일럿 학습 실행
# 사용: train_pilot.sh [run_id] [seed] [추가 mlagents-learn 인자...]
set -e
source "$(dirname "$0")/env.sh"
RUN_ID=${1:-proto_pilot_s1}
SEED=${2:-1}
shift 2 2>/dev/null || true
MLAGENTS="$HOME/remote/ragdollfight/ml/.venv/bin/mlagents-learn"
CFG="$PROJ/tools/proto/proto_pilot.yaml"
RESULTS="$PROJ/ml_results"
mkdir -p "$RESULTS"
export PYTHONUTF8=1
exec "$MLAGENTS" "$CFG" --run-id="$RUN_ID" --seed="$SEED" --results-dir="$RESULTS" --torch-device=cuda --force "$@"
