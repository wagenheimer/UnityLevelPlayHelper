using System;
using System.Collections.Generic;
using System.Linq;

using UnityEditor;

namespace Wagenheimer.LevelPlayHelper.Editor
{
    /// <summary>
    /// Unity Ads half of the verification: every rewarded/interstitial ad unit must be served by a live
    /// Unity Ads bidding instance that uses the Monetization Game ID and the BP_* placement, and that
    /// sits in the ad unit's mediation group. A wrong Game ID never errors at runtime - Unity Ads just
    /// never fills - so these are reported as errors, loudly.
    /// </summary>
    internal static partial class LevelPlayVerifier
    {
        static void VerifyUnityAds(Report report, SerializedObject helper, string label, string prefix, LevelPlayApiClient.AppDto app)
        {
            void Add(Level level, string format, string text) =>
                report.Findings.Add(new Finding { Level = level, Platform = label, Format = format, Text = text, UnityAds = true });

            var expectedGameId = GetString(helper, LevelPlayUnityAds.GameIdProperty(prefix)).Trim();
            if (expectedGameId.Length == 0)
            {
                Add(Level.Warning, "", $"{label}: no Unity Ads Game ID on the prefab, so the one in the dashboard cannot be confirmed. " +
                                       $"Set it in Ad Units > {label} > Unity Ads Game ID. {LevelPlayUnityAds.GameIdHelp}");
            }
            else
            {
                var localProblem = LevelPlayUnityAds.DescribeGameIdProblem(expectedGameId);
                if (localProblem != null)
                {
                    Add(Level.Error, "", $"{label}: the Unity Ads Game ID on the prefab {localProblem}. {LevelPlayUnityAds.GameIdHelp}");
                    expectedGameId = "";
                }
            }

            var instances = LevelPlayCloudCache.InstancesFor(app.appKey);
            if (instances == null)
            {
                Add(Level.Warning, "", $"{label}: mediation instances of {app.appName} were not loaded - Unity Ads cannot be checked. Press Load from account.");
                return;
            }

            var unityAds = instances.Where(LevelPlayUnityAds.IsUnityAds).ToList();
            VerifyUnityAdsGameId(unityAds, expectedGameId, label, Add);

            var groups = LevelPlayCloudCache.GroupsFor(app.appKey);
            if (groups == null)
                Add(Level.Warning, "", $"{label}: mediation groups of {app.appName} were not loaded - group membership cannot be checked.");

            foreach (var format in LevelPlayUnityAds.Formats)
            {
                var adUnitId = GetString(helper, FormatProperty(prefix, format));
                if (string.IsNullOrEmpty(adUnitId)) continue;

                var unitGroups = LevelPlayUnityAds.GroupsOf(groups, adUnitId);
                VerifyUnityAdsInstance(unityAds, unitGroups, label, prefix, format, Add);
                if (groups != null) VerifyIronSourceInGroups(instances, unitGroups, label, format, Add);
            }

            if (groups != null)
                VerifyGroups(helper, groups, label, prefix, Add);
        }

        /// <summary>The app-level Game ID: one value shared by every Unity Ads instance of the app.</summary>
        static void VerifyUnityAdsGameId(List<LevelPlayApiClient.InstanceDto> unityAds, string expectedGameId, string label,
            Action<Level, string, string> add)
        {
            if (unityAds.Count == 0) return; // reported per format

            var configs = unityAds.Select(i => (i.appConfig1 ?? "").Trim()).Distinct().ToList();
            if (configs.Count > 1)
                add(Level.Error, "", $"{label}: the Unity Ads instances use DIFFERENT Game IDs ({string.Join(", ", configs)}); LevelPlay needs one per app. Press Set up Unity Ads.");

            var healthy = configs.Count == 1;
            foreach (var config in configs)
            {
                var problem = LevelPlayUnityAds.DescribeGameIdProblem(config);
                if (problem != null)
                {
                    healthy = false;
                    add(Level.Error, "", $"{label}: WRONG UNITY ADS GAME ID in the LevelPlay dashboard - it {problem}. Unity Ads never fills with it. " +
                                         $"Set the right one on the prefab and press Set up Unity Ads. {LevelPlayUnityAds.GameIdHelp}");
                }
                else if (expectedGameId.Length > 0 && !string.Equals(config, expectedGameId, StringComparison.Ordinal))
                {
                    healthy = false;
                    add(Level.Error, "", $"{label}: WRONG UNITY ADS GAME ID - the LevelPlay dashboard has {config}, the prefab expects {expectedGameId}. " +
                                         "Press Set up Unity Ads to correct the dashboard (or fix the prefab if it is the prefab that is wrong).");
                }
            }

            if (healthy)
                add(Level.Ok, "", expectedGameId.Length > 0
                    ? $"{label}: Unity Ads Game ID {configs[0]} in the dashboard matches the prefab."
                    : $"{label}: Unity Ads Game ID {configs[0]} in the dashboard looks like a Monetization Game ID.");
        }

        static void VerifyUnityAdsInstance(List<LevelPlayApiClient.InstanceDto> unityAds, List<LevelPlayApiClient.GroupDto> unitGroups,
            string label, string prefix, string format, Action<Level, string, string> add)
        {
            var placement = LevelPlayUnityAds.ExpectedPlacement(prefix, format);
            var candidates = unityAds.Where(i => string.Equals(i.adFormat, format, StringComparison.OrdinalIgnoreCase)).ToList();

            if (candidates.Count == 0)
            {
                add(Level.Error, format, $"{label} {format}: NO Unity Ads instance - only ironSource serves this ad unit. Press Set up Unity Ads " +
                                         $"(the {placement} placement must exist in {LevelPlayUnityAds.PlacementsHelp}).");
                return;
            }

            var instance = LevelPlayUnityAds.Pick(candidates, unitGroups);
            var problems = new List<string>();

            if (!instance.isLive)
                problems.Add("is NOT live");

            if (!string.Equals((instance.instanceConfig1 ?? "").Trim(), placement, StringComparison.Ordinal))
                problems.Add($"uses placement '{instance.instanceConfig1}', expected '{placement}' (create it in {LevelPlayUnityAds.PlacementsHelp} if missing)");

            foreach (var group in unitGroups.Where(g => !LevelPlayUnityAds.InGroup(g, instance.instanceId)))
                problems.Add($"is not in the ad unit's mediation group '{group.groupName}' ({group.groupId}), so it gets no traffic there");

            if (problems.Count > 0)
            {
                add(Level.Error, format, $"{label} {format}: Unity Ads instance {instance.instanceName} ({instance.instanceId}) " +
                                         string.Join("; ", problems) + ". Press Set up Unity Ads.");
                return;
            }

            add(Level.Ok, format, unitGroups.Count > 0
                ? $"{label} {format}: Unity Ads {instance.instanceName} is live, placement {placement}, in group(s) {string.Join(", ", unitGroups.Select(g => $"'{g.groupName}'"))}."
                : $"{label} {format}: Unity Ads {instance.instanceName} is live, placement {placement}.");
        }

        /// <summary>ironSource always runs alongside Unity Ads: its instance must be in every group of the ad unit too.</summary>
        static void VerifyIronSourceInGroups(List<LevelPlayApiClient.InstanceDto> instances, List<LevelPlayApiClient.GroupDto> unitGroups,
            string label, string format, Action<Level, string, string> add)
        {
            var candidates = instances.Where(i => LevelPlayUnityAds.IsIronSource(i) &&
                                                  string.Equals(i.adFormat, format, StringComparison.OrdinalIgnoreCase)).ToList();
            if (candidates.Count == 0)
            {
                add(Level.Error, format, $"{label} {format}: no ironSource instance for this format.");
                return;
            }

            var ironSource = LevelPlayUnityAds.Pick(candidates, unitGroups);
            foreach (var group in unitGroups.Where(g => g.instances != null && g.instances.Length > 0 && !LevelPlayUnityAds.InGroup(g, ironSource.instanceId)))
                add(Level.Error, format, $"{label} {format}: ironSource {ironSource.instanceName} ({ironSource.instanceId}) is not in mediation group " +
                                         $"'{group.groupName}' ({group.groupId}). Press Set up Unity Ads.");
        }

        /// <summary>Every ad unit the prefab uses needs a mediation group, and a group without instances cannot fill.</summary>
        static void VerifyGroups(SerializedObject helper, List<LevelPlayApiClient.GroupDto> groups, string label, string prefix,
            Action<Level, string, string> add)
        {
            foreach (var format in Formats)
            {
                var adUnitId = GetString(helper, FormatProperty(prefix, format));
                if (string.IsNullOrEmpty(adUnitId)) continue;

                // Banners are not part of the Unity Ads setup; a problem there is a warning, not an error.
                var level = LevelPlayUnityAds.Formats.Contains(format) ? Level.Error : Level.Warning;
                var unitGroups = groups.Where(g => string.Equals(g.mediationAdUnitId, adUnitId, StringComparison.OrdinalIgnoreCase)).ToList();

                if (unitGroups.Count == 0)
                {
                    add(level, format, $"{label} {format}: the ad unit {Mask(adUnitId)} has no mediation group - nothing can serve it.");
                    continue;
                }

                foreach (var group in unitGroups.Where(g => g.instances == null || g.instances.Length == 0))
                {
                    add(level, format, $"{label} {format}: mediation group '{group.groupName}' ({group.groupId}) has NO instances - the ad unit cannot fill." +
                                       (level == Level.Error ? " Press Set up Unity Ads." : " If the game shows this format, add the ironSource bidding instance to the group in the dashboard."));
                }
            }
        }
    }
}
