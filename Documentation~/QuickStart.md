# Quick Start

1. XR Origin이 있는 Scene을 엽니다.
2. `Tools > VR Hand Tools > Hand Pose Capture`를 실행합니다.
3. Hand Side(Left/Right)를 선택합니다.
4. ① **선택 손 전체 준비 자동 구성**을 실행합니다.
   - XR Hands / HandVisualizer Sample이 필요하면 공식 Sample API로 Import됩니다.
5. Play Mode에서 Open / Grip Pose를 캡처합니다.
6. AnimationClip과 AnimatorController(Blend Tree)를 생성합니다.
7. ④ **Controller 연결**에서 Grip Driver / InputActionManager를 설정합니다.
8. Edit Mode에서 **현재 Edit Mode Scene에 Controller 설정 재적용**이 필요하면 실행합니다.
9. `Ctrl+S`로 Scene을 저장합니다.
10. Play Mode에서 Grip 입력으로 손 Open/Grab이 동작하는지 확인합니다.

1차 Open/Grip 애니메이션 준비는 Left와 Right를 각각 반복합니다.

## 2차 물체 전용 Grab Pose

### XR 추적 손 사용

1. `2차 · 물체 전용 잡기 자세 만들기`를 선택합니다.
2. `촬영 손 종류`에서 `XR 추적 손`을 선택합니다.
3. Target Grab Object를 지정하고 Play Mode를 실행합니다.
4. 물체를 잡을 자세로 손을 놓은 뒤 해당 손의 `촬영`을 누릅니다.
   - 양손이 추적되면 Left/Right를 같은 프레임에 함께 저장합니다.
   - 한 손만 추적되면 해당 손만 저장합니다.
5. Play Mode를 종료하면 캡처된 손의 Attach·Binding·Ghost가 적용됩니다.

### 다른 프로젝트에서 가져온 Scene 손 사용

1. 사용할 손 Prefab과 Mesh·Material·Rig 의존 파일을 현재 프로젝트로 가져옵니다.
2. 손을 현재 Scene에 배치합니다.
3. `촬영 손 종류`에서 `Scene 손 직접 지정`을 선택합니다.
4. `왼손 Scene Root` 또는 `오른손 Scene Root`에 손 모델의 최상위 Root를 지정합니다.
5. Play Mode를 실행하고 기존 방식대로 손 모양과 위치를 조정해 물체를 잡는 자세를 만듭니다.
6. 해당 손의 `촬영`을 눌러 현재 포즈를 Record로 저장합니다.
7. Play Mode를 종료하면 Attach, Binding과 같은 손 모델의 Ghost가 Scene에 자동 적용됩니다.

손 Root 아래에는 `SkinnedMeshRenderer`가 있어야 하며, Renderer가 사용하는 모든 bone은 지정한 Root 아래에 있어야 합니다.

### 런타임에 생성되는 물체에 손 Ghost 연결하기

1. `촬영 손 종류`를 `Scene 손 직접 지정`으로 선택합니다.
2. `런타임 물체 탐색 부모`에 Play 종료 후에도 Scene에 남고 실제 물체가 생성되는 상위 오브젝트를 지정합니다.
3. Play Mode를 시작합니다. 지정한 부모 아래의 `XRGrabInteractable` 후보가 하나면 자동으로 감지됩니다.
4. 자동 감지되지 않으면 Hierarchy에서 Play 중 실제 Grab 물체를 선택하고 `Play 중 현재 선택한 실제 물체 사용`을 누릅니다.
5. Scene 손으로 잡는 자세를 만든 뒤 해당 손을 촬영하고 Play Mode를 종료합니다.
6. 탐색 부모에 `Runtime Hand Ghost Attachment`가 추가되고 손 Ghost Prefab이 생성됩니다.
7. 다시 Play Mode를 시작하면 실제 Grab 물체 아래에 `VRHandPoseTool_Ghosts/손_Ghost`가 연결됩니다.

실제 물체의 복제본은 Scene에 남기지 않습니다. 손 Ghost는 실제 물체의 자식이므로 물체가 이동하면 함께 이동하고, 물체가 비활성화되거나 삭제되면 같이 보이지 않습니다. 물체가 다시 생성되면 연결 컴포넌트가 새 인스턴스를 찾아 손 Ghost를 다시 붙입니다. 연결 컴포넌트의 `고스트 표시`와 `고스트 색상`에서 표시 여부와 색상을 바꿀 수 있습니다.
