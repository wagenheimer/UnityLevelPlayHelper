using System.Globalization;

using Sentry;
using Sentry.Unity;

using UnityEngine;
using UnityEngine.Scripting;

[assembly: AlwaysLinkAssembly]

namespace Wagenheimer.LevelPlayHelper
{
    /// <summary>
    /// Sends <see cref="LevelPlayHelper.OnInitProblem"/> to Sentry with the cause as a tag and as the grouping key, so
    /// "an ad blocker is on" and "the SDK is stuck" are separate issues instead of one vague "callback missing".
    ///
    /// Compiled only when io.sentry.unity 4 or newer is in the project. Define LEVELPLAYHELPER_DISABLE_SENTRY to leave it out.
    /// Adds nothing that identifies the player: see <see cref="LevelPlayInitReport"/> for the fields.
    /// </summary>
    [Preserve]
    internal static class LevelPlaySentryReporter
    {
        // AlwaysLinkAssembly + Preserve: no game code references this assembly, and stripping would drop it.
        [Preserve]
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Install()
        {
            // Remove first: without a domain reload the static event survives from the previous Play session.
            LevelPlayHelper.OnInitProblem -= Send;
            LevelPlayHelper.OnInitProblem += Send;
            LevelPlayHelper.CrashReporterReady = () => SentrySdk.IsEnabled;
        }

        private static void Send(LevelPlayInitReport report)
        {
            if (!SentrySdk.IsEnabled)
                return;

            SentrySdk.CaptureMessage("LevelPlay did not start: " + report.Summary, scope =>
            {
                scope.SetFingerprint(new[] { "levelplay-init", report.Problem.ToString() });
                scope.SetTag("ads.init_problem", report.Problem.ToString());
                scope.SetTag("ads.network", report.Reachability.ToString());
                scope.SetTag("ads.levelplay", report.PluginVersion ?? "unknown");
                scope.SetTag("ads.init_error", report.ErrorCode.ToString(CultureInfo.InvariantCulture));
                scope.SetExtra("ads.connection_check", report.ConnectionDetail);
                scope.SetExtra("ads.init_calls", report.InitCalls);
                scope.SetExtra("ads.waited_seconds", Mathf.RoundToInt(report.WaitedSeconds));
            }, report.IsError ? SentryLevel.Error : SentryLevel.Warning);
        }
    }
}
