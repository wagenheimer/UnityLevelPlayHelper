using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace Wagenheimer.LevelPlayHelper.Editor
{
    /// <summary>
    /// Part of <see cref="StartupSequenceAudit"/>: checks the build profiles of <c>com.wagenheimer.buildpipeline</c>
    /// (<c>ProjectBuildConfig.asset</c>) against <c>LEVELPLAYHELPER_NO_ADS</c>. A paid Android/iOS edition that keeps this
    /// package installed must define it, or it runs the consent/ATT sequence of the Free edition (an error after 20 s and,
    /// on iOS, ATT waiting in the queue). A Free edition must not define it, or it never asks for consent.
    /// Reads the asset as text, so it also works without the BuildPipeline assembly and in batch mode.
    /// </summary>
    internal static class StartupPaidEditionAudit
    {
        internal const string NoAdsDefine = "LEVELPLAYHELPER_NO_ADS";

        private const string RulesDoc = "Packages/com.wagenheimer.levelplayhelper/docs/STARTUP_SEQUENCE.md";

        // BuildPipeline's platform enum: 2 = Android, 3 = iOS.
        private const int AndroidPlatform = 2;
        private const int IosPlatform = 3;

        private static readonly Regex ProfileStart = new Regex(@"^  - id: *(\S+)\s*$", RegexOptions.Multiline | RegexOptions.Compiled);
        private static readonly Regex IntField = new Regex(@"^    (platform|isFullGame): *(\d+)\s*$", RegexOptions.Multiline | RegexOptions.Compiled);
        private static readonly Regex DefineItem = new Regex(@"^    - *'?([^'\r\n]+?)'?\s*$", RegexOptions.Multiline | RegexOptions.Compiled);

        internal static void Check(List<StartupFinding> findings)
        {
            foreach (var path in Directory.EnumerateFiles("Assets", "ProjectBuildConfig.asset", SearchOption.AllDirectories))
            {
                string text;
                try { text = File.ReadAllText(path); }
                catch (IOException) { continue; }

                CheckConfig(findings, path.Replace('\\', '/'), text);
            }
        }

        private static void CheckConfig(List<StartupFinding> findings, string path, string text)
        {
            var paidWithout = new List<string>();
            var freeWith = new List<string>();
            var paidCount = 0;

            foreach (var profile in ReadProfiles(text))
            {
                if (profile.Platform != AndroidPlatform && profile.Platform != IosPlatform)
                    continue;

                if (profile.IsFullGame)
                {
                    paidCount++;
                    if (!profile.DefinesNoAds)
                        paidWithout.Add(profile.Id);
                }
                else if (profile.DefinesNoAds)
                {
                    freeWith.Add(profile.Id);
                }
            }

            if (freeWith.Count > 0)
            {
                var finding = new StartupFinding
                {
                    Id = "free-no-ads",
                    Severity = StartupSeverity.Fail,
                    Title = "A Free mobile profile defines " + NoAdsDefine + ": " + string.Join(", ", freeWith),
                    Detail = NoAdsDefine + " turns the consent step off. A Free edition built with it never asks for consent, " +
                             "so ads stay closed (or, worse, run without an answer if the game bypasses the gate).",
                    HowToFix = "In " + path + " remove " + NoAdsDefine + " from these profiles' scriptingDefines and add '!" +
                               NoAdsDefine + "' instead, so switching from a paid profile also removes it. See " + RulesDoc + "."
                };
                finding.Files.Add(path);
                findings.Add(finding);
            }

            if (paidWithout.Count > 0)
            {
                var finding = new StartupFinding
                {
                    Id = "paid-no-ads-define",
                    Severity = StartupSeverity.Warning,
                    Title = "Paid mobile profile(s) without " + NoAdsDefine + ": " + string.Join(", ", paidWithout),
                    Detail = "These Android/iOS profiles are marked isFullGame. If the paid edition shows no ads, it still runs the " +
                             "Free startup sequence: no ConsentGate is created, so it logs 'No ConsentGate found' after 20 s and, on iOS, " +
                             "the ATT step waits in the queue. If this paid edition does show ads, ignore this warning.",
                    HowToFix = "In " + path + " add " + NoAdsDefine + " to the scriptingDefines of each listed profile and '!" + NoAdsDefine +
                               "' to the Free profiles. With BuildPipeline's define registry, also declare it in gameDefines " +
                               "(requiredWhen: full, forbiddenWhen: free). Then make sure the Full build does not initialize LevelPlay. See " +
                               RulesDoc + " section 'Builds without ads'."
                };
                finding.Files.Add(path);
                findings.Add(finding);
            }
            else if (paidCount > 0 && freeWith.Count == 0)
            {
                findings.Add(new StartupFinding
                {
                    Id = "paid-no-ads-ok",
                    Severity = StartupSeverity.Pass,
                    Title = "Paid mobile profiles define " + NoAdsDefine,
                    Detail = paidCount + " paid Android/iOS profile(s) skip the consent/ATT sequence."
                });
            }
        }

        private static IEnumerable<Profile> ReadProfiles(string text)
        {
            var starts = ProfileStart.Matches(text);
            for (var i = 0; i < starts.Count; i++)
            {
                var from = starts[i].Index;
                var to = i + 1 < starts.Count ? starts[i + 1].Index : text.Length;
                var block = text.Substring(from, to - from);

                // The last profile runs into the next top-level key (definePresets, gameDefines...): cut there.
                var nextKey = Regex.Match(block.Substring(starts[i].Length), @"^  [A-Za-z]", RegexOptions.Multiline);
                if (nextKey.Success)
                    block = block.Substring(0, starts[i].Length + nextKey.Index);

                var profile = new Profile { Id = starts[i].Groups[1].Value, Platform = -1 };
                foreach (Match field in IntField.Matches(block))
                {
                    var value = int.Parse(field.Groups[2].Value);
                    if (field.Groups[1].Value == "platform") profile.Platform = value;
                    else profile.IsFullGame = value == 1;
                }

                foreach (Match item in DefineItem.Matches(block))
                {
                    if (item.Groups[1].Value.Trim() == NoAdsDefine)
                        profile.DefinesNoAds = true;
                }

                yield return profile;
            }
        }

        private struct Profile
        {
            public string Id;
            public int Platform;
            public bool IsFullGame;
            public bool DefinesNoAds;
        }
    }
}
