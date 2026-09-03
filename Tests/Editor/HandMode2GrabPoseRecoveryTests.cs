using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.XR.Hands;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using VRHandPoseTool;
using VRHandPoseTool.Editor;
using Object = UnityEngine.Object;

namespace VRHandPoseTool.Editor.Tests
{
    public class HandMode2GrabPoseRecoveryTests
    {
        const string TempScenePath = "Assets/_VRHandPoseTool_Mode2RecoveryTest.unity";

        readonly List<Object> m_OwnedObjects = new();

        [SetUp]
        public void SetUp()
        {
            HandSceneObjectLocator.ClearAllStored(HandSide.Left);
            HandSceneObjectLocator.ClearAllStored(HandSide.Right);
            HandGrabPosePendingApplyBridge.ClearPending();
            CreateAndOpenTempScene();
        }

        [TearDown]
        public void TearDown()
        {
            HandSceneObjectLocator.ClearAllStored(HandSide.Left);
            HandSceneObjectLocator.ClearAllStored(HandSide.Right);
            HandGrabPosePendingApplyBridge.ClearPending();

            for (var i = m_OwnedObjects.Count - 1; i >= 0; i--)
            {
                if (m_OwnedObjects[i] != null)
                    Object.DestroyImmediate(m_OwnedObjects[i]);
            }
            m_OwnedObjects.Clear();

            if (AssetDatabase.LoadAssetAtPath<Object>(TempScenePath) != null)
                AssetDatabase.DeleteAsset(TempScenePath);
        }

        [Test]
        public void PlaybackResolver_AcceptsValidSkinnedRig_WithoutNameBasedSideGuessing()
        {
            var left = CreateValidHandHierarchy(null, HandSide.Left, "LeftHand");

            var accepted = HandMode2PlaybackHandResolver.ValidateManualRoot(
                left.transform,
                HandSide.Left);
            Assert.IsTrue(accepted.success, accepted.message);
            Assert.AreEqual(HandSkeletonCatalog.RequiredBoneCount, accepted.skeletonValidation.foundBoneCount);
            Assert.IsTrue(
                HandMode2PlaybackHandResolver.ValidateManualRoot(left.transform, HandSide.Right).success,
                "명시적으로 지정한 커스텀 Rig는 이름 prefix만으로 반대 손이라고 거부하지 않습니다.");
        }

        [Test]
        public void SceneHandSetupReadiness_AcceptsImportedSkinnedRig_BeforePlayMode()
        {
            var target = CreateGameObject("SceneHandReadinessTarget");
            target.AddComponent<XRGrabInteractable>();
            var right = CreateValidHandHierarchy(null, HandSide.Right, "ImportedRightHand");

            var setupReadiness = HandGrabPoseCaptureService.EvaluateSceneHandSetupReadiness(
                HandSide.Right,
                right.transform,
                target);
            var captureReadiness = HandGrabPoseCaptureService.EvaluateSceneHandReadiness(
                HandSide.Right,
                right.transform,
                target);

            Assert.IsTrue(setupReadiness.canCapture, string.Join(" / ", setupReadiness.blockers));
            Assert.AreSame(right.transform, setupReadiness.playbackHandRoot);
            Assert.AreEqual(HandSkeletonCatalog.RequiredBoneCount, setupReadiness.boneCount);
            Assert.IsFalse(captureReadiness.canCapture);
            CollectionAssert.Contains(captureReadiness.blockers, "Play Mode가 아닙니다.");
        }

        [Test]
        public void SceneHandLocator_RestoresImportedHandForPostPlayGhost()
        {
            var right = CreateValidHandHierarchy(null, HandSide.Right, "ImportedRightHand");
            Assert.IsTrue(
                HandSceneObjectLocator.CaptureAndStore(
                    right.transform,
                    HandSide.Right,
                    SceneObjectLocatorRole.SceneHandRoot,
                    out var locator,
                    out var captureError),
                captureError);

            var restored = HandSceneObjectLocator.Resolve(
                HandSceneObjectLocator.FromJson(HandSceneObjectLocator.ToJson(locator)),
                HandSide.Right,
                SceneObjectLocatorRole.SceneHandRoot,
                allowPlaybackFinderFallback: false);

            Assert.IsTrue(restored.success, restored.message);
            Assert.AreSame(right.transform, restored.transform);
        }

        [Test]
        public void SceneHandGhost_CreatesFromRestoredImportedHandAndCapturedRecord()
        {
            const string targetName = "SceneHandPostPlayGhostTarget";
            var target = CreateGameObject(targetName);
            target.AddComponent<XRGrabInteractable>();
            var right = CreateValidHandHierarchy(null, HandSide.Right, "ImportedRightHand");
            right.GetComponentInChildren<SkinnedMeshRenderer>().sharedMesh.bounds =
                new Bounds(Vector3.zero, Vector3.one * 0.1f);
            var record = CreateRecord(
                target,
                HandSide.Right,
                includeTargetIdentity: true,
                captureSource: HandGrabPoseCaptureService.CaptureSourceSceneHand);
            var ghostsRoot = CreateGameObject(
                HandGhostPreviewService.GhostsRootName,
                target.transform);
            var hiddenRuntimeGhost = CreateGameObject(
                HandSideUtility.BuildGhostName(target.name, HandSide.Right),
                ghostsRoot.transform);
            var hiddenSettings = hiddenRuntimeGhost.AddComponent<GhostDisplaySettings>();
            hiddenSettings.Configure(false, Color.cyan);

            try
            {
                Assert.IsTrue(
                    HandGrabPosePendingApplyBridge.TryApplyRecordToTargetNow(
                        target,
                        HandSide.Right,
                        record,
                        requireExactTargetMatch: true,
                        out var applyMessage),
                    applyMessage);

                var ghost = HandGhostPreviewService.CreateOrUpdateGhostFromRecord(
                    target,
                    right.transform,
                    record,
                    HandGhostAppearanceSettings.Default,
                    HandSide.Right);

                Assert.IsTrue(ghost.success, ghost.message);
                Assert.IsNotEmpty(
                    StandaloneGhostSupportUtility.GetMarkersInChildren(target).ToArray());
                Assert.IsTrue(StandaloneGhostSupportUtility.TryReadDisplaySettings(
                    ghost.ghostRoot, out _, out _));
            }
            finally
            {
                var ghostPrefabPath = HandGhostPreviewService.GetGhostPrefabPath(
                    targetName,
                    HandSide.Right);
                if (AssetDatabase.LoadAssetAtPath<GameObject>(ghostPrefabPath) != null)
                    AssetDatabase.DeleteAsset(ghostPrefabPath);
                AssetDatabase.Refresh();
            }
        }

        [Test]
        public void PlayModeCapturePreview_CreatesImmediatelyUnderActualTarget_AndUpdatesInPlace()
        {
            var target = CreateGameObject("ImmediatePreviewRuntimeTarget");
            target.AddComponent<XRGrabInteractable>();
            var right = CreateValidHandHierarchy(null, HandSide.Right, "ImportedRightHand");
            right.GetComponentInChildren<SkinnedMeshRenderer>().sharedMesh.bounds =
                new Bounds(Vector3.zero, Vector3.one * 0.1f);
            var record = CreateRecord(
                target,
                HandSide.Right,
                includeTargetIdentity: true,
                captureSource: HandGrabPoseCaptureService.CaptureSourceSceneHand);

            var outsidePlay = HandGhostPreviewService.CreateOrUpdatePlayModeGhostFromRecord(
                target,
                right.transform,
                record,
                HandGhostAppearanceSettings.Default,
                HandSide.Right);
            Assert.IsFalse(outsidePlay.success);
            StringAssert.Contains("Play Mode", outsidePlay.message);

            var first = HandGhostPreviewService.CreateOrUpdatePlayModeGhostFromRecordForTest(
                target,
                right.transform,
                record,
                HandGhostAppearanceSettings.Default,
                HandSide.Right);

            Assert.IsTrue(first.success, first.message);
            Assert.AreSame(target.transform, first.ghostRoot.transform.parent.parent);
            Assert.AreNotSame(hiddenRuntimeGhost, first.ghostRoot);
            Assert.IsFalse(hiddenSettings.GhostVisible);
            StringAssert.EndsWith(
                HandGhostPreviewService.CapturePreviewSuffix,
                first.ghostRoot.name);
            Assert.IsTrue(StandaloneGhostSupportUtility.TryReadDisplaySettings(
                first.ghostRoot, out var previewVisible, out _));
            Assert.IsTrue(previewVisible);
            StringAssert.Contains("즉시 손 Ghost 표시 완료", first.message);

            var second = HandGhostPreviewService.CreateOrUpdatePlayModeGhostFromRecordForTest(
                target,
                right.transform,
                record,
                HandGhostAppearanceSettings.Default,
                HandSide.Right);

            Assert.IsTrue(second.success, second.message);
            Assert.AreSame(first.ghostRoot, second.ghostRoot);
            Assert.IsTrue(second.wasUpdated);
            Assert.AreEqual(
                2,
                target.transform.Find(HandGhostPreviewService.GhostsRootName).childCount);
        }

        [Test]
        public void RuntimeTargetSetup_LeavesOnlyAttachmentAndParentsGhostToRealTarget()
        {
            const string runtimeTargetName = "_VRHandPoseTool_Test_RuntimeInspectionTool";
            var anchor = CreateGameObject("Runtime Spawn Anchor");
            var recordTarget = CreateGameObject("Record Target");
            var right = CreateValidHandHierarchy(null, HandSide.Right, "ImportedRightHand");
            right.GetComponentInChildren<SkinnedMeshRenderer>().sharedMesh.bounds =
                new Bounds(Vector3.zero, Vector3.one * 0.1f);
            var record = CreateRecord(
                recordTarget,
                HandSide.Right,
                includeTargetIdentity: false,
                captureSource: HandGrabPoseCaptureService.CaptureSourceSceneHand);
            var ghostPrefabPath = HandGhostPreviewService.GetGhostPrefabPath(
                runtimeTargetName,
                HandSide.Right);

            try
            {
                var setup = RuntimeHandGhostAttachmentSetupService.CreateOrUpdate(
                    anchor,
                    runtimeTargetName,
                    new[] { runtimeTargetName },
                    new Vector3(0.2f, 0.3f, 0.4f),
                    Quaternion.Euler(0f, 45f, 0f),
                    Vector3.one,
                    HandSide.Right,
                    right.transform,
                    record,
                    HandGhostAppearanceSettings.Default);

                Assert.IsTrue(setup.success, setup.message);
                Assert.IsNotNull(setup.attachment);
                Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<GameObject>(ghostPrefabPath));
                Assert.IsNull(anchor.transform.Find(ObjectGhostPreviewService.GhostRootName));
                Assert.IsNull(anchor.transform.Find(runtimeTargetName), "임시 Target이 Scene에 남으면 안 됩니다.");

                var realTarget = CreateGameObject(runtimeTargetName + "(Clone)", anchor.transform);
                realTarget.AddComponent<XRGrabInteractable>();
                setup.attachment.GetType().GetMethod("RefreshAttachment")?.Invoke(
                    setup.attachment, null);
                var spawnedGhost = setup.attachment.GetType()
                    .GetField("m_Ghost", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.GetValue(setup.attachment) as GameObject;

                Assert.IsNotNull(spawnedGhost);
                Assert.AreSame(
                    realTarget.transform,
                    spawnedGhost.transform.parent.parent);
            }
            finally
            {
                if (AssetDatabase.LoadAssetAtPath<GameObject>(ghostPrefabPath) != null)
                    AssetDatabase.DeleteAsset(ghostPrefabPath);
                AssetDatabase.Refresh();
            }
        }

        [Test]
        public void SceneHandWorkflow_DoesNotCaptureOutsidePlayMode()
        {
            var target = CreateGameObject("SceneHandWorkflowTarget");
            target.AddComponent<XRGrabInteractable>();
            var right = CreateValidHandHierarchy(null, HandSide.Right, "ImportedRightHand");
            var workflow = new HandPoseWorkflow();
            workflow.SetMode(HandPoseWorkflowMode.ObjectGrabPose);

            var success = workflow.Capture(
                HandCaptureSelection.Right,
                leftTracking: null,
                rightTracking: null,
                target: target,
                leftPlayback: null,
                rightPlayback: null,
                leftGripAction: null,
                rightGripAction: null,
                objectGrabCaptureSource: HandObjectGrabCaptureSource.SceneHands,
                leftSceneHand: null,
                rightSceneHand: right.transform);

            Assert.IsFalse(success);
            StringAssert.Contains("Play Mode", workflow.Message);
        }

        [Test]
        public void PlaybackResolver_RejectsRuntimeCloneTrackingHandAndGhost()
        {
            var clone = CreateValidHandHierarchy(null, HandSide.Right, "RightHand(Clone)");
            var tracking = CreateValidHandHierarchy(null, HandSide.Right, "RightHandTracking");
            tracking.AddComponent<XRHandSkeletonDriver>();
            var ghostsRoot = CreateGameObject(HandGhostPreviewService.GhostsRootName);
            var ghost = CreateValidHandHierarchy(ghostsRoot.transform, HandSide.Right, "RightGhostSource");

            Assert.IsFalse(
                HandMode2PlaybackHandResolver.ValidateManualRoot(clone.transform, HandSide.Right).success);
            Assert.IsFalse(
                HandMode2PlaybackHandResolver.ValidateManualRoot(tracking.transform, HandSide.Right).success);
            Assert.IsFalse(
                HandMode2PlaybackHandResolver.ValidateManualRoot(ghost.transform, HandSide.Right).success);

            Assert.IsTrue(
                HandMode2PlaybackHandResolver.ValidateRuntimePreviewRoot(
                    clone.transform,
                    HandSide.Right).success,
                "현재 Play 세션의 Runtime Clone은 즉시 미리보기 원본으로 사용할 수 있어야 합니다.");
            Assert.IsTrue(
                HandMode2PlaybackHandResolver.ValidateRuntimePreviewRoot(
                    tracking.transform,
                    HandSide.Right).success,
                "현재 Play 세션의 Tracking/Scene Rig도 즉시 미리보기 원본으로 사용할 수 있어야 합니다.");
            Assert.IsFalse(
                HandMode2PlaybackHandResolver.ValidateRuntimePreviewRoot(
                    ghost.transform,
                    HandSide.Right).success,
                "Ghost 자체를 다시 복제하는 것은 계속 거부해야 합니다.");
        }

        [Test]
        public void PlaybackResolver_RestoresEditModeRootFromStoredLocator()
        {
            var right = CreateValidHandHierarchy(null, HandSide.Right, "RightHand");
            Assert.IsTrue(
                HandSceneObjectLocator.CaptureAndStore(
                    right.transform,
                    HandSide.Right,
                    SceneObjectLocatorRole.PlaybackHandRoot,
                    out _,
                    out var captureError),
                captureError);

            var resolved = HandMode2PlaybackHandResolver.Resolve(
                HandSide.Right,
                assignedRoot: null,
                mode1Root: null,
                allowSafeSetup: false);

            Assert.IsTrue(resolved.success, resolved.message);
            Assert.AreSame(right.transform, resolved.handRoot);
            Assert.AreEqual(
                HandMode2PlaybackHandResolver.ResolveSource.StoredLocator,
                resolved.source);
        }

        [Test]
        public void PlaybackResolver_ReusesValidMode1RootForSameSide()
        {
            var left = CreateValidHandHierarchy(null, HandSide.Left, "LeftHand");

            var resolved = HandMode2PlaybackHandResolver.Resolve(
                HandSide.Left,
                assignedRoot: null,
                mode1Root: left.transform,
                allowSafeSetup: false);

            Assert.IsTrue(resolved.success, resolved.message);
            Assert.AreSame(left.transform, resolved.handRoot);
            Assert.AreEqual(
                HandMode2PlaybackHandResolver.ResolveSource.Mode1Root,
                resolved.source);
        }

        [Test]
        public void PlaybackResolver_NoRoot_ReturnsMode2ManualRecoveryReason()
        {
            var resolved = HandMode2PlaybackHandResolver.Resolve(
                HandSide.Left,
                assignedRoot: null,
                mode1Root: null,
                allowSafeSetup: false);

            Assert.IsFalse(resolved.success);
            StringAssert.Contains("Edit Mode Playback Hand를 찾지 못했습니다", resolved.message);
            StringAssert.Contains("고급: Ghost 원본 손 설정", resolved.message);
        }

        [Test]
        public void GrabTargetLocator_UsesHierarchyFallbackWhenGlobalIdIsInvalid()
        {
            var target = CreateGameObject("Rifle");
            target.AddComponent<XRGrabInteractable>();
            Assert.IsTrue(
                HandSceneObjectLocator.TryCapture(
                    target.transform,
                    HandSide.Right,
                    SceneObjectLocatorRole.GrabTarget,
                    out var locator,
                    out var captureError),
                captureError);
            locator.editModeGlobalObjectId =
                "GlobalObjectId_V1-2-ffffffffffffffffffffffffffffffff-99-99";

            var resolved = HandSceneObjectLocator.Resolve(
                locator,
                HandSide.Right,
                SceneObjectLocatorRole.GrabTarget,
                allowPlaybackFinderFallback: false);

            Assert.IsTrue(resolved.success, resolved.message);
            Assert.AreSame(target.transform, resolved.transform);
            Assert.AreEqual("SiblingIndexPath", resolved.resolveMethod);
        }

        [Test]
        public void RecordMatcher_RequiresTargetLocator_NotNameOnly()
        {
            var parent = CreateGameObject("Targets");
            var target = CreateGameObject("Rifle", parent.transform);
            target.AddComponent<XRGrabInteractable>();
            Assert.IsTrue(
                HandGrabPoseRecordMatcher.TryBuildTargetIdentity(
                    target,
                    out var identity,
                    out var identityError),
                identityError);

            var exact = CreateRecord(target, HandSide.Right, includeTargetIdentity: true);
            var legacy = CreateRecord(target, HandSide.Right, includeTargetIdentity: false);
            var wrongSide = CreateRecord(target, HandSide.Left, includeTargetIdentity: true);

            Assert.AreNotEqual(
                HandGrabPoseRecordMatcher.MatchKind.None,
                HandGrabPoseRecordMatcher.Match(exact, HandSide.Right, identity));
            Assert.AreEqual(
                HandGrabPoseRecordMatcher.MatchKind.LegacyNameOnly,
                HandGrabPoseRecordMatcher.Match(legacy, HandSide.Right, identity));
            Assert.AreEqual(
                HandGrabPoseRecordMatcher.MatchKind.None,
                HandGrabPoseRecordMatcher.Match(wrongSide, HandSide.Right, identity));
        }

        [Test]
        public void ExactRecords_RecoverLeftAndRightBindingWithoutPlayMode()
        {
            var target = CreateGameObject("TwoHandedTarget");
            target.AddComponent<XRGrabInteractable>();
            var left = CreateRecord(target, HandSide.Left, includeTargetIdentity: true);
            var right = CreateRecord(target, HandSide.Right, includeTargetIdentity: true);

            Assert.IsTrue(
                HandGrabPosePendingApplyBridge.TryApplyRecordToTargetNow(
                    target,
                    HandSide.Left,
                    left,
                    requireExactTargetMatch: true,
                    out var leftMessage),
                leftMessage);
            Assert.IsTrue(
                HandGrabPosePendingApplyBridge.TryApplyRecordToTargetNow(
                    target,
                    HandSide.Right,
                    right,
                    requireExactTargetMatch: true,
                    out var rightMessage),
                rightMessage);

            var binding = target.GetComponent<HandGrabPoseBinding>();
            Assert.IsNotNull(binding);
            Assert.AreSame(left, binding.LeftRecord);
            Assert.AreSame(right, binding.RightRecord);
            Assert.IsNotNull(binding.AttachLeft);
            Assert.IsNotNull(binding.AttachRight);
        }

        [Test]
        public void ManualLegacyRightRecord_AppliesToCurrentTargetAndUpgradesLocator()
        {
            var target = CreateGameObject("INT_RecoveryTongs_01");
            target.AddComponent<XRGrabInteractable>();
            var legacyRight = CreateRecord(target, HandSide.Right, includeTargetIdentity: false);

            Assert.IsFalse(legacyRight.HasTargetIdentity);
            Assert.IsTrue(
                HandGrabPosePendingApplyBridge.TryApplyRecordToTargetNow(
                    target,
                    HandSide.Right,
                    legacyRight,
                    requireExactTargetMatch: false,
                    out var message),
                message);

            var binding = target.GetComponent<HandGrabPoseBinding>();
            Assert.IsNotNull(binding);
            Assert.AreSame(legacyRight, binding.RightRecord);
            Assert.AreEqual(legacyRight.AttachLocalPosition, binding.AttachRight.localPosition);
            Assert.AreEqual(legacyRight.AttachLocalRotation, binding.AttachRight.localRotation);
            Assert.IsTrue(legacyRight.HasTargetIdentity);
            StringAssert.Contains("Right Record를 INT_RecoveryTongs_01 Binding에 적용했습니다", message);
        }

        [Test]
        public void ManualApply_RejectsOppositeHandSlot()
        {
            var target = CreateGameObject("Target");
            target.AddComponent<XRGrabInteractable>();
            var left = CreateRecord(target, HandSide.Left, includeTargetIdentity: false);
            LogAssert.Expect(LogType.Error, new Regex("Right 슬롯에는 Left Record"));

            Assert.IsFalse(
                HandGrabPosePendingApplyBridge.TryApplyRecordToTargetNow(
                    target,
                    HandSide.Right,
                    left,
                    requireExactTargetMatch: false,
                    out var message));
            StringAssert.Contains("Right 슬롯에는 Left Record", message);
            Assert.IsNull(target.GetComponent<HandGrabPoseBinding>());
        }

        [Test]
        public void ManualApply_RejectsNullTargetAndNullRecordWithReason()
        {
            var target = CreateGameObject("Target");
            target.AddComponent<XRGrabInteractable>();
            var right = CreateRecord(target, HandSide.Right, includeTargetIdentity: false);
            LogAssert.Expect(LogType.Error, new Regex("Target이 지정되지 않았습니다"));
            LogAssert.Expect(LogType.Error, new Regex("Record가 지정되지 않았습니다"));

            Assert.IsFalse(
                HandGrabPosePendingApplyBridge.TryApplyRecordToTargetNow(
                    null,
                    HandSide.Right,
                    right,
                    requireExactTargetMatch: false,
                    out var targetMessage));
            Assert.IsFalse(
                HandGrabPosePendingApplyBridge.TryApplyRecordToTargetNow(
                    target,
                    HandSide.Right,
                    null,
                    requireExactTargetMatch: false,
                    out var recordMessage));
            StringAssert.Contains("Target", targetMessage);
            StringAssert.Contains("Record", recordMessage);
        }

        [Test]
        public void AutomaticApply_StillRejectsLocatorMismatch()
        {
            var sourceTarget = CreateGameObject("SourceTarget");
            var currentTarget = CreateGameObject("CurrentTarget");
            currentTarget.AddComponent<XRGrabInteractable>();
            var right = CreateRecord(sourceTarget, HandSide.Right, includeTargetIdentity: true);
            LogAssert.Expect(LogType.Error, new Regex("정확히 일치하지 않아 자동 연결하지 않았습니다"));

            Assert.IsFalse(
                HandGrabPosePendingApplyBridge.TryApplyRecordToTargetNow(
                    currentTarget,
                    HandSide.Right,
                    right,
                    requireExactTargetMatch: true,
                    out var message));
            StringAssert.Contains("정확히 일치하지 않아", message);
            Assert.IsNull(currentTarget.GetComponent<HandGrabPoseBinding>());
        }

        [Test]
        public void ManualApply_ReusesExistingBinding()
        {
            var target = CreateGameObject("Target");
            target.AddComponent<XRGrabInteractable>();
            var existingBinding = target.AddComponent<HandGrabPoseBinding>();
            var right = CreateRecord(target, HandSide.Right, includeTargetIdentity: false);

            Assert.IsTrue(
                HandGrabPosePendingApplyBridge.TryApplyRecordToTargetNow(
                    target,
                    HandSide.Right,
                    right,
                    requireExactTargetMatch: false,
                    out var message),
                message);
            Assert.AreSame(existingBinding, target.GetComponent<HandGrabPoseBinding>());
            Assert.AreEqual(1, target.GetComponents<HandGrabPoseBinding>().Length);
            Assert.AreSame(right, existingBinding.RightRecord);
        }

        [Test]
        public void ManualApply_ImmediatelyUpdatesGhostReadiness()
        {
            var target = CreateGameObject("Target");
            target.AddComponent<XRGrabInteractable>();
            var playback = CreateValidHandHierarchy(null, HandSide.Right, "RightPlaybackHand");
            var right = CreateRecord(target, HandSide.Right, includeTargetIdentity: false);

            var before = HandMode2PlaybackHandResolver.EvaluateGhostReadiness(
                target,
                HandSide.Right,
                playback.transform,
                right);
            Assert.IsFalse(before.canCreate);
            Assert.IsTrue(
                HandGrabPosePendingApplyBridge.TryApplyRecordToTargetNow(
                    target,
                    HandSide.Right,
                    right,
                    requireExactTargetMatch: false,
                    out var message),
                message);

            var after = HandMode2PlaybackHandResolver.EvaluateGhostReadiness(
                target,
                HandSide.Right,
                playback.transform,
                right);
            Assert.IsTrue(after.bindingExists);
            Assert.IsTrue(after.recordConnected);
            Assert.IsTrue(after.playbackHandValid, after.playbackValidation.message);
            Assert.IsTrue(after.canCreate, after.message);
        }

        [Test]
        public void ShortcutCapture_RightOnly_SavesOnlyRightRecord()
        {
            var target = CreateGameObject("Target");
            var rightRoot = CreateGameObject("RightTrackedHand").transform;

            var result = CaptureForShortcut(target, null, rightRoot, hasPending: false);

            Assert.IsTrue(result.success, result.message);
            Assert.AreEqual(1, result.detectedCount);
            Assert.AreEqual(1, result.successCount);
            Assert.IsNull(result.leftRecord);
            Assert.IsNotNull(result.rightRecord);
        }

        [Test]
        public void ShortcutCapture_LeftOnly_SavesOnlyLeftRecord()
        {
            var target = CreateGameObject("Target");
            var leftRoot = CreateGameObject("LeftTrackedHand").transform;

            var result = CaptureForShortcut(target, leftRoot, null, hasPending: false);

            Assert.IsTrue(result.success, result.message);
            Assert.AreEqual(1, result.successCount);
            Assert.IsNotNull(result.leftRecord);
            Assert.IsNull(result.rightRecord);
        }

        [Test]
        public void ShortcutCapture_BothHands_SavesBothInOneBatch()
        {
            var target = CreateGameObject("Target");
            var leftRoot = CreateGameObject("LeftTrackedHand").transform;
            var rightRoot = CreateGameObject("RightTrackedHand").transform;

            var result = CaptureForShortcut(target, leftRoot, rightRoot, hasPending: false);

            Assert.IsTrue(result.success, result.message);
            Assert.AreEqual(2, result.detectedCount);
            Assert.AreEqual(2, result.successCount);
            Assert.IsNotNull(result.leftRecord);
            Assert.IsNotNull(result.rightRecord);
        }

        [Test]
        public void ShortcutCapture_NoTrackedHands_DoesNotSaveAndExplainsReason()
        {
            var target = CreateGameObject("Target");

            var result = CaptureForShortcut(target, null, null, hasPending: false);

            Assert.IsFalse(result.success);
            Assert.AreEqual(0, result.successCount);
            StringAssert.Contains("유효하게 추적되는 손이 없습니다", result.message);
        }

        [Test]
        public void ShortcutCapture_PendingExists_BlocksDuplicateSaveAndExplainsResolution()
        {
            var target = CreateGameObject("Target");
            var rightRoot = CreateGameObject("RightTrackedHand").transform;
            var captureCallCount = 0;

            var result = HandMode2TrackedPoseCaptureCoordinator.Capture(
                target,
                null,
                rightRoot,
                hasPendingApply: true,
                (_, _, _) => ReadyForCapture(),
                (side, _, captureTarget) =>
                {
                    captureCallCount++;
                    return SuccessfulCapture(captureTarget, side);
                });

            Assert.IsFalse(result.success);
            Assert.IsTrue(result.pendingBlocked);
            Assert.AreEqual(0, captureCallCount);
            StringAssert.Contains("중복 저장을 차단", result.message);
            StringAssert.Contains("Play Mode를 종료", result.message);
        }

        [Test]
        public void GrabTargetResolver_UsesComponentOnSelectedObject()
        {
            var selected = CreateGameObject("Selected");
            var grab = selected.AddComponent<XRGrabInteractable>();

            var result = HandGrabTargetResolver.Resolve(selected);

            Assert.IsTrue(result.success, result.message);
            Assert.AreSame(selected, result.canonicalTarget);
            Assert.AreSame(grab, result.grabInteractable);
        }

        [Test]
        public void GrabTargetResolver_SelectedObjectTakesPriorityOverParentAndChildren()
        {
            var parent = CreateGameObject("Parent");
            parent.AddComponent<XRGrabInteractable>();
            var selected = CreateGameObject("Selected", parent.transform);
            var selectedGrab = selected.AddComponent<XRGrabInteractable>();
            CreateGameObject("Child", selected.transform).AddComponent<XRGrabInteractable>();

            var result = HandGrabTargetResolver.Resolve(selected);

            Assert.IsTrue(result.success, result.message);
            Assert.AreSame(selected, result.canonicalTarget);
            Assert.AreSame(selectedGrab, result.grabInteractable);
            Assert.AreEqual(1, result.candidates.Count);
        }

        [Test]
        public void GrabTargetResolver_UsesUniqueParentComponent()
        {
            var parent = CreateGameObject("Parent");
            var grab = parent.AddComponent<XRGrabInteractable>();
            var selected = CreateGameObject("SelectedMesh", parent.transform);

            var result = HandGrabTargetResolver.Resolve(selected);

            Assert.IsTrue(result.success, result.message);
            Assert.AreSame(parent, result.canonicalTarget);
            Assert.AreSame(grab, result.grabInteractable);
        }

        [Test]
        public void GrabTargetResolver_UsesUniqueChildComponent()
        {
            var selected = CreateGameObject("SelectedRoot");
            var child = CreateGameObject("GrabChild", selected.transform);
            var grab = child.AddComponent<XRGrabInteractable>();

            var result = HandGrabTargetResolver.Resolve(selected);

            Assert.IsTrue(result.success, result.message);
            Assert.AreSame(child, result.canonicalTarget);
            Assert.AreSame(grab, result.grabInteractable);
        }

        [Test]
        public void GrabTargetSetup_ValidChildGrabDoesNotAddDuplicateToSelectedRoot()
        {
            var selected = CreateGameObject("SelectedRoot");
            var child = CreateGameObject("GrabChild", selected.transform);
            var grab = child.AddComponent<XRGrabInteractable>();

            var result = HandGrabTargetResolver.TryEnsureGrabConfiguration(selected);

            Assert.IsTrue(result.success, result.message);
            Assert.IsFalse(result.changed);
            Assert.AreSame(child, result.canonicalTarget);
            Assert.AreSame(grab, result.grabInteractable);
            Assert.AreEqual(0, selected.GetComponents<XRGrabInteractable>().Length);
        }

        [Test]
        public void GrabTargetResolver_MultipleChildren_RequiresExplicitCandidate()
        {
            var selected = CreateGameObject("SelectedRoot");
            var first = CreateGameObject("FirstGrab", selected.transform)
                .AddComponent<XRGrabInteractable>();
            CreateGameObject("SecondGrab", selected.transform)
                .AddComponent<XRGrabInteractable>();

            var ambiguous = HandGrabTargetResolver.Resolve(selected);
            var explicitResult = HandGrabTargetResolver.Resolve(selected, first);

            Assert.IsFalse(ambiguous.success);
            Assert.AreEqual(
                HandGrabTargetResolver.ResolveStatus.MultipleCandidates,
                ambiguous.status);
            Assert.AreEqual(2, ambiguous.candidates.Count);
            StringAssert.Contains("자동 선택하지 않았습니다", ambiguous.message);
            Assert.IsTrue(explicitResult.success, explicitResult.message);
            Assert.AreSame(first.gameObject, explicitResult.canonicalTarget);
        }

        [Test]
        public void GrabTargetSetup_WhenMissing_AddsGrabAndReusesRigidbodyAndCollider()
        {
            var selected = CreateGameObject("INT_RecoveryTongs_01");
            var rigidbody = selected.AddComponent<Rigidbody>();
            rigidbody.mass = 3.25f;
            rigidbody.useGravity = false;
            rigidbody.isKinematic = true;
            var collider = selected.AddComponent<BoxCollider>();
            collider.center = new Vector3(0.1f, 0.2f, 0.3f);
            collider.size = new Vector3(1.2f, 2.3f, 3.4f);

            var result = HandGrabTargetResolver.TryEnsureGrabConfiguration(selected);

            Assert.IsTrue(result.success, result.message);
            Assert.IsTrue(result.changed);
            Assert.IsTrue(result.reusedRigidbody);
            Assert.IsFalse(result.addedRigidbody);
            Assert.IsFalse(result.addedCollider);
            Assert.AreSame(rigidbody, selected.GetComponent<Rigidbody>());
            Assert.AreEqual(3.25f, rigidbody.mass);
            Assert.IsFalse(rigidbody.useGravity);
            Assert.IsTrue(rigidbody.isKinematic);
            Assert.AreSame(collider, selected.GetComponent<BoxCollider>());
            Assert.AreEqual(new Vector3(0.1f, 0.2f, 0.3f), collider.center);
            Assert.AreEqual(new Vector3(1.2f, 2.3f, 3.4f), collider.size);
            Assert.AreEqual(1, selected.GetComponents<XRGrabInteractable>().Length);
            CollectionAssert.Contains(result.grabInteractable.colliders, collider);
        }

        [Test]
        public void GrabTargetSetup_WhenPhysicsMissing_AddsRequiredComponentsWithoutDuplicates()
        {
            var selected = CreateGameObject("Target");

            var result = HandGrabTargetResolver.TryEnsureGrabConfiguration(selected);

            Assert.IsTrue(result.success, result.message);
            Assert.IsTrue(result.addedRigidbody);
            Assert.IsTrue(result.addedCollider);
            Assert.AreEqual(1, selected.GetComponents<Rigidbody>().Length);
            Assert.AreEqual(1, selected.GetComponents<Collider>().Length);
            Assert.AreEqual(1, selected.GetComponents<XRGrabInteractable>().Length);
        }

        [Test]
        public void GrabTargetSetup_ExistingGrab_PreservesGrabPhysicsAndAttachSettings()
        {
            var selected = CreateGameObject("Target");
            var rigidbody = selected.AddComponent<Rigidbody>();
            var collider = selected.AddComponent<BoxCollider>();
            var attach = CreateGameObject("ExistingAttach", selected.transform).transform;
            var grab = selected.AddComponent<XRGrabInteractable>();
            grab.movementType = XRBaseInteractable.MovementType.Kinematic;
            grab.throwOnDetach = false;
            grab.useDynamicAttach = true;
            grab.attachTransform = attach;
            grab.colliders.Add(collider);

            var result = HandGrabTargetResolver.TryEnsureGrabConfiguration(selected);

            Assert.IsTrue(result.success, result.message);
            Assert.IsFalse(result.changed);
            Assert.AreSame(grab, result.grabInteractable);
            Assert.AreSame(rigidbody, selected.GetComponent<Rigidbody>());
            Assert.AreEqual(XRBaseInteractable.MovementType.Kinematic, grab.movementType);
            Assert.IsFalse(grab.throwOnDetach);
            Assert.IsTrue(grab.useDynamicAttach);
            Assert.AreSame(attach, grab.attachTransform);
            CollectionAssert.Contains(grab.colliders, collider);
            Assert.AreEqual(1, selected.GetComponents<XRGrabInteractable>().Length);
        }

        [Test]
        public void SingleRightRecord_OppositeMissing_DoesNotBlockGhostOrCompletionReadiness()
        {
            var target = CreateGameObject("Target");
            target.AddComponent<XRGrabInteractable>();
            var playback = CreateValidHandHierarchy(null, HandSide.Right, "RightPlaybackHand");
            var right = CreateRecord(target, HandSide.Right, includeTargetIdentity: false);

            Assert.IsTrue(
                HandGrabPosePendingApplyBridge.TryApplyRecordToTargetNow(
                    target,
                    HandSide.Right,
                    right,
                    requireExactTargetMatch: false,
                    out var applyMessage),
                applyMessage);
            var binding = target.GetComponent<HandGrabPoseBinding>();
            var ghost = HandMode2PlaybackHandResolver.EvaluateGhostReadiness(
                target,
                HandSide.Right,
                playback.transform,
                right);
            var completion = HandMode2ConfiguredSideEvaluator.Evaluate(
                binding,
                side => side == HandSide.Right);

            Assert.IsNull(binding.LeftRecord);
            Assert.AreSame(right, binding.RightRecord);
            Assert.IsTrue(ghost.canCreate, ghost.message);
            Assert.AreEqual(1, completion.configuredSideCount);
            Assert.IsTrue(completion.complete);
        }

        Scene CreateAndOpenTempScene()
        {
            if (AssetDatabase.LoadAssetAtPath<Object>(TempScenePath) != null)
                AssetDatabase.DeleteAsset(TempScenePath);
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Assert.IsTrue(EditorSceneManager.SaveScene(scene, TempScenePath));
            AssetDatabase.Refresh();
            return SceneManager.GetActiveScene();
        }

        HandMode2TrackedPoseCaptureCoordinator.BatchResult CaptureForShortcut(
            GameObject target,
            Transform leftRoot,
            Transform rightRoot,
            bool hasPending)
        {
            return HandMode2TrackedPoseCaptureCoordinator.Capture(
                target,
                leftRoot,
                rightRoot,
                hasPending,
                (_, _, _) => ReadyForCapture(),
                (side, _, captureTarget) => SuccessfulCapture(captureTarget, side));
        }

        static HandGrabPoseCaptureService.Readiness ReadyForCapture()
        {
            return new HandGrabPoseCaptureService.Readiness
            {
                canCapture = true,
                blockers = new List<string>(),
                warnings = new List<string>(),
            };
        }

        HandGrabPoseCaptureService.CaptureResult SuccessfulCapture(
            GameObject target,
            HandSide handSide)
        {
            var record = CreateRecord(target, handSide, includeTargetIdentity: false);
            return new HandGrabPoseCaptureService.CaptureResult
            {
                success = true,
                message = $"{handSide} 저장 완료",
                errors = new List<string>(),
                warnings = new List<string>(),
                saveResult = new HandGrabPoseRecordFactory.SaveResult
                {
                    success = true,
                    asset = record,
                    assetPath = $"Assets/{handSide}_GrabPose.asset",
                },
            };
        }

        GameObject CreateGameObject(string name, Transform parent = null)
        {
            var go = new GameObject(name);
            if (parent != null)
                go.transform.SetParent(parent, false);
            m_OwnedObjects.Add(go);
            return go;
        }

        GameObject CreateValidHandHierarchy(Transform parent, HandSide handSide, string rootName)
        {
            var root = CreateGameObject(rootName, parent);
            var created = new Dictionary<string, Transform>();
            foreach (var (boneName, expectedParentBoneName) in HandSkeletonCatalog.GetRequiredHierarchy(handSide))
            {
                var parentTransform = expectedParentBoneName == HandSkeletonCatalog.ParentIsHandRoot
                    ? root.transform
                    : created[expectedParentBoneName];
                created[boneName] = CreateGameObject(boneName, parentTransform).transform;
            }

            var meshHost = CreateGameObject("Mesh", root.transform);
            var mesh = new Mesh { name = rootName + "Mesh" };
            m_OwnedObjects.Add(mesh);
            var renderer = meshHost.AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh = mesh;
            renderer.rootBone = root.transform;
            renderer.bones = new List<Transform>(created.Values).ToArray();
            return root;
        }

        HandGrabPoseRecord CreateRecord(
            GameObject target,
            HandSide handSide,
            bool includeTargetIdentity,
            string captureSource = null)
        {
            HandGrabPoseRecordMatcher.TryBuildTargetIdentity(
                target,
                out var identity,
                out _);
            var bones = new List<HandBonePoseData>();
            foreach (var (boneName, parentBoneName) in HandSkeletonCatalog.GetRequiredHierarchy(handSide))
            {
                bones.Add(new HandBonePoseData
                {
                    boneName = boneName,
                    parentBoneName = parentBoneName,
                    localRotation = Quaternion.identity,
                    localScale = Vector3.one,
                });
            }

            var record = ScriptableObject.CreateInstance<HandGrabPoseRecord>();
            m_OwnedObjects.Add(record);
            record.Initialize(new HandGrabPoseRecord.CaptureData
            {
                recordId = Guid.NewGuid().ToString("N"),
                poseName = target.name + handSide,
                handSide = handSide,
                captureSource = captureSource,
                capturedAtUtc = DateTime.UtcNow.ToString("o"),
                targetObjectName = target.name,
                targetScenePath = includeTargetIdentity ? identity.scenePath : string.Empty,
                targetGlobalObjectId = includeTargetIdentity ? identity.globalObjectId : string.Empty,
                targetSiblingIndexPath = includeTargetIdentity ? identity.siblingIndexPath : null,
                targetTransformNamePath = includeTargetIdentity ? identity.transformNamePath : null,
                handRootLocalRotation = Quaternion.identity,
                attachLocalPosition = handSide == HandSide.Left
                    ? new Vector3(-0.1f, 0.02f, 0.03f)
                    : new Vector3(0.1f, 0.02f, 0.03f),
                attachLocalRotation = Quaternion.identity,
                interactorAttachLocalRotation = Quaternion.identity,
                interactorToHandRootLocalRotation = Quaternion.identity,
                bones = bones,
            });
            return record;
        }
    }
}
