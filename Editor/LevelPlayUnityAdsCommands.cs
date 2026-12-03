using System.Linq;
using System.Text;
using System.Threading.Tasks;

using UnityEditor;

namespace Wagenheimer.LevelPlayHelper.Editor
{
    /// <summary>
    /// Scriptable entry points for the Unity Ads check and setup, e.g. from the Unity CLI:
    /// <code>
    /// unity command script eval --code "return await Wagenheimer.LevelPlayHelper.Editor.LevelPlayUnityAdsCommands.CheckAsync();"
    /// unity command script eval --code "return await Wagenheimer.LevelPlayHelper.Editor.LevelPlayUnityAdsCommands.PlanAsync();"
    /// unity command script eval --code "return await Wagenheimer.LevelPlayHelper.Editor.LevelPlayUnityAdsCommands.SetupAsync();"
    /// </code>
    /// Credentials stay in EditorPrefs; nothing here prints them.
    /// </summary>
    public static class LevelPlayUnityAdsCommands
    {
        /// <summary>Re-fetches the account and returns the full checker report (App Keys, ad units, Unity Ads). Writes nothing.</summary>
        public static async Task<string> CheckAsync()
        {
            var helper = LevelPlayHelperLocator.FindPreferred();
            await LevelPlayAccountSync.SyncAsync(helper);
            return FormatReport(LevelPlayVerifier.Verify(helper != null ? new SerializedObject(helper) : null));
        }

        /// <summary>Dry run: what Set up Unity Ads would change. Writes nothing.</summary>
        public static async Task<string> PlanAsync()
        {
            var plan = await LevelPlayUnityAdsSetup.BuildPlanAsync(LevelPlayHelperLocator.FindPreferred());
            return (plan.HasChanges ? "DRY RUN - would apply:\n" : "DRY RUN - nothing to change:\n") + plan.Describe();
        }

        /// <summary>Plans, asks for confirmation in a dialog, then applies and re-fetches.</summary>
        public static Task<string> SetupAsync() =>
            LevelPlayUnityAdsSetup.RunInteractiveAsync(LevelPlayHelperLocator.FindPreferred());

        /// <summary>Re-checks the cached account data without fetching (useful after editing the cache in a test).</summary>
        public static string CheckCached()
        {
            var helper = LevelPlayHelperLocator.FindPreferred();
            return FormatReport(LevelPlayVerifier.Verify(helper != null ? new SerializedObject(helper) : null));
        }

        static string FormatReport(LevelPlayVerifier.Report report)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"{report.Errors} error(s), {report.Warnings} warning(s), {report.OkCount} ok");
            foreach (var finding in report.Findings.OrderByDescending(f => f.Level))
            {
                var tag = finding.Level == LevelPlayVerifier.Level.Error ? "ERROR"
                    : finding.Level == LevelPlayVerifier.Level.Warning ? "WARN " : "ok   ";
                sb.AppendLine(tag + " " + finding.Text);
            }
            return sb.ToString().TrimEnd();
        }
    }
}
