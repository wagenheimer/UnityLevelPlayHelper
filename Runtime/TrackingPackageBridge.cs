using System;

namespace Wagenheimer.LevelPlayHelper
{
    /// <summary>
    /// Automatic hand-off to <c>com.wagenheimer.tracking</c> when it is installed (detected by the
    /// asmdef versionDefine, no project code needed):
    /// <list type="bullet">
    /// <item><description>the tracking package is the single ATT owner, so the helper never sends its own request
    /// (its <c>requestAuthorization</c> flag is ignored);</description></item>
    /// <item><description><see cref="LevelPlayHelper.InitializationGate"/> waits for
    /// <c>TrackingConsent.IsResolved</c>, so <c>LevelPlay.Init()</c> runs after the ATT answer and the SDK
    /// reads the advertising identifier when the player allows it;</description></item>
    /// <item><description>the Info.plist purpose string is written by the tracking package only for builds that
    /// declare tracking (the free profile), never by the helper.</description></item>
    /// </list>
    /// Without the package every member is a no-op and the helper keeps its own ATT flow.
    /// </summary>
    public static class TrackingPackageBridge
    {
        private static bool installed;

        /// <summary>True when com.wagenheimer.tracking owns App Tracking Transparency in this project.</summary>
        public static bool OwnsAtt =>
#if WAGENHEIMER_TRACKING_PACKAGE
            true;
#else
            false;
#endif

        /// <summary>True when the tracking package has nothing left to wait for (or is not installed).</summary>
        public static bool IsResolved =>
#if WAGENHEIMER_TRACKING_PACKAGE
            !Wagenheimer.Tracking.TrackingConsent.IsRequired || Wagenheimer.Tracking.TrackingConsent.IsResolved;
#else
            true;
#endif

        /// <summary>
        /// Chains the tracking wait into <see cref="LevelPlayHelper.InitializationGate"/>, keeping any gate already
        /// installed (ConsentGate, project code). Idempotent.
        /// </summary>
        public static void InstallGate()
        {
            if (!OwnsAtt || installed)
                return;

            installed = true;
            Func<bool> previous = LevelPlayHelper.InitializationGate;
            LevelPlayHelper.InitializationGate = previous == null
                ? (Func<bool>)(() => IsResolved)
                : () => IsResolved && previous();
        }
    }
}
