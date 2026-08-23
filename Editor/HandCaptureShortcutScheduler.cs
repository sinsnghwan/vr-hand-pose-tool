using System;
using UnityEditor;

namespace VRHandPoseTool.Editor
{
    public enum HandCaptureSelection { Left, Right, Both }
    public enum HandCaptureDelay { Immediate = 0, ThreeSeconds = 3, FiveSeconds = 5, TenSeconds = 10 }

    public static class HandCaptureSelectionPolicy
    {
        public static HandSide[] GetSides(HandCaptureSelection selection) => selection switch
        {
            HandCaptureSelection.Left => new[] { HandSide.Left },
            HandCaptureSelection.Right => new[] { HandSide.Right },
            _ => new[] { HandSide.Left, HandSide.Right },
        };

        public static bool ShouldHandleShortcut(bool editingTextField) => !editingTextField;
    }

    /// <summary>단축키 예약의 시간·중복·취소 정책. Scene과 UI를 참조하지 않습니다.</summary>
    public sealed class HandCaptureShortcutScheduler
    {
        public bool IsPending { get; private set; }
        public HandCaptureSelection Selection { get; private set; }
        public double DueTime { get; private set; }
        public string CancelReason { get; private set; }

        public double RemainingSeconds(double now) => IsPending ? Math.Max(0d, DueTime - now) : 0d;

        public bool TrySchedule(HandCaptureSelection selection, HandCaptureDelay delay, double now, out string message)
        {
            if (IsPending)
            {
                message = "이미 촬영이 예약되어 있습니다. Esc로 취소한 뒤 다시 시도하세요.";
                return false;
            }
            Selection = selection;
            DueTime = now + (int)delay;
            IsPending = true;
            CancelReason = null;
            message = delay == HandCaptureDelay.Immediate ? "즉시 촬영" : $"{(int)delay}초 뒤 촬영 예약";
            return true;
        }

        public bool TryTakeDue(double now, out HandCaptureSelection selection)
        {
            selection = Selection;
            if (!IsPending || now < DueTime)
                return false;
            IsPending = false;
            return true;
        }

        public bool Cancel(string reason)
        {
            if (!IsPending)
                return false;
            IsPending = false;
            CancelReason = reason;
            return true;
        }
    }

    internal static class HandCaptureDelayPreferences
    {
        const string Prefix = "VRHandPoseTool.CaptureDelay.";
        public static HandCaptureDelay Load(HandCaptureSelection selection) =>
            (HandCaptureDelay)EditorPrefs.GetInt(Prefix + selection, Default(selection));
        public static void Save(HandCaptureSelection selection, HandCaptureDelay delay) =>
            EditorPrefs.SetInt(Prefix + selection, (int)delay);
        static int Default(HandCaptureSelection selection) =>
            selection == HandCaptureSelection.Both ? 5 : 0;
    }
}
