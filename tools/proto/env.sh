# 프로토타입 실행 공통 설정 (서버에서 source)
# PROJ: 프로토 전용 Unity 프로젝트 사본 (원본 작업 사본과 분리, Assets/Scripts만 rsync)
PROJ=${PROJ:-$HOME/remote/rf-proto}
UNITY=${UNITY:-$HOME/Unity/Hub/Editor/6000.6.8f1/Editor/Unity}
# 기준 설정: 순수 관절 목표 자세 구동 + 걸음 기반 이동 (인위적 피해배율·추가 타격충격·경직 없음). 체형은 -protoBody chunky
BASE="windupTime=0.15;strikeTime=0.10;recoverTime=0.14;punchCapScale=2.8;punchStrength=11;strikeDamperScale=0.15;animLayer=true;gaitMode=true;punchHorizontal=true;hookUpDeg=18;punchTwistDeg=58;punchTwistBackDeg=35;punchWindupLeanDeg=8;punchCommitLeanDeg=16;punchRollDeg=14;breatheDeg=0;leanGain=0;enableGripLean=false;uprightCapScale=4;uprightKp=2200;uprightKd=150;spineStrength=2.0;spineDamperScale=0.65;headStrength=0.85;headDamperScale=0.55;koMinRelSpeed=3.6;koImpulseMin=0.35;koImpulseScale=5.0;liftMaxG=2.5;liftKp=70;liftKd=14;staminaDrainPerHand=0.07;koBaseTime=5.0;koMaxTime=9.0"
