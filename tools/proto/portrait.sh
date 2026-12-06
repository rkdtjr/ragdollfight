#!/bin/bash
# 외형 근접 확인 한 장: 자세 4개(행: 서기·펀치·만세·뻗기) × 카메라 3개(열: 정면·3/4·옆)
# 사용: portrait.sh <이름> ["추가 설정"]   결과: $PROJ/pt_<이름>.png
source "$(dirname "$0")/env.sh"
name=$1; extra=$2
cd "$PROJ"
timeout 900 xvfb-run -a "$UNITY" -batchmode -projectPath "$PROJ" -executeMethod RagdollFight.EditorTools.ProtoFilm.RunPortrait \
  -filmOut "$PROJ/pt_$name.png" -protoSet "$BASE;$extra" -quit -logFile "$PROJ/pt_$name.log"
grep -E "error CS|EXCEPTION|portrait" "pt_$name.log" | head -8
