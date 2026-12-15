using System.Text;

using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

using UnityEngine;

namespace Wagenheimer.LevelPlayHelper.Editor
{
    /// <summary>
    /// Stops Android and iOS builds when the project does not follow the mandatory startup sequence
    /// (ConsentGate through the coordinator, ATT after it, no legacy privacy dialog, no manual consent calls).
    /// The message lists every problem with the exact fix, so a person or an AI agent can repair it without
    /// opening the checker. Other platforms (desktop, Steam) never show ad consent and are not blocked.
    /// </summary>
    internal sealed class StartupSequenceBuildGuard : IPreprocessBuildWithReport
    {
        public int callbackOrder => -90;

        public void OnPreprocessBuild(BuildReport report)
        {
            var platform = report.summary.platform;
            if (platform != BuildTarget.Android && platform != BuildTarget.iOS)
                return;

            var findings = StartupSequenceAudit.Run();
            foreach (var finding in findings)
            {
                if (finding.Severity == StartupSeverity.Warning)
                    Debug.LogWarning(Describe(finding));
            }

            if (!StartupSequenceAudit.HasFailure(findings))
                return;

            var message = new StringBuilder();
            message.AppendLine("[LevelPlayHelper] BUILD BLOCKED: the startup sequence (consent -> ATT -> game) is not set up correctly.");
            foreach (var finding in findings)
            {
                if (finding.Severity == StartupSeverity.Fail)
                    message.AppendLine().AppendLine(Describe(finding));
            }

            message.AppendLine().Append("Fix it with Tools > Wagenheimer > LevelPlay > Setup Checker, or follow HOW TO FIX above. Rules: ")
                .Append("Packages/com.wagenheimer.levelplayhelper/docs/STARTUP_SEQUENCE.md");

            Debug.LogError(message.ToString());
            throw new BuildFailedException(message.ToString());
        }

        internal static string Describe(StartupFinding finding)
        {
            var text = new StringBuilder();
            text.Append("[").Append(finding.Severity.ToString().ToUpperInvariant()).Append("] ").AppendLine(finding.Title);
            text.Append("  WHY: ").AppendLine(finding.Detail);
            if (!string.IsNullOrEmpty(finding.HowToFix))
                text.Append("  HOW TO FIX: ").AppendLine(finding.HowToFix);

            foreach (var file in finding.Files)
                text.Append("  FILE: ").AppendLine(file);

            return text.ToString().TrimEnd();
        }
    }
}
