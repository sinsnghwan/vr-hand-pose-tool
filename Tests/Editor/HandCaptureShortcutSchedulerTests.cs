using NUnit.Framework;
using VRHandPoseTool.Editor;

namespace VRHandPoseTool.Tests.Editor
{
    public class HandCaptureShortcutSchedulerTests
    {
        [TestCase(HandCaptureDelay.Immediate, 0)]
        [TestCase(HandCaptureDelay.ThreeSeconds, 3)]
        [TestCase(HandCaptureDelay.FiveSeconds, 5)]
        [TestCase(HandCaptureDelay.TenSeconds, 10)]
        public void Delay_UsesConfiguredSeconds(HandCaptureDelay delay, int seconds)
        {
            var scheduler = new HandCaptureShortcutScheduler();
            Assert.That(scheduler.TrySchedule(HandCaptureSelection.Left, delay, 10, out _), Is.True);
            Assert.That(scheduler.DueTime, Is.EqualTo(10 + seconds));
        }

        [Test]
        public void DuplicateRequest_IsBlocked()
        {
            var scheduler = new HandCaptureShortcutScheduler();
            scheduler.TrySchedule(HandCaptureSelection.Left, HandCaptureDelay.FiveSeconds, 0, out _);
            Assert.That(scheduler.TrySchedule(HandCaptureSelection.Right, HandCaptureDelay.Immediate, 1, out _), Is.False);
            Assert.That(scheduler.Selection, Is.EqualTo(HandCaptureSelection.Left));
        }

        [Test]
        public void Cancel_PreventsDueCapture()
        {
            var scheduler = new HandCaptureShortcutScheduler();
            scheduler.TrySchedule(HandCaptureSelection.Both, HandCaptureDelay.FiveSeconds, 0, out _);
            Assert.That(scheduler.Cancel("Esc"), Is.True);
            Assert.That(scheduler.TryTakeDue(10, out _), Is.False);
        }

        [TestCase(HandCaptureSelection.Left, HandSide.Left, 1)]
        [TestCase(HandCaptureSelection.Right, HandSide.Right, 1)]
        [TestCase(HandCaptureSelection.Both, HandSide.Left, 2)]
        public void Selection_MapsToExpectedSides(HandCaptureSelection selection, HandSide first, int count)
        {
            var sides = HandCaptureSelectionPolicy.GetSides(selection);
            Assert.That(sides, Has.Length.EqualTo(count));
            Assert.That(sides[0], Is.EqualTo(first));
        }

        [Test]
        public void EditingTextField_BlocksShortcut()
        {
            Assert.That(HandCaptureSelectionPolicy.ShouldHandleShortcut(true), Is.False);
            Assert.That(HandCaptureSelectionPolicy.ShouldHandleShortcut(false), Is.True);
        }
    }
}
