# 프로토타입 실행 공통 설정 (서버에서 source)
# PROJ: 프로토 전용 Unity 프로젝트 사본 (원본 작업 사본과 분리, Assets/Scripts만 rsync)
PROJ=${PROJ:-$HOME/remote/rf-proto}
UNITY=${UNITY:-$HOME/Unity/Hub/Editor/6000.6.8f1/Editor/Unity}
# 기준 설정: 동작 층 + 걸음 기반 이동, 수평 ㄱ자 펀치, 단단하면서 역동적인 타격감(FIRM_snappy). 체형은 -protoBody chunky
BASE="windupTime=0.15;strikeTime=0.10;recoverTime=0.14;punchCapScale=2.8;punchStrength=11;strikeDamperScale=0.15;animLayer=true;gaitMode=true;punchHorizontal=true;hookUpDeg=18;punchTwistDeg=58;punchTwistBackDeg=35;punchWindupLeanDeg=8;punchCommitLeanDeg=16;punchRollDeg=14;breatheDeg=0;leanGain=0;enableGripLean=false;uprightCapScale=4;uprightKp=2800;uprightKd=180;spineStrength=2.8;spineDamperScale=0.8;headStrength=1.0;headDamperScale=0.7;hitFlinchTime=0.09;hitFlinchSpineScale=0.75;hitFlinchKdScale=0.55;hitPopImpulse=18;hitPopTorque=0;hitPopLocalRatio=0.45;koImpulseScale=26;staminaDrainPerHand=0.07;koBaseTime=5.0;koMaxTime=9.0"
