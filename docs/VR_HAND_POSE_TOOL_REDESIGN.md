# VR Hand Pose Tool 전체 재설계

> 2026-08-15 확정 변경: 아래 문서의 번호 단계형 Wizard 제안은 폐기한다. 최종 제품은
> `기본 Open/Grip 만들기`와 `물체별 잡기 자세 만들기` 두 개의 단일 화면만 제공한다.
> 사용자의 정상 행동은 손/Target 선택(필요한 경우), Play 진입, Pose 구성, F5/F6/F7 촬영뿐이다.
> F5=Left, F6=Right, F7=Both이며 각 키는 즉시/3초/5초/10초 지연을 독립 저장한다.
> Mode 1은 Open→Grip→Clip→Controller→입력 연결을 자동 처리하고 Mode 2는
> Record→Attach→Binding→Runtime→Ghost를 자동 처리한다. Ghost와 Binding은 내부적으로
> 독립된 실행 계획이지만 사용자 버튼으로 노출하지 않는다. 한 손 완료와 반대 손 보존은
> 정상 흐름이다. 캡처 성공 조건은 26 bone이 아니라 선택 Root 아래 SkinnedMeshRenderer가
> 참조하는 유효한 bone 경로가 하나 이상 존재하는 것이다. 부분 적용은 실패이며 기존 정상
> 결과를 보존한다. 레거시 UI·Finder·Recovery는 새 계약의 테스트가 확보되고 전체 참조가
> 사라진 뒤 제거한다. 이 확정 변경은 아래의 기존 단계형 예시보다 우선한다.

## 1. 문서 목적과 범위

이 문서는 현재 구현을 부분 보수하기 위한 명세가 아니다. 사용자가 실제로 수행하는 두 작업을 제품의 최상위 경계로 삼아 UI, 상태, Scene 변경, 에셋 생성, Play Mode 전환을 처음부터 다시 나눈다.

- 작업 A: 기본 손 Open/Grip 애니메이션 만들기(이하 Mode 1)
- 작업 B: 물체 전용 잡기 자세 만들기(이하 Mode 2)

이번 분석은 `Editor`, `Runtime`, `Tests`, `Samples~`, 기존 사용자 문서와 패키지 메타데이터를 대상으로 했다. 현행 `HandPoseCaptureWindow`는 약 6,668줄이고, 준비·탐색·캡처·에셋 생성·Scene 변경·Play Mode 복원·진단·삭제를 한 객체에서 조정한다. 이미 여러 서비스가 추출되어 있으나 대부분 static이고 창이 구체 서비스를 직접 호출해 제품 경계가 형성되지 않았다.

### 재설계 원칙

1. 사용자는 각 단계에서 주 작업 하나만 이해하면 된다.
2. Mode 1과 Mode 2는 화면, 세션, 완료 조건, 메시지를 공유하지 않는다.
3. Capture, Preview, Runtime Apply는 서로 다른 유스케이스다.
4. Ghost 생성은 Binding 적용의 전제도 결과도 아니다.
5. 한 단계는 다음 단계의 Scene 구성이나 컴포넌트를 생성하지 않는다.
6. Left와 Right는 독립 상태이며 한 손만으로 정상 완료할 수 있다.
7. 자동 탐색은 후보가 하나이고 검증을 통과할 때만 확정한다. 실패는 수동 복구로 국소화한다.
8. 이름 추측은 후보 제시에만 사용하고 identity 확정에는 사용하지 않는다.
9. Scene 변경은 실행 전에 변경 목록을 보여 주고, Undo 가능한 단일 작업으로 실행한다.
10. 기존 구조에 새 설계를 맞추지 않는다. 기존 기능은 유지·재사용·교체·제거 후보로 분류한다.

## 2. 현재 제품과 기능 목록

### 2.1 Mode 1: 기본 손 애니메이션

현재 구현은 다음을 한 흐름에서 제공한다.

- XR Hands 설치 및 HandVisualizer Sample 확인/가져오기
- 선택 손의 Tracking Hand 생성 또는 재사용, 26 Joint 검증
- Playback Hand 생성 또는 탐색과 배치
- Grip InputAction 탐색 및 연결
- Tracking Hand에서 Open Pose와 Grip Pose 캡처
- `XRHandPoseAsset` 저장
- Pose Asset에서 Open/Grip `AnimationClip` 생성
- 1D Blend Tree와 `AnimatorController` 생성
- Playback Hand에 Animator, `ControllerHandGripAnimator`, `InputActionManager` 구성
- Play Mode 정렬 결과를 Edit Mode의 Visual Offset으로 반영
- 결과 진단과 완료 상태 표시

### 2.2 Mode 2: 물체 전용 Grab Pose

- 선택 물체에서 canonical `XRGrabInteractable` 탐색
- 필요 시 Rigidbody, Collider, `XRGrabInteractable` 자동 추가
- Left/Right Tracking Hand를 독립 탐색하고 F8로 현재 프레임을 일괄 캡처
- 추적 중인 손만 처리하여 한 손 또는 양손 Record 생성
- Target-relative 손 루트·Attach·Interactor·Bone 정보를 `HandGrabPoseRecord`로 저장
- 동일 Target/HandSide Record 갱신과 레거시 Record 수동 선택/identity 업그레이드
- Play Mode 캡처 후 Pending Apply 등록, Edit Mode 복귀 후 적용
- 손별 Record와 Playback Hand를 사용한 Ghost Scene Instance 및 Prefab 생성
- `HandGrabPoseBinding`과 Left/Right Attach 생성 및 연결
- `XRGrabInteractable`을 `HandSideAwareGrabInteractable`로 마이그레이션
- Interactor에 `HandInteractorSide` 구성
- Target에 `HandGrabPosePlayer` 런타임 구성
- Wrist Attach 보정, 런타임 진단, 완료 상태 표시
- 한 손 결과 초기화, Ghost 제거, 생성 에셋 삭제

### 2.3 상태와 전환

- 창 선택 모드, 단계, 선택 손, Asset GUID, 일부 Scene `GlobalObjectId`를 `EditorPrefs`에 저장한다.
- `HandSceneObjectLocator`는 Scene 경로, sibling index/name path 등을 보조 identity로 사용한다.
- Controller 설정, Visual Alignment, Grab Pose Apply가 각각 별도 pending 저장소와 play-mode callback을 가진다.
- EnteredPlayMode에서 Tracking Hand 참조를 비우고 다시 탐색하며, EnteredEditMode에서 Target/Playback/Record를 복원하고 pending 작업을 적용한다.

## 3. 현재 구조 분석

### 3.1 책임 지도

| 영역 | 현재 주요 구현 | 관찰된 문제 |
|---|---|---|
| 전체 UI/조정 | `HandPoseCaptureWindow` | 두 모드와 레거시 화면, 상태, 실행 로직이 한 클래스에 집중 |
| 기본 Pose 캡처 | `HandPoseCaptureService`, `HandPoseAssetFactory` | 캡처와 저장 호출이 창에서 연속 결합 |
| 애니메이션 | `HandPoseAnimationClipExporter`, `HandAnimatorControllerSetupService` | 생성·진단·연결이 단계 사이에서 중첩 |
| 손 준비 | Sample/Tracking/Playback/Controller setup 서비스 | `FullPrep`가 여러 Scene 변경을 한 버튼에 묶음 |
| Mode 2 캡처 | `HandGrabPoseCaptureService`, `HandMode2TrackedPoseCaptureCoordinator` | 캡처 성공이 Pending Apply 등록까지 이어짐 |
| Target/Record | `HandGrabTargetResolver`, `HandGrabPoseRecordFactory/Matcher` | 선택 객체와 canonical target, 이름/locator/GOID 복구 규칙이 여러 곳에 존재 |
| Ghost | `HandGhostPreviewService`와 mesh/material/path 유틸 | Scene Instance, Prefab Asset, material, selection 변경까지 한 작업에 포함 |
| Binding/Runtime | `HandGrabPosePendingApplyBridge`, Binding, migration/setup 서비스 | Binding, Attach, Interactable 마이그레이션, Player 구성이 하나의 apply 경로에 혼합 |
| 런타임 | `HandGrabPosePlayer`, `HandSideAwareGrabInteractable` | Player가 pose 적용, 손 정렬, Ghost 표시, 전역 손 탐색, 진단까지 담당 |
| 복구 | `EditorPrefs`, `SessionState`, locator, 여러 pending bridge | 저장 위치와 lifecycle이 분산되고 실패 의미가 일관되지 않음 |
| 삭제/초기화 | Window와 `HandGrabPoseSideResetService` | 세션 초기화, Scene 결과 제거, Asset 영구 삭제의 의미가 UI 하단에 혼재 |

### 3.2 핵심 문제

#### 너무 커진 EditorWindow와 UI/작업 로직 혼합

창은 `OnGUI` 렌더링 외에도 자동 탐색, 저장 경로 결정, Undo, Selection 변경, AssetDatabase 작업, Play Mode callback, 복원과 삭제를 수행한다. UI 테스트 없이도 Scene 로직을 시험하기 어렵고, 서비스 호출 순서를 바꾸는 UI 수정이 동작을 바꿀 수 있다.

#### Mode 1/Mode 2 상태 공유와 오염

`m_HandSide`, `m_PlaybackHandRoot`, Grip/Animator 관련 필드, Target/Ghost 관련 필드와 다수의 last-message 필드가 같은 창 인스턴스에 있다. Mode 2가 Mode 1 Playback Root를 fallback으로 사용하며 전체 reset은 두 모드의 locator/pending 상태를 함께 건드린다. 모드 전환은 독립 세션 전환이 아니라 같은 가변 상태를 다른 방식으로 보는 것에 가깝다.

#### 단계 사이 숨은 부작용

- Mode 1의 “전체 준비”는 package/sample 확인, Tracking/Playback 생성, Grip 연결을 묶는다.
- Mode 2 Target 준비는 물리 컴포넌트와 Grab Interactable을 생성할 수 있다.
- 캡처는 Record 저장 뒤 Pending Apply를 등록하고 Play Mode 종료를 유도할 수 있다.
- Pending Apply는 Binding/Attach뿐 아니라 런타임 구성과 마이그레이션까지 수행한다.
- Ghost 생성은 Scene Ghost와 Prefab/Material Asset을 함께 만들 수 있다.

따라서 단계 완료 여부가 사용자가 누른 현재 버튼뿐 아니라 과거 callback과 자동 복구의 성공에 좌우된다.

#### Ghost와 Binding 책임 혼합

현재 Ghost readiness가 Target의 Binding에 연결된 Record를 기준으로 판단되는 경로가 있다. 반대로 런타임 Player는 Ghost Marker를 전역 탐색하여 wrist 정렬과 renderer 숨김/복구까지 한다. Preview 산출물이 Runtime Apply의 사실상 의존성이 되어 “미리보기 없이 적용” 또는 “적용 없이 미리보기”가 명확한 제품 흐름이 아니다.

#### Play Mode/Edit Mode 객체 혼동

Play Mode clone의 `GlobalObjectId`는 Edit Mode Scene 객체를 안정적으로 가리키지 않는다. 이를 보완하기 위해 locator와 fallback 탐색이 추가됐지만, 창·resolver·pending bridge가 각자 runtime/ghost/tracking 제외 규칙을 가진다. 잘못 복원된 객체에 설정을 적용하지 않도록 보수적으로 실패해야 하는데, 일부 경로는 전역 자동 탐색으로 대체한다.

#### EditorPrefs와 참조 복구 문제

Asset GUID와 Scene GOID가 같은 window preference 계층에 저장된다. `EditorPrefs`는 사용자/머신 전역이고 Scene/프로젝트 세션 모델이 아니며, Scene 미로드·복제·경로 변경·domain reload를 상태 타입으로 표현하지 못한다. 복원 실패 후 자동 탐색 결과가 원래 identity와 같은지 보장하기도 어렵다.

#### 반복되는 탐색·검증·상태 표시

손 root, wrist, interactor, target, ghost를 창과 여러 서비스가 반복 탐색한다. readiness 구조체도 서비스마다 형태가 다르고, UI는 같은 사실을 여러 단계/HelpBox/로그에 반복 표시한다. 완료 조건과 실제 실행 전 조건이 서로 다른 계산을 사용할 위험이 있다.

#### 자동 처리와 수동 복구의 경계 불명확

자동 검색, 안전한 자동 setup, exact Record 복구, 수동 ObjectField, legacy identity upgrade가 같은 화면에서 교차한다. 사용자는 자동으로 무엇이 바뀌는지, 단순 후보 제시인지, Scene을 수정하는지 알기 어렵다.

#### static 직접 호출과 결합

서비스가 대부분 static이며 AssetDatabase, Selection, Resources, EditorApplication 같은 Unity 전역 API를 직접 호출한다. 입력과 외부 효과가 분리되지 않아 실패 재현, fake repository, 계획 검증, 부분 실패/rollback 테스트가 어렵다.

#### 오류 수정의 연쇄 위험

대형 창의 완료 조건, pending 상태, locator, Ghost readiness, Binding readiness가 서로의 세부 구현을 안다. 한 단계의 복구 조건을 완화하면 다른 단계가 잘못 완료되거나 반대 손/Target에 적용될 수 있다.

#### 사용자가 다음 행동을 알기 어려움

주 작업과 diagnostics, 수동 ObjectField, legacy recovery, 삭제가 한 스크롤에 공존하고 메시지가 누적된다. 비활성 버튼 이유와 현재 모드 요구사항이 버튼에서 떨어져 있으며, Edit/Play Mode 요구가 단계별로 일관되게 강조되지 않는다.

## 4. 새 제품 사용 흐름

### 4.1 시작 화면

창을 열면 이전 wizard의 중간 화면을 바로 복원하지 않고 작업 선택 화면을 보여 준다. 복원 가능한 세션이 있으면 각 작업 카드 안에 “이어하기”를 별도 표시한다.

- **기본 손 애니메이션 만들기**: Open/Grip 캡처, Clip/Controller 생성, 입력 적용
- **물체 전용 잡기 자세 만들기**: Target별 Record, Ghost Preview, Grab 설정 적용

두 카드는 별도의 Session을 생성한다. 다른 작업으로 전환할 때 기존 세션은 그대로 보존되지만 필드나 메시지는 공유하지 않는다.

### 4.2 Mode 1 흐름

#### 1. 손 및 XR 환경 준비

- 입력: 작업할 Left/Right 선택, 기존 Tracking/Playback Hand 또는 자동 준비 옵션
- 주 작업: `준비 계획 검토` 후 `선택한 손 준비`
- 자동: 설치된 XR Hands/Sample/손 후보 검증
- 사용자 행동: 모호한 후보 선택, 필요한 경우 Sample Import 승인
- 산출물: 손별 Tracking/Playback identity와 준비 결과
- 금지: Pose, Clip, AnimatorController 생성
- 완료: 선택한 각 손에 대해 Tracking과 Playback skeleton이 유효함. Grip Action은 이 단계의 필수가 아니라 Step 4 입력으로 둘 수 있다.

#### 2. Open Pose 캡처

- 요구 모드: Play Mode
- 주 작업: `Open Pose 캡처`
- 산출물: 손별 Open Pose Asset
- 금지: Grip Pose, Clip, Controller, Scene component 생성
- 완료: 작업 대상으로 선택한 각 손의 Open Pose가 저장되고 validation 통과

#### 3. Grip Pose 캡처

- 요구 모드: Play Mode
- 주 작업: `Grip Pose 캡처`
- 산출물: 손별 Grip Pose Asset
- 금지: Clip/Controller/입력 연결
- 완료: 한 손 작업이면 해당 손, 양손 작업이면 각 손의 Grip Pose validation 통과

#### 4. 애니메이션과 입력 적용

- 요구 모드: Edit Mode
- 입력: Open/Grip Asset 쌍, Playback Hand, Grip InputAction
- 주 작업: `적용 계획 검토 및 실행`
- 계획에 표시: 생성/갱신할 Clip과 Controller Asset, 추가/변경할 Scene component, InputActionManager 등록
- 산출물: 손별 Clip, Controller, 명시적 Scene 적용 결과
- 금지: Tracking Hand 생성, Pose 재캡처, 자동 Play Mode 진입
- 완료: Animator/driver/action 연결 검증 통과

#### 5. 검증 및 완료

- 주 작업: `런타임 검증 시작` 또는 검증 체크리스트 확인
- Play Mode runtime 확인과 Edit Mode 구성 검증을 구분
- 실패는 Step 4의 “수정 계획 만들기”로 돌아가며 자동 수정하지 않음
- 한 손만 유효하면 “해당 손 완료”로 정상 종료

### 4.3 Mode 2 흐름

#### 1. 대상 물체 선택

- 요구 모드: Edit Mode
- 입력: 사용자 선택 객체, 필요 시 canonical Grab Target 후보
- 주 작업: `대상 확정`
- 자동: 기존 Grab 구성과 identity를 읽기만 함
- 수동: 후보가 여러 개면 명시적으로 선택
- 별도 작업: Grab 기본 구성 부족 시 “구성 계획 만들기”를 보여 주고 승인 후 실행
- 산출물: 불변 `TargetIdentity`와 선택 시점 snapshot
- 금지: Record/Ghost/Binding 생성

#### 2. 손 Pose 캡처

- 요구 모드: Play Mode
- 화면에 항상 `F8: 캡처 가능/불가 · 이유` 표시
- 주 작업: `현재 추적 손 캡처`(F8과 동일 command)
- Left/Right 카드는 각각 미선택/준비/캡처 성공/실패 상태를 가짐
- 추적되는 손만 저장하며 반대 손 부재는 경고나 실패가 아님
- 산출물: 손별 `HandGrabPoseRecord`와 캡처 결과
- 금지: Binding, Attach, Player, Ghost 생성 및 Play Mode 자동 종료

#### 3. Ghost 미리보기

- 요구 모드: Edit Mode
- 입력: Target, 손별 Record, 손별 Playback Hand
- 주 작업: `Ghost 미리보기 만들기`
- 산출물: Preview Scene Object. Prefab 저장은 고급 패널의 별도 명령
- Record는 Session 또는 직접 선택에서 읽으며 Binding을 요구하지 않음
- 금지: Binding/Attach/Interactable/Player 변경
- 완료: 선택한 손 중 하나 이상의 Ghost 생성 성공. Ghost 생성을 건너뛰어도 Step 4로 진행 가능

#### 4. 잡기 설정 적용

- 요구 모드: Edit Mode
- 입력: Target, 적용할 손별 Record, Interactor/Playback mapping
- 주 작업: `적용 계획 검토 및 실행`
- 계획 항목: Binding 추가/갱신, 손별 Attach 생성/갱신, 필요 시 HandSideAware migration, Player 추가/설정, Interactor side marker
- Ghost는 계획 입력이나 변경 항목에 포함하지 않음
- 손별 적용을 독립 트랜잭션으로 지원하고 양손 일괄 실행은 두 plan의 묶음일 뿐임
- 완료: 요청한 손 각각의 binding/runtime validation 통과

#### 5. 검증 및 완료

- Edit Mode 정적 검증과 Play Mode 동작 검증을 분리
- 최소 완료: Target identity 유효, 한 손 이상의 Record/Binding/Attach/runtime mapping 유효
- Ghost 존재 여부는 Preview 상태로만 표시하고 제품 완료를 막지 않음
- 반대 손 미작업은 “선택 안 함”이지 “누락”이 아님

## 5. 새 UI/UX 설계

### 5.1 공통 레이아웃

- 권장 최소 너비: **520 px**, 권장 너비 620–760 px
- 최소 높이: 520 px
- 전체 창이 아니라 중앙 콘텐츠만 세로 스크롤한다.
- 상단 고정: 작업명, `단계 n/5`, Edit/Play Mode 배지, 필수 상태 2–4개
- 중앙 스크롤: 현재 단계의 설명, 입력, Left/Right 카드, 주 작업 버튼 하나
- 하단 고정: 이전/다음, 단일 오류 요약, “고급” 진입
- 520 px 미만에서는 좌우 카드가 세로로 쌓인다. 넓은 창에서는 두 카드가 1:1로 배치된다.

Mode 배지 색상은 색만으로 의미를 전달하지 않는다.

- Edit Mode: 파란 테두리 + `EDIT MODE 필요`
- Play Mode: 주황 테두리 + `PLAY MODE 필요`
- 전환 중: 회색 + spinner + `전환 중 — 실행 불가`

### 5.2 메시지 정책

메시지는 `DiagnosticModel` 한 곳에서 생성하고 화면당 다음만 보인다.

- 상단: 현재 실행을 막는 가장 중요한 상태 한 개
- 버튼 바로 아래: 비활성 이유 정확히 한 줄
- 하단: 오류/경고 개수와 최우선 메시지 한 개
- 상세 패널: 전체 진단, 근거, 관련 객체, 복구 가능 여부

성공 메시지는 새 작업이 시작되면 사라지는 transient message로 두고, 완료 사실은 카드 상태로 표현한다. 같은 오류를 HelpBox, 상태 행, 로그에 중복 표시하지 않는다.

### 5.3 자동과 수동의 구분

- `자동 확인`: read-only, 즉시 수행 가능
- `계획 만들기`: 변경 없음, 예상 변경 목록 생성
- `적용`: 명시적 Scene/Asset 변경, Undo/확인 제공
- `수동 지정`: 고급 패널에서 열고 지정 후 동일 validator를 통과해야 확정
- `복구`: 무엇을 복원하며 identity 신뢰도가 무엇인지 표시

### 5.4 텍스트 와이어프레임 — 시작 화면

```text
┌──────────────────────────────────────────────────────────┐
│ VR Hand Pose Tool                              [진단 ⚙] │
├──────────────────────────────────────────────────────────┤
│ 무엇을 만들까요?                                         │
│                                                          │
│ ┌──────────────────────┐  ┌───────────────────────────┐ │
│ │ 기본 손 애니메이션   │  │ 물체 전용 잡기 자세      │ │
│ │ Open / Grip / Input  │  │ Record / Preview / Apply │ │
│ │ [새로 시작] [이어하기]│  │ [새로 시작] [이어하기]  │ │
│ └──────────────────────┘  └───────────────────────────┘ │
│                                                          │
│ 최근 세션: Rifle · Right · 3/5 (복원 가능)               │
└──────────────────────────────────────────────────────────┘
```

### 5.5 텍스트 와이어프레임 — Mode 2 캡처

```text
┌──────────────────────────────────────────────────────────┐
│ 물체 전용 잡기 자세   2/5 손 Pose 캡처  [PLAY MODE 필요] │
│ Target: Rifle (identity 확인됨)      F8: 캡처 가능       │
├──────────────────────────────────────────────────────────┤
│ 캡처할 손을 물체에 맞춘 뒤 현재 프레임을 저장하세요.     │
│                                                          │
│ ┌──────────── Left ───────────┐ ┌────────── Right ─────┐│
│ │ 작업 대상: 켬              │ │ 작업 대상: 끔        ││
│ │ Tracking: 준비됨            │ │ 미작업(정상)          ││
│ │ Record: 아직 없음           │ │                      ││
│ └─────────────────────────────┘ └──────────────────────┘│
│                                                          │
│              [ 현재 추적 손 캡처 (F8) ]                  │
│              실행 시 Left Record 1개를 저장합니다.       │
│                                                          │
│ 자동 처리: 추적 손 검증 · Target-relative pose 계산      │
│ 사용자 행동: 손을 원하는 위치에 놓고 버튼 또는 F8        │
├──────────────────────────────────────────────────────────┤
│ [이전]                         오류 없음          [다음] │
└──────────────────────────────────────────────────────────┘
```

### 5.6 텍스트 와이어프레임 — 적용 계획

```text
┌──────────────────────────────────────────────────────────┐
│ 물체 전용 잡기 자세   4/5 잡기 설정 적용 [EDIT MODE 필요]│
├──────────────────────────────────────────────────────────┤
│ Target: Rifle                                            │
│ Right Record: Rifle_Right_GrabPose                        │
│                                                          │
│ 적용 계획                                                 │
│  + HandGrabPoseBinding 추가                               │
│  + VRHandPoseTool_Attach_Right 생성                       │
│  ~ XRGrabInteractable → HandSideAwareGrabInteractable     │
│  + HandGrabPosePlayer 추가                                │
│  = Ghost: 변경하지 않음                                   │
│                                                          │
│                    [ 이 계획 적용 ]                       │
│                    Undo 1회로 되돌릴 수 있습니다.         │
├──────────────────────────────────────────────────────────┤
│ [이전]                     경고 1개 [보기]        [다음] │
└──────────────────────────────────────────────────────────┘
```

### 5.7 고급 패널

고급 패널은 기본 흐름 밖의 drawer 또는 별도 창으로 둔다.

- 전체 진단과 validation evidence
- 자동 탐색 후보 및 수동 ObjectField
- legacy Record 검사와 명시적 identity 업그레이드
- pending transition 보기/재시도/취소
- 손별 결과 정리, Preview 제거, 생성 Asset 삭제
- Ghost appearance와 Prefab 저장
- migration 상세 옵션

삭제는 “세션 초기화”, “Scene 결과 제거”, “Asset 영구 삭제”를 서로 다른 명령과 확인 문구로 제공한다.

## 6. 새 코드 아키텍처

### 6.1 계층

```text
Editor UI (View)
  → Workflow Router / Mode Controller
    → Use Case (Evaluate / BuildPlan / Execute)
      → Domain validation + identity
      → Ports (Scene, Asset, PlayMode, Undo, Clock, Selection)
        → Unity Editor adapters

Runtime components/data는 Editor 계층을 참조하지 않는다.
```

UI는 `WorkflowViewModel`과 command만 다룬다. Unity 객체를 표시할 수는 있지만 Scene 변경 API나 기존 static service를 직접 호출하지 않는다. Controller가 use case 결과를 session과 message model에 반영한다.

### 6.2 공통 결과 계약

```text
OperationResult<T>
  Status: Succeeded | Failed | Cancelled | Partial
  Value: T?
  Diagnostics: Diagnostic[]
  Changes: ChangeReceipt[]
  Recovery: RecoveryAction[]
  CorrelationId: string

Diagnostic
  Code, Severity, UserMessage, TechnicalDetail
  SubjectIdentity, StepId, HandSide?
  IsBlocking, IsRecoverable, SuggestedActionId?
```

예외는 adapter 경계에서 `Diagnostic`으로 변환한다. UI용 한국어 문자열을 서비스가 조립하지 않고 안정적인 code와 구조화된 evidence를 반환한다.

### 6.3 Plan과 Result

모든 Asset/Scene 변경 use case는 두 단계 API를 가진다.

```text
BuildPlan(Request, Snapshot) -> OperationResult<ExecutionPlan>
Execute(ExecutionPlan, ExecutionContext) -> OperationResult<ExecutionReceipt>
```

`ExecutionPlan`에는 plan id, 생성 시각, 입력 identity, precondition fingerprint, 손별 변경 목록, Asset 경로 정책, Undo 필요 여부, 되돌릴 수 없는 항목이 들어간다. Execute는 현재 상태 fingerprint를 다시 확인한다. 달라졌으면 실행하지 않고 stale-plan 오류를 반환한다.

### 6.4 책임별 설계

| 구성요소 | 입력 | 출력 | 대표 실패 |
|---|---|---|---|
| Main Window / Workflow Router | route, session id | 현재 controller/view model | 세션 없음, schema 불일치 |
| Mode 1 Controller/View | `Mode1Session`, command | `Mode1ViewModel`, session event | 단계 precondition 미충족 |
| Mode 2 Controller/View | `Mode2Session`, command | `Mode2ViewModel`, session event | Target 변경, 손별 상태 불일치 |
| 단계별 View | immutable view model | user intent command | 자체 Scene 변경 없음 |
| Workflow Session Store | serializable session DTO | load/save result | 손상, 버전 불일치, Scene 미로드 |
| Validation/Readiness | typed snapshot + rule set | `ReadinessReport` | blocking diagnostic 목록 |
| Tracking Hand Resolver | Play Mode scene snapshot, side | 후보/확정 runtime handle | 0개, 복수, 반대 손, ghost/runtime 종류 오류 |
| Playback Hand Resolver | Edit Mode scene snapshot, side, locator | stable Scene identity + handle | Scene 미로드, locator 불일치, skeleton 오류 |
| Capture Coordinator | target identity, 손별 tracking handles | 손별 capture payload/result | subsystem 정지, target drift, bone 누락 |
| Record Repository/Matcher | Record query, exact target identity, side | exact/legacy/ambiguous match | 이름만 일치, 복수 exact, side mismatch |
| Ghost Builder | target, record, playback, appearance | `GhostPlan/Result` | bone remap 실패, target mismatch; Binding과 무관 |
| Grab Binding Builder | target, side-record map, interactor map | `BindingPlan/Result` | migration 불가, attach 계산 실패, side mismatch |
| Pending Play Mode Transition | minimal pending command | lifecycle/result | Scene/target fingerprint 변경, 만료, 중복 |
| Result Cleanup | cleanup scope | `CleanupPlan/Result` | 참조 중 Asset, 대상 identity 불일치 |
| UI Message/Diagnostic Model | 모든 operation diagnostics | deduplicated summary/detail | 동일 code+subject+step 중복 제거 |

### 6.5 세부 서비스 경계

#### Validation/Readiness

- `EvaluateStep(session, sceneSnapshot)`은 read-only다.
- 결과: `CanExecutePrimary`, `CanGoNext`, `BlockingReasons`, `Warnings`, `Evidence`.
- 실행 버튼과 완료 화면은 반드시 같은 report를 사용한다.
- 이름 문자열, 전역 검색, Scene 변경을 수행하지 않는다.

#### Tracking Hand Resolver

- Play Mode에서만 runtime handle을 반환한다.
- 후보는 session에 영속 저장하지 않는다.
- side marker/skeleton validation을 우선하고 이름은 후보 점수에만 사용한다.
- 복수 후보면 자동 선택하지 않는다.

#### Playback Hand Resolver

- Edit Mode Scene 객체만 허용한다.
- `SceneObjectIdentity`로 먼저 복원하고 수동 선택은 identity를 새로 캡처한다.
- Mode 1 객체를 Mode 2에서 재사용하려면 사용자가 선택하거나 명시적 reuse policy가 있어야 한다. 암묵 fallback은 금지한다.

#### Capture Coordinator

- Capture payload 생성까지만 담당하고 Record 저장은 repository에 위임한다.
- batch 결과는 Left/Right 각각 성공/실패를 가진다. 반대 손 미선택은 `NotRequested`다.
- 캡처 뒤 Pending Apply, Play Mode 종료, Ghost/Binding 생성은 하지 않는다.

#### Record Repository/Matcher

- `Save(CapturePayload, SavePolicy)`와 `Find(TargetIdentity, HandSide)` 분리.
- Exact: project/scene/target stable identity + side 일치.
- Legacy: identity 불충분. 자동 적용 불가, 수동 승인 후 업그레이드 가능.
- 이름 일치는 검색 후보일 뿐 match 결과가 아니다.
- 동일 `(TargetIdentity, HandSide)` 갱신 정책과 새 revision 정책을 명시적으로 선택한다.

#### Ghost Builder

- Record에서 직접 pose를 읽는다. `HandGrabPoseBinding`을 조회하지 않는다.
- 기본 결과는 Scene-only preview다.
- Prefab/Material Asset 저장은 별도 plan이다.
- Ghost root에는 target stable id, record asset GUID, side, schema version marker를 기록한다.

#### Grab Binding Builder

- Binding/Attach/migration/player/interactor marker를 계획의 독립 change item으로 만든다.
- 손별 적용은 다른 손 slot을 변경하지 않는다.
- Ghost 조회, 생성, 삭제, renderer 제어를 하지 않는다.
- Wrist 계산은 Record의 명시적 capture space와 선택된 interactor identity만 사용한다.

#### Pending Play Mode Transition

원칙적으로 Mode 2 Capture는 Play Mode에서 Record Asset 저장까지 완료하고, 적용은 사용자가 Edit Mode Step 4에서 실행한다. 자동 Apply pending은 제거한다. 불가피하게 Play Mode 측정값을 Edit Mode Scene에 반영해야 하는 Mode 1 alignment만 명시적 pending command로 유지한다.

상태는 `Prepared → WaitingForEditMode → Validating → Applied | Failed | Cancelled | Expired`로 표현한다. callback은 실행자가 아니라 pending coordinator 하나만 구독한다.

#### Result Cleanup

cleanup scope를 구분한다.

- `SessionOnly`: 세션 참조/메시지만 초기화
- `PreviewOnly`: Ghost Scene Instance만 제거
- `SceneApply(side?)`: Binding slot/Attach 등 계획된 결과만 제거
- `GeneratedAssets`: 명시적으로 선택한 Asset만 영구 삭제

모든 정리는 먼저 plan을 만들며 Asset 삭제는 Undo 불가임을 별도 표시한다.

### 6.6 Undo 정책

다음은 반드시 Unity Undo 단일 group을 사용한다.

- Tracking/Playback Hand Scene instance 생성과 hierarchy 변경
- Rigidbody/Collider/Grab Interactable 추가 또는 migration
- Animator/driver/InputActionManager 추가·설정
- Visual Offset 생성·변경
- Ghost Scene Instance 생성·갱신·제거
- Binding/Attach/Player/Interactor marker 생성·변경
- Scene apply 결과 cleanup

Asset 생성·갱신·삭제는 일반 Scene Undo와 같지 않다. 생성/갱신 전 경로 충돌 정책과 backup/revision 정책을 plan에 표시하고, 삭제는 명시적 확인을 요구한다. 실행 실패 시 새로 생성한 Asset과 Scene 변경을 가능한 범위에서 transaction receipt로 rollback한다.

## 7. 데이터와 상태 설계

### 7.1 Session 루트

```text
WorkflowSessionEnvelope
  schemaVersion
  projectId
  sessionId
  workflowType: Mode1 | Mode2
  createdAtUtc / updatedAtUtc
  activeStepId
  mode1State? / mode2State?   // 동시에 하나만 존재
  diagnostics[]              // session-scoped, transient 제외
```

### 7.2 Mode 1 상태

```text
Mode1Session
  selectedSides: Set<HandSide>
  hands.Left / hands.Right:
    participation: NotSelected | Selected
    trackingPreparation
    playbackSceneIdentity
    openPoseAssetIdentity
    gripPoseAssetIdentity
    animationOutputIdentity
    inputApplyState
    completion
```

### 7.3 Mode 2 상태

```text
Mode2Session
  target: TargetIdentity
  targetSelectionSnapshot
  hands.Left / hands.Right:
    participation: NotSelected | Selected | AutoDetected
    trackingRuntimeState       // 영속 참조 없음
    playbackSceneIdentity
    recordAssetIdentity
    captureState
    previewState
    applyState
    completion
  previewSettings
```

Left/Right 객체는 같은 타입이지만 인스턴스가 완전히 독립적이다. “현재 선택 손” 하나로 양쪽 상태를 덮어쓰지 않는다.

### 7.4 Identity 타입

#### TargetIdentity

- project id
- Scene Asset GUID
- canonical GameObject `GlobalObjectId`(Edit Mode에서 유효할 때)
- hierarchy sibling-index path + transform-name path fallback
- expected component identity/type
- 선택 시 fingerprint(선택적)
- display name은 표시용이며 equality에 사용하지 않음

#### SceneObjectIdentity

- Scene Asset GUID, GOID, hierarchy fallback, role, HandSide, expected component/skeleton signature
- Scene이 로드되지 않으면 `Unresolved(SceneNotLoaded)`를 반환하고 다른 객체를 자동 대입하지 않음

#### AssetIdentity

- Asset GUID + expected type + optional local file id
- 경로/이름은 표시와 migration 보조 정보

Tracking Hand는 Play Mode 임시 `RuntimeObjectHandle(sessionGeneration, instanceId, side, skeletonSignature)`만 유지하고 직렬화하지 않는다. Playback Hand는 SceneObjectIdentity, Record는 AssetIdentity로 저장한다.

### 7.5 Pending Apply 최소 데이터

```text
PendingTransition
  schemaVersion, transitionId, workflowSessionId
  commandType
  sourceStepId, handSide?
  sourceSceneGuid
  targetSceneObjectIdentity
  assetIdentities[]
  immutable measurement payload (필요한 경우만)
  preconditionFingerprint
  createdAtUtc, expiresAtUtc
  status, lastDiagnosticCode
```

runtime instance id, Transform 참조, UI foldout, 전체 session, 메시지 문자열은 저장하지 않는다.

### 7.6 단계 완료와 오류

각 단계 상태는 `NotStarted | Ready | InProgress | Completed | Blocked | NeedsReview`다. 완료는 저장된 bool이 아니라 산출물 identity를 현재 validator로 다시 검증한 결과다. 캐시된 상태에는 validator version을 기록한다.

오류는 다음을 포함한다.

- code/severity/step/side/subject
- blocking 여부
- recoverability: `Automatic | ManualSelection | RetryAfterModeChange | Recreate | NotRecoverable`
- recovery action id

### 7.7 복원 정책

- 창 재실행: 프로젝트별 session asset 또는 `Library` 성격의 project-local store에서 envelope 복원. 사용자 전역 `EditorPrefs`에는 창 크기 등 UI preference만 저장한다.
- Domain reload: session DTO 재로드, Scene/Asset identity 재해석, 완료 조건 재검증.
- Play Mode 진입: Edit Mode Scene identity만 저장하고 runtime 참조는 폐기.
- Play Mode 종료: Tracking runtime state를 `NotResolved`로 바꾸고 자동 apply하지 않는다. pending이 있으면 coordinator가 identity/fingerprint 검증 뒤 사용자에게 결과를 표시한다.
- Scene 미로드: 세션을 지우지 않고 `SceneNotLoaded`로 보존.
- Target identity 불일치: 자동 복구하지 않고 Target 재확정 요구.

## 8. 런타임 구조 정리

`HandGrabPosePlayer`의 현재 책임도 구현 단계에서 나눠야 한다.

- `HandGrabPosePlayer`: grab/release 이벤트와 side별 record 재생 orchestration
- `PlaybackHandProvider`: 명시적으로 연결된 side별 Playback Hand 제공; 전역 검색 제거
- `HandPoseApplicator`: Bone pose 적용만 수행
- `HandRootAligner`: record/attach 기준 정렬만 수행
- `PreviewVisibilityController`(선택): Ghost 표시를 런타임에 정말 유지할 제품 결정이 있을 때만 별도 component로 제공
- diagnostic dump는 Editor 또는 별도 opt-in diagnostic component로 이동

`HandSideAwareGrabInteractable`은 기존 XR 설정을 보존하는 migration contract와 side attach 선택만 담당해야 한다. Record, Ghost, Player 탐색 책임을 갖지 않는다.

## 9. 마이그레이션 전략

### 9.1 재사용 후보

검증된 순수 로직 또는 명확한 데이터 계약은 감싸서 재사용한다.

- `HandSkeletonCatalog`, `HandSideUtility`의 side/skeleton 규칙
- `HandPoseTargetSpace`, `HandPoseBonePathUtility`, `HandPoseJointApplier`
- `XRHandPoseAsset`, `HandGrabPoseRecord`, `HandBonePoseData`
- Sample/package resolver의 경로 정규화와 후보 평가 로직
- `HandAttachWristCorrectionService`의 계산 부분
- `HandGhostTransformPathUtility`, skinned mesh remap/validation의 순수 부분
- 기존 AnimationClip diagnostic/생성 로직 중 AssetDatabase 의존을 adapter 뒤로 옮길 수 있는 부분

### 9.2 리팩터링 후보

- `HandPoseCaptureService`, `HandGrabPoseCaptureService`: capture payload와 저장 분리
- `HandGrabPoseRecordFactory/Matcher`: repository + exact identity policy로 재구성
- Tracking/Playback/Interactor finder: 공통 resolver contract와 scene query port 도입
- `HandGhostPreviewService`: Scene preview와 Prefab/Material 저장 분리
- `HandGrabPosePendingApplyBridge`: 명시적 Binding Builder로 교체
- controller setup/alignment pending bridge: 단일 transition coordinator로 통합
- `HandSideAwareGrabInteractableMigrationService`: plan builder와 executor 분리
- `HandSelectedHandFullPrepService`: 여러 독립 plan의 UI orchestration으로 분해
- `HandGrabPosePlayer`: 적용/정렬/preview visibility/diagnostic 분리

### 9.3 제거 후보

- `HandPoseCaptureWindow` 안의 레거시 wizard draw/action 경로
- Mode 1과 Mode 2 사이 암묵 Playback fallback
- 이름만으로 Record/Target/손을 확정하는 fallback
- 캡처 직후 자동 Pending Binding Apply와 자동 Play Mode 종료
- Ghost readiness가 Binding 존재를 요구하는 규칙
- Runtime Player의 전역 Ghost/Playback Hand 검색
- 중복 status row, HelpBox, Debug.Log 문자열 조립
- 여러 서비스의 개별 playMode callback/pending lifecycle
- 창 footer의 혼합 reset/delete UI
- 구형 snapshot 기반 Ghost/Grab 경로가 Record 기반 흐름과 중복된다면 legacy adapter만 남기고 기본 UI에서는 제거
- 별도 `LeftGripInputActionFinder`가 일반 side-aware finder와 완전히 중복된다면 호환 shim 후 제거

### 9.4 안전한 교체 순서

1. 기존 코드를 그대로 둔 채 domain DTO, identity, diagnostic, plan/result contract와 adapter interface를 추가한다.
2. 순수 validator와 repository query를 구현하고 기존 Asset/Scene에서 read-only 검증한다.
3. 새 Mode 2 UI를 먼저 feature flag/별도 menu로 추가한다. Capture → Preview → Apply를 독립 use case로 연결한다.
4. 기존 Record와 runtime component를 읽는 compatibility adapter를 붙인다.
5. 새 Mode 1 UI와 preparation/capture/animation apply use case를 연결한다.
6. 단일 pending coordinator로 전환한다. 기존 pending key는 읽어서 새 형식으로 1회 migration한 뒤 legacy handler를 비활성화한다.
7. 새 흐름이 동등성 테스트를 통과한 후 기존 창을 read-only legacy entry 또는 새 router redirect로 바꾼다.
8. 한 릴리스 이상 telemetry/사용자 피드백 없이 기존 코드를 물리 삭제하지 않는다. 삭제는 별도 버전/승인 작업으로 한다.

### 9.5 기존 에셋 및 v0.2.0 호환

- `XRHandPoseAsset`, `AnimationClip`, `AnimatorController`, `HandGrabPoseRecord`는 기존 GUID를 유지하며 읽는다.
- 기존 `Assets/VRHandPoseToolOutput` 경로를 기본 discovery 대상으로 유지하되 새 저장 위치를 강제하지 않는다.
- Record에 충분한 target identity가 있으면 exact로 사용한다.
- 이름만 있는 legacy Record는 자동 적용하지 않고 “검토 필요”로 노출한다. 사용자가 현재 Target/side를 확인하면 기존 Asset 자체를 upgrade하거나 새 revision을 만드는 선택을 제공한다.
- v0.2.0 단일 pending 데이터는 target/side/asset 검증 후 새 pending 또는 recoverable diagnostic으로 변환한다. 불명확하면 폐기하지 않고 수동 복구 목록에 둔다.
- 기존 `ControllerHandGripAnimator`, `HandGrabPoseBinding`, `HandGrabPosePlayer`, `HandSideAwareGrabInteractable` 직렬화 필드는 `[FormerlySerializedAs]` 또는 adapter를 통해 유지한다.
- 기존 Animator parameter/Blend Tree 이름은 진단으로 감지하고 새 구조가 읽을 수 있게 한다. 자동 rename은 하지 않는다.
- 기존 Scene에 생성된 Ghost는 marker와 target/side가 명확할 때 Preview로 인식한다. 이름만 일치하면 legacy 표시만 한다.

### 9.6 현재 WIP에서 유지할 항목

- Left/Right 동시 F8 캡처와 추적 중인 손만 성공 처리
- 한 손 누락이 Ghost/완료를 막지 않는 규칙
- exact target identity 우선, legacy name-only 자동 거부
- runtime clone/tracking/ghost를 Playback Hand로 거부하는 검증
- 복수 canonical target 후보를 임의 선택하지 않는 정책
- 기존 Binding 재사용과 반대 손 slot 보존
- 동일 Target/side Record 중복 파일 억제 의도
- locator의 scene path + hierarchy fallback 개념

## 10. 테스트 전략

### 10.1 순수 EditMode 단위 테스트

- 단계 상태 전이와 Mode 1/Mode 2 세션 격리
- Left/Right 상태 변경이 반대 손을 변경하지 않음
- `TargetIdentity`, `SceneObjectIdentity`, `AssetIdentity` equality/resolve
- exact/legacy/ambiguous Record matching
- readiness와 button blocker가 같은 rule 결과를 사용
- plan fingerprint, stale plan 거부, partial result 모델
- diagnostic deduplication과 recoverability
- legacy pending/session schema migration

Unity 전역 API는 port를 fake로 대체하고 static singleton 없이 테스트한다.

### 10.2 Scene 변경 테스트

- 각 builder의 plan은 Scene을 변경하지 않음
- Execute는 계획된 component/object만 변경
- Undo 1회로 원상 복구
- 두 번 실행해도 중복 생성 없음(idempotency)
- 중간 실패 시 rollback/partial receipt 정확성
- Prefab instance, additive scene, disabled object, 여러 XR Origin
- 사용자 기존 Rigidbody/Collider/XR 설정 보존

### 10.3 Play Mode 전환 테스트

- Edit → Play → Edit에서 session identity 보존, runtime handle 폐기
- Scene reload/domain reload 전후 pending 최소 데이터 복원
- Target/Scene fingerprint 변경 시 apply 거부
- pending 중복/만료/취소/실패 재시도
- 캡처가 Play Mode 종료나 Binding apply를 암묵 실행하지 않음

### 10.4 손 구성 테스트

- Left only, Right only, Both, Neither selected
- 양손 중 한 손 capture 실패 시 다른 손 성공 보존
- 반대 손 Playback/Record/Interactor 거부
- 같은 이름의 좌우 root와 sibling이 있어도 identity로 구분
- 한 손 완료가 정상 completion으로 표시

### 10.5 잘못된 손/Target 테스트

- 캡처 뒤 Target 선택 변경
- parent/child에 복수 Grab 후보
- 이름이 같은 다른 Scene/다른 object
- runtime clone 또는 Ghost를 Playback으로 지정
- Record side mismatch와 target locator mismatch
- Scene 미로드/GOID 무효/hierarchy 변경

### 10.6 레거시 Record 테스트

- exact identity Record 자동 발견
- name-only Record는 자동 apply 불가
- 수동 승인 upgrade 후 exact match
- v0.2.0/v0.3.0 직렬화 읽기와 기존 GUID 유지
- 동일 Target/side 저장 정책에 따른 update/revision

### 10.7 Ghost와 Binding 독립성 테스트

- Binding 없이 Ghost 생성 가능
- Ghost 없이 Binding 적용 및 완료 가능
- Ghost 생성/제거가 Binding, Attach, Player를 변경하지 않음
- Binding 적용/제거가 Ghost Scene Object/Prefab/Material을 변경하지 않음
- Ghost 실패가 Binding readiness를 막지 않음
- runtime preview visibility 옵션이 없으면 Player가 Ghost를 검색하지 않음

### 10.8 기존 생성 에셋 호환 테스트

- 기존 Pose → Clip/Controller 재사용
- 기존 Record → 새 Ghost Builder와 Binding Builder 입력
- 기존 Binding/Player Scene 직렬화 유지
- 기존 출력 경로 외 사용자 지정 경로
- 기존 parameter/action 연결 진단

현재 테스트에서 이미 다루는 path normalization, sample import, locator, controller persistence, target resolution, one-hand capture, exact record recovery는 새 contract의 회귀 테스트로 옮긴다. Window 메서드가 아니라 use case와 adapter를 직접 검증하도록 바꾼다.

## 11. 현재 구조에서 가장 위험한 문제 10개

1. 6,668줄 Window가 UI와 모든 mutation 순서를 소유해 작은 수정의 영향 범위를 예측하기 어렵다.
2. Mode 1/Mode 2가 손 선택, Playback, locator, pending, 메시지 상태를 공유해 교차 오염될 수 있다.
3. Capture 성공이 Pending Apply와 Edit Mode Scene 변경으로 이어져 사용자가 승인하지 않은 다음 단계 작업이 실행된다.
4. Ghost와 Binding/Runtime Player가 서로를 탐색하고 readiness에 사용하여 Preview 실패가 런타임 구성에 전파된다.
5. Play Mode clone과 Edit Mode Scene 객체를 GOID/fallback 탐색으로 연결하면서 잘못된 객체 적용 위험이 있다.
6. 여러 pending bridge와 play-mode callback이 실행 순서와 실패 상태를 각각 관리한다.
7. 이름/전역 검색 fallback이 명시적 identity 실패를 가리고 잘못된 손·Target을 선택할 수 있다.
8. static 서비스가 Unity 전역 상태와 Asset/Scene mutation을 직접 수행해 격리 테스트와 rollback이 어렵다.
9. 완료 조건, readiness, 상태 표시가 중복 구현되어 UI 표시와 실제 실행 가능성이 어긋날 수 있다.
10. 초기화, 손별 reset, Ghost 제거, Asset 영구 삭제가 같은 창 하단에 모여 작업 범위와 복구 가능성이 불명확하다.

## 12. 기능 분류

### 유지할 기능

- 기본 손 Open/Grip Pose, Clip, Controller, Grip Input 연결
- Tracking/Playback Hand 준비와 skeleton 검증
- Target별 Left/Right Record 캡처
- F8 양손 batch capture 및 한 손 정상 처리
- Record 기반 Ghost Preview
- 손별 Binding/Attach와 side-aware grab/runtime pose 재생
- exact identity/locator 기반 복원
- Undo 가능한 Scene 구성
- 단계별 검증과 기존 생성 에셋 읽기

### 제거할 기능 또는 기본 UI에서 숨길 기능

- 두 모드를 한 wizard 상태로 공유하는 방식
- 캡처 후 자동 Play Mode 종료/Binding 적용
- Ghost를 Binding/완료의 필수 조건으로 취급
- 이름만으로 자동 확정
- 단계 곳곳의 중복 diagnostics와 manual ObjectField
- 여러 pending bridge의 독립 callback
- 구형 Snapshot Ghost 경로가 Record 경로와 중복될 경우 기본 노출
- 전체 준비 버튼이 서로 다른 Scene 변경을 숨겨 실행하는 방식
- footer에 항상 노출된 초기화/영구 삭제

### 새로 만들 기능

- 시작 화면과 완전히 독립된 두 workflow session
- 손별 participation 상태와 독립 완료
- 구조화된 identity/readiness/diagnostic 모델
- 변경 전 Execution Plan, stale plan 검증, Execution Receipt
- Ghost Scene Preview와 Prefab 저장 분리
- Binding Builder와 Ghost 무관성
- 통합 Pending Transition coordinator
- project-local versioned session store와 migration
- 정확한 버튼 비활성 이유와 단일 메시지 영역
- session/preview/scene apply/assets로 나뉜 cleanup plan

## 13. 권장 파일/폴더 구조

```text
Editor/
  UI/
    HandPoseToolWindow.cs
    WorkflowRouter.cs
    Shared/
      WorkflowHeaderView.cs
      WorkflowFooterView.cs
      HandSideCardView.cs
      DiagnosticPanel.cs
    Mode1/
      Mode1Controller.cs
      Mode1ViewModel.cs
      Steps/
        HandEnvironmentStepView.cs
        OpenPoseCaptureStepView.cs
        GripPoseCaptureStepView.cs
        AnimationApplyStepView.cs
        Mode1ValidationStepView.cs
    Mode2/
      Mode2Controller.cs
      Mode2ViewModel.cs
      Steps/
        TargetSelectionStepView.cs
        GrabPoseCaptureStepView.cs
        GhostPreviewStepView.cs
        GrabApplyStepView.cs
        Mode2ValidationStepView.cs
  Application/
    Common/
      OperationResult.cs
      ExecutionPlan.cs
      Diagnostic.cs
      ReadinessReport.cs
    Mode1/
      PrepareHandsUseCase.cs
      CaptureBasicPoseUseCase.cs
      BuildAnimationApplyPlan.cs
      ValidateMode1UseCase.cs
    Mode2/
      SelectTargetUseCase.cs
      CaptureGrabPoseUseCase.cs
      BuildGhostPreviewPlan.cs
      BuildGrabBindingPlan.cs
      ValidateMode2UseCase.cs
    Cleanup/
      BuildCleanupPlan.cs
      ExecuteCleanupPlan.cs
  Domain/
    Sessions/
      WorkflowSessionEnvelope.cs
      Mode1Session.cs
      Mode2Session.cs
      HandWorkState.cs
    Identity/
      TargetIdentity.cs
      SceneObjectIdentity.cs
      AssetIdentity.cs
    Validation/
      Mode1Rules.cs
      Mode2Rules.cs
    Plans/
      ChangeItem.cs
      PlanFingerprint.cs
  Services/
    Capture/
    Resolution/
    Records/
    Ghost/
    Binding/
    Animation/
    Cleanup/
    Transitions/
  Infrastructure/
    UnitySceneAdapter.cs
    UnityAssetRepository.cs
    UnityUndoTransaction.cs
    ProjectSessionStore.cs
    Legacy/
      LegacyRecordAdapter.cs
      LegacyPendingMigration.cs

Runtime/
  Data/
  Pose/
  Grab/
    HandGrabPosePlayer.cs
    PlaybackHandProvider.cs
    HandRootAligner.cs
  Preview/                 # 런타임 preview가 제품 결정상 필요할 때만

Tests/
  Editor/
    Domain/
    Application/
    Infrastructure/
    Compatibility/
  PlayMode/
```

기존 파일은 전환 기간 동안 현재 위치에 유지하고 adapter를 통해 새 use case 뒤에 연결한다. 물리 이동/삭제는 호환 단계가 끝난 별도 작업으로 한다.

## 14. 구현 단계와 완료 기준

### 단계 0. 결정 확정과 기준선

- 완료 기준: 아래 “구현 전 결정 사항” 승인, 기존 기능/Asset fixture와 Scene fixture 고정, 현재 회귀 테스트 목록 확정

### 단계 1. Domain contract와 테스트 기반

- 완료 기준: session/identity/diagnostic/readiness/plan/result가 Unity UI 없이 테스트되고 Mode 간 및 손 간 격리 테스트 통과

### 단계 2. Infrastructure adapter와 read-only 검증

- 완료 기준: 기존 Scene/Asset을 변경하지 않고 새 resolver/repository가 동일 대상을 찾으며 모호한 대상을 자동 선택하지 않음

### 단계 3. Mode 2 Capture 분리

- 완료 기준: Target 확정과 F8 capture가 Record 저장까지만 수행, 한 손/양손/잘못된 Target 테스트 통과, Play Mode 자동 종료/Apply 없음

### 단계 4. Ghost Preview 독립화

- 완료 기준: Binding 없이 생성 가능, Preview 작업 전후 Binding/Runtime component diff가 0, Scene Preview와 Prefab 저장 분리

### 단계 5. Grab Apply 독립화

- 완료 기준: plan에 모든 Scene 변경 표시, 손별 Undo/idempotency/rollback 통과, Ghost diff가 0

### 단계 6. Mode 1 재구성

- 완료 기준: 준비/Open/Grip/Apply/검증이 각각 독립 command이고 다음 단계 산출물을 몰래 생성하지 않음

### 단계 7. 통합 session/transition

- 완료 기준: 창/domain reload/Play Mode 왕복 복원, Scene mismatch 안전 실패, legacy pending 1회 migration, callback 단일화

### 단계 8. 새 UI 기본화와 호환 검증

- 완료 기준: 520 px 및 넓은 창 QA, 비활성 이유/단일 메시지 정책 준수, 기존 v0.2.0/v0.3.0 fixture end-to-end 통과

### 단계 9. 레거시 축소

- 완료 기준: 새 router가 기본 entry, 기존 창은 compatibility 경로로만 접근, 제거 후보별 사용 근거와 다음 major version 삭제 계획 승인

## 15. 예상 호환성 위험

- 기존 Record의 Target identity가 이름뿐이어서 자동 연결이 중단될 수 있음
- 기존 Scene의 Playback Hand/Interactor에 명시적 side marker가 없어 수동 확인이 늘 수 있음
- 기존 `HandGrabPosePlayer`가 전역 Ghost 탐색과 정렬에 의존한 Scene은 동작 차이가 생길 수 있음
- 기존 Ghost Prefab/marker naming convention만으로 연결된 프로젝트는 migration 필요
- `HandSideAwareGrabInteractable` migration 시 Unity/XRI 버전별 serialized property 차이
- 기존 AnimatorController의 parameter/state 이름 사용자 수정본을 exact validation이 거부할 수 있음
- v0.2.0 pending key가 불완전하거나 다른 Scene을 가리키면 자동 복원이 중단됨
- Asset 갱신 정책을 revision 방식으로 바꾸면 외부 참조 GUID 기대와 충돌할 수 있음
- package sample/import 경로가 사용자 프로젝트 구조에 따라 다름
- 기존 프로젝트가 Play Mode 변경의 자동 Edit Mode 반영에 의존했다면 명시적 Apply 단계가 행동 변화로 느껴질 수 있음

## 16. 구현 전 사용자에게 확인받아야 할 결정 사항

1. **지원 기준 Unity/XRI 버전**: 현재 package의 Unity 6000.0/XRI 3.4.1만 보장할지 범위를 넓힐지.
2. **UI 기술**: IMGUI를 유지할지 UI Toolkit으로 새 창을 만들지.
3. **한 손 선택 방식**: 시작부터 Left/Right를 명시 선택할지, Mode 2에서 Play Mode 추적 상태로 자동 참여시킬지.
4. **Record 저장 정책**: 동일 Target/side를 같은 Asset로 갱신할지 revision을 만들지, 사용자 선택을 허용할지.
5. **Target identity upgrade**: legacy Record Asset을 제자리 수정할지 새 Asset을 만들지.
6. **Ghost 제품 범위**: Scene-only Preview를 기본으로 하고 Prefab 저장을 고급 기능으로 둘지, Ghost를 런타임에도 표시할지.
7. **Runtime Ghost visibility**: grab/release 때 Ghost 숨김/복구를 핵심 기능으로 유지할지 Preview 전용으로 제거할지.
8. **Grab migration 정책**: 기존 `XRGrabInteractable`을 자동 교체할지, 별도 side-aware companion component 방식으로 바꿀지.
9. **기본 손 준비 범위**: Sample Import/Tracking/Playback/Input을 하나의 승인된 plan으로 제공할지 단계별 plan으로 더 세분화할지.
10. **세션 저장 위치**: project-local Library 데이터, ProjectSettings asset, 사용자 선택 가능한 Session Asset 중 무엇을 사용할지.
11. **기존 출력 경로**: `Assets/VRHandPoseToolOutput`을 계속 기본값으로 유지할지 프로젝트별 설정을 도입할지.
12. **레거시 지원 기간**: v0.2.0/v0.3.0 adapter와 기존 창을 몇 릴리스 동안 유지할지.
13. **삭제 정책**: 툴이 Asset 영구 삭제를 계속 제공할지, Project 창에서 사용자가 직접 삭제하도록 축소할지.
14. **수동 정렬/Attach 보정**: 핵심 Step 4에 포함할지 진단 기반 고급 작업으로 둘지.
15. **완료의 의미**: Edit Mode 정적 검증만으로 완료할지, Play Mode 수동 확인 체크를 필수로 할지.

이 결정들이 확정되기 전에는 새 UI나 runtime 동작을 구현하지 않는다. 특히 Ghost의 런타임 역할, Record 갱신 정책, Grab migration 방식은 데이터 호환성과 사용자 Scene 변경 범위를 크게 바꾸므로 먼저 확정해야 한다.
