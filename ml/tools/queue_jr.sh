#!/usr/bin/env bash
# 점프 돌진 봇 실험 B: 1장 보상 B · 스태미나 O 모델(시드 1~3)에서 이어서 100만 스텝.
# 대조군 = 학습 상대 그대로, 실험군 = 점프 돌진 봇 25% 섞기. 시드 1 실험군은 파일럿(pilot_jumprush_B_stamina)을 그대로 쓴다.
# 경로: ML = 이 저장소의 ml 폴더, B = 학습용 빌드 폴더(한글 경로 X), OUT_DIR = 로그·중간 결과
ML="$(cd "$(dirname "$0")/.." && pwd)"
B="${RAGDOLL_BUILD_DIR:-$(cygpath -m "$LOCALAPPDATA" 2>/dev/null || echo "$LOCALAPPDATA")/ragdollfight}"
T="${OUT_DIR:-$ML/tools_out}"; mkdir -p "$T"
cd "$ML" || exit 1
export PYTHONUTF8=1
LOG="$T/queue_jr.log"
run() { # id config seed
  local id=$1 cfg=$2 seed=$3
  if [ -f "results/$id/Fighter.onnx" ]; then echo "$(date '+%T') SKIP $id" >> "$LOG"; return; fi
  echo "$(date '+%T') START $id" >> "$LOG"
  uv run mlagents-learn "$cfg" --run-id="$id" --seed $seed --base-port 5005 --initialize-from=x2_B_stamina_s$seed > "$T/run_$id.out" 2>&1
  if grep -q "Copied" "$T/run_$id.out"; then echo "$(date '+%T') DONE $id" >> "$LOG"; else echo "$(date '+%T') FAIL $id" >> "$LOG"; tail -3 "$T/run_$id.out" >> "$LOG"; exit 1; fi
}
run jr_control_s1 config/control_more_B_stamina.yaml 1
run jr_mix_s2 config/pilot_jumprush_B_stamina.yaml 2
run jr_control_s2 config/control_more_B_stamina.yaml 2
run jr_mix_s3 config/pilot_jumprush_B_stamina.yaml 3
run jr_control_s3 config/control_more_B_stamina.yaml 3
echo "$(date '+%T') ALL DONE" >> "$LOG"
