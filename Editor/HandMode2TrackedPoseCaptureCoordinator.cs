using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using VRHandPoseTool;

namespace VRHandPoseTool.Editor
{
    /// <summary>
    /// F8과 마우스 캡처가 공유하는 한 프레임 양손/한 손 저장 정책입니다.
    /// 감지되지 않은 반대 손은 실패로 계산하지 않습니다.
    /// </summary>
    internal static class HandMode2TrackedPoseCaptureCoordinator
    {
        internal struct BatchResult
        {
            public bool success;
            public bool pendingBlocked;
            public int detectedCount;
            public int successCount;
            public int failureCount;
            public HandGrabPoseRecord leftRecord;
            public HandGrabPoseRecord rightRecord;
            public List<string> savedPaths;
            public string message;
        }

        internal static BatchResult Capture(
            GameObject canonicalTarget,
            Transform leftTrackingRoot,
            Transform rightTrackingRoot,
            bool hasPendingApply,
            Func<HandSide, Transform, GameObject, HandGrabPoseCaptureService.Readiness> readinessEvaluator,
            Func<HandSide, Transform, GameObject, HandGrabPoseCaptureService.CaptureResult> capture)
        {
            var result = new BatchResult { savedPaths = new List<string>() };
            if (canonicalTarget == null)
            {
                result.message = "Canonical Grab Target이 지정되지 않아 Pose를 저장하지 않았습니다.";
                return result;
            }

            if (hasPendingApply)
            {
                result.pendingBlocked = true;
                result.message =
                    "이미 적용 대기 중인 Grab Pose Record가 있어 중복 저장을 차단했습니다.\n" +
                    "Play Mode를 종료해 Pending Binding 적용을 완료하거나, ④ 단계에서 적용 대기를 확인·정리한 뒤 다시 저장하세요.";
                return result;
            }

            if (readinessEvaluator == null || capture == null)
            {
                result.message = "캡처 서비스가 준비되지 않았습니다.";
                return result;
            }

            var requests = new[]
            {
                (side: HandSide.Left, root: leftTrackingRoot),
                (side: HandSide.Right, root: rightTrackingRoot),
            };
            var summary = new StringBuilder();
            foreach (var request in requests)
            {
                if (request.root == null)
                    continue;

                result.detectedCount++;
                var readiness = readinessEvaluator(request.side, request.root, canonicalTarget);
                if (!readiness.canCapture)
                {
                    result.failureCount++;
                    summary.AppendLine($"[{HandSideUtility.GetLabel(request.side)}] 캡처 조건 미충족");
                    if (readiness.blockers != null)
                        foreach (var blocker in readiness.blockers)
                            summary.AppendLine("• " + blocker);
                    summary.AppendLine();
                    continue;
                }

                // 두 손 호출은 같은 Editor 이벤트에서 연속 실행되어 동일 Unity 프레임 Pose를 사용합니다.
                var captured = capture(request.side, request.root, canonicalTarget);
                if (captured.success)
                {
                    result.successCount++;
                    if (request.side == HandSide.Left)
                        result.leftRecord = captured.saveResult.asset;
                    else
                        result.rightRecord = captured.saveResult.asset;
                    result.savedPaths.Add(
                        $"{HandSideUtility.GetLabel(request.side)}: {captured.saveResult.assetPath}");
                    summary.AppendLine($"[{HandSideUtility.GetLabel(request.side)}] 저장 완료");
                    summary.AppendLine(captured.message);
                }
                else
                {
                    result.failureCount++;
                    summary.AppendLine($"[{HandSideUtility.GetLabel(request.side)}] 저장 실패");
                    summary.AppendLine(captured.message);
                    if (captured.errors != null)
                        foreach (var error in captured.errors)
                            summary.AppendLine("• " + error);
                }
                summary.AppendLine();
            }

            if (result.detectedCount == 0)
            {
                result.message =
                    "현재 유효하게 추적되는 손이 없습니다. 손을 카메라 앞에 보인 뒤 다시 탐색하세요.";
                return result;
            }

            summary.AppendLine(
                $"Target: {canonicalTarget.name}\n" +
                $"한 번의 캡처 결과: 성공 {result.successCount}손 / 실패 {result.failureCount}손");
            result.success = result.successCount > 0;
            result.message = summary.ToString().TrimEnd();
            return result;
        }
    }

    internal static class HandMode2ConfiguredSideEvaluator
    {
        internal struct Result
        {
            public int configuredSideCount;
            public bool allConfiguredSidesComplete;
            public bool complete;
        }

        internal static Result Evaluate(
            HandGrabPoseBinding binding,
            Func<HandSide, bool> isConfiguredSideComplete)
        {
            var result = new Result { allConfiguredSidesComplete = true };
            if (binding == null || isConfiguredSideComplete == null)
            {
                result.allConfiguredSidesComplete = false;
                return result;
            }

            foreach (var handSide in new[] { HandSide.Left, HandSide.Right })
            {
                if (binding.GetRecord(handSide) == null)
                    continue;
                result.configuredSideCount++;
                result.allConfiguredSidesComplete &= isConfiguredSideComplete(handSide);
            }

            result.complete = result.configuredSideCount > 0 && result.allConfiguredSidesComplete;
            return result;
        }
    }
}
