#!/usr/bin/env bash
# 스킬 모드(스태미나 O) 모델 6개를 봇 4종 x 200판 평가 (봇도 스킬 사용: 돌진·밀어내기 봇만)
ML="$(cd "$(dirname "$0")/.." && pwd)"
T="${OUT_DIR:-$ML/tools_out}"; mkdir -p "$T"; OUT="$T/eval_skill.txt"
cd "$ML" || exit 1
export PYTHONUTF8=1
for m in skill_A_stamina_s1 skill_B_stamina_s1 skill_A_stamina_s2 skill_B_stamina_s2 skill_A_stamina_s3 skill_B_stamina_s3; do
  for bot in Rush Grab Random Fsm; do
    if grep -q "^$m $bot | RESULT" "$OUT" 2>/dev/null; then continue; fi
    line=$(timeout 900 uv run --with "onnxruntime<1.20" python tools/pyeval.py "$m" "results/$m/Fighter.onnx" $bot 0 404 200 env_skill -rules stamina -skills 1 -botSkills 1 2>&1 | grep -E "^RESULT|Error" | tail -1)
    echo "$m $bot | $line" >> "$OUT"
  done
done
echo "ALL DONE" >> "$OUT"
