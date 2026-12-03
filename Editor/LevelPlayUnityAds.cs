using System;
using System.Collections.Generic;
using System.Linq;

namespace Wagenheimer.LevelPlayHelper.Editor
{
    /// <summary>
    /// The rules for running Unity Ads alongside ironSource, shared by the checker and the auto-setup:
    /// expected instance and placement names, where the Game ID lives on the helper, and what a
    /// valid Unity Ads Monetization Game ID looks like.
    /// </summary>
    internal static class LevelPlayUnityAds
    {
        public const string NetworkName = "unityAds";

        /// <summary>Formats that must be served by a Unity Ads bidding instance.</summary>
        public static readonly string[] Formats = { "rewarded", "interstitial" };

        public const string GameIdHelp =
            "Use Unity Cloud > Apps > <your app> > Monetization tab > Game ID (the same number shown beside the placements in " +
            "Monetization > Placements). NOT the 'MMP settings' Game ID under User Acquisition (8002xxxxx), NOT the Game ID in the " +
            "'Complete app integration' dialog, and NOT the Unity Cloud project ID (a UUID).";

        public const string PlacementsHelp =
            "Unity Cloud > Monetization > Placements > Create placement (one Rewarded and one Interstitial per platform)";

        public static string PlatformLabel(string prefix) =>
            string.Equals(prefix, "ios", StringComparison.OrdinalIgnoreCase) ? "iOS" : "Android";

        public static string Capitalize(string value) =>
            string.IsNullOrEmpty(value) ? value : char.ToUpperInvariant(value[0]) + value.Substring(1);

        /// <summary>BP_Rewarded_Android, BP_Interstitial_iOS, ...</summary>
        public static string ExpectedPlacement(string prefix, string format) =>
            $"BP_{Capitalize(format)}_{PlatformLabel(prefix)}";

        /// <summary>UnityAds_Rewarded, UnityAds_Interstitial.</summary>
        public static string ExpectedInstanceName(string format) => "UnityAds_" + Capitalize(format);

        /// <summary>Serialized field on LevelPlayHelper holding the expected Game ID.</summary>
        public static string GameIdProperty(string prefix) => prefix + "UnityAdsGameId";

        public static string AdUnitProperty(string prefix, string format) => prefix + Capitalize(format) + "AdUnitId";

        public static bool IsUnityAds(LevelPlayApiClient.InstanceDto instance) =>
            instance != null && string.Equals(instance.networkName, NetworkName, StringComparison.OrdinalIgnoreCase);

        public static bool IsIronSource(LevelPlayApiClient.InstanceDto instance) =>
            instance != null && string.Equals(instance.networkName, "ironSource", StringComparison.OrdinalIgnoreCase);

        public static bool InGroup(LevelPlayApiClient.GroupDto group, int instanceId) =>
            group?.instances != null && group.instances.Any(i => i.id == instanceId);

        /// <summary>Every mediation group of an ad unit (an ad unit can have several, e.g. country segments).</summary>
        public static List<LevelPlayApiClient.GroupDto> GroupsOf(IEnumerable<LevelPlayApiClient.GroupDto> groups, string adUnitId) =>
            (groups ?? Enumerable.Empty<LevelPlayApiClient.GroupDto>())
            .Where(g => string.Equals(g.mediationAdUnitId, adUnitId, StringComparison.OrdinalIgnoreCase))
            .ToList();

        /// <summary>
        /// The instance that represents a network for a format: one already in the ad unit's groups, then a bidder,
        /// then the first. The checker and the setup both use this, so they always look at the same instance.
        /// </summary>
        public static LevelPlayApiClient.InstanceDto Pick(IEnumerable<LevelPlayApiClient.InstanceDto> candidates,
            IReadOnlyCollection<LevelPlayApiClient.GroupDto> unitGroups)
        {
            var list = candidates.ToList();
            return list.FirstOrDefault(i => unitGroups.Any(g => InGroup(g, i.instanceId)))
                   ?? list.FirstOrDefault(i => i.isBidder)
                   ?? list.FirstOrDefault();
        }

        /// <summary>
        /// Null when <paramref name="value"/> looks like a Unity Ads Monetization Game ID, otherwise why it does not.
        /// The wrong values seen in practice: the Unity Cloud project UUID and the User Acquisition MMP Game ID.
        /// </summary>
        public static string DescribeGameIdProblem(string value)
        {
            var v = (value ?? "").Trim();
            if (v.Length == 0) return "is empty";

            if (Guid.TryParse(v, out _))
                return $"'{v}' is a UUID: that is the Unity Cloud PROJECT ID, not the Monetization Game ID";

            if (!v.All(c => c >= '0' && c <= '9'))
                return $"'{v}' is not a number: the Monetization Game ID is digits only";

            if (v.Length >= 9 && v.StartsWith("800", StringComparison.Ordinal))
                return $"'{v}' looks like the User Acquisition 'MMP settings' Game ID (8002xxxxx), not the Monetization Game ID";

            return null;
        }
    }
}
