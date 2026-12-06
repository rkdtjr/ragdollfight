# 프로토타입 실행 공통 설정 (서버에서 source)
# PROJ: 프로토 전용 Unity 프로젝트 사본 (원본 작업 사본과 분리, Assets/Scripts만 rsync)
PROJ=${PROJ:-$HOME/remote/rf-proto}
UNITY=${UNITY:-$HOME/Unity/Hub/Editor/6000.6.8f1/Editor/Unity}
# 현재 기준 설정 (2026-12-06): 동작 층 + 걸음 기반 이동, 짧은 펀치 타이밍. 체형은 -protoBody chunky
BASE="windupTime=0.08;strikeTime=0.12;recoverTime=0.15;punchCapScale=1;animLayer=true;gaitMode=true"
