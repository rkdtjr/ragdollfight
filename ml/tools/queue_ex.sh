#!/usr/bin/env bash
# 공략 AI와 스킬(박치기) 학습을 하나씩: 짧은 시험 → 공략 AI 100만(대상 모델에서 시작) → 스킬 300만
ML="$(cd "$(dirname "$0")/.." && pwd)"
T="${OUT_DIR:-$ML/tools_out}"; mkdir -p "$T"; LOG="$T/queue_ex.log"
cd "$ML" || exit 1
export PYTHONUTF8=1
run() { # run-id config extra-args...
  local id=$1 cfg=$2; shift 2
  if [ -f "results/$id/Fighter.onnx" ]; then echo "skip $id" >> "$LOG"; return 0; fi
  echo "$(date '+%F %T') start $id" >> "$LOG"
  uv run mlagents-learn "$cfg" --run-id="$id" --base-port 5015 "$@" > "$T/run_$id.out" 2>&1 || { echo "FAIL $id" >> "$LOG"; exit 1; }
  echo "$(date '+%F %T') done $id" >> "$LOG"
}
sed 's/max_steps: [0-9]*/max_steps: 20000/' config/exploit_B_stamina.yaml > "$T/smoke_ex.yaml"
sed 's/max_steps: [0-9]*/max_steps: 20000/' config/skill_B_stamina.yaml > "$T/smoke_skill.yaml"
run smoke_ex "$T/smoke_ex.yaml" --force
run smoke_skill "$T/smoke_skill.yaml" --force
run exploit_B_stamina "config/exploit_B_stamina.yaml" --initialize-from=x2_B_stamina_s1
run skill_B_stamina_s1 "config/skill_B_stamina.yaml" --seed 1
echo "ALL DONE" >> "$LOG"
