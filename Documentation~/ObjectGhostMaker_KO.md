# 일반 오브젝트 고스트 만들기

`Tools > VR Hand Tools > Object Ghost Maker`를 엽니다.

1. Hierarchy에서 흡착패드처럼 고스트로 표시할 Scene Object를 선택합니다.
2. `현재 선택 사용`을 누릅니다.
3. 색상과 투명도를 조절합니다.
4. `고스트 생성 / 갱신`을 누릅니다.

생성되는 고스트에는 Renderer, MeshFilter, LODGroup처럼 보이는 데 필요한 구성만 남습니다.
Rigidbody, Collider, XR Grab Interactable, Animator, 사용자 스크립트는 제거됩니다.
원본 오브젝트는 수정되지 않으며, 기존 손 고스트 제작 기능과 Material Asset도 별도로 유지됩니다.

이 기능은 시각적 고스트만 생성합니다. 잡기, 놓기, Socket, 자동 흡착, 회수 기능은 포함하지 않습니다.
