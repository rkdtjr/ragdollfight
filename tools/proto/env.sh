# 프로토타입 실행 공통 설정 (서버에서 source)
# PROJ: 프로토 전용 Unity 프로젝트 사본 (원본 작업 사본과 분리, Assets/Scripts만 rsync)
PROJ=${PROJ:-$HOME/remote/rf-proto}
UNITY=${UNITY:-$HOME/Unity/Hub/Editor/6000.6.8f1/Editor/Unity}
# 기준 설정: 동작 층 + 걸음 기반 이동, 수평 ㄱ자 펀치, 강한 직립 (미는 힘에 기대지 않음). 체형은 -protoBody chunky
BASE="windupTime=0.18;strikeTime=0.12;recoverTime=0.15;punchCapScale=1;animLayer=true;gaitMode=true;punchHorizontal=true;punchTwistDeg=40;punchTwistBackDeg=25;punchCommitLeanDeg=0;breatheDeg=0;leanGain=0;uprightCapScale=4;uprightKp=3000;uprightKd=300;spineStrength=3"
