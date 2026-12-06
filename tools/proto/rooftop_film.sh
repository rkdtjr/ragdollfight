#!/bin/bash
# 참고 영상 옥상 장면과 같은 상황의 1:1 영상 (직사각형 옥상, 낮은 담, 뒤쪽 난간)
# 사용: rooftop_film.sh <이름> [초] [시드] ["추가 설정"] ["봇 설정"]
# 결과: $PROJ/r_<이름>.mp4, 로그 rooftop_<이름>.log
source "$(dirname "$0")/env.sh"
name=$1; sec=${2:-40}; seed=${3:-0}; extra=$4; bot=$5
cd "$PROJ"; rm -rf "rooftop_$name"
timeout 3000 xvfb-run -a "$UNITY" -batchmode -projectPath "$PROJ" -executeMethod RagdollFight.EditorTools.ProtoFilm.RunRooftop \
  -filmOut "$PROJ/rooftop_$name" -filmSeconds "$sec" -filmSeed "$seed" -protoSet "$BASE;$extra" ${bot:+-botSet "$bot"} -quit -logFile "$PROJ/rooftop_$name.log"
grep -E "error CS|EXCEPTION|unknown" "rooftop_$name.log" | head -5
ffmpeg -loglevel error -y -framerate 25 -i "rooftop_$name/f%04d.png" -c:v libx264 -profile:v main -pix_fmt yuv420p -movflags +faststart "r_$name.mp4"
grep -A40 "\[Film\] rooftop" "rooftop_$name.log" | grep -E "Film|^ t=" | head -40
