#!/usr/bin/env bash
# 공략 AI를 학습 상대에 섞어 다시 학습 (보강 모델) → 평가 → 보강 모델을 상대로 공략 AI를 한 번 더 학습 → 평가
#  1) 빌드 env_hard (Resources에 AI_Exploit, AI_Control 추가)
#  2) harden_B_stamina: 대상 모델(x2_B_stamina_s1)에서 이어서 100만 스텝, 경기장 절반은 공략 AI(고정), 절반은 봇
#  3) 평가 1
#  4) 빌드 env_hard2 (Resources에 AI_Hard 추가)
#  5) exploit2_B_stamina: 보강 모델에서 시작해 보강 모델(고정)만 상대로 100만 스텝
#  6) 평가 2
export LOCALAPPDATA="${LOCALAPPDATA:-C:/Users/m0105/AppData/Local}"
export APPDATA="${APPDATA:-C:/Users/m0105/AppData/Roaming}"
export USERPROFILE="${USERPROFILE:-C:/Users/m0105}"
export PATH="/c/Users/m0105/.local/bin:$PATH"
export PYTHONUTF8=1
ML="$(cd "$(dirname "$0")/.." && pwd)"
REPO="$(cd "$ML/.." && pwd)"
B="$(cygpath -u "$LOCALAPPDATA")/ragdollfight"
D="$B/simproj"
U="/c/Program Files/Unity/Hub/Editor/6000.6.8f1/Editor/Unity.exe"
T="$ML/tools_out"; mkdir -p "$T"
LOG="$T/queue_harden.log"; OUT="$ML/results/eval_harden.txt"
cd "$ML" || exit 1
say() { echo "$(date '+%F %T') $*" >> "$LOG"; }
fail() { say "FAIL $*"; exit 1; }

build() { # name
  local name=$1
  if [ -f "$B/$name/RagdollTrain.exe" ]; then say "skip build $name"; return 0; fi
  say "build $name"
  cp -r "$REPO/Assets/Scripts/." "$D/Assets/Scripts/" || fail "copy scripts"
  timeout 1500 "$U" -batchmode -nographics -projectPath "$(cygpath -w "$D")" -executeMethod RagdollFight.EditorTools.TrainingBuild.Build -buildOutput "$(cygpath -w "$B/$name/RagdollTrain.exe")" -quit -logFile "$(cygpath -w "$B/${name}_build.log")" > /dev/null 2>&1
  grep -q "Result: Success" "$B/${name}_build.log" || fail "build $name: $(grep -E 'error CS|No valid' "$B/${name}_build.log" | head -2)"
  say "built $name"
}
train() { # run-id config extra-args...
  local id=$1 cfg=$2; shift 2
  if [ -f "results/$id/Fighter.onnx" ]; then say "skip train $id"; return 0; fi
  say "start $id"
  uv run mlagents-learn "$cfg" --run-id="$id" --base-port 5015 "$@" > "$T/run_$id.out" 2>&1 || fail "train $id"
  [ -f "results/$id/Fighter.onnx" ] || fail "no onnx $id"
  say "done $id"
}
ev() { # tag model bot build args...
  local tag=$1 m=$2 bot=$3 bd=$4; shift 4
  if grep -q "^$tag | RESULT" "$OUT" 2>/dev/null; then return; fi
  line=$(timeout 900 uv run --with "onnxruntime<1.20" python tools/pyeval.py "$tag" "$m" $bot 0 404 200 "$bd" -rules stamina "$@" 2>&1 | grep -E "^RESULT|Error" | tail -1)
  echo "$tag | $line" >> "$OUT"
  say "eval $tag: $line"
}

say "=== queue_harden start"
# 설정 파일
sed -e '1s/.*/# 보강 모델: 대상 모델(x2_B_stamina_s1)에서 이어서 100만 스텝. 경기장 절반은 공략 AI(AI_Exploit, 고정), 절반은 봇(돌진 40 · 밀어내기 40 · 무작위 20%)/' \
    -e 's#ragdollfight/env_ex/#ragdollfight/env_hard/#' \
    -e 's#"-opponentModel", "AI_Target"#"-opponentModel", "AI_Exploit", "-opponentRatio", "0.5"#' config/exploit_B_stamina.yaml > config/harden_B_stamina.yaml
sed -e '1s/.*/# 공략 AI 2: 보강 모델(AI_Hard, 고정)만 상대로 100만 스텝 (--initialize-from=harden_B_stamina)/' \
    -e 's#ragdollfight/env_ex/#ragdollfight/env_hard2/#' \
    -e 's#"-opponentModel", "AI_Target"#"-opponentModel", "AI_Hard"#' config/exploit_B_stamina.yaml > config/exploit2_B_stamina.yaml
grep -q 'AI_Exploit", "-opponentRatio", "0.5"' config/harden_B_stamina.yaml || fail "harden yaml"
grep -q '"AI_Hard"' config/exploit2_B_stamina.yaml || fail "exploit2 yaml"

# 1) 빌드
cp results/x2_B_stamina_s1/Fighter.onnx "$D/Assets/Resources/AI_Target.onnx"
cp results/exploit_B_stamina/Fighter.onnx "$D/Assets/Resources/AI_Exploit.onnx"
cp results/jr_control_s1/Fighter.onnx "$D/Assets/Resources/AI_Control.onnx"
build env_hard

# 짧은 시험: 2만 스텝, 고정 모델 상대 판과 봇 상대 판이 둘 다 기록되는지 확인
if [ ! -f "$T/smoke_harden.ok" ]; then
  sed 's/max_steps: [0-9]*/max_steps: 20000/' config/harden_B_stamina.yaml > "$T/smoke_harden.yaml"
  rm -rf results/smoke_harden
  say "start smoke_harden"
  uv run mlagents-learn "$T/smoke_harden.yaml" --run-id=smoke_harden --base-port 5015 --initialize-from=x2_B_stamina_s1 --force > "$T/run_smoke_harden.out" 2>&1 || fail "smoke"
  grep -a -q "Match/Win_vs_Target" results/smoke_harden/Fighter/events.out.tfevents.* || fail "smoke: no Win_vs_Target"
  grep -a -q -E "Match/Win_vs_(Rush|Grab|Random)" results/smoke_harden/Fighter/events.out.tfevents.* || fail "smoke: no bot arenas"
  touch "$T/smoke_harden.ok"; say "smoke ok"
fi

# 2) 보강 학습
train harden_B_stamina config/harden_B_stamina.yaml --initialize-from=x2_B_stamina_s1

# 3) 평가 1 (왼쪽 모델 기준 승·패)
H=results/harden_B_stamina/Fighter.onnx
ev target_vs_exploit  results/x2_B_stamina_s1/Fighter.onnx Rush env_hard -opponentModel AI_Exploit
ev control_vs_exploit results/jr_control_s1/Fighter.onnx   Rush env_hard -opponentModel AI_Exploit
ev hard_vs_exploit    $H Rush env_hard -opponentModel AI_Exploit
ev exploit_vs_control results/exploit_B_stamina/Fighter.onnx Rush env_hard -opponentModel AI_Control
ev hard_vs_target     $H Rush env_hard -opponentModel AI_Target
for bot in Rush Grab Random Fsm; do ev hard_vs_$bot $H $bot env_hard; done
say "=== stage1 done"

# 4) 빌드 2
cp $H "$D/Assets/Resources/AI_Hard.onnx"
build env_hard2
ev exploit_vs_hard results/exploit_B_stamina/Fighter.onnx Rush env_hard2 -opponentModel AI_Hard

# 5) 공략 AI 2
train exploit2_B_stamina config/exploit2_B_stamina.yaml --initialize-from=harden_B_stamina

# 6) 평가 2
E2=results/exploit2_B_stamina/Fighter.onnx
ev exploit2_vs_hard   $E2 Rush env_hard2 -opponentModel AI_Hard
ev exploit2_vs_target $E2 Rush env_hard2 -opponentModel AI_Target
ev hard_vs_hard       $H  Rush env_hard2 -opponentModel AI_Hard
for bot in Rush Grab Random Fsm; do ev exploit2_vs_$bot $E2 $bot env_hard2; done
echo "ALL DONE" >> "$OUT"; say "=== ALL DONE"
