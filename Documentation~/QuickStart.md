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

1. `2차 · 물체 전용 잡기 자세 만들기`를 선택합니다.
2. Target Grab Object를 지정하고 Play Mode를 실행합니다.
3. 물체를 잡을 자세로 손을 놓은 뒤 `현재 보이는 손 Pose 저장`을 누릅니다.
   - 양손이 추적되면 Left/Right를 같은 프레임에 함께 저장합니다.
   - 한 손만 추적되면 해당 손만 저장합니다.
4. Play Mode를 종료하면 캡처된 모든 손의 Attach와 Binding이 함께 적용됩니다.
5. `캡처된 손 Ghost 한 번에 생성`을 누릅니다.
6. 개별 손만 다시 작업해야 할 때만 각 단계의 `고급: 손별` 메뉴를 사용합니다.
