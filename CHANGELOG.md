# Changelog

## 0.3.1 - 2026-09-01

- 물체별 잡기 자세에 `Scene 손 직접 지정` 촬영 방식을 추가
- 다른 프로젝트에서 가져온 임의의 Skinned Hand Rig를 Edit Mode에서 손별로 지정 가능
- 지정한 Scene 손의 현재 포즈를 Record로 저장하고 Attach·Binding·Ghost를 한 번에 생성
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

- Embedded UPM 패키지 위치: `Packages/com.senghwan.vr-hand-pose-tool`
- displayName을 `VR Hand Tools`로 정리 (Package ID 유지)
- Grip Driver / Visual Offset Edit Mode 영속화 보존
- XR Hands 공식 HandVisualizer 메시/프리팹 재배포 제외
- 사용자 생성 AnimationClip/AnimatorController Sample Output 제외
- Installation / QuickStart / KnownLimitations 문서 추가

## 0.1.0

- 초기 Editor/Runtime 도구 구성
