using System;
using UnityEditor;
using UnityEngine;

namespace VRHandPoseTool.Editor
{
    /// <summary>
    /// 손 포즈 제작 기능과 분리된 일반 오브젝트 고스트 전용 Editor 탭입니다.
    /// 잡기, 스냅, Socket 기능은 포함하지 않습니다.
    /// </summary>
    public sealed class ObjectGhostMakerWindow : EditorWindow
    {
        const string MenuPath = "Tools/VR Hand Tools/Object Ghost Maker";

        [SerializeField] GameObject m_SourceObject;
        [SerializeField] Color m_RimColor = new(0.35f, 0.85f, 1f, 1f);
        [SerializeField] float m_BaseAlpha = 0.07f;
        [SerializeField] float m_RimPower = 3f;
        [SerializeField] float m_RimIntensity = 2f;
        [SerializeField] float m_PulseSpeed = 1.2f;
        [SerializeField] float m_PulseAmount = 0.2f;
        [SerializeField] bool m_KeepSourceParent;

        string m_LastMessage;
        MessageType m_LastMessageType = MessageType.Info;
        Vector2 m_Scroll;

        [MenuItem(MenuPath)]
        public static void ShowWindow()
        {
            var window = GetWindow<ObjectGhostMakerWindow>("Object Ghost Maker");
            window.minSize = new Vector2(420f, 400f);
            window.Show();
        }

        void OnEnable()
        {
            Selection.selectionChanged += OnSelectionChanged;
            TryUseSelection();
        }

        void OnDisable()
        {
            Selection.selectionChanged -= OnSelectionChanged;
        }

        void OnSelectionChanged()
        {
            if (m_SourceObject == null)
                TryUseSelection();
            Repaint();
        }

        void OnGUI()
        {
            EditorGUILayout.LabelField("일반 오브젝트 고스트", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "선택한 Scene Object의 보이는 Mesh만 복제해 반투명 배치 가이드를 만듭니다.\n" +
                "Rigidbody, Collider, XR Grab Interactable, 사용자 스크립트는 고스트에서 제거하며 " +
                "원본 오브젝트와 손 고스트 제작 기능은 수정하지 않습니다.",
                MessageType.Info);

            m_Scroll = EditorGUILayout.BeginScrollView(m_Scroll);
            try
            {
                DrawControls();
            }
            catch (Exception exception)
            {
                // Never let an action exception escape between GUILayout Begin/End calls.
                // Escaping here causes Unity's secondary "Invalid GUILayout state" error.
                m_LastMessage = "Object Ghost Maker 처리 중 오류가 발생했습니다.\n" + exception.Message;
                m_LastMessageType = MessageType.Error;
                Debug.LogException(exception);
            }
            finally
            {
                EditorGUILayout.EndScrollView();
            }
        }

        void DrawControls()
        {
            EditorGUI.BeginChangeCheck();
            m_SourceObject = (GameObject)EditorGUILayout.ObjectField(
                "Source Object",
                m_SourceObject,
                typeof(GameObject),
                true);
            if (EditorGUI.EndChangeCheck())
                ClearMessage();

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("현재 선택 사용"))
                    TryUseSelection(forceMessage: true);
                if (GUILayout.Button("선택 해제"))
                {
                    m_SourceObject = null;
                    ClearMessage();
                }
            }

            EditorGUILayout.Space(8f);
            EditorGUILayout.LabelField("고스트 외형", EditorStyles.boldLabel);
            m_BaseAlpha = EditorGUILayout.Slider("Base Alpha", m_BaseAlpha, 0.03f, 0.3f);
            m_RimColor = EditorGUILayout.ColorField("Rim Color", m_RimColor);
            m_RimPower = EditorGUILayout.Slider("Rim Power", m_RimPower, 1f, 8f);
            m_RimIntensity = EditorGUILayout.Slider("Rim Intensity", m_RimIntensity, 0f, 5f);
            m_PulseSpeed = EditorGUILayout.Slider("Pulse Speed", m_PulseSpeed, 0f, 5f);
            m_PulseAmount = EditorGUILayout.Slider("Pulse Amount", m_PulseAmount, 0f, 1f);

            EditorGUILayout.Space(8f);
            m_KeepSourceParent = EditorGUILayout.ToggleLeft(
                "원본과 같은 부모 아래에 Ghost Root 생성",
                m_KeepSourceParent);
            EditorGUILayout.HelpBox(
                m_KeepSourceParent
                    ? "원본 부모 아래 VRHandPoseTool_ObjectGhosts를 만듭니다."
                    : "Scene 최상단에 VRHandPoseTool_ObjectGhosts를 만듭니다.",
                MessageType.None);

            EditorGUILayout.Space(10f);
            using (new EditorGUI.DisabledScope(m_SourceObject == null || Application.isPlaying))
            {
                var oldColor = GUI.backgroundColor;
                try
                {
                    GUI.backgroundColor = new Color(0.4f, 0.85f, 1f);
                    if (GUILayout.Button("고스트 생성 / 갱신", GUILayout.Height(34f)))
                        CreateOrUpdate();
                }
                finally
                {
                    GUI.backgroundColor = oldColor;
                }

                if (GUILayout.Button("이 오브젝트의 고스트 제거", GUILayout.Height(25f)))
                    Remove();
            }

            if (Application.isPlaying)
                EditorGUILayout.HelpBox("Play Mode에서는 생성·제거할 수 없습니다.", MessageType.Warning);

            if (!string.IsNullOrEmpty(m_LastMessage))
                EditorGUILayout.HelpBox(m_LastMessage, m_LastMessageType);
        }

        void CreateOrUpdate()
        {
            var result = ObjectGhostPreviewService.CreateOrUpdate(
                m_SourceObject,
                BuildAppearance(),
                m_KeepSourceParent);
            m_LastMessage = result.message;
            m_LastMessageType = result.success ? MessageType.Info : MessageType.Error;
        }

        void Remove()
        {
            var result = ObjectGhostPreviewService.RemoveForSource(
                m_SourceObject,
                m_KeepSourceParent);
            m_LastMessage = result.message;
            m_LastMessageType = result.success ? MessageType.Info : MessageType.Warning;
        }

        HandGhostAppearanceSettings BuildAppearance() => new()
        {
            baseAlpha = m_BaseAlpha,
            rimColor = m_RimColor,
            rimPower = m_RimPower,
            rimIntensity = m_RimIntensity,
            pulseSpeed = m_PulseSpeed,
            pulseAmount = m_PulseAmount,
        };

        void TryUseSelection(bool forceMessage = false)
        {
            var selected = ObjectGhostPreviewService.ResolveSelection();
            if (selected != null)
            {
                m_SourceObject = selected;
                if (forceMessage)
                {
                    m_LastMessage = $"Source Object: {selected.name}";
                    m_LastMessageType = MessageType.Info;
                }
            }
            else if (forceMessage)
            {
                m_LastMessage = "Hierarchy에서 일반 오브젝트를 먼저 선택하세요.";
                m_LastMessageType = MessageType.Warning;
            }
        }

        void ClearMessage() => m_LastMessage = null;
    }
}
