#!/usr/bin/env bash
# 3인 난투 모델 6개를 봇 4종(두 봇 같은 종류) x 200판 평가
ML="$(cd "$(dirname "$0")/.." && pwd)"
T="${OUT_DIR:-$ML/tools_out}"; mkdir -p "$T"; OUT="$T/eval_ffa.txt"
cd "$ML" || exit 1
export PYTHONUTF8=1
for m in ffa_A_stamina_s1 ffa_B_stamina_s1 ffa_A_stamina_s2 ffa_B_stamina_s2 ffa_A_stamina_s3 ffa_B_stamina_s3; do
  for bot in Rush Grab Random Fsm; do
    if grep -q "^$m $bot | RESULT" "$OUT" 2>/dev/null; then continue; fi
    line=$(timeout 900 uv run --with "onnxruntime<1.20" python tools/pyeval.py "$m" "results/$m/Fighter.onnx" $bot 0 404 200 env_ffa -rules stamina -ffa 1 2>&1 | grep -E "^RESULT|Error" | tail -1)
    echo "$m $bot | $line" >> "$OUT"
  done
done
echo "ALL DONE" >> "$OUT"
