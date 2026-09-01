using System.Linq;
using UnityEditor;
using UnityEditor.ShortcutManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

namespace VRHandPoseTool.Editor
{
    /// <summary>Hand pose workflow의 입력과 결과만 표시하는 단일 화면입니다.</summary>
    public sealed class HandPoseCaptureWindow : EditorWindow
    {
        const string MenuPath = "Tools/VR Hand Tools/Hand Pose Capture";
        static HandPoseCaptureWindow s_Active;

        [SerializeField] HandPoseWorkflowMode m_Mode;
        [SerializeField] Transform m_LeftTracking;
        [SerializeField] Transform m_RightTracking;
        [SerializeField] Transform m_LeftPlayback;
        [SerializeField] Transform m_RightPlayback;
        [SerializeField] Transform m_LeftSceneHand;
        [SerializeField] Transform m_RightSceneHand;
        [SerializeField] string m_LeftSceneHandLocatorJson;
        [SerializeField] string m_RightSceneHandLocatorJson;
        [SerializeField] GameObject m_Target;
        [SerializeField] GameObject m_RuntimeObjectGhostAnchor;
        [SerializeField] string m_LeftRuntimeObjectGhostAnchorLocatorJson;
        [SerializeField] string m_RightRuntimeObjectGhostAnchorLocatorJson;
        [SerializeField] HandObjectGrabCaptureSource m_ObjectGrabCaptureSource;
        [SerializeField] InputActionReference m_LeftGripAction;
        [SerializeField] InputActionReference m_RightGripAction;
        [SerializeField] bool m_Advanced;
        [SerializeField] bool m_Details;
        [SerializeField] HandCaptureSelection m_LastSelection;
        [SerializeField] bool m_HasLastSelection;
        [SerializeField] HandCaptureVisualChoice m_LeftVisualChoice;
        [SerializeField] HandCaptureVisualChoice m_RightVisualChoice;
        [SerializeField] Transform m_LeftCustomVisual;
        [SerializeField] Transform m_RightCustomVisual;

        HandPoseWorkflow m_Workflow;
        HandCaptureShortcutScheduler m_Scheduler;
        HandCaptureDelay m_LeftDelay;
        HandCaptureDelay m_RightDelay;
        HandCaptureDelay m_BothDelay;
        Vector2 m_Scroll;
        double m_NextAutoResolve;
        HandCaptureVisualSession m_VisualSession;
        string m_AutoConnectionStatus;
        string m_ReadOnlyEnvironmentStatus;
        string m_ApprovedSetupStatus;
        string m_PlaybackSetupStatus;
        string m_SceneHandSourceStatus;
        string m_RuntimeObjectGhostStatus;

        [MenuItem(MenuPath)]
        public static void ShowWindow()
        {
            var window = GetWindow<HandPoseCaptureWindow>("Hand Pose Capture");
            window.minSize = new Vector2(460, 430);
            window.Show();
        }

        public static void ShowWindowAndResumeFullPrep(HandSide handSide)
        {
            ShowWindow();
            var window = GetWindow<HandPoseCaptureWindow>();
            window.m_Mode = HandPoseWorkflowMode.BasicOpenGrip;
            if (EditorApplication.isPlaying)
                window.TryAutoResolve(handSide);
            else if (HandAutomaticBootstrapService.HasApprovedWork)
                window.ApplyBootstrapResult(HandAutomaticBootstrapService.ResumeApproved());
            window.Repaint();
        }

        [Shortcut("VR Hand Pose Tool/Capture Left", KeyCode.F5)]
        static void CaptureLeft() => RouteShortcut(HandCaptureSelection.Left);

        [Shortcut("VR Hand Pose Tool/Capture Right", KeyCode.F6)]
        static void CaptureRight() => RouteShortcut(HandCaptureSelection.Right);

        [Shortcut("VR Hand Pose Tool/Capture Both", KeyCode.F7)]
        static void CaptureBoth() => RouteShortcut(HandCaptureSelection.Both);

        static void RouteShortcut(HandCaptureSelection selection)
        {
            if (!HandCaptureSelectionPolicy.ShouldHandleShortcut(EditorGUIUtility.editingTextField)) return;
            var window = s_Active ?? Resources.FindObjectsOfTypeAll<HandPoseCaptureWindow>().FirstOrDefault();
            window?.Schedule(selection);
        }

        void OnEnable()
        {
            s_Active = this;
            m_Workflow ??= new HandPoseWorkflow();
            m_Scheduler ??= new HandCaptureShortcutScheduler();
            m_Workflow.SetMode(m_Mode);
            m_LeftDelay = HandCaptureDelayPreferences.Load(HandCaptureSelection.Left);
            m_RightDelay = HandCaptureDelayPreferences.Load(HandCaptureSelection.Right);
            m_BothDelay = HandCaptureDelayPreferences.Load(HandCaptureSelection.Both);
            RefreshPreflight();
            HandAutomaticBootstrapService.Completed += ApplyBootstrapResult;
            HandPlaybackAuthoringSetupService.Completed += ApplyPlaybackSetupResult;
            EditorApplication.update += Tick;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            AssemblyReloadEvents.beforeAssemblyReload += CancelForReload;
        }

        void OnDisable()
        {
            CancelScheduled("창이 닫혀 예약 촬영을 취소했습니다.");
            CleanupVisualSession();
            EditorApplication.update -= Tick;
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            AssemblyReloadEvents.beforeAssemblyReload -= CancelForReload;
            HandAutomaticBootstrapService.Completed -= ApplyBootstrapResult;
            HandPlaybackAuthoringSetupService.Completed -= ApplyPlaybackSetupResult;
            if (s_Active == this) s_Active = null;
        }

        void CancelForReload()
        {
            CancelScheduled("컴파일이 시작되어 예약 촬영을 취소했습니다.");
            CleanupVisualSession();
        }

        void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingEditMode
                && m_Mode == HandPoseWorkflowMode.ObjectGrabPose
                && m_ObjectGrabCaptureSource == HandObjectGrabCaptureSource.SceneHands)
            {
                CacheSceneHandLocatorsForPlay(preserveExistingOnFailure: true);
                CacheRuntimeObjectGhostAnchorLocators(preserveExistingOnFailure: true);
            }
            if (state == PlayModeStateChange.EnteredPlayMode
                && m_Mode == HandPoseWorkflowMode.ObjectGrabPose
                && m_ObjectGrabCaptureSource == HandObjectGrabCaptureSource.SceneHands)
            {
                RestoreSceneHandReferencesFromLocators();
                RestoreRuntimeObjectGhostAnchorReference();
                TryAutoResolveRuntimeGrabTarget();
            }
            if (state == PlayModeStateChange.ExitingPlayMode)
            {
                CancelScheduled("Play Mode가 종료되어 예약 촬영을 취소했습니다.");
                CleanupVisualSession();
            }
            if (state == PlayModeStateChange.EnteredEditMode)
                EditorApplication.delayCall += () =>
                {
                    if (m_ObjectGrabCaptureSource == HandObjectGrabCaptureSource.SceneHands)
                    {
                        RestoreSceneHandReferencesFromLocators();
                        RestoreRuntimeObjectGhostAnchorReference();
                    }
                    if (m_ObjectGrabCaptureSource != HandObjectGrabCaptureSource.SceneHands
                        || m_RuntimeObjectGhostAnchor == null)
                    {
                        m_Workflow?.FinalizeMode2(
                            m_Target,
                            m_LeftPlayback,
                            m_RightPlayback,
                            m_LeftSceneHand,
                            m_RightSceneHand);
                    }
                    RefreshPreflight();
                };
            Repaint();
        }

        void Tick()
        {
            if (EditorApplication.isPlaying
                && m_Mode == HandPoseWorkflowMode.ObjectGrabPose
                && m_ObjectGrabCaptureSource == HandObjectGrabCaptureSource.SceneHands
                && m_RuntimeObjectGhostAnchor != null)
            {
                TryAutoResolveRuntimeGrabTarget();
            }
            if (EditorApplication.isPlaying
                && m_ObjectGrabCaptureSource != HandObjectGrabCaptureSource.SceneHands
                && EditorApplication.timeSinceStartup >= m_NextAutoResolve)
            {
                m_NextAutoResolve = EditorApplication.timeSinceStartup + 1d;
                EnsureVisualSession();
            }
            if (m_Scheduler == null || !m_Scheduler.IsPending) return;
            if (m_Scheduler.TryTakeDue(EditorApplication.timeSinceStartup, out var selection))
            {
                EditorApplication.Beep();
                ExecuteCapture(selection);
            }
            Repaint();
        }

        void Schedule(HandCaptureSelection selection)
        {
            if (!m_Workflow.CanUseSelection(selection, out _))
            {
                ExecuteCapture(selection);
                return;
            }
            var delay = selection == HandCaptureSelection.Left ? m_LeftDelay
                : selection == HandCaptureSelection.Right ? m_RightDelay : m_BothDelay;
            if (m_Scheduler.TrySchedule(selection, delay, EditorApplication.timeSinceStartup, out _)
                && delay == HandCaptureDelay.Immediate
                && m_Scheduler.TryTakeDue(EditorApplication.timeSinceStartup, out var due))
                ExecuteCapture(due);
            Repaint();
        }

        void ExecuteCapture(HandCaptureSelection selection)
        {
            m_LastSelection = selection;
            m_HasLastSelection = true;
            m_Workflow.Capture(selection, m_LeftTracking, m_RightTracking, m_Target,
                m_LeftPlayback, m_RightPlayback, m_LeftGripAction, m_RightGripAction,
                m_ObjectGrabCaptureSource, m_LeftSceneHand, m_RightSceneHand,
                m_RuntimeObjectGhostAnchor,
                m_LeftRuntimeObjectGhostAnchorLocatorJson,
                m_RightRuntimeObjectGhostAnchorLocatorJson);
            Repaint();
        }

        void CancelScheduled(string reason)
        {
            if (m_Scheduler?.Cancel(reason) == true)
            {
                CleanupVisualSession();
                Repaint();
            }
        }

        void OnGUI()
        {
            HandleCancelKey(Event.current);
            m_Scroll = EditorGUILayout.BeginScrollView(m_Scroll);
            try
            {
                EditorGUILayout.Space(10);
                DrawSectionTitle("작업 모드");
                DrawModeButtons();
                EditorGUILayout.Space(12);
                DrawSectionTitle("현재 대상");
                DrawCurrentTarget();
                EditorGUILayout.Space(12);
                DrawSectionTitle("현재 상태");
                DrawStatus();
                EditorGUILayout.Space(12);
                DrawSectionTitle("촬영 설정");
                DrawCaptureRow("F5", "왼손", HandCaptureSelection.Left, ref m_LeftDelay);
                DrawCaptureRow("F6", "오른손", HandCaptureSelection.Right, ref m_RightDelay);
                DrawCaptureRow("F7", "양손", HandCaptureSelection.Both, ref m_BothDelay);
                DrawPendingControls();
                EditorGUILayout.Space(10);
                DrawAdvanced();
                DrawDetails();
                EditorGUILayout.Space(10);
            }
            finally
            {
                EditorGUILayout.EndScrollView();
            }
        }

        void HandleCancelKey(Event currentEvent)
        {
            if (currentEvent == null
                || currentEvent.type != EventType.KeyDown
                || currentEvent.keyCode != KeyCode.Escape
                || !HandCaptureSelectionPolicy.ShouldHandleShortcut(EditorGUIUtility.editingTextField))
                return;

            CancelScheduled("Esc로 예약 촬영을 취소했습니다.");
            currentEvent.Use();
        }

        static void DrawSectionTitle(string title) =>
            EditorGUILayout.LabelField(title, EditorStyles.boldLabel);

        void DrawModeButtons()
        {
            EditorGUILayout.BeginHorizontal();
            try
            {
                if (GUILayout.Toggle(m_Mode == HandPoseWorkflowMode.BasicOpenGrip,
                        "기본 Open / Grip", "Button", GUILayout.MinHeight(34)))
                    ChangeMode(HandPoseWorkflowMode.BasicOpenGrip);
                if (GUILayout.Toggle(m_Mode == HandPoseWorkflowMode.ObjectGrabPose,
                        "물체별 잡기 자세", "Button", GUILayout.MinHeight(34)))
                    ChangeMode(HandPoseWorkflowMode.ObjectGrabPose);
            }
            finally { EditorGUILayout.EndHorizontal(); }

            EditorGUILayout.LabelField(
                m_Mode == HandPoseWorkflowMode.BasicOpenGrip
                    ? "Open과 Grip 포즈를 차례로 촬영합니다."
                    : "선택한 물체에 맞는 손 자세를 촬영하면 나머지는 자동 적용됩니다.",
                EditorStyles.wordWrappedMiniLabel);
        }

        void ChangeMode(HandPoseWorkflowMode mode)
        {
            if (m_Mode == mode) return;
            CancelScheduled("작업 모드가 변경되어 예약 촬영을 취소했습니다.");
            CleanupVisualSession();
            m_Mode = mode;
            m_Workflow.SetMode(mode);
            RefreshPreflight();
        }

        void DrawCurrentTarget()
        {
            if (m_Mode == HandPoseWorkflowMode.BasicOpenGrip)
            {
                DrawHandStatus("왼손", m_LeftTracking);
                DrawHandStatus("오른손", m_RightTracking);
                return;
            }

            EditorGUI.BeginChangeCheck();
            var target = (GameObject)EditorGUILayout.ObjectField(
                "잡을 실제 물체",
                m_Target,
                typeof(GameObject),
                true);
            if (EditorGUI.EndChangeCheck()) SetTarget(target);
            if (GUILayout.Button(
                    EditorApplication.isPlaying
                        ? "Play 중 현재 선택한 실제 물체 사용"
                        : "현재 선택한 물체 사용",
                    GUILayout.Height(26)))
                SetTarget(Selection.activeGameObject);

            EditorGUILayout.LabelField(
                m_Target == null
                    ? m_ObjectGrabCaptureSource == HandObjectGrabCaptureSource.SceneHands
                      && m_RuntimeObjectGhostAnchor != null
                        ? "실제 물체: Play 중 생성/잡힌 물체 자동 감지 대기"
                        : "대상: 선택되지 않음"
                    : $"실제 물체: {m_Target.name}");
            DrawObjectGrabCaptureSource();
            EditorGUILayout.LabelField($"적용 손: {HandPoseCaptureWindowText.SelectionLabel(CurrentSelection)}");
            EditorGUILayout.LabelField("촬영 후 포즈·잡기 위치·고스트가 자동 적용됩니다.", EditorStyles.wordWrappedMiniLabel);
        }

        void DrawObjectGrabCaptureSource()
        {
            EditorGUI.BeginChangeCheck();
            var source = (HandObjectGrabCaptureSource)EditorGUILayout.Popup(
                "촬영 손 종류",
                (int)m_ObjectGrabCaptureSource,
                new[] { "XR 추적 손", "Scene 손 직접 지정" });
            if (EditorGUI.EndChangeCheck())
            {
                CancelScheduled("촬영 손 종류가 변경되어 예약 촬영을 취소했습니다.");
                m_ObjectGrabCaptureSource = source;
                if (source == HandObjectGrabCaptureSource.SceneHands)
                {
                    CacheSceneHandLocatorsForPlay(preserveExistingOnFailure: true);
                    CacheRuntimeObjectGhostAnchorLocators(preserveExistingOnFailure: true);
                    RestoreSceneHandReferencesFromLocators();
                    RestoreRuntimeObjectGhostAnchorReference();
                }
                m_Workflow.Reset(source == HandObjectGrabCaptureSource.SceneHands
                    ? "Scene 손을 지정하고 Play Mode에서 잡기 포즈를 만든 뒤 촬영하세요. Play 중에도 모든 설정을 바꿀 수 있습니다."
                    : "Play Mode에서 XR 추적 손으로 잡기 Pose를 만든 뒤 촬영하세요.");
            }

            if (m_ObjectGrabCaptureSource != HandObjectGrabCaptureSource.SceneHands)
            {
                EditorGUILayout.LabelField(
                    "Play Mode에서 실제 손 추적 결과를 촬영합니다.",
                    EditorStyles.wordWrappedMiniLabel);
                return;
            }

            EditorGUILayout.HelpBox(
                "다른 프로젝트에서 가져온 손을 현재 Scene에 배치하고 최상위 Root를 지정하세요. " +
                "Play Mode에서도 손 종류, 저장 부모, Scene 손 Root를 변경할 수 있습니다. " +
                "기존 방식대로 손 모양과 위치를 조정해 촬영한 뒤 Play Mode를 종료하면 Ghost가 Scene에 남습니다.",
                MessageType.Info);

            EditorGUILayout.Space(6f);
            EditorGUILayout.LabelField("런타임 생성 물체", EditorStyles.miniBoldLabel);
            EditorGUI.BeginChangeCheck();
            var runtimeGhostAnchor = (GameObject)EditorGUILayout.ObjectField(
                "런타임 물체 탐색 부모",
                m_RuntimeObjectGhostAnchor,
                typeof(GameObject),
                true);
            if (EditorGUI.EndChangeCheck())
                SetRuntimeObjectGhostAnchor(runtimeGhostAnchor);

            EditorGUILayout.HelpBox(
                m_RuntimeObjectGhostAnchor == null
                    ? "Play Mode에서 생성되거나 활성화되는 Grab 물체라면, " +
                      "그 물체가 생성되는 영구 Scene 부모를 지정하세요. " +
                      "일반 Scene 물체라면 비워 두세요."
                    : $"{m_RuntimeObjectGhostAnchor.name} 아래에 나타나는 실제 Grab 물체를 찾아 손 Ghost를 자식으로 연결합니다. " +
                      "실제 물체가 숨겨지거나 제거되면 손 Ghost도 함께 숨겨지거나 제거됩니다. " +
                      "Play 중 후보가 하나면 자동 감지하며, 여러 개면 실제 물체를 선택하고 촬영하세요.",
                m_RuntimeObjectGhostAnchor == null ? MessageType.None : MessageType.Info);
            if (!string.IsNullOrWhiteSpace(m_RuntimeObjectGhostStatus))
                EditorGUILayout.LabelField(m_RuntimeObjectGhostStatus, EditorStyles.wordWrappedMiniLabel);

            EditorGUI.BeginChangeCheck();
            var left = (Transform)EditorGUILayout.ObjectField(
                "왼손 Scene Root", m_LeftSceneHand, typeof(Transform), true);
            var right = (Transform)EditorGUILayout.ObjectField(
                "오른손 Scene Root", m_RightSceneHand, typeof(Transform), true);
            if (EditorGUI.EndChangeCheck())
            {
                m_LeftSceneHand = left;
                m_RightSceneHand = right;
                CacheSceneHandLocatorsForPlay();
                m_Workflow.Reset("Scene 손 지정 완료. Play Mode에서 자세를 만든 뒤 촬영하세요.");
            }

            DrawSceneHandReadiness("왼손", HandSide.Left, m_LeftSceneHand);
            DrawSceneHandReadiness("오른손", HandSide.Right, m_RightSceneHand);
            if (!string.IsNullOrWhiteSpace(m_SceneHandSourceStatus))
                EditorGUILayout.HelpBox(
                    m_SceneHandSourceStatus,
                    m_SceneHandSourceStatus.Contains("실패") ? MessageType.Error : MessageType.Info);
        }

        void DrawSceneHandReadiness(string label, HandSide handSide, Transform handRoot)
        {
            if (handRoot == null)
                return;

            var readiness = EditorApplication.isPlaying
                ? HandGrabPoseCaptureService.EvaluateSceneHandReadiness(handSide, handRoot, m_Target)
                : HandGrabPoseCaptureService.EvaluateSceneHandSetupReadiness(
                    handSide,
                    handRoot,
                    m_Target,
                    allowMissingRuntimeTarget: m_RuntimeObjectGhostAnchor != null);
            EditorGUILayout.LabelField(
                readiness.canCapture
                    ? EditorApplication.isPlaying
                        ? $"{label}: 촬영 가능 · {readiness.boneCount}개 bone · {handRoot.name}"
                        : $"{label}: 설정 완료 · Play Mode 시작 가능 · {readiness.boneCount}개 bone · {handRoot.name}"
                    : $"{label}: 확인 필요 · {string.Join(" / ", readiness.blockers)}",
                EditorStyles.wordWrappedMiniLabel);
        }

        void CacheSceneHandLocatorsForPlay(bool preserveExistingOnFailure = false)
        {
            var leftMessage = CacheSceneHandLocator(
                HandSide.Left,
                m_LeftSceneHand,
                ref m_LeftSceneHandLocatorJson,
                preserveExistingOnFailure);
            var rightMessage = CacheSceneHandLocator(
                HandSide.Right,
                m_RightSceneHand,
                ref m_RightSceneHandLocatorJson,
                preserveExistingOnFailure);

            m_SceneHandSourceStatus = string.Join(
                "\n",
                new[] { leftMessage, rightMessage }.Where(message => !string.IsNullOrWhiteSpace(message)));
        }

        static string CacheSceneHandLocator(
            HandSide handSide,
            Transform handRoot,
            ref string locatorJson,
            bool preserveExistingOnFailure)
        {
            if (handRoot == null)
            {
                if (preserveExistingOnFailure
                    && (HandSceneObjectLocator.FromJson(locatorJson) != null
                        || HandSceneObjectLocator.TryGetStored(
                            handSide,
                            SceneObjectLocatorRole.SceneHandRoot,
                            out _)))
                {
                    return $"{HandSideUtility.GetLabel(handSide)} Scene 손은 기존 저장 정보를 사용합니다.";
                }

                locatorJson = string.Empty;
                HandSceneObjectLocator.ClearStored(handSide, SceneObjectLocatorRole.SceneHandRoot);
                return null;
            }

            if (!HandSceneObjectLocator.TryCapture(
                    handRoot,
                    handSide,
                    SceneObjectLocatorRole.SceneHandRoot,
                    out var locator,
                    out var errorMessage))
            {
                if (preserveExistingOnFailure
                    && HandSceneObjectLocator.FromJson(locatorJson) != null
                    && HandSceneObjectLocator.TryGetStored(
                        handSide,
                        SceneObjectLocatorRole.SceneHandRoot,
                        out _))
                {
                    return $"{HandSideUtility.GetLabel(handSide)} Scene 손은 기존 저장 정보를 사용합니다.";
                }

                locatorJson = string.Empty;
                HandSceneObjectLocator.ClearStored(handSide, SceneObjectLocatorRole.SceneHandRoot);
                return $"{HandSideUtility.GetLabel(handSide)} Scene 손 저장 실패: {errorMessage}";
            }

            if (!locator.skeletonValid || !locator.hasSkinnedMeshRenderer)
            {
                if (preserveExistingOnFailure
                    && HandSceneObjectLocator.FromJson(locatorJson) != null
                    && HandSceneObjectLocator.TryGetStored(
                        handSide,
                        SceneObjectLocatorRole.SceneHandRoot,
                        out _))
                {
                    return $"{HandSideUtility.GetLabel(handSide)} Scene 손은 기존 저장 정보를 사용합니다.";
                }

                locatorJson = string.Empty;
                HandSceneObjectLocator.ClearStored(handSide, SceneObjectLocatorRole.SceneHandRoot);
                return $"{HandSideUtility.GetLabel(handSide)} Scene 손 저장 실패: 유효한 Skinned Hand Rig가 아닙니다.";
            }

            HandSceneObjectLocator.Store(handSide, SceneObjectLocatorRole.SceneHandRoot, locator);
            locatorJson = HandSceneObjectLocator.ToJson(locator);
            return $"{HandSideUtility.GetLabel(handSide)} Scene 손 준비 완료: {handRoot.name}";
        }

        void RestoreSceneHandReferencesFromLocators()
        {
            var leftMessage = RestoreSceneHandReference(
                HandSide.Left,
                m_LeftSceneHandLocatorJson,
                ref m_LeftSceneHand);
            var rightMessage = RestoreSceneHandReference(
                HandSide.Right,
                m_RightSceneHandLocatorJson,
                ref m_RightSceneHand);

            m_SceneHandSourceStatus = string.Join(
                "\n",
                new[] { leftMessage, rightMessage }.Where(message => !string.IsNullOrWhiteSpace(message)));
        }

        static string RestoreSceneHandReference(
            HandSide handSide,
            string locatorJson,
            ref Transform handRoot)
        {
            var locator = HandSceneObjectLocator.FromJson(locatorJson);
            if (locator == null
                && !HandSceneObjectLocator.TryGetStored(
                    handSide,
                    SceneObjectLocatorRole.SceneHandRoot,
                    out locator))
            {
                handRoot = null;
                return null;
            }

            var resolved = HandSceneObjectLocator.Resolve(
                locator,
                handSide,
                SceneObjectLocatorRole.SceneHandRoot,
                allowPlaybackFinderFallback: false);
            if (!resolved.success || resolved.transform == null)
            {
                handRoot = null;
                return $"{HandSideUtility.GetLabel(handSide)} Scene 손 복원 실패: {resolved.message}";
            }

            handRoot = resolved.transform;
            return $"{HandSideUtility.GetLabel(handSide)} Scene 손 연결됨: {handRoot.name}";
        }

        void SetTarget(GameObject target)
        {
            if (target != null && EditorApplication.isPlaying)
            {
                var resolved = HandGrabTargetResolver.Resolve(target);
                if (resolved.success)
                    target = resolved.canonicalTarget;
            }

            m_Target = target;
            if (m_ObjectGrabCaptureSource == HandObjectGrabCaptureSource.SceneHands
                && m_RuntimeObjectGhostAnchor != null)
            {
                m_Workflow.Reset(target == null
                    ? "Play Mode에서 생성된 실제 물체를 기다리는 중입니다."
                    : $"실제 Grab 물체 연결: {target.name}. 손 자세를 만든 뒤 촬영하세요.");
                return;
            }
            m_Workflow.PrepareMode2Target(target);
        }

        void SetRuntimeObjectGhostAnchor(GameObject anchor)
        {
            m_RuntimeObjectGhostAnchor = anchor;
            if (anchor != null && m_Target == anchor)
                m_Target = null;

            CacheRuntimeObjectGhostAnchorLocators();
            m_Workflow.Reset(anchor == null
                ? "일반 Scene 물체 촬영 방식으로 설정했습니다."
                : "런타임 물체 탐색 부모를 지정했습니다. Play Mode에서 실제 물체가 생성되면 자동 감지합니다.");
        }

        void CacheRuntimeObjectGhostAnchorLocators(bool preserveExistingOnFailure = false)
        {
            var left = CacheRuntimeObjectGhostAnchorLocator(
                HandSide.Left,
                ref m_LeftRuntimeObjectGhostAnchorLocatorJson,
                preserveExistingOnFailure);
            var right = CacheRuntimeObjectGhostAnchorLocator(
                HandSide.Right,
                ref m_RightRuntimeObjectGhostAnchorLocatorJson,
                preserveExistingOnFailure);
            m_RuntimeObjectGhostStatus = string.Join(
                "\n",
                new[] { left, right }.Where(message => !string.IsNullOrWhiteSpace(message)));
        }

        string CacheRuntimeObjectGhostAnchorLocator(
            HandSide handSide,
            ref string locatorJson,
            bool preserveExistingOnFailure)
        {
            if (m_RuntimeObjectGhostAnchor == null)
            {
                if (preserveExistingOnFailure
                    && (HandSceneObjectLocator.FromJson(locatorJson) != null
                        || HandSceneObjectLocator.TryGetStored(
                            handSide,
                            SceneObjectLocatorRole.RuntimeGhostAnchor,
                            out _)))
                {
                    return $"{HandSideUtility.GetLabel(handSide)} 탐색 부모는 기존 저장 정보를 사용합니다.";
                }

                locatorJson = string.Empty;
                HandSceneObjectLocator.ClearStored(
                    handSide,
                    SceneObjectLocatorRole.RuntimeGhostAnchor);
                return null;
            }

            if (!HandSceneObjectLocator.TryCapture(
                    m_RuntimeObjectGhostAnchor.transform,
                    handSide,
                    SceneObjectLocatorRole.RuntimeGhostAnchor,
                    out var locator,
                    out var errorMessage))
            {
                if (preserveExistingOnFailure
                    && HandSceneObjectLocator.FromJson(locatorJson) != null)
                    return $"{HandSideUtility.GetLabel(handSide)} 탐색 부모는 기존 저장 정보를 사용합니다.";

                locatorJson = string.Empty;
                return $"{HandSideUtility.GetLabel(handSide)} 탐색 부모 저장 실패: {errorMessage}";
            }

            HandSceneObjectLocator.Store(
                handSide,
                SceneObjectLocatorRole.RuntimeGhostAnchor,
                locator);
            locatorJson = HandSceneObjectLocator.ToJson(locator);
            return $"{HandSideUtility.GetLabel(handSide)} 탐색 부모 준비 완료: {m_RuntimeObjectGhostAnchor.name}";
        }

        void RestoreRuntimeObjectGhostAnchorReference()
        {
            var locator = HandSceneObjectLocator.FromJson(m_LeftRuntimeObjectGhostAnchorLocatorJson)
                ?? HandSceneObjectLocator.FromJson(m_RightRuntimeObjectGhostAnchorLocatorJson);
            if (locator == null)
            {
                m_RuntimeObjectGhostAnchor = null;
                return;
            }

            var handSide = (HandSide)locator.handSide;
            var resolved = HandSceneObjectLocator.Resolve(
                locator,
                handSide,
                SceneObjectLocatorRole.RuntimeGhostAnchor,
                allowPlaybackFinderFallback: false);
            if (!resolved.success || resolved.transform == null)
            {
                m_RuntimeObjectGhostAnchor = null;
                m_RuntimeObjectGhostStatus = "런타임 물체 탐색 부모 복원 실패: " + resolved.message;
                return;
            }

            m_RuntimeObjectGhostAnchor = resolved.transform.gameObject;
            m_RuntimeObjectGhostStatus = "런타임 물체 탐색 부모 연결됨: " + m_RuntimeObjectGhostAnchor.name;
        }

        void TryAutoResolveRuntimeGrabTarget()
        {
            if (!EditorApplication.isPlaying || m_RuntimeObjectGhostAnchor == null)
                return;

            if (m_Target != null
                && m_Target != m_RuntimeObjectGhostAnchor
                && m_Target.GetComponent<XRGrabInteractable>() != null)
                return;

            var candidates = m_RuntimeObjectGhostAnchor
                .GetComponentsInChildren<XRGrabInteractable>(true)
                .Where(candidate => candidate != null
                    && candidate.gameObject != m_RuntimeObjectGhostAnchor)
                .ToArray();
            var selected = candidates
                .Where(candidate => candidate.interactorsSelecting.Count > 0)
                .ToArray();
            var resolved = selected.Length == 1
                ? selected[0]
                : candidates.Length == 1
                    ? candidates[0]
                    : null;
            if (resolved == null || resolved.gameObject == m_Target)
                return;

            m_Target = resolved.gameObject;
            m_RuntimeObjectGhostStatus =
                $"Play 중 실제 Grab 물체 자동 감지: {HandGrabTargetResolver.GetHierarchyPath(resolved.transform)}";
            m_Workflow.Reset($"실제 Grab 물체 자동 연결: {resolved.name}. 손 자세를 만든 뒤 촬영하세요.");
        }

        static void DrawHandStatus(string label, Transform hand)
        {
            var state = hand != null
                ? $"감지됨 · {hand.name}"
                : EditorApplication.isPlaying ? "감지 대기" : "현재 사용 불가";
            EditorGUILayout.LabelField($"{label}: {state}");
        }

        void DrawStatus()
        {
            var status = HandPoseCaptureWindowText.BuildStatus(
                m_Mode, m_Workflow.Phase, CurrentSelection,
                m_Scheduler, EditorApplication.timeSinceStartup, m_Target,
                m_ObjectGrabCaptureSource,
                m_ObjectGrabCaptureSource == HandObjectGrabCaptureSource.SceneHands
                && m_RuntimeObjectGhostAnchor != null);
            EditorGUILayout.HelpBox(status.message, status.messageType);

            if (m_Workflow.HasError && !string.IsNullOrWhiteSpace(m_Workflow.Message))
                EditorGUILayout.HelpBox(m_Workflow.Message, MessageType.Error);

            if (!EditorApplication.isPlaying
                && !HandGrabPosePendingApplyBridge.LastApplySucceeded
                && !string.IsNullOrWhiteSpace(HandGrabPosePendingApplyBridge.LastApplyMessage))
            {
                EditorGUILayout.HelpBox(
                    "Play 종료 후 손 Ghost 연결 저장 실패:\n" +
                    HandGrabPosePendingApplyBridge.LastApplyMessage,
                    MessageType.Error);

                if (HandGrabPosePendingApplyBridge.HasRetryablePending
                    && GUILayout.Button("실패한 손 Ghost 연결 다시 적용", GUILayout.Height(26f)))
                {
                    HandGrabPosePendingApplyBridge.TryApplyPendingNow();
                    Repaint();
                }
            }
            else if (!EditorApplication.isPlaying
                     && HandGrabPosePendingApplyBridge.LastApplySucceeded
                     && !string.IsNullOrWhiteSpace(HandGrabPosePendingApplyBridge.LastApplyMessage))
            {
                EditorGUILayout.HelpBox(
                    "Play 종료 후 손 Ghost 연결 저장 완료:\n" +
                    HandGrabPosePendingApplyBridge.LastApplyMessage,
                    MessageType.Info);
            }

            if (m_Mode == HandPoseWorkflowMode.ObjectGrabPose
                && m_ObjectGrabCaptureSource == HandObjectGrabCaptureSource.SceneHands)
            {
                EditorGUILayout.LabelField(
                    "Scene 손은 XR Hands 설정 없이 Play Mode에서 직접 자세를 만든 뒤 촬영합니다. " +
                    "촬영 버튼을 누르면 현재 실제 물체에 손 Ghost가 즉시 표시되고, " +
                    "Play Mode 종료 후 다음 실행용 연결 설정이 저장됩니다.",
                    EditorStyles.wordWrappedMiniLabel);
                return;
            }

            if (GUILayout.Button("촬영 환경 자동 설정", GUILayout.Height(30f)))
                ConfirmAndRunEnvironmentSetup();
            EditorGUILayout.LabelField(
                m_ReadOnlyEnvironmentStatus ?? "기존 촬영 환경을 확인하는 중입니다.",
                EditorStyles.wordWrappedMiniLabel);
            if (!string.IsNullOrWhiteSpace(m_ApprovedSetupStatus))
                EditorGUILayout.HelpBox(m_ApprovedSetupStatus, MessageType.Info);

            EditorGUILayout.Space(6f);
            EditorGUILayout.LabelField("재생 손 / 애니메이션", EditorStyles.miniBoldLabel);
            if (GUILayout.Button("재생 손 / 애니메이션 자동 설정", GUILayout.Height(30f)))
                ConfirmAndRunPlaybackSetup();
            EditorGUILayout.LabelField(
                "Left/Right Playback Hand와 Animator·Grip 입력 환경을 만들고, 촬영된 Open/Grip 결과를 자동 연결합니다.",
                EditorStyles.wordWrappedMiniLabel);
            if (!string.IsNullOrWhiteSpace(m_PlaybackSetupStatus))
                EditorGUILayout.HelpBox(m_PlaybackSetupStatus, MessageType.Info);
        }

        void DrawCaptureRow(string key, string targetLabel, HandCaptureSelection selection, ref HandCaptureDelay delay)
        {
            EditorGUILayout.BeginHorizontal();
            try
            {
                GUILayout.Label(key, HandPoseCaptureWindowText.ShortcutBadgeStyle, GUILayout.Width(38));
                GUILayout.Label(targetLabel, GUILayout.Width(52));
                var index = HandPoseCaptureWindowText.DelayIndex(delay);
                var nextIndex = EditorGUILayout.Popup(index, HandPoseCaptureWindowText.DelayLabels, GUILayout.MinWidth(90));
                var next = HandPoseCaptureWindowText.DelayAt(nextIndex);
                if (next != delay)
                {
                    delay = next;
                    HandCaptureDelayPreferences.Save(selection, delay);
                }
                using (new EditorGUI.DisabledScope(m_Scheduler.IsPending))
                    if (GUILayout.Button("촬영", GUILayout.Width(64))) Schedule(selection);
            }
            finally { EditorGUILayout.EndHorizontal(); }
        }

        void DrawPendingControls()
        {
            if (!m_Scheduler.IsPending) return;
            if (GUILayout.Button("예약 취소 (Esc)", GUILayout.Height(24)))
                CancelScheduled("사용자가 예약 촬영을 취소했습니다.");
        }

        void DrawAdvanced()
        {
            if (m_Mode == HandPoseWorkflowMode.ObjectGrabPose
                && m_ObjectGrabCaptureSource == HandObjectGrabCaptureSource.SceneHands)
                return;

            m_Advanced = EditorGUILayout.Foldout(m_Advanced, "고급 설정", true);
            if (!m_Advanced) return;
            using (new EditorGUI.IndentLevelScope())
            {
                EditorGUI.BeginChangeCheck();
                DrawVisualChoice("왼손 촬영 모델", ref m_LeftVisualChoice);
                DrawVisualChoice("오른손 촬영 모델", ref m_RightVisualChoice);
                m_LeftCustomVisual = (Transform)EditorGUILayout.ObjectField("커스텀 왼손 모델", m_LeftCustomVisual, typeof(Transform), true);
                m_RightCustomVisual = (Transform)EditorGUILayout.ObjectField("커스텀 오른손 모델", m_RightCustomVisual, typeof(Transform), true);
                if (EditorGUI.EndChangeCheck())
                {
                    CleanupVisualSession();
                    EnsureVisualSession();
                }
                EditorGUILayout.LabelField("자동 연결 상태", m_AutoConnectionStatus ?? "확인 중", EditorStyles.wordWrappedLabel);
                if (GUILayout.Button("자동 감지 다시 실행"))
                {
                    CleanupVisualSession();
                    RefreshPreflight();
                    EnsureVisualSession();
                }
            }
        }

        void DrawDetails()
        {
            if (string.IsNullOrWhiteSpace(m_Workflow.Message)) return;
            m_Details = EditorGUILayout.Foldout(m_Details, "세부 결과", true);
            if (!m_Details) return;
            using (new EditorGUI.IndentLevelScope())
                EditorGUILayout.HelpBox(m_Workflow.Message,
                    m_Workflow.HasError ? MessageType.Error : MessageType.None);
        }

        void TryAutoResolve(HandSide side)
        {
            if (!EditorApplication.isPlaying) return;
            var found = HandPoseTrackedHandFinder.FindTrackedHand(side);
            if (!found.success) return;
            if (side == HandSide.Left) m_LeftTracking = found.handRoot;
            else m_RightTracking = found.handRoot;
        }

        HandCaptureSelection? CurrentSelection =>
            m_Workflow.SessionSelection ?? (m_HasLastSelection ? m_LastSelection : null);

        static void DrawVisualChoice(string label, ref HandCaptureVisualChoice choice)
        {
            var labels = new[] { "자동", "Unity 기본 손", "커스텀 손" };
            choice = (HandCaptureVisualChoice)EditorGUILayout.Popup(label, (int)choice, labels);
        }

        void RefreshPreflight()
        {
            var inspection = HandAutomaticBootstrapService.InspectReadOnly();
            m_ReadOnlyEnvironmentStatus = inspection.summary;
            m_AutoConnectionStatus = HandCapturePreflightService.Evaluate().userMessage;
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;

            var leftTracking = HandPoseTrackedHandFinder.FindTrackedHand(HandSide.Left);
            var rightTracking = HandPoseTrackedHandFinder.FindTrackedHand(HandSide.Right);
            if (leftTracking.success) m_LeftTracking = leftTracking.handRoot;
            if (rightTracking.success) m_RightTracking = rightTracking.handRoot;

            var leftPlayback = HandPlaybackHandFinder.FindPlaybackHand(HandSide.Left);
            var rightPlayback = HandPlaybackHandFinder.FindPlaybackHand(HandSide.Right);
            if (leftPlayback.success) m_LeftPlayback = leftPlayback.handRoot;
            if (rightPlayback.success) m_RightPlayback = rightPlayback.handRoot;
        }

        void ConfirmAndRunEnvironmentSetup()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                m_ApprovedSetupStatus = "촬영 환경 설정은 Edit Mode에서 시작하세요.";
                return;
            }

            var inspection = HandAutomaticBootstrapService.InspectReadOnly();
            var detail = inspection.summary + "\n\n필요한 경우 다음 항목만 생성·설정합니다:\n" +
                         "• 패키지와 Hand Tracking Provider\n" +
                         "• XR Origin\n" +
                         "• HandVisualizer Sample\n" +
                         "• Left/Right Tracking Hand Hierarchy\n\n" +
                         "기존 정상 설정과 Hierarchy는 우선 재사용합니다.";
            if (!EditorUtility.DisplayDialog("촬영 환경 자동 설정", detail, "승인하고 설정", "취소")) return;
            ApplyBootstrapResult(HandAutomaticBootstrapService.BeginApproved(HandAutomaticBootstrapService.Plan.Both));
        }

        void ApplyBootstrapResult(HandAutomaticBootstrapService.Result result)
        {
            m_ApprovedSetupStatus = result.message;
            m_AutoConnectionStatus = result.message;
            if (result.leftTracking != null) m_LeftTracking = result.leftTracking;
            if (result.rightTracking != null) m_RightTracking = result.rightTracking;
            if (result.leftPlayback != null) m_LeftPlayback = result.leftPlayback;
            if (result.rightPlayback != null) m_RightPlayback = result.rightPlayback;
            if (result.leftGripAction != null) m_LeftGripAction = result.leftGripAction;
            if (result.rightGripAction != null) m_RightGripAction = result.rightGripAction;
            Repaint();
        }

        void ConfirmAndRunPlaybackSetup()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                m_PlaybackSetupStatus = "재생 손 설정은 Edit Mode에서 시작하세요.";
                return;
            }
            const string detail =
                "다음 항목을 기존 Hierarchy 우선 재사용 방식으로 준비합니다:\n\n" +
                "• Left/Right Controller 및 Visual 부모·자식 구조\n" +
                "• Left/Right Playback Hand\n" +
                "• Animator와 ControllerHandGripAnimator\n" +
                "• Grip Input Action과 InputActionManager\n" +
                "• Open/Grip 촬영 후 AnimationClip·AnimatorController 자동 연결";
            if (!EditorUtility.DisplayDialog("재생 손 / 애니메이션 자동 설정", detail, "승인하고 설정", "취소")) return;
            ApplyPlaybackSetupResult(HandPlaybackAuthoringSetupService.BeginApproved());
        }

        void ApplyPlaybackSetupResult(HandPlaybackAuthoringSetupService.Result result)
        {
            m_PlaybackSetupStatus = result.message;
            if (result.leftPlayback != null) m_LeftPlayback = result.leftPlayback;
            if (result.rightPlayback != null) m_RightPlayback = result.rightPlayback;
            if (result.leftGrip != null) m_LeftGripAction = result.leftGrip;
            if (result.rightGrip != null) m_RightGripAction = result.rightGrip;
            Repaint();
        }

        void EnsureVisualSession()
        {
            if (!EditorApplication.isPlaying
                || m_ObjectGrabCaptureSource == HandObjectGrabCaptureSource.SceneHands
                || m_VisualSession != null)
                return;
            try
            {
                m_VisualSession = new HandCaptureVisualSession();
                var left = m_VisualSession.Prepare(HandSide.Left, m_LeftVisualChoice, m_LeftCustomVisual);
                var right = m_VisualSession.Prepare(HandSide.Right, m_RightVisualChoice, m_RightCustomVisual);
                m_LeftTracking = left.success ? left.captureVisual : null;
                m_RightTracking = right.success ? right.captureVisual : null;
                m_AutoConnectionStatus = $"{left.message}\n{right.message}";
            }
            catch (System.Exception exception)
            {
                CleanupVisualSession();
                m_AutoConnectionStatus = "손을 자동으로 연결하지 못했습니다: " + exception.Message;
            }
        }

        void CleanupVisualSession()
        {
            m_VisualSession?.Dispose();
            m_VisualSession = null;
            m_LeftTracking = null;
            m_RightTracking = null;
        }
    }
}
