#!/bin/bash
# 기립 영상: 방향 0/90/180/270°로 각각 1초에 160 N·s 밀어 넘어뜨리고 5초 촬영, 2×2로 합침
# 사용: getup_film.sh <이름> <none|punch|move|move+punch> ["추가 설정"]
# 결과: $PROJ/g_<이름>.mp4, 시트 gs_<이름>.png, 로그 gf_<이름>_<방향>.log (0.1초마다 상태·기울기·발 상태)
source "$(dirname "$0")/env.sh"
name=$1; inp=${2:-none}; extra=$3
cd "$PROJ"
for y in 0 90 180 270; do
  rm -rf "gf_${name}_$y"
  timeout 1200 xvfb-run -a "$UNITY" -batchmode -projectPath "$PROJ" -executeMethod RagdollFight.EditorTools.ProtoFilm.RunGetup \
    -filmOut "$PROJ/gf_${name}_$y" -getupYaw $y -getupInput "$inp" -protoBody chunky -protoSet "$BASE;$extra" -quit -logFile "$PROJ/gf_${name}_$y.log"
  grep -E "error CS|EXCEPTION" "gf_${name}_$y.log" | head -3
done
ffmpeg -loglevel error -y -framerate 25 -i "gf_${name}_0/f%04d.png" -framerate 25 -i "gf_${name}_90/f%04d.png" -framerate 25 -i "gf_${name}_180/f%04d.png" -framerate 25 -i "gf_${name}_270/f%04d.png" \
  -filter_complex "[0][1]hstack[a];[2][3]hstack[b];[a][b]vstack,scale=1600:-2" -c:v libx264 -profile:v main -pix_fmt yuv420p -movflags +faststart "g_$name.mp4"
ffmpeg -loglevel error -y -ss 1 -i "g_$name.mp4" -vf "select='not(mod(n\,5))',scale=600:-1,tile=4x4:padding=2" -frames:v 1 "gs_$name.png"
ls -la "g_$name.mp4"
