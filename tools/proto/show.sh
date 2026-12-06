#!/bin/bash
# 대본 시연 영상 (11초: 서기·걷기·펀치 연타·옆걸음·밀려 넘어짐·걸어가며 펀치)
# 사용: show.sh <이름> ["추가 설정"] [front|side]
# 결과: $PROJ/s_<이름>.mp4, 장면 시트 sh_<이름>_{a,b,c}.png (0·4·8초부터), 로그 show_<이름>.log
source "$(dirname "$0")/env.sh"
name=$1; extra=$2; cam=${3:-side}
cd "$PROJ"; rm -rf "show_$name"
timeout 1200 xvfb-run -a "$UNITY" -batchmode -projectPath "$PROJ" -executeMethod RagdollFight.EditorTools.ProtoFilm.RunShow \
  -filmOut "$PROJ/show_$name" -filmCam "$cam" -protoBody chunky -protoSet "$BASE;$extra" -quit -logFile "$PROJ/show_$name.log"
grep -E "error CS|EXCEPTION|unknown" "show_$name.log" | head -5
ffmpeg -loglevel error -y -framerate 25 -i "show_$name/f%04d.png" -c:v libx264 -profile:v main -pix_fmt yuv420p -movflags +faststart "s_$name.mp4"
for p in a:0 b:4 c:8; do
  ffmpeg -loglevel error -y -ss ${p#*:} -i "s_$name.mp4" -vf "select='not(mod(n\,3))',scale=400:-1,tile=6x4:padding=2" -frames:v 1 "sh_${name}_${p%%:*}.png"
done
ls -la "s_$name.mp4"
