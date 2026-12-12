# 서로 상대로 학습 실험 (12/05~12/07) 모음

`feat/cross-style` 브랜치는 **main에 합치지 않는** 개인 작업 모음이다. 실험을 실제로 돌린 커밋 `c360315`(12/04, 스킬 모드 보상 A vs B) 위에 그대로 올렸다. 그래서 이 브랜치를 체크아웃하면 실험 당시 코드와 같다. 그 뒤 main에 들어간 3인 난투·공략 AI 등은 이 브랜치에 없다.

## 커밋 (주제별)

| 커밋 | 내용 |
| --- | --- |
| 학습 코드 | `FighterController`·`HandGrabber`·`FighterAgent`·`TrainingArena`·`TrainingManager`: 고정 상대 학습, 두 정책 동시 학습(D), 스킬 이식(C) 모드. `ProjectSettings`: 창 모드 960×540, 백그라운드 실행, Standard 셰이더 항상 포함(빌드 분홍 화면 방지) |
| 모델 51개 | `Assets/Resources/AI_*.onnx`. 관전 게임 목록과 같다. 12/07 리그 25개 포함 |
| 관전 게임 | `ArenaGame.cs`: 추천 대결 8개(숫자 키 1~8, 0 = 설정), 모델 51개, 스킬↔비스킬 모델 교체 시 관측 크기 버그 수정 |
| 실험 도구·보고서 | `experiments/cross_style/exp_120x/`: 학습 설정 yaml, 평가·리그·이식 스크립트. `reports/`: 실험별 보고서와 리그 표 |
| 발표 자료 | `experiments/cross_style/slides/`: 8장(스킬 vs 비스킬) 합본 PPT, 팀 생성 스크립트 패치 |

## 이름 규칙

- 트랙 A·B·C·D, 이름 끝 숫자 = 시드. 예: `AI_SkillCrackA2` = 트랙 A 시드 2.
- X0 = `AI_SkillExp2`(출발 스킬 모델), P0 = `AI_DefendP1`(출발 비스킬 모델). 시드 1~3 모두 같은 X0·P0에서 출발했다.
- `_500k`·`_1M`·`_1.5M`·`_2M` = 트랙 D의 저장 시점(스텝).

## 관전 게임 빌드

```
Unity.exe -batchmode -nographics -projectPath <이 폴더> -executeMethod RagdollFight.EditorTools.TrainingBuild.BuildGame -buildOutput <출력>\RagdollFight.exe -quit -logFile build.log
```

## 발표 자료 패치

`slides/build_deck_v2_ch8.patch`는 main `01026dc`의 `docs/build_deck_v2.py` 기준이다(이 브랜치 기준이 아님). main 체크아웃에서 `git apply` 후 `cross_style_slide_data.json`을 `ml/results/`에 두고, 생성 명령 끝에 그 경로를 붙인다.

## 참고

- 학습 설정 yaml 안의 `D:\Training\...` 경로는 실험한 데스크톱 경로다. 다른 PC에서는 고쳐서 쓴다.
- 학습 로그·체크포인트·평가 원자료(대용량)는 넣지 않았다.
