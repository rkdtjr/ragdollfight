#!/usr/bin/env bash
# 스킬 모드 (스태미나 O) 보상 A vs B, 시드 1~3을 하나씩 (시드 순서로 번갈아)
ML="$(cd "$(dirname "$0")/.." && pwd)"
T="${OUT_DIR:-$ML/tools_out}"; mkdir -p "$T"; LOG="$T/queue_skill.log"
cd "$ML" || exit 1
export PYTHONUTF8=1
for s in 1 2 3; do
  for r in A B; do
    id=skill_${r}_stamina_s$s
    if [ -f "results/$id/Fighter.onnx" ]; then echo "skip $id" >> "$LOG"; continue; fi
    echo "$(date '+%F %T') start $id" >> "$LOG"
    uv run mlagents-learn "config/skill_${r}_stamina.yaml" --run-id="$id" --seed $s --base-port 5015 > "$T/run_$id.out" 2>&1 || { echo "FAIL $id" >> "$LOG"; exit 1; }
    echo "$(date '+%F %T') done $id" >> "$LOG"
  done
done
echo "ALL DONE" >> "$LOG"
