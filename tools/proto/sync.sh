#!/bin/bash
# 로컬 Assets/Scripts → 서버 프로토 사본 (원본 작업 사본 ~/remote/ragdollfight는 건드리지 않음)
# 사용 (로컬 저장소 루트에서): tools/proto/sync.sh [호스트]
HOST=${1:-home-ts}
rsync -a --delete -e "ssh -o BatchMode=yes" Assets/Scripts/ "$HOST:remote/rf-proto/Assets/Scripts/"
ssh -o BatchMode=yes "$HOST" "mkdir -p remote/rf-proto/tools/proto"
rsync -a -e "ssh -o BatchMode=yes" tools/proto/ "$HOST:remote/rf-proto/tools/proto/"
rsync -a -e "ssh -o BatchMode=yes" ml/config/proto_*.yaml "$HOST:remote/rf-proto/tools/proto/"
