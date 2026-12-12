# AGENTS.md — 팀원·코딩 에이전트용 작업 안내

래그돌 격투 강화학습 (금오공대 GA3032/AK0028 1조). Unity 6 + ML-Agents(PPO)로 링아웃 격투 AI를 학습한다.
게임 설명과 조작은 `README.md`, 이 문서는 **코드를 고치거나 실험을 돌릴 때 알아야 할 것**을 모은다.

## 1. 환경

| 항목 | 값 |
|---|---|
| Unity | **6000.6.8f1** (ML-Agents 패키지 4.2.0) |
| Python | `ml/`에서 **uv** 사용 (Python 3.10.12, mlagents 1.1.0, torch 2.2.2+cu121). `setuptools<70` 고정 (mlagents가 `pkg_resources` 필요) |
| OS | Windows 기준으로 작성됨. 셸 스크립트는 Git Bash |

```bash
cd ml && uv sync
export PYTHONUTF8=1          # 설정 파일에 한글 주석이 있어서 필수 (Windows 기본 cp949)
```

## 2. 꼭 알아야 할 함정

1. **한글 경로에서 학습이 안 된다.** ML-Agents 통신 DLL이 한글 경로에서 열리지 않는다. 학습용 실행 파일은 영문 경로 `%LOCALAPPDATA%\ragdollfight\<이름>\RagdollTrain.exe`에 빌드한다. `ml/config/*.yaml`의 `env_path`도 그 경로를 가리킨다 (자기 PC 경로로 바꿀 것).
2. **에디터를 연 채로 배치 빌드할 수 없다.** 같은 프로젝트를 Unity가 열고 있으면 배치 모드가 실패한다. 프로젝트 사본(`%LOCALAPPDATA%\ragdollfight\simproj`)에 `Assets/Scripts`(와 필요한 `Assets/Resources/*.onnx`)를 복사해서 빌드한다.
3. **빌드에서 화면이 분홍색이 되던 문제**: 색을 코드에서 만들어서 Standard 쉐이더가 빌드에서 빠졌었다. `TrainingBuild.Build()`가 이제 항상 포함 목록에 넣는다. 화면을 쓰는 기능(비전 학습, 녹화)은 이 수정 **이후** 빌드로만 쓸 것. `ml/results/visionB_1M`은 수정 **전** 빌드로 학습됐다.
4. **Unity 라이선스**: 배치 빌드가 `No valid Unity Editor license found`로 실패하면 Unity Hub에 다시 로그인.
5. **메모리**: 학습 두 개를 동시에 돌리면 메모리 부족으로 꺼진 적이 있다. 하나씩 돌린다 (`ml/tools/queue*.sh`가 순서대로 돌리는 예시).
6. **포트**: 동시에 두 학습을 돌릴 때는 `--base-port`를 다르게 (5005, 5015 …). 파이썬 평가 스크립트는 5055(`pyeval`), 5065(`statseval`)를 쓴다.

## 3. 빌드

```bash
"<Unity.exe>" -batchmode -nographics -projectPath "<simproj>" \
  -executeMethod RagdollFight.EditorTools.TrainingBuild.Build \
  -buildOutput "$LOCALAPPDATA/ragdollfight/env/RagdollTrain.exe" -quit -logFile build.log
grep "Result:" build.log     # Build Finished, Result: Success
```

**물리 자가 테스트** (코드를 고친 뒤 커밋 전에 돌린다): `-executeMethod RagdollFight.EditorTools.RagdollFightTools.RunPhysicsSelfTest` → 로그에 `[SelfTest] ALL PASSED`.
그 밖의 테스트: `SpinnerTest.Run`, `RimSweeperTest.Run`, `TiltTest.Run`, 스크린샷 `Snapshot.Take -snapshotOut a.png` (그래픽 필요, `-nographics` 빼기).

## 4. 학습

```bash
cd ml && export PYTHONUTF8=1
uv run mlagents-learn config/x2_B_stamina.yaml --run-id=myrun --seed 1
uv run mlagents-learn config/x2sp_B_stamina.yaml --run-id=mysp --initialize-from=x2_B_stamina_s1   # 셀프 플레이
uv run python summary.py myrun          # 학습 곡선 표
```

소요 시간 (RTX 3060 Ti + 12코어, 하나씩): 300만 스텝 약 1시간 · 셀프 플레이 300만 약 2시간 50분 · 비전 100만 약 55분.

### 학습 설정 파일 (`ml/config/`)

| 파일 | 실험 |
|---|---|
| `x2_{A,B}_{stamina,physics}.yaml` | **본 실험 2×2**: 보상 A/B × 스태미나 O/X, 300만 스텝 (`--seed 1~3`) |
| `x2sp_*.yaml` | 셀프 플레이 (경기장 절반 AI vs AI), 2×2 시드 1 모델에서 이어서 |
| `control_more_B_stamina.yaml` / `pilot_jumprush_B_stamina.yaml` | 점프 돌진 봇 실험: 대조군 / 실험군(점프 돌진 봇 25%), 100만 스텝 |
| `exploit_B_stamina.yaml` | 공략 AI: 보상 B · 스태미나 O 시드 1 모델(빌드 Resources의 `AI_Target`)만 상대로 100만 스텝 (`--initialize-from=x2_B_stamina_s1`) |
| `harden_B_stamina.yaml` / `exploit2_B_stamina.yaml` | 공략 대응: 대상 모델에서 이어서 경기장 절반은 공략 AI(`AI_Exploit`), 절반은 봇 상대로 100만 스텝 → 보강 모델(`AI_Hard`)만 상대로 새 공략 AI 100만 스텝 (`ml/tools/queue_harden.sh`, 결과 `results/eval_harden*.txt`) |
| `skill_B_stamina.yaml` | 스킬(박치기) 켬, 행동 7가지, 봇도 박치기 |
| `ffa_{A,B}_stamina.yaml` | 3인 난투 (AI 1 + 봇 2, 마지막까지 남으면 승), 관측 60, 300만 스텝 |
| `bar_blind.yaml` / `bar_see.yaml` | 가운데 회전 막대 환경, 막대 관측 없음 / 있음 |
| `vision_B.yaml`, `vision_B_1M.yaml` | 번외: 화면 입력 (64×64 × 2장 + 몸 감각 17) |
| `reward_A_mf.yaml`, `reward_B_mf.yaml`, `selfplay.yaml`, `reward_B_physics*.yaml`, `selfplay_physics.yaml`, `mix.yaml`, `pilot.yaml` | **이전 코드 버전** 실험. 2×2와 직접 비교하지 말 것 |

## 5. 평가

**Unity 평가 모드** (모델이 빌드 안 `Assets/Resources/<이름>.onnx`에 있어야 함):
```bash
RagdollTrain.exe -batchmode -nographics -arenas 8 -eval 200 -model AI_B -bot Fsm -rules stamina -timescale 20 -logFile eval.log
RagdollTrain.exe ... -model 모델1 -opponentModel 모델2      # AI vs AI (모델1 기준 승·패)
```

**파이썬 평가** (`ml/tools/`, 학습 결과 폴더의 onnx를 바로 씀, 빌드에 모델 넣을 필요 없음):

| 스크립트 | 하는 일 |
|---|---|
| `pyeval.py` | 승·패·동시 낙하·시간 종료·판 길이 |
| `statseval.py` | 위 + 행동 통계 (잡기, 잡힘, 들기, 거리, 점프한 상대 잡기 등). 관측 40개 모델용 |
| `curves.py`, `sp_curves.py` | TensorBoard 기록에서 학습 곡선 추출 |
| `speval.sh` | 셀프 플레이 단계별·AI vs AI·봇 평가 (빌드까지 함) |
| `eval_jr.sh` | 점프 돌진 봇 실험 평가 |
| `eval_exploit.sh` · `eval_skill.sh` · `eval_botphysique.sh` · `eval_ffa.sh` | 공략 AI · 스킬 · 봇 피지컬 · 3인 난투 평가. `pyeval.py`는 `EVAL_WORKER=N`으로 포트를 바꿔 여러 개를 동시에 돌릴 수 있다 |
| `queue*.sh` | 학습 여러 개를 하나씩 돌리는 예시 |

경로는 환경 변수로 바꿀 수 있다: `RAGDOLL_BUILD_DIR`(기본 `%LOCALAPPDATA%/ragdollfight`), `OUT_DIR`(기본 `ml/tools_out`), `SIMPROJ`, `UNITY_EXE`.

### 실행 인자 (`TrainingManager.cs`)

| 인자 | 의미 |
|---|---|
| `-arenas N` · `-eval N` · `-timescale X` | 경기장 수 · N판 평가 후 종료 · 속도 |
| `-shaping 0\|1` · `-mutualFall X` | 보상 A / B · 동시 낙하 보상 (기본 −0.5) |
| `-rules stamina\|physics` | 스태미나 O / 스태미나 X (기본 stamina) |
| `-bot Rush\|Grab\|Random\|Fsm\|JumpRush` | 상대 봇 고정 (기본: 돌진 40 · 밀어내기 40 · 무작위 20%) |
| `-jumpRushWeight W` · `-rushGrab 0` | 학습 상대에 점프 돌진 봇 비율 W · 돌진 봇이 잡지 않음 |
| `-model` · `-opponentModel` · `-selfplay R` | 평가 모델 · AI vs AI · 셀프 플레이 경기장 비율 |
| `-spinner 1` · `-rim 1` · `-tilt 1` | 가운데 회전 막대 · 가장자리 막대 · 기울어지는 바닥 (`-spinnerSpeed`, `-rimPeriod`, `-tiltSpring`) |
| `-spinnerObs 1` · `-vision 1` | 막대 관측 3개 추가(43) · 화면 입력 모드 |
| `-botReaction S` · `-botSpeed X` · `-botMoveSpeed X` · `-botMass X` · `-botStrength X` | 봇 피지컬: 판단 간격(초) · 이동 입력 크기 · 이동 속도·몸무게·팔 힘 배율 (봇에게만) |
| `-ffa 1` | 3인 난투: AI 1명 + 봇 2명. 봇은 가장 가까운 상대를 노림. 모델 이름에 `FFA`가 있으면 관측 60개 |
| `-skills 1` · `-botSkills 1` | 박치기 켬 (학습 모델은 행동 7가지) · 봇도 박치기 |
| `-opponentModel M` (학습 중) | 공략 AI 학습: 상대를 고정 모델 M으로 (평가가 아닐 때) |
| `-opponentRatio R` | 고정 모델 상대 경기장 비율 (기본 1, 나머지는 봇 상대) |
| `-recordDir DIR -recordFrames N` | 경기 화면을 PNG로 저장 (`-arenas 1`, 그래픽 필요) |

## 6. 코드 지도

| 위치 | 내용 |
|---|---|
| `Assets/Scripts/Fighter/` | 래그돌, `FighterController`(균형·이동·잡기·스태미나·규칙 모드), `HandGrabber`, 봇(`InputSources.cs`, `Bots.cs`, `FsmBot.cs`) |
| `Assets/Scripts/Game/` | 경기장(`Arena`: 기울어지는 바닥 포함), `Spinner`, `RimSweeper`, `ArenaGame`(플레이 씬 + 설정 창), 카메라 |
| `Assets/Scripts/ML/` | `FighterAgent`(관측·행동·보상), `TrainingArena`(학습 경기장·봇 선택·통계), `TrainingManager`(실행 인자), `FrameRecorder` |
| `Assets/Scripts/Editor/` | 빌드, 자가 테스트, 스크린샷 |

- **관측 40개** 순서는 `FighterAgent.CollectObservations` 참고. `statseval.py`가 인덱스를 직접 쓴다 (예: 15/17 = 내 손이 상대를 잡음, 36 = 상대가 들림, 37 = 상대가 나를 잡음). 관측을 바꾸면 이 스크립트도 고칠 것.
- **모델 이름 규칙**: `AI_Bar*` = 막대 관측 43개, `AI_Vis*` = 화면 입력. 게임과 평가가 이름으로 입력 크기를 정한다.
- **행동** MultiDiscrete `[9, 2, 2, 2, 2, 3]` = 이동, 왼손, 오른손, 점프, 몸 방향, 팔 높이. 행동을 바꾸면 기존 모델은 모두 못 쓴다.
- **스킬 모델**: 행동 `[9, 2, 2, 2, 2, 3, 2, 2]` (박치기, 펀치). 스킬 모델 관측은 45개(기본 40 + 내·상대 기절 게이지, 상대 박치기 준비·돌진 중, 내 박치기·펀치 준비됨). 보상 B + 스킬 모드에는 사건 보상(박치기 맞힘/맞음 ±0.1, 펀치 ±0.03, 기절시킴/기절 ±0.15, 기절한 상대 링아웃 +0.2)이 붙는다. 모델 이름에 `Skill`이 있으면 스킬 모델로 읽는다. 박치기: 준비 자세 0.25초(머리를 뒤로 젖힘) → 몸 전체 돌진, 0.4초 안에 머리가 상대 몸에 닿으면 상대가 1초 기절(잡은 손이 풀림)하고 4 m/s로 밀려남. 쿨다운 2초, 스태미나 0.2. 펀치: 팔을 번갈아 뻗음, 쿨다운 0.5초, 스태미나 0.08, 맞으면 기절 게이지 +0.35(가득 차면 1.5초 기절, 초당 0.15씩 줄어듦). 스킬 모드에서는 스태미나 회복이 절반. 게임 키: 박치기 F, 펀치 E. 테스트 `SkillTest.Run`. 게임 빌드: `TrainingBuild.BuildGame`.

## 7. 결과 파일 (`ml/results/`)

| 파일 | 내용 |
|---|---|
| `x2_*_s{1,2,3}/` | 2×2 모델 12개 (최종 `Fighter.onnx`, 설정, TensorBoard) |
| `eval_2x2_and_vision.txt` | 2×2 봇 4종 × 200판, 비전 모델 평가 |
| `stats_behavior.jsonl` · `curves_2x2.json` | 행동 통계 · 학습 곡선 |
| `x2sp_*_s1/` · `eval_selfplay.txt` · `selfplay_elo.json` | 셀프 플레이 모델과 평가 |
| `jr_*`, `pilot_jumprush_B_stamina/` · `eval_jumprush.jsonl` | 점프 돌진 봇 실험 |
| `barBlind_s1/`, `barSee_s1/`, `visionB_1M/` | 가운데 막대, 비전 |

`.pt` 체크포인트와 중간 onnx는 `.gitignore`로 빠져 있다 (최종 모델만 올림).

**발표 자료**: `docs/래그돌격투_2x2_실험결과.pptx`. 다시 만들기:
```bash
cd ml && uv run --with python-pptx --with pillow python ../docs/build_deck_v2.py \
  results/eval_2x2_and_vision.txt results/stats_behavior.jsonl results/curves_2x2.json \
  results/eval_selfplay.txt results/selfplay_elo.json results/eval_jumprush.jsonl \
  results/eval_skill.txt results/skill_train_stats.json results/eval_botphysique.txt \
  results/eval_exploit.txt results/eval_ffa.txt
```

## 8. 결과를 다룰 때 주의

- 문서·발표에는 **측정값만** 적고 해석은 따로 표시한다. 시드 수와 판 수를 같이 적는다.
- **스태미나 X**는 스태미나만 끈 것이 아니다. 잡은 팔 힘 배율(1.6 → 8), 들기 보조 없음, 손 빠지는 힘(6000 → 1500 N), 기어오르기 방식도 함께 다르다.
- **ELO**는 ML-Agents가 마지막 스텝 보상 부호로 승패를 정한다. 동시 낙하와 시간 종료는 패로 계산되고 봇 상대 판도 섞이므로 실력 지표로 쓰지 말 것.
- 셀프 플레이 저장본은 최근 5개만 남는다 (`keep_checkpoints: 5`).
- `README.md`의 "이전 코드 버전 실험" 절은 2×2 전 코드 기준이다. 최신 결과는 "결과 (최신)" 절.

## 9. 용어

| 발표·문서 | 코드 |
|---|---|
| 스태미나 O / 스태미나 X | `RuleSet.Stamina` / `RuleSet.Physics` (`-rules stamina/physics`) |
| 보상 A / 보상 B | `-shaping 0` / `-shaping 1` |
| 돌진 · 밀어내기 · 무작위 · 만능 · 점프 돌진 봇 | `Rush` · `Grab` · `Random` · `Fsm` · `JumpRush` |
