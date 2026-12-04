#!/usr/bin/env bash
# 점프 돌진 봇 실험 평가: 모델마다 봇 5종 x 200판 (스태미나 O, env_jump). 결과는 jsonl 한 줄씩.
# 사용: eval_jr.sh 모델이름...   (ml/results/<이름>/Fighter.onnx)
# 경로: ML = 이 저장소의 ml 폴더, B = 학습용 빌드 폴더(한글 경로 X), OUT_DIR = 로그·중간 결과
ML="$(cd "$(dirname "$0")/.." && pwd)"
B="${RAGDOLL_BUILD_DIR:-$(cygpath -m "$LOCALAPPDATA" 2>/dev/null || echo "$LOCALAPPDATA")/ragdollfight}"
T="${OUT_DIR:-$ML/tools_out}"; mkdir -p "$T"
cd "$ML" || exit 1
export PYTHONUTF8=1
OUT="$T/jr_eval.jsonl"
for m in "$@"; do
  for bot in JumpRush Rush Grab Random Fsm; do
    if grep -q "\"name\": \"$m\", \"bot\": \"$bot\"" "$OUT" 2>/dev/null; then continue; fi
    timeout 900 uv run --with "onnxruntime<1.20" python "$ML/tools/statseval.py" "$m" "results/$m/Fighter.onnx" $bot stamina 200 env_jump 2>&1 | grep "^STATS" | sed 's/^STATS //' >> "$OUT"
  done
done
echo "eval done: $*"
