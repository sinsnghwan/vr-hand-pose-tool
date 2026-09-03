# VR Hand Tools

XR Hands Tracking Hand로 Open/Grip Pose를 캡처하고, Controller Hand용 AnimationClip·AnimatorController·Grip Driver와 입력 연결을 자동 구성하는 Unity Editor Tool입니다.

Package ID: `com.vrhandtools.hand-pose-tool`

## 지원 Unity 버전

- Unity 6000.0 이상

## 필수 패키지

- Input System
- XR Interaction Toolkit
- XR Hands
- XR Core Utils

버전은 `package.json` 의존성을 따릅니다.

## 설치

### Git URL 설치 (권장)

1. `Window > Package Manager`
2. 좌측 상단 `+`
3. `Install package from git URL...`
4. 아래 URL 입력 후 `Install`

`https://<git-host>/<organization>/<repository>.git`

0.4.0 이전의 개인 식별자가 포함된 Package ID에서 업데이트하는 경우에는 Package
Manager에서 이전 항목을 제거한 뒤 위 Git URL을 다시 추가하세요.

## 독립 Ghost 출력

패키지를 불러오면 `Assets/VRHandToolsGenerated`에 표시 컴포넌트,
런타임 부착 컴포넌트, Fresnel Shader가 자동 생성됩니다. 생성된 Ghost Prefab과
Material은 이 프로젝트 로컬 파일만 참조하므로 별도의 변환 버튼이 필요하지 않습니다.
Ghost를 만든 뒤 VR Hand Tools 패키지를 제거해도 Ghost 표시·색상과 런타임 Target
부착 기능은 유지됩니다. 고정 경로의 관리 파일만 갱신하므로 중복 파일은 만들지 않습니다.

저장소에 새 버전이 올라온 뒤에는 Package Manager에서 이 패키지를 선택하고 `Update`를 누르면 최신 커밋으로 갱신할 수 있습니다.

### TGZ 설치

자세한 내용은 [Documentation~/Installation.md](Documentation~/Installation.md)를 참고하세요.

요약:

1. `Window > Package Manager`
2. 좌측 상단 `+`
3. `Add package from tarball...`
4. `com.vrhandtools.hand-pose-tool-<version>.tgz` 선택

## 첫 실행

1. `Tools > VR Hand Tools > Hand Pose Capture`
2. Hand Side 선택
3. ① 선택 손 전체 준비 자동 구성

상세 절차는 [Documentation~/QuickStart.md](Documentation~/QuickStart.md)를 참고하세요.

## HandVisualizer Sample

이 패키지는 XR Hands 공식 HandVisualizer FBX/Prefab/Material을 **재배포하지 않습니다**.

① 단계에서 필요할 때 Unity 공식 Sample API로 HandVisualizer Sample을 Import합니다.

## Play Mode와 Edit Mode

Unity는 Play Mode Scene 변경을 종료 시 복원합니다.

Controller 설정(Animator, Grip Driver, IAM)과 Visual Offset은 툴의 **Edit Mode 재적용 / pending 영속화** 절차로 Scene에 반영합니다. 적용 후 `Ctrl+S`로 Scene을 저장하세요.

## 생성 결과 위치

도구가 생성하는 Pose / AnimationClip / AnimatorController / Grab Pose / Ghost / Input Action은 프로젝트의 다음 폴더에 저장됩니다.

`Assets/VRHandPoseToolOutput/`

## Left / Right

- 1차 기본 손 애니메이션(Open/Grip)은 손뼈와 입력이 다르므로 Left/Right를 각각 준비합니다.
- 2차 물체 전용 Grab Pose와 Ghost는 추적 중인 손을 자동 감지합니다.
  - 양손이 보이면 한 번에 Left/Right를 모두 처리합니다.
  - 한 손만 보이면 해당 손만 처리합니다.
  - 내부 Record·Attach·Binding은 런타임 정확성을 위해 손별로 분리 저장됩니다.
- 다른 프로젝트에서 가져온 손을 사용하려면 `촬영 손 종류`를 `Scene 손 직접 지정`으로 바꿉니다.
  - 현재 Scene에 배치된 Skinned Hand Rig의 최상위 Root를 왼손 또는 오른손 슬롯에 지정합니다.
  - 기존 촬영 방식과 동일하게 Play Mode에서 손 모양과 위치를 조정한 뒤 해당 손의 `촬영`을 누릅니다.
  - Play Mode를 종료하면 Record를 기준으로 Attach·Binding·Ghost가 Scene에 자동 적용되어 남습니다.
  - 이 방식은 XR Hand Tracking이나 패키지가 생성한 Playback Hand를 요구하지 않습니다.
  - Play Mode에서 생성되거나 활성화되는 물체는 `런타임 물체 탐색 부모`에 영구 Scene 부모를 지정합니다.
  - Play 종료 후 Scene에는 연결 설정과 손 Ghost Prefab만 남습니다. 다음 Play에서 실제 물체가 나타나면 `실제 물체 → Hand Ghost` 계층으로 자동 연결됩니다.
  - 실제 물체가 비활성화·삭제·재생성되면 손 Ghost도 같은 생명주기를 따릅니다. 물체의 시각 복제본은 만들지 않습니다.

## 현재 미지원

- Trigger / 검지 독립 애니메이션 분리

알려진 제한은 [Documentation~/KnownLimitations.md](Documentation~/KnownLimitations.md)를 참고하세요.

## 라이선스

`UNLICENSED` (개인용 배포본)
