# 프로토타입 (`Assets/Scripts/Proto`) 작업 안내

- 브랜치: `feat/active-ragdoll-rebuild`
- 작업 사유: `docs/redesign-concept.md`

---

## 1. 실행

| 항목 | 값 |
|---|---|
| 서버 | `home-ts` (ssh), Unity 6000.6.8f1 `~/Unity/Hub/Editor/6000.6.8f1/Editor/Unity` |
| 프로젝트 사본 | `~/remote/rf-proto` (`tools/proto/sync.sh`가 `Assets/Scripts`·`tools/proto` rsync). `~/remote/ragdollfight`는 수정 금지 |
| 물리 | `Physics.simulationMode = Script`, dt 0.01 |

`tools/proto/` 스크립트 (서버에서 `bash ~/remote/rf-proto/tools/proto/<스크립트>`)

| 스크립트 | 사용 | 결과 |
|---|---|---|
| `sync.sh` | 로컬에서 실행 | 서버 사본 갱신 |
| `tests.sh` | `<이름> <테스트,…> ["필드=값;…"] ["봇 필드=값;…"] ["Ragdoll 정적 필드=값;…"]` | `t_<이름>.log`, `[Proto]` 줄 출력 |
| `show.sh` | `<이름> ["설정"] [side\|front]` | 대본 시연 11 s `s_<이름>.mp4` + 장면 시트 |
| `bots_film.sh` | `<이름> [초] [시드] ["설정"] ["봇 설정"]` | 봇 대 봇 `b_<이름>.mp4` (반지름 3 m) |
| `getup_film.sh` | `<이름> none\|punch\|move ["설정"]` | 넘어진 뒤 기립 2×2 영상 |
| `portrait.sh` | `<이름> ["설정"]` | 4자세 × 3방향 외형 PNG `pt_<이름>.png` |
| `rooftop_film.sh` | `<이름> [초] [시드] ["설정"] ["봇 설정"]` | 참고 영상 옥상 장면과 같은 상황 (6 × 5 m 옥상, 낮은 담 0.35 m, 뒤쪽 난간 1 m, 빠른 펀치 봇 1:1) `r_<이름>.mp4`. 로그에 자세·상대 움직임 통계 |
| `track_pair.py` | 로컬: `uv run --no-project --with numpy python tools/proto/track_pair.py <영상> <시작> <길이> <teal x y> <orange x y>` | 영상 속 두 선수 색 추적 → 거리 변동·두 선수 축 회전 속도. 참고 영상과 우리 영상에 같은 방법 적용 |

- 기준 설정 `BASE` (`env.sh`)를 항상 함께 씀. `animLayer`·`gaitMode` 등 기준값 다수가 필드 기본값과 다름
- 체형은 `-protoBody chunky` (스크립트에 포함)
- 영상: `xvfb-run` + ffmpeg `-profile:v main -movflags +faststart` (Windows 재생 호환)
- 참고 영상: YouTube `crS5pbfySBM`. 옥상 1:1 약 1:20~1:32 (난간 밖으로 던지기 포함), 링 장면 약 3:55~5:25
  - 내려받기: `yt-dlp -f <형식> --download-sections "*60-240" -o gb.%(ext)s <URL>` (옥상 장면 = 클립 0:20~0:32)

### 판정 방식

- 목표 (`docs/redesign-concept.md`): 참고 영상과 같은 상황을 나란히 놓았을 때 같은 장르로 보이는 것
- 비교 영상: 참고 클립과 `r_<이름>.mp4`를 ffmpeg `hstack`으로 나란히 (`scale=640:360` 3개 또는 `960:540` 2개) → 사용자가 Windows에서 봄 (`%TEMP%`에 복사 후 `powershell.exe Start-Process`)
- 최종 판정은 사용자가 영상으로. 수치(`rooftop_film.sh` 통계, `hitreact`·`pushreact`, `track_pair.py`)는 차이의 원인 확인용

### 테스트 (`ProtoVerify.Run`, `-protoTests` 이름)

| 이름 | 내용 |
|---|---|
| `gait` | 서기 3 s, 걷기 3 s, 가슴 밀기 15~90 N·s × 6방향 |
| `punch` · `range` · `pshape` | 펀치 충격량, 거리별 유효 사거리, 팔 모양 추적 |
| `ko` | 거리 0.6 / 0.75 m에서 KO까지 펀치 수 |
| `getupin` | KO 또는 160 N·s로 넘어진 뒤 입력별(없음·이동·펀치) 기립 시간, 손 짚기 비율 |
| `grab` · `lift` · `drag` | 잡기 시간, 들기 높이, 끌기 |
| `heldhit` | 양손으로 잡힌 쪽이 0.2 s마다 펀치 (서서 잡힘 / 들림) → 잡은 쪽 피해·KO |
| `hitreact` | 거리 0.6 m에서 0.6 s마다 펀치 8회 → 펀치별 맞은 쪽·친 쪽 가슴 기울기·yaw 변화 |
| `pushreact` | 서 있는 몸 머리·가슴에 수평 충격 5~40 N·s (뒤·옆) → 기울기, 허리·목 꺾임, 걸음, 넘어짐, 회복 시간 |
| `bots` | `ProtoBot` 대 `ProtoBot` 12판 × 30 s 통계 |
| `skill` | 정책 리그전 (아래) |

### 정책 리그전 (`ProtoSkill.cs`, 테스트 `skill`)

- 정책끼리 쌍마다 N판 (홀수 판 자리 바꿈), 반지름 3 m, 30 s. 링아웃 = 승, 동시 낙하·시간 종료 = 무
- 추가 인자: `skillGames=N` (기본 10), `skillPolicies=a,b,…` (기본 `idle,random,spam,push,grab,fsm`)
- 정책: `idle` 가만히 / `random` 0.2~0.6 s마다 무작위 / `spam` 다가가 연타 / `push` 상대를 가장자리 쪽으로 밂 / `grab` 서 있는 상대 양손 잡기 → 만세 들기 → 가장자리에서 놓기 / `fsm` `ProtoBot` / `fsmfast` `ProtoBot` + 펀치 간격 0.15~0.25 s / `cgrab`·`flee`·`duck` 평소 spam, 잡히면 맞잡기·중앙으로 도망·숙이고 물러나기
- 출력: 승-패-무 행렬, 쌍별 판 길이·동시 낙하·KO당한 횟수·붙어 있는 시간

## 2. 코드 구조

| 파일 | 내용 |
|---|---|
| `Proto/ProtoFighter.cs` | 입력 → 몸 제어 전체 (걸음·균형, 동작 층, 손, 피해·KO, 스태미나) |
| `Proto/ProtoBot.cs` | 룰 봇: Approach → Fight (거리 유지 + 펀치) → 상대 KO 시 Grab → Drag → Lift → Carry → Release |
| `Fighter/Ragdoll.cs` | `BodyShape.Chunky` 몸 (키 1.66 m, 다리 0.42 m, 팔 0.56 m). 어깨 관절 `ChunkyShoulderX·Y` (±0.30, 1.06) |
| `Fighter/RagdollSkin.cs` | 외형: lathe 메시 + CPU 선형 블렌드 스키닝. 렌더 직전 `RagdollSkin.UpdateAll()` 필요 (배치 모드에서 SkinnedMeshRenderer 갱신 안 됨) |
| `Editor/ProtoVerify.cs` · `ProtoSkill.cs` · `ProtoFilm.cs` | 테스트 · 정책 리그전 · 영상 |

### 입력 (`ProtoInput`)

- `move` 이동 (월드 xz), `aim` 조준 방향, `pitch` 조준 상하
- `handL`·`handR`: 누르는 순간 펀치, 계속 누르면 뻗은 채 잡기
- `raise`: 양팔 만세. 잡고 있으면 그대로 들어 올림

### 걸음·균형 (`gaitMode`)

- 딛은 발 → 무게중심 방향 지면 반력 (마찰 원뿔 제한), 발 사이 무게중심 투영 비율로 분배
- 걸음: capture point `x_com + v·√(h/g)` 기준 발 목표, 오차 > `stepTrigger`이면 한 발씩 (`swingTime` 0.2 s)
- 발목 전략: 발바닥 반 길이 (`ankleHalf` 0.08 m) 안에서는 걸음 없이 무게중심 이동
- 다리 2관절 IK (`LegIK`) + 힘 쌍 (딛은 발 고정, 드는 발 궤적)
- 발 마찰: 걸음 중 0.9, 짚고 일어날 때 0.05
- `GetUpWeight > gaitMaxGetUp` (0.05)이면 짚고 일어나기 모드 (골반 수직 지지력), 이동 속도 30%
- 이동 힘은 골반에 작용 (`moveForceAtFoot` false. 발에 작용하면 가속 시 뒤로 넘어짐)
- 외력 추정 (`ExternalForce`)에서 자기 다리 수평력 제외

### 동작 층 (`animLayer`)

- 평상시 팔 내림 + 걸음에 맞춰 흔들기 (`restArmsDown`, `downOutDeg` 22°)
- 펀치 (`punchHorizontal`): 준비 0.18 s = 위팔을 옆으로 어깨 높이 (앞 20°), 팔꿈치 100° 접어 아래팔 수평 (위에서 보면 ㄱ자) → 타격 = 팔꿈치를 바깥에 둔 채 수평면 2관절 IK로 펴서 목표점까지 (`punchIKThrough` 0.12 m 관통)
  - 팔꿈치 축을 세로로 고정하는 위팔 drive: `DriveUpperHinge`
  - 상체 비틀기 준비 25° / 타격 40°, 반 발 전진. 숙임 없음 (`punchCommitLeanDeg` 0)
- 넘어져 있으면 새 펀치 시작 안 함 (`noPunchWhileDown`). 단 상대에게 잡혀 있으면 허용
- 넘어져 있을 때 각 손이 어깨 아래 바닥을 짚음 (`groundPushArms`)

### 직립

- 골반 직립 torque `uprightKp` 3000 / `uprightKd` 300, 상한 = 지지력 × 지지 영역 반폭 × `uprightCapScale` (4)
- 미는 힘 쪽으로 기대기 없음 (`leanGain` 0), 허리 근력 `spineStrength` 3

### 피해·KO

- 피해 = 상대 주먹이 타격 단계일 때의 접촉, 부위 무관. 충격량 = 맞은 부위 질량 × 접촉 스텝 속도 변화
- 펀치 한 번 = 피해 한 번: 기준(`koImpulseMin` 0.4 N·s)을 넘은 접촉 뒤 0.25 s 동안 같은 주먹 접촉 무시
- 뇌진탕 += (충격량 − 0.4) / `koImpulseScale` (15) × 배율, 초당 0.05 감소, 1 이상 KO
  - 상대를 잡고 있는 동안 배율 `gripHitMult` (3)
- KO: 잡은 손 모두 풀림. 시간 3 s + 1.5 s × 이전 KO 횟수 (상한 8 s)

### 스태미나

- 펀치 1회 0.04, 잡기 유지 중 소모, 회복 0.35/s. 0이 되면 잡은 손 풀림, 팔 힘 50%

## 3. 현재 측정값

`BASE`, chunky, 2026-12-06

| 항목 | 값 |
|---|---|
| 서기 3 s | 걸음 0, 기울기 7° |
| 걷기 3 s | 4.82 m, 15걸음, 딛은 발 미끄러짐 2.00 m |
| 가슴 밀기 60 / 90 N·s (6방향) | 넘어짐 0/6, 2걸음 / 넘어짐 0/6, 2~4걸음 |
| 머리 수평 충격 20 N·s (`pushreact`, 뒤 / 옆) | 기울기 19° / 11°, 0.6 / 0.3 s에 회복, 넘어짐 없음 |
| 잡힌 채 맞받아치기 (`heldhit`, 서서 / 들림) | 잡은 쪽 2.78 s / 1.98 s에 KO |
| 봇 대전 (12판 × 30 s, 분당) | 넘어짐 3.69, KO 4.05, 링아웃 0.35, 펀치 171 |
| 옥상 40 s (`rooftop_film.sh`, 시드 0) | 넘어져 있는 시간 10%. 서 있을 때 가슴 기울기 평균 15°, 30° 초과 7%. 거리 0.70 m. 두 선수 축 회전 37°/s |

정책 리그전 (10판/쌍, 행 기준 승-패-무, 점수)

| | grab | fsm | spam | push | 점수 |
|---|---|---|---|---|---|
| grab | - | 8-0-2 | 6-0-4 | 9-0-1 | 0.90 |
| fsm | 0-8-2 | - | 0-0-10 | 3-0-7 | 0.60 |

- `spam`·`push`가 낀 판은 대부분 무승부 (동시 낙하 또는 시간 종료)

참고 영상 대비 (`track_pair.py`, 옥상 5 s 구간)

| 지표 | 참고 | 우리 |
|---|---|---|
| 두 선수 축 회전 속도 평균 | 131°/s | 55°/s |
| 거리 표준편차 / 평균 | 0.25 | 0.08 |

## 4. 남은 문제

1. 붙어 있을 때 상대 움직임이 참고보다 작음 (위 표). 참고는 서로 빙글빙글 돌고 붙었다 떨어지기를 반복
   - 바꿔 본 값과 결과 (옥상 30 s 축 회전, 기준 39°/s): 발 마찰 0.3·이동 가속 4 → 26~40 (변화 없음) / 펀치 충격량 10~20배 → 29~41, 넘어져 있는 시간 16~26%로 증가 / 봇 `strafeMove` 0.5·1 → 76·91
   - > 해석: 물리보다 입력 (계속 방향을 바꾸며 움직이는 조작) 쪽 영향이 큼. 사용자 의견: Gang Beasts에는 조작을 불확실하게 만드는 요소가 있는 것 같고, 단순 탄성 문제는 아님
2. 펀치가 덜 역동적 (사용자 판정). 참고는 펀치마다 몸 각이 크게 출렁임 (작용·반작용). 주먹 충격량 증폭은 넘어짐만 늘어 쓰지 않음
3. `ko`·`hitreact` 테스트는 곧은 펀치 기준 배치 (정면 0.6 / 0.75 m)라 수평 펀치로는 거의 안 닿음 (`ko` 24회 중 1~2회, `hitreact` 0/8). 실제 대전에서는 KO 나옴 (봇 분당 4.05). 테스트 배치 수정 필요
4. 동시 낙하: 붙어서 싸우다 한쪽을 떨어뜨리면 다른 쪽도 따라 떨어짐 (원인 미확인)
5. 발차기·점프 없음
6. 걷기 발 미끄러짐 (4.8 m 중 2.0 m)
7. 넘어질 때 손으로 막는 반응 없음
8. 무대는 옥상 영상용만 (`ProtoFilm.RunRooftop`). 학습·테스트 경기장은 원형
9. 학습 환경 (`TrainingArena`·`FighterAgent`) 연결 전
