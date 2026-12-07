using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

using UnityEngine;

using Wagenheimer.LevelPlayHelper.TrackingBootstrap;

namespace Wagenheimer.LevelPlayHelper.Editor
{
    /// <summary>
    /// Stops an iOS build when <c>com.wagenheimer.tracking</c> is missing. Without it the helper still compiles,
    /// but the app would ship without the App Tracking Transparency alert, which App Review rejects for ad SDKs.
    /// Other platforms only get a warning. The install is started either way.
    /// </summary>
    internal sealed class TrackingBuildGuard : IPreprocessBuildWithReport
    {
        public int callbackOrder => -100;

        public void OnPreprocessBuild(BuildReport report)
        {
#if !LEVELPLAYHELPER_HAS_TRACKING
            TrackingPackageInstaller.EnsureInstalled(true);

            var message =
                $"[LevelPlayHelper] {TrackingPackageInstaller.PackageName} is not installed. It is being added now " +
                $"({TrackingPackageInstaller.GitUrl}); wait for Unity to resolve it, then open " +
                "Tools > Wagenheimer > Tracking > Tracking Checker and build again.";

            if (report.summary.platform == BuildTarget.iOS)
                throw new BuildFailedException(message);

            Debug.LogWarning(message);
#endif
        }
    }
}
