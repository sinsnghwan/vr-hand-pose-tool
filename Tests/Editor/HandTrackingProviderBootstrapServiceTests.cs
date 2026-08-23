using NUnit.Framework;

namespace VRHandPoseTool.Editor.Tests
{
    public class HandTrackingProviderBootstrapServiceTests
    {
        [Test]
        public void ExistingWorkingProvider_IsPreservedWithoutOpenXrChanges()
        {
            var backend = new FakeBackend { HasWorkingHandProvider = true };
            var result = HandTrackingProviderBootstrapService.Ensure(backend);
            Assert.IsTrue(result.success, result.message);
            Assert.AreEqual(0, backend.installCalls);
            Assert.AreEqual(0, backend.configureCalls);
        }

        [Test]
        public void MissingProvider_InstallsOpenXr_ThenResumesAndConfigures()
        {
            var backend = new FakeBackend { IsSupportedTarget = true };
            var install = HandTrackingProviderBootstrapService.Ensure(backend);
            Assert.AreEqual(HandTrackingProviderBootstrapService.State.InstallingPackage, install.state);
            Assert.IsTrue(install.resumeRequired);
            Assert.AreEqual(1, backend.installCalls);

            backend.IsOpenXrPackageInstalled = true;
            backend.providerBecomesAvailableAfterConfigure = true;
            var resumed = HandTrackingProviderBootstrapService.Ensure(backend);
            Assert.IsTrue(resumed.success, resumed.message);
            Assert.IsTrue(resumed.changed);
            Assert.AreEqual(1, backend.configureCalls);
            Assert.AreEqual(1, backend.validateCalls);
        }

        [Test]
        public void InstalledOpenXr_RequiringReload_PersistsResumeState()
        {
            var backend = new FakeBackend
            {
                IsSupportedTarget = true,
                IsOpenXrPackageInstalled = true,
            };
            var result = HandTrackingProviderBootstrapService.Ensure(backend);
            Assert.AreEqual(HandTrackingProviderBootstrapService.State.ReloadRequired, result.state);
            Assert.IsTrue(result.resumeRequired);
            Assert.AreEqual(1, backend.configureCalls);
        }

        [Test]
        public void UnsupportedTarget_RequestsSingleApprovalFallback()
        {
            var result = HandTrackingProviderBootstrapService.Ensure(new FakeBackend());
            Assert.AreEqual(HandTrackingProviderBootstrapService.State.Unsupported, result.state);
            Assert.IsTrue(result.requiresApproval);
        }

        sealed class FakeBackend : HandTrackingProviderBootstrapService.IBackend
        {
            public bool HasWorkingHandProvider { get; set; }
            public bool IsSupportedTarget { get; set; }
            public bool IsOpenXrPackageInstalled { get; set; }
            public bool IsMetaQuestProject { get; set; }
            public bool providerBecomesAvailableAfterConfigure;
            public int installCalls;
            public int configureCalls;
            public int validateCalls;

            public bool InstallOpenXrPackage(out string error)
            {
                installCalls++;
                error = null;
                return true;
            }

            public bool ConfigureOpenXr(out bool changed, out string error)
            {
                configureCalls++;
                changed = true;
                error = null;
                return true;
            }

            public bool ValidateHandProvider(out string error)
            {
                validateCalls++;
                error = providerBecomesAvailableAfterConfigure ? null : "reload";
                return providerBecomesAvailableAfterConfigure;
            }
        }
    }
}
