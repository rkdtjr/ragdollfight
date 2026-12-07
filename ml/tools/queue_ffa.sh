#!/usr/bin/env bash
# 3인 난투 보상 A vs B, 시드 3개씩 하나씩 학습
ML="$(cd "$(dirname "$0")/.." && pwd)"
T="${OUT_DIR:-$ML/tools_out}"; mkdir -p "$T"; LOG="$T/queue_ffa.log"
cd "$ML" || exit 1
export PYTHONUTF8=1
for s in 1 2 3; do
  for r in A B; do
    id=ffa_${r}_stamina_s$s
    if [ -f "results/$id/Fighter.onnx" ]; then echo "skip $id" >> "$LOG"; continue; fi
    echo "$(date '+%F %T') start $id" >> "$LOG"
    uv run mlagents-learn "config/ffa_${r}_stamina.yaml" --run-id="$id" --seed $s --base-port 5015 > "$T/run_$id.out" 2>&1 || { echo "FAIL $id" >> "$LOG"; exit 1; }
    echo "$(date '+%F %T') done $id" >> "$LOG"
  done
done
echo "ALL DONE" >> "$LOG"
