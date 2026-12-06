#!/bin/bash
# 사용: tests.sh <이름> <테스트 목록, 쉼표> ["추가 설정 a=1;b=2"] ["봇 설정"] ["몸 치수 ChunkyShoulderX=0.42"]
# 예: tests.sh base gait,getup,getupin,ko,bots
# 테스트 이름: ProtoVerify.Run의 Want("...") (stand gait legik impulse push punch range pshape ko stamina grab getup getupin lift drag heldhit hitreact pushreact bots skill duel air)
source "$(dirname "$0")/env.sh"
name=$1; tests=$2; extra=$3; bot=$4; body=$5
cd "$PROJ"
timeout 3000 "$UNITY" -batchmode -nographics -projectPath "$PROJ" -executeMethod RagdollFight.EditorTools.ProtoVerify.Run \
  -protoTests "$tests" -protoBody chunky -protoSet "$BASE;$extra" ${bot:+-botSet "$bot"} ${body:+-bodySet "$body"} -quit -logFile "$PROJ/t_$name.log"
grep -E "error CS|Exception" "t_$name.log" | head -5
grep -E "^\[Proto\]" "t_$name.log" | cut -c9-400
