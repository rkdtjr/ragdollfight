#!/usr/bin/env bash
# 셀프 플레이 평가 (3장): 단계별 모델을 Resources에 넣고 빌드한 뒤 Unity -eval 로 AI vs AI · 봇 평가.
# 사용: speval.sh [조건들...]  (기본: 4개 모두)
# 경로: ML = 이 저장소의 ml 폴더, B = 학습용 빌드 폴더(한글 경로 X), OUT_DIR = 로그·중간 결과
ML="$(cd "$(dirname "$0")/.." && pwd)"
B="${RAGDOLL_BUILD_DIR:-$(cygpath -m "$LOCALAPPDATA" 2>/dev/null || echo "$LOCALAPPDATA")/ragdollfight}"
T="${OUT_DIR:-$ML/tools_out}"; mkdir -p "$T"
D="${SIMPROJ:-$B/simproj}"   # 에디터를 연 채로 빌드하려고 만든 프로젝트 사본
U="${UNITY_EXE:-/c/Program Files/Unity/Hub/Editor/6000.6.8f1/Editor/Unity.exe}"
OUT="$T/speval.txt"
CONDS=${@:-"A_stamina B_stamina A_physics B_physics"}
pick() { # run_dir target_step -> 가장 가까운 저장본 onnx (경로에 한글이 있어 셸로 처리)
  local best="" bd=999999999 f st d
  for f in "$1"/Fighter/Fighter-*.onnx; do
    st=${f##*Fighter-}; st=${st%.onnx}; d=$(( st > $2 ? st - $2 : $2 - st ))
    if [ $d -lt $bd ]; then bd=$d; best=$f; fi
  done
  echo "$best"
}
for c in $CONDS; do
  R="$ML/results/x2sp_${c}_s1"
  [ -f "$R/Fighter.onnx" ] || { echo "skip $c (not finished)" >> "$OUT"; continue; }
  cp "$ML/results/x2_${c}_s1/Fighter.onnx" "$D/Assets/Resources/SPE_${c}_0.onnx"
  # 저장본은 최근 5개만 남는다 (150만 · 200만 · 250만 · 300만 + 최종)
  for st in 15 20 25; do cp "$(pick "$R" ${st}00000)" "$D/Assets/Resources/SPE_${c}_${st}.onnx"; done
  cp "$R/Fighter.onnx" "$D/Assets/Resources/SPE_${c}_30.onnx"
  echo "models $c: 15=$(basename "$(pick "$R" 1500000)") 20=$(basename "$(pick "$R" 2000000)") 25=$(basename "$(pick "$R" 2500000)") 30=final" >> "$OUT"
done
rm -rf "${B:?}/env_speval"
timeout 900 "$U" -batchmode -nographics -projectPath "$D" -executeMethod RagdollFight.EditorTools.TrainingBuild.Build -buildOutput "$B/env_speval/RagdollTrain.exe" -quit -logFile "$B/speval_build.log" >/dev/null 2>&1
grep -q "Result: Success" "$B/speval_build.log" || { echo "BUILD FAILED: $(grep -E 'error CS|No valid' "$B/speval_build.log" | head -2)" >> "$OUT"; exit 1; }
mkdir -p "$B/evals/speval"; cd "$B" || exit 1
ev() { # tag rules model [opponentModel|bot:X]
  local tag=$1 rules=$2 m=$3 o=$4 args
  if [[ $o == bot:* ]]; then args="-bot ${o#bot:}"; else args="-opponentModel $o"; fi
  timeout 1500 ./env_speval/RagdollTrain.exe -batchmode -nographics -arenas 8 -eval 200 -model "$m" $args -rules "$rules" -timescale 20 -logFile "evals/speval/$tag.log" >/dev/null 2>&1
  echo "SPE $tag $rules $m vs $o || $(grep -h '200/200' "evals/speval/$tag.log" | sed 's/.*200\/200 *//')" >> "$OUT"
}
for c in $CONDS; do
  [ -f "$ML/results/x2sp_${c}_s1/Fighter.onnx" ] || continue
  r=stamina; [[ $c == *physics ]] && r=physics
  p="SPE_${c}"
  for s in 15 20 25 30; do ev "${c}_${s}_vs_0" $r ${p}_$s ${p}_0; done           # 단계 vs 시작 (셀프 플레이 전)
  ev "${c}_20_vs_15" $r ${p}_20 ${p}_15; ev "${c}_25_vs_20" $r ${p}_25 ${p}_20; ev "${c}_30_vs_25" $r ${p}_30 ${p}_25   # 이웃 단계끼리
  ev "${c}_30_mirror" $r ${p}_30 ${p}_30                                        # 같은 모델끼리
  for bot in Rush Grab Random Fsm; do ev "${c}_30_${bot}" $r ${p}_30 bot:$bot; done
done
# 같은 스태미나 조건 안에서 보상 A vs B (셀프 플레이 300만끼리)
[ -f "$ML/results/x2sp_B_stamina_s1/Fighter.onnx" ] && ev "AvsB_stamina_30" stamina SPE_A_stamina_30 SPE_B_stamina_30
[ -f "$ML/results/x2sp_B_physics_s1/Fighter.onnx" ] && ev "AvsB_physics_30" physics SPE_A_physics_30 SPE_B_physics_30
echo "ALL DONE $(date '+%T')" >> "$OUT"
