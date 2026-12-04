#!/usr/bin/env bash
# 순서대로 학습: 비전 100만 → 2x2 (시드 1의 4조건, 시드 2, 시드 3). 이미 끝난 run은 건너뛴다. 하나라도 실패하면 멈춘다.
# 경로: ML = 이 저장소의 ml 폴더, B = 학습용 빌드 폴더(한글 경로 X), OUT_DIR = 로그·중간 결과
ML="$(cd "$(dirname "$0")/.." && pwd)"
B="${RAGDOLL_BUILD_DIR:-$(cygpath -m "$LOCALAPPDATA" 2>/dev/null || echo "$LOCALAPPDATA")/ragdollfight}"
T="${OUT_DIR:-$ML/tools_out}"; mkdir -p "$T"
cd "$ML" || exit 1
export PYTHONUTF8=1

LOG="$T/queue.log"
run() { # id config seed
  local id=$1 cfg=$2 seed=$3
  if [ -f "results/$id/Fighter.onnx" ]; then echo "$(date '+%F %T') SKIP $id (done)" >> "$LOG"; return 0; fi
  local resume=""; [ -d "results/$id" ] && resume="--resume"
  echo "$(date '+%F %T') START $id seed=$seed $resume" >> "$LOG"
  uv run mlagents-learn "$cfg" --run-id="$id" --seed "$seed" --base-port 5005 $resume > "$T/run_$id.out" 2>&1
  if grep -q "Copied" "$T/run_$id.out"; then
    echo "$(date '+%F %T') DONE $id $(grep 'Step:' "$T/run_$id.out" | tail -1 | sed 's/.*Step: //')" >> "$LOG"
  else
    echo "$(date '+%F %T') FAIL $id (stopping queue)" >> "$LOG"; tail -5 "$T/run_$id.out" >> "$LOG"; exit 1
  fi
}
run visionB_1M config/vision_B_1M.yaml 1
for seed in 1 2 3; do
  for c in A_stamina B_stamina A_physics B_physics; do
    run "x2_${c}_s$seed" "config/x2_$c.yaml" $seed
  done
done
echo "$(date '+%F %T') ALL DONE" >> "$LOG"
