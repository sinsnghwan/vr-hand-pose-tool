# Changelog

## [0.4.0] - 2026-09-03

- 생성 Ghost가 프로젝트 로컬 런타임 컴포넌트와 Shader를 자동 사용하도록 변경했습니다.
- 패키지 제거 후에도 Ghost 표시, 색상, 런타임 Target 부착이 유지됩니다.
- 패키지 ID와 Assembly 이름에서 개인 식별자를 제거했습니다.

## 0.3.10 - 2026-09-01

- Play 종료와 함께 손 원본 또는 Target Scene이 언로드된 경우 저장된 Scene Asset을 Additive로 자동 로드한 뒤 Pending 연결을 다시 적용합니다.
- 자동 로드 전 활성 Scene을 보존하며, 특정 Scene 이름이나 Hierarchy 이름 없이 Locator의 Scene 경로/GUID만 사용합니다.
- Play Mode와 Prefab Stage에서는 Scene 자동 로드를 차단하고, 실제 Scene Asset으로 확인된 경로만 엽니다.
- 실패 Pending 재적용이 성공하면 촬영 창에 완료 결과를 표시합니다.

## 0.3.9 - 2026-09-01

- Scene 손, Grab Target, 런타임 탐색 부모가 서로 다른 Additive Scene에 있어도 저장된 Scene Locator를 기준으로 복원합니다.
- 활성 Scene 이름이나 특정 Hierarchy 이름에 의존하지 않고, 로드된 Scene 경로/GUID와 정확한 sibling/name 경로로 대상을 검증합니다.
- Playback Hand 자동 탐색을 현재 로드된 모든 Scene의 유일 후보 기준으로 확장했습니다.
- Play 종료 후 자동 적용에 실패한 Pending을 촬영 창에서 다시 적용할 수 있는 버튼을 추가했습니다.
- 패키지 코드에서 프로젝트 전용 Scene·오브젝트 이름이 하드코딩되지 않았는지 회귀 검색을 추가 확인했습니다.

## 0.3.8 - 2026-09-01

- 촬영 직후 미리보기 검증이 현재 Play Mode의 Scene 손을 영구 Playback Root 규칙으로 잘못 거부하던 문제를 수정했습니다.
- 현재 Play 세션의 Scene Rig와 Runtime Clone은 즉시 Ghost 원본으로 허용하고, Ghost 자체를 원본으로 사용하는 경우는 계속 차단합니다.

## 0.3.7 - 2026-09-01

- Scene 손 촬영 버튼을 누른 즉시 현재 Play Mode의 실제 Grab 물체 아래에 확인용 손 Ghost를 표시합니다.
- 재촬영 시 즉시 미리보기를 중복 생성하지 않고 같은 손 Ghost를 갱신합니다.
- 이전 버전에서 Scene에 남긴 Object Ghost는 새 촬영 즉시 숨기고, 영구 연결 성공 후 제거합니다.
- 즉시 미리보기 실패와 Play 종료 후 영구 연결 실패 원인을 촬영 창에 직접 표시합니다.
- Package Manager의 불필요한 author 메타데이터를 제거했습니다.

## 0.3.6 - 2026-09-01

- 런타임 생성 물체의 시각 복제본을 Scene에 남기지 않고, 실제 `XRGrabInteractable`에 손 Ghost만 자식으로 연결합니다.
- 실제 물체의 활성화·비활성화·삭제·재생성에 손 Ghost가 함께 반응합니다.
- 런타임 연결 컴포넌트에서 손 Ghost 표시 여부와 색상을 설정할 수 있습니다.
- 이전 캡처가 Scene에 남긴 동일 Target의 Object Ghost를 새 연결 적용 시 자동 정리합니다.
- 특정 프로젝트의 오브젝트 명칭을 제거하고 UI를 범용적인 런타임 물체 용어로 정리했습니다.

## 0.3.5 - 2026-09-01

- 생성되는 손 Ghost와 Object Ghost에 `Ghost Display Settings`를 자동 추가합니다.
- Inspector의 `고스트 표시` 체크로 GameObject를 지우지 않고 Renderer만 계속 표시하거나 숨길 수 있습니다.
- `고스트 색상`에서 각 Ghost의 Fresnel 색상을 개별 선택할 수 있습니다.

## 0.3.4 - 2026-09-01

- Play Mode에서도 촬영 손 종류, Ghost 저장 부모, 왼손/오른손 Scene Root를 변경할 수 있도록 촬영 창의 잠금을 제거했습니다.
- Play 중 지정한 영속 Scene 손과 Ghost Anchor도 Hierarchy Locator로 저장하여 Play 종료 후 Ghost 복원에 사용할 수 있습니다.

## 0.3.3 - 2026-09-01

- Play Mode에서만 생성되는 Grab Object를 시각 전용 Object Ghost Prefab으로 보존
- `Ghost 저장 부모`로 지정한 영속 Scene Anchor 아래에 물체 Ghost와 손 Ghost를 함께 복원
- Anchor 하위의 유일한/현재 잡힌 `XRGrabInteractable`을 Play Mode에서 실제 물체로 자동 감지
- 런타임 물체의 위치·회전·world scale을 Anchor 기준으로 저장해 Play 종료 후 재현

## 0.3.2 - 2026-09-01

- `Scene 손 직접 지정`을 기존 촬영 흐름과 동일한 Play Mode 촬영 방식으로 변경
- Play 진입 전 Scene 손 Locator를 보존하고 Play 종료 후 동일 손 모델로 Ghost 자동 생성
- Scene 손 모드에서 불필요한 XR Tracking Visual 자동 생성을 건너뛰도록 수정
- Unity가 거부하던 전역 Escape Shortcut 선언을 제거하고 창 포커스 입력으로 취소 기능 유지

## 0.3.1 - 2026-09-01

- 물체별 잡기 자세에 `Scene 손 직접 지정` 촬영 방식을 추가
- 다른 프로젝트에서 가져온 임의의 Skinned Hand Rig를 손별로 지정 가능
- 지정한 Scene 손의 현재 포즈를 Record로 저장하고 Attach·Binding·Ghost 생성 가능
- XR Tracking Hand와 패키지 생성 Playback Hand 없이도 Scene 손 Ghost 제작 가능

## 0.3.0 - 2026-08-07

- 2차 물체 전용 Grab Pose에서 Left/Right 선택 반복을 제거
- 추적 중인 양손은 한 번의 버튼으로 동일 프레임에 함께 캡처
- 한 손만 추적 중이면 해당 손만 자동 캡처
- 캡처된 Left/Right Record 기반 Ghost를 한 번에 생성·제거
- Pending Apply를 단일 항목에서 다중 항목으로 확장하여 양손 Binding 동시 적용
- 동일 Target·HandSide 재캡처 시 기존 Record Asset을 갱신하여 ` 1`, ` 2` 중복 파일 방지
- 0.2.0의 단일 Pending Apply 데이터를 자동 이관하고 오래된 동일 손 Pending을 새 경로로 교체

## 0.2.0 - 2026-08-04

- Embedded UPM 패키지 위치: `Packages/com.vrhandtools.hand-pose-tool`
- displayName을 `VR Hand Tools`로 정리 (Package ID 유지)
- Grip Driver / Visual Offset Edit Mode 영속화 보존
- XR Hands 공식 HandVisualizer 메시/프리팹 재배포 제외
- 사용자 생성 AnimationClip/AnimatorController Sample Output 제외
- Installation / QuickStart / KnownLimitations 문서 추가

## 0.1.0

- 초기 Editor/Runtime 도구 구성
