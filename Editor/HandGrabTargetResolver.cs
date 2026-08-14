using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using VRHandPoseTool;

namespace VRHandPoseTool.Editor
{
    /// <summary>
    /// 사용자가 고른 물체 주변에서 실제 XR Grab 컴포넌트가 있는 canonical Target을 찾습니다.
    /// 자신, 부모, 자식 후보 전체를 검사하며 여러 후보를 임의 선택하지 않습니다.
    /// </summary>
    internal static class HandGrabTargetResolver
    {
        internal enum CandidateScope
        {
            SelectedObject = 0,
            Parent = 1,
            Child = 2,
        }

        internal enum ResolveStatus
        {
            MissingSelection = 0,
            Resolved = 1,
            MissingGrabConfiguration = 2,
            MultipleCandidates = 3,
        }

        internal struct Candidate
        {
            public XRGrabInteractable interactable;
            public CandidateScope scope;
            public string hierarchyPath;

            public GameObject gameObject => interactable != null ? interactable.gameObject : null;
        }

        internal struct Result
        {
            public ResolveStatus status;
            public GameObject selectedObject;
            public GameObject canonicalTarget;
            public XRGrabInteractable grabInteractable;
            public List<Candidate> candidates;
            public string message;

            public bool success => status == ResolveStatus.Resolved
                && canonicalTarget != null
                && grabInteractable != null;
            public bool canAutoConfigure => status == ResolveStatus.MissingGrabConfiguration
                && selectedObject != null;
        }

        internal struct SetupResult
        {
            public bool success;
            public bool changed;
            public GameObject selectedObject;
            public GameObject canonicalTarget;
            public XRGrabInteractable grabInteractable;
            public Rigidbody rigidbody;
            public bool reusedRigidbody;
            public bool addedRigidbody;
            public bool addedCollider;
            public int reusedColliderCount;
            public string message;
        }

        internal static Result Resolve(
            GameObject selectedObject,
            XRGrabInteractable preferredCandidate = null)
        {
            var result = new Result
            {
                selectedObject = selectedObject,
                candidates = new List<Candidate>(),
            };

            if (selectedObject == null)
            {
                result.status = ResolveStatus.MissingSelection;
                result.message = "사용자가 선택한 Target이 없습니다.";
                return result;
            }

            // The lookup order is intentional. A valid component on the explicitly selected
            // object is more specific than one elsewhere in its hierarchy. Only when a tier is
            // empty do we inspect the next tier; ambiguity is still never resolved arbitrarily.
            CollectOnObject(selectedObject, CandidateScope.SelectedObject, result.candidates);
            if (result.candidates.Count == 0)
            {
                var parent = selectedObject.transform.parent;
                while (parent != null)
                {
                    CollectOnObject(parent.gameObject, CandidateScope.Parent, result.candidates);
                    parent = parent.parent;
                }
            }

            if (result.candidates.Count == 0)
            {
                foreach (var grab in selectedObject.GetComponentsInChildren<XRGrabInteractable>(true))
                {
                    if (grab == null || grab.gameObject == selectedObject)
                        continue;
                    AddCandidate(grab, CandidateScope.Child, result.candidates);
                }
            }

            if (preferredCandidate != null)
            {
                var preferred = result.candidates.Find(c => c.interactable == preferredCandidate);
                if (preferred.interactable != null)
                    return Resolved(result, preferred, "사용자가 선택한 Grab 후보를 canonical Target으로 사용합니다.");
            }

            if (result.candidates.Count == 1)
                return Resolved(result, result.candidates[0], "유일한 XR Grab 후보를 canonical Target으로 자동 선택했습니다.");

            if (result.candidates.Count == 0)
            {
                result.status = ResolveStatus.MissingGrabConfiguration;
                result.canonicalTarget = selectedObject;
                result.message =
                    "선택한 오브젝트 자신·부모·자식에서 XRGrabInteractable 계열을 찾지 못했습니다.";
                return result;
            }

            result.status = ResolveStatus.MultipleCandidates;
            result.message = BuildMultipleCandidateMessage(result.candidates);
            return result;
        }

        internal static SetupResult TryEnsureGrabConfiguration(
            GameObject selectedObject,
            XRGrabInteractable preferredCandidate = null)
        {
            var resolution = Resolve(selectedObject, preferredCandidate);
            if (resolution.success)
            {
                return new SetupResult
                {
                    success = true,
                    changed = false,
                    selectedObject = selectedObject,
                    canonicalTarget = resolution.canonicalTarget,
                    grabInteractable = resolution.grabInteractable,
                    rigidbody = resolution.canonicalTarget.GetComponent<Rigidbody>(),
                    reusedRigidbody = resolution.canonicalTarget.GetComponent<Rigidbody>() != null,
                    message =
                        $"기존 Grab 구성을 재사용합니다: {GetHierarchyPath(resolution.canonicalTarget.transform)} " +
                        $"({resolution.grabInteractable.GetType().Name})",
                };
            }

            if (resolution.status == ResolveStatus.MultipleCandidates)
                return Failed(selectedObject, resolution.message);
            if (!resolution.canAutoConfigure)
                return Failed(selectedObject, resolution.message);
            if (Application.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode)
                return Failed(selectedObject, "Target Grab 구성 자동 적용은 Edit Mode에서만 가능합니다.");
            if (!selectedObject.scene.IsValid() || !selectedObject.scene.isLoaded)
                return Failed(selectedObject, "선택한 Target이 열린 Scene 오브젝트가 아닙니다.");
            if (PrefabUtility.IsPartOfPrefabAsset(selectedObject))
                return Failed(selectedObject, "Prefab Asset에는 Grab 구성을 직접 추가할 수 없습니다.");
            if (PrefabStageUtility.GetCurrentPrefabStage() != null)
            {
                return Failed(
                    selectedObject,
                    "Prefab Mode에서는 Scene Target Grab 구성을 자동 적용하지 않습니다. Prefab Mode를 닫고 Scene 인스턴스에서 다시 시도하세요.");
            }

            if (!TryResolveSetupHost(selectedObject, out var setupHost, out var existingRigidbody, out var hostError))
                return Failed(selectedObject, hostError);

            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("Apply Target Grab Configuration");
            var undoGroup = Undo.GetCurrentGroup();

            try
            {
                var result = new SetupResult
                {
                    selectedObject = selectedObject,
                    canonicalTarget = setupHost,
                    changed = true,
                };

                var rigidbody = existingRigidbody;
                if (rigidbody == null)
                {
                    rigidbody = Undo.AddComponent<Rigidbody>(setupHost);
                    result.addedRigidbody = true;
                }
                else
                {
                    result.reusedRigidbody = true;
                }

                var colliders = CollectReusableColliders(selectedObject, setupHost);
                if (colliders.Count == 0)
                {
                    var added = Undo.AddComponent<BoxCollider>(selectedObject);
                    FitBoxColliderToRenderers(added, selectedObject);
                    colliders.Add(added);
                    result.addedCollider = true;
                }
                else
                {
                    result.reusedColliderCount = colliders.Count;
                }

                // Resolve 직후 후보가 없음을 확인했으므로 중복 Grab 컴포넌트를 만들지 않습니다.
                var grab = Undo.AddComponent<XRGrabInteractable>(setupHost);
                foreach (var collider in colliders)
                {
                    if (collider != null && !grab.colliders.Contains(collider))
                        grab.colliders.Add(collider);
                }

                result.rigidbody = rigidbody;
                result.grabInteractable = grab;
                result.success = rigidbody != null && grab != null && colliders.Count > 0;
                if (!result.success)
                {
                    Undo.RevertAllDownToGroup(undoGroup);
                    return Failed(selectedObject, "Rigidbody, Collider 또는 XRGrabInteractable 구성을 검증하지 못했습니다.");
                }

                EditorUtility.SetDirty(selectedObject);
                EditorUtility.SetDirty(setupHost);
                EditorUtility.SetDirty(rigidbody);
                EditorUtility.SetDirty(grab);
                foreach (var collider in colliders)
                    if (collider != null)
                        EditorUtility.SetDirty(collider);
                EditorSceneManager.MarkSceneDirty(setupHost.scene);
                Undo.CollapseUndoOperations(undoGroup);

                var summary = new StringBuilder();
                summary.AppendLine("Target Grab 구성 자동 적용 완료");
                summary.AppendLine($"사용자 선택 대상: {GetHierarchyPath(selectedObject.transform)}");
                summary.AppendLine($"Canonical Grab Target: {GetHierarchyPath(setupHost.transform)}");
                summary.AppendLine(result.addedRigidbody
                    ? "Rigidbody: 새로 추가"
                    : "Rigidbody: 기존 컴포넌트 재사용");
                summary.AppendLine(result.addedCollider
                    ? "Collider: 기존 Collider가 없어 BoxCollider 추가"
                    : $"Collider: 기존 {result.reusedColliderCount}개 재사용");
                summary.Append("XRGrabInteractable: 새로 추가 (기존 Grab 설정 덮어쓰기 없음)");
                result.message = summary.ToString();
                Debug.Log($"[HandGrabTargetSetup] {result.message}", setupHost);
                return result;
            }
            catch (Exception ex)
            {
                Undo.RevertAllDownToGroup(undoGroup);
                Debug.LogException(ex, selectedObject);
                return Failed(selectedObject, $"Target Grab 구성 자동 적용 중 예외가 발생했습니다: {ex.Message}");
            }
        }

        static void CollectOnObject(
            GameObject gameObject,
            CandidateScope scope,
            List<Candidate> candidates)
        {
            if (gameObject == null)
                return;
            foreach (var grab in gameObject.GetComponents<XRGrabInteractable>())
                AddCandidate(grab, scope, candidates);
        }

        static void AddCandidate(
            XRGrabInteractable grab,
            CandidateScope scope,
            List<Candidate> candidates)
        {
            if (grab == null || candidates.Any(c => c.interactable == grab))
                return;
            candidates.Add(new Candidate
            {
                interactable = grab,
                scope = scope,
                hierarchyPath = GetHierarchyPath(grab.transform),
            });
        }

        static Result Resolved(Result result, Candidate candidate, string reason)
        {
            result.status = ResolveStatus.Resolved;
            result.canonicalTarget = candidate.gameObject;
            result.grabInteractable = candidate.interactable;
            result.message =
                $"{reason}\nCanonical Grab Target: {candidate.hierarchyPath} " +
                $"({candidate.interactable.GetType().Name}, {candidate.scope})";
            return result;
        }

        static bool TryResolveSetupHost(
            GameObject selectedObject,
            out GameObject setupHost,
            out Rigidbody existingRigidbody,
            out string error)
        {
            setupHost = selectedObject;
            error = null;
            existingRigidbody = selectedObject.GetComponent<Rigidbody>();
            if (existingRigidbody != null)
                return true;

            var parentRigidbody = selectedObject.GetComponentInParent<Rigidbody>();
            if (parentRigidbody != null)
            {
                existingRigidbody = parentRigidbody;
                setupHost = parentRigidbody.gameObject;
                return true;
            }

            var childRigidbodies = selectedObject
                .GetComponentsInChildren<Rigidbody>(true)
                .Where(r => r != null)
                .Distinct()
                .ToArray();
            if (childRigidbodies.Length == 1)
            {
                existingRigidbody = childRigidbodies[0];
                setupHost = existingRigidbody.gameObject;
                return true;
            }

            if (childRigidbodies.Length > 1)
            {
                error =
                    $"선택 대상 아래 Rigidbody 후보가 {childRigidbodies.Length}개여서 자동 구성 위치를 결정할 수 없습니다.";
                return false;
            }

            return true;
        }

        static List<Collider> CollectReusableColliders(GameObject selectedObject, GameObject setupHost)
        {
            var result = selectedObject
                .GetComponentsInChildren<Collider>(true)
                .Where(c => c != null)
                .Distinct()
                .ToList();
            if (result.Count == 0 && setupHost != selectedObject)
                result.AddRange(setupHost.GetComponents<Collider>().Where(c => c != null));
            return result.Distinct().ToList();
        }

        static void FitBoxColliderToRenderers(BoxCollider collider, GameObject selectedObject)
        {
            if (collider == null || selectedObject == null)
                return;

            var renderers = selectedObject.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0)
                return;

            var bounds = renderers[0].bounds;
            for (var i = 1; i < renderers.Length; i++)
                bounds.Encapsulate(renderers[i].bounds);

            var transform = collider.transform;
            var min = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
            var max = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
            for (var x = 0; x < 2; x++)
            for (var y = 0; y < 2; y++)
            for (var z = 0; z < 2; z++)
            {
                var world = new Vector3(
                    x == 0 ? bounds.min.x : bounds.max.x,
                    y == 0 ? bounds.min.y : bounds.max.y,
                    z == 0 ? bounds.min.z : bounds.max.z);
                var local = transform.InverseTransformPoint(world);
                min = Vector3.Min(min, local);
                max = Vector3.Max(max, local);
            }

            collider.center = (min + max) * 0.5f;
            collider.size = max - min;
        }

        static string BuildMultipleCandidateMessage(IReadOnlyList<Candidate> candidates)
        {
            var summary = new StringBuilder();
            summary.AppendLine($"XR Grab 후보가 {candidates.Count}개여서 자동 선택하지 않았습니다.");
            for (var i = 0; i < candidates.Count; i++)
            {
                var candidate = candidates[i];
                summary.AppendLine(
                    $"{i + 1}. [{candidate.scope}] {candidate.hierarchyPath} " +
                    $"({candidate.interactable.GetType().Name})");
            }
            summary.Append("아래 후보 목록에서 Canonical Grab Target을 직접 선택하세요.");
            return summary.ToString();
        }

        static SetupResult Failed(GameObject selectedObject, string message)
        {
            var result = new SetupResult
            {
                success = false,
                selectedObject = selectedObject,
                message = string.IsNullOrWhiteSpace(message)
                    ? "Target Grab 구성을 적용하지 못했습니다."
                    : message,
            };
            Debug.LogError($"[HandGrabTargetSetup] {result.message}", selectedObject);
            return result;
        }

        internal static string GetHierarchyPath(Transform transform)
        {
            return transform != null ? HandPoseCaptureService.GetHierarchyPath(transform) : "(없음)";
        }
    }
}
