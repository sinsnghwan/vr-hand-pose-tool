using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using VRHandPoseTool;

namespace VRHandPoseTool.Editor
{
    /// <summary>촬영 전 Playback Hand에 필요한 공용 런타임 컴포넌트를 중복 없이 배치합니다.</summary>
    internal static class HandPlaybackRuntimeComponentSetupService
    {
        internal struct Result
        {
            public bool success;
            public bool changed;
            public string message;
        }

        internal static Result Ensure(Transform playbackHandRoot, InputActionReference gripAction)
        {
            if (playbackHandRoot == null)
                return new Result { message = "Playback Hand Root가 없습니다." };
            if (gripAction == null)
                return new Result { message = "Grip Input Action이 없습니다." };

            var changed = false;
            var animator = playbackHandRoot.GetComponent<Animator>();
            if (animator == null)
            {
                animator = Undo.AddComponent<Animator>(playbackHandRoot.gameObject);
                changed = true;
            }

            var drivers = playbackHandRoot.GetComponents<ControllerHandGripAnimator>();
            if (drivers.Length > 1)
                return new Result { message = "Playback Hand에 ControllerHandGripAnimator가 중복되어 있습니다." };
            var driver = drivers.Length == 1 ? drivers[0] : Undo.AddComponent<ControllerHandGripAnimator>(playbackHandRoot.gameObject);
            if (drivers.Length == 0) changed = true;

            Undo.RecordObject(driver, "Prepare Controller Hand Grip Driver");
            var serialized = new SerializedObject(driver);
            serialized.FindProperty("handAnimator").objectReferenceValue = animator;
            var actionProperty = serialized.FindProperty("gripAction");
            HandPoseControllerHandSetupService.SetInputActionReferencePublic(actionProperty, gripAction);
            serialized.FindProperty("gripParameterName").stringValue = "Grip";
            serialized.FindProperty("useSmoothing").boolValue = true;
            serialized.FindProperty("smoothingSpeed").floatValue = 12f;
            serialized.ApplyModifiedPropertiesWithoutUndo();

            // Open/Grip Clip과 Controller가 아직 없을 때는 오류 로그 없이 대기합니다.
            if (animator.runtimeAnimatorController == null && driver.enabled)
            {
                driver.enabled = false;
                changed = true;
            }

            if (!HandPoseControllerHandSetupService.TryEnsureInputActionManagerForGrip(
                    playbackHandRoot, gripAction, out var manager, out _, out var managerError))
                return new Result { message = managerError };

            EditorUtility.SetDirty(animator);
            EditorUtility.SetDirty(driver);
            EditorUtility.SetDirty(manager);
            if (playbackHandRoot.gameObject.scene.IsValid())
                EditorSceneManager.MarkSceneDirty(playbackHandRoot.gameObject.scene);

            return new Result
            {
                success = true,
                changed = changed,
                message = "Animator, Grip Driver, InputActionManager 배치 완료",
            };
        }
    }
}
