#!/usr/bin/env bash
# 봇 피지컬 단계별 평가: 1장 스태미나 O 모델(보상 A/B x 시드 1~3)을 봇 3종 x 200판, 단계마다 봇만 강하게.
ML="$(cd "$(dirname "$0")/.." && pwd)"
T="${OUT_DIR:-$ML/tools_out}"; mkdir -p "$T"; OUT="$T/botphysique.txt"
cd "$ML" || exit 1
export PYTHONUTF8=1
LEVELS=(
  "L0_기본|"
  "L1_반응0.05s|-botReaction 0.05"
  "L2_반응+입력1.0|-botReaction 0.05 -botSpeed 1"
  "L3_L2+속도1.2배|-botReaction 0.05 -botSpeed 1 -botMoveSpeed 1.2"
  "L4_L2+몸무게1.5배|-botReaction 0.05 -botSpeed 1 -botMass 1.5"
  "L5_L2+팔힘1.5배|-botReaction 0.05 -botSpeed 1 -botStrength 1.5"
  "L6_전부|-botReaction 0.05 -botSpeed 1 -botMoveSpeed 1.2 -botMass 1.5 -botStrength 1.5"
)
for lv in "${LEVELS[@]}"; do
  tag=${lv%%|*}; args=${lv#*|}
  for m in x2_B_stamina_s1 x2_B_stamina_s2 x2_B_stamina_s3 x2_A_stamina_s1 x2_A_stamina_s2 x2_A_stamina_s3; do
    for bot in Rush Grab Fsm; do
      if grep -q "^$tag $m $bot " "$OUT" 2>/dev/null; then continue; fi
      line=$(timeout 900 uv run --with "onnxruntime<1.20" python tools/pyeval.py "$m" "results/$m/Fighter.onnx" $bot 0 404 200 env_bot $args 2>&1 | grep -E "^RESULT|Error" | tail -1)
      echo "$tag $m $bot | $line" >> "$OUT"
    done
  done
done
echo "ALL DONE" >> "$OUT"
