#!/bin/bash
# 서버(home-ts)에서 ProtoFighter Linux 학습 바이너리 빌드
set -e
source "$(dirname "$0")/env.sh"
OUT="$PROJ/env/ProtoTrain.x86_64"
mkdir -p "$PROJ/env"
"$UNITY" -batchmode -nographics -projectPath "$PROJ" \
  -executeMethod RagdollFight.EditorTools.ProtoTrainingBuild.BuildLinux \
  -buildOutput "$OUT" -quit -logFile "$PROJ/build_proto_train.log"
grep -E "ProtoTrainingBuild|error CS|EXCEPTION" "$PROJ/build_proto_train.log" | tail -n 20
ls -lh "$OUT"
