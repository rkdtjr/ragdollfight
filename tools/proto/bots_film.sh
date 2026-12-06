#!/bin/bash
# 봇 대 봇 시연 영상 (반지름 3 m 경기장, 링아웃 시 다음 판)
# 사용: bots_film.sh <이름> [초] [시드] ["추가 설정"] ["봇 설정"]
# 결과: $PROJ/b_<이름>.mp4
source "$(dirname "$0")/env.sh"
name=$1; sec=${2:-45}; seed=${3:-0}; extra=$4; bot=$5
cd "$PROJ"; rm -rf "bots_$name"
timeout 3000 xvfb-run -a "$UNITY" -batchmode -projectPath "$PROJ" -executeMethod RagdollFight.EditorTools.ProtoFilm.RunBots \
  -filmOut "$PROJ/bots_$name" -filmSeconds "$sec" -filmSeed "$seed" -filmFollow 4.5 -protoBody chunky -protoSet "$BASE;$extra" \
  ${bot:+-botSet "$bot"} -quit -logFile "$PROJ/bots_$name.log"
grep -E "error CS|EXCEPTION|unknown" "bots_$name.log" | head -5
ffmpeg -loglevel error -y -framerate 25 -i "bots_$name/f%04d.png" -c:v libx264 -profile:v main -pix_fmt yuv420p -movflags +faststart "b_$name.mp4"
grep -E "^\[Film\]" "bots_$name.log" | tail -5
ls -la "b_$name.mp4"
