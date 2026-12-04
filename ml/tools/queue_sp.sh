#!/usr/bin/env bash
# 셀프 플레이: 2x2 시드 1 모델 4개에서 이어서 300만 스텝씩, 하나씩. 끝난 run은 건너뛰고, 실패하면 멈춘다.
# 경로: ML = 이 저장소의 ml 폴더, B = 학습용 빌드 폴더(한글 경로 X), OUT_DIR = 로그·중간 결과
ML="$(cd "$(dirname "$0")/.." && pwd)"
B="${RAGDOLL_BUILD_DIR:-$(cygpath -m "$LOCALAPPDATA" 2>/dev/null || echo "$LOCALAPPDATA")/ragdollfight}"
T="${OUT_DIR:-$ML/tools_out}"; mkdir -p "$T"
cd "$ML" || exit 1
export PYTHONUTF8=1

LOG="$T/queue_sp.log"
for c in A_stamina B_stamina A_physics B_physics; do
  id="x2sp_${c}_s1"
  if [ -f "results/$id/Fighter.onnx" ]; then echo "$(date '+%F %T') SKIP $id" >> "$LOG"; continue; fi
  init="--initialize-from=x2_${c}_s1"; [ -d "results/$id" ] && init="--resume"
  echo "$(date '+%F %T') START $id $init" >> "$LOG"
  uv run mlagents-learn "config/x2sp_$c.yaml" --run-id="$id" --seed 1 --base-port 5005 $init > "$T/run_$id.out" 2>&1
  if grep -q "Copied" "$T/run_$id.out"; then
    echo "$(date '+%F %T') DONE $id $(grep 'Step:' "$T/run_$id.out" | tail -1 | sed 's/.*Step: //')" >> "$LOG"
  else
    echo "$(date '+%F %T') FAIL $id" >> "$LOG"; tail -5 "$T/run_$id.out" >> "$LOG"; exit 1
  fi
done
echo "$(date '+%F %T') ALL DONE" >> "$LOG"
