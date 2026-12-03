using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.Build;

namespace Wagenheimer.LevelPlayHelper.Editor
{
    /// <summary>
    /// Read-only account sync shared by the Ad Units tab, the Overview checklist and the Account tab:
    /// pulls the applications and their ad units, mediation instances and groups into <see cref="LevelPlayCloudCache"/>.
    /// Never creates or changes anything in the LevelPlay account.
    /// </summary>
    internal static class LevelPlayAccountSync
    {
        public static bool IsBusy { get; private set; }

        /// <summary>Raised on the main thread after every sync attempt (success or failure).</summary>
        public static event Action Synced;

        public static string LastError { get; private set; } = "";

        /// <summary>
        /// Fetches every application, then the ad units of the apps this game can use (the apps whose
        /// App Key is on the helper, or whose bundle id matches the Player Settings).
        /// </summary>
        public static async Task<bool> SyncAsync(LevelPlayHelper helper)
        {
            if (IsBusy) return false;
            if (!LevelPlayApiCredentials.HasCredentials)
            {
                LastError = "No LevelPlay API credentials on this machine.";
                Synced?.Invoke();
                return false;
            }

            IsBusy = true;
            LastError = "";
            try
            {
                var (result, list) = await LevelPlayApiClient.GetApplicationsAsync();
                if (!result.Ok)
                {
                    LastError = result.Error;
                    return false;
                }

                LevelPlayCloudCache.SetApps(list);

                var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var platform in new[] { "Android", "iOS" })
                {
                    var app = MatchApp(platform, helper);
                    if (app != null) wanted.Add(app.appKey);
                }

                foreach (var key in wanted)
                {
                    var error = await FetchAppDetailsAsync(key);
                    if (!string.IsNullOrEmpty(error)) LastError = error;
                }

                return string.IsNullOrEmpty(LastError);
            }
            catch (Exception e)
            {
                LastError = e.Message;
                return false;
            }
            finally
            {
                IsBusy = false;
                Synced?.Invoke();
            }
        }

        /// <summary>
        /// Fetches the ad units, mediation instances and mediation groups of one app into the cache.
        /// Returns the first error, or an empty string.
        /// </summary>
        public static async Task<string> FetchAppDetailsAsync(string appKey)
        {
            var error = "";
            LevelPlayCloudCache.ForgetDetails(appKey);

            var (unitsResult, units) = await LevelPlayApiClient.GetAdUnitsAsync(appKey);
            if (unitsResult.Ok) LevelPlayCloudCache.SetUnits(appKey, units);
            else error = unitsResult.Error;

            var (instancesResult, instances) = await LevelPlayApiClient.GetInstancesAsync(appKey);
            if (instancesResult.Ok) LevelPlayCloudCache.SetInstances(appKey, instances);
            else if (error.Length == 0) error = instancesResult.Error;

            var (groupsResult, groups) = await LevelPlayApiClient.GetGroupsAsync(appKey);
            if (groupsResult.Ok) LevelPlayCloudCache.SetGroups(appKey, groups);
            else if (error.Length == 0) error = groupsResult.Error;

            return error;
        }

        /// <summary>Account apps for one platform ("Android" or "iOS").</summary>
        public static List<LevelPlayApiClient.AppDto> AppsFor(string platform) =>
            LevelPlayCloudCache.Apps
                .Where(a => string.Equals(a.platform, platform, StringComparison.OrdinalIgnoreCase))
                .ToList();

        /// <summary>
        /// The account app this game uses on <paramref name="platform"/>: the one whose App Key is already on
        /// the helper wins, then the one whose bundle id matches the Player Settings, then the first one.
        /// </summary>
        public static LevelPlayApiClient.AppDto MatchApp(string platform, LevelPlayHelper helper)
        {
            var candidates = AppsFor(platform);
            if (candidates.Count == 0) return null;

            var key = HelperString(helper, PrefixFor(platform) + "AppKey");
            if (!string.IsNullOrEmpty(key))
            {
                var byKey = candidates.FirstOrDefault(a => string.Equals(a.appKey, key, StringComparison.OrdinalIgnoreCase));
                if (byKey != null) return byKey;
            }

            var bundle = BundleIdFor(platform);
            if (!string.IsNullOrEmpty(bundle))
            {
                var byBundle = candidates.FirstOrDefault(a => string.Equals(a.bundleId, bundle, StringComparison.OrdinalIgnoreCase));
                if (byBundle != null) return byBundle;
            }

            return candidates[0];
        }

        public static string PrefixFor(string platform) =>
            string.Equals(platform, "iOS", StringComparison.OrdinalIgnoreCase) ? "ios" : "android";

        public static string BundleIdFor(string platform)
        {
            try
            {
                return string.Equals(platform, "iOS", StringComparison.OrdinalIgnoreCase)
                    ? PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.iOS)
                    : PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Android);
            }
            catch
            {
                return "";
            }
        }

        /// <summary>The account ad unit for a format ("rewarded", "interstitial", "banner"), or null.</summary>
        public static LevelPlayApiClient.AdUnitDto UnitFor(LevelPlayApiClient.AppDto app, string format)
        {
            var units = app != null ? LevelPlayCloudCache.UnitsFor(app.appKey) : null;
            return units?.FirstOrDefault(u => string.Equals(u.adFormat, format, StringComparison.OrdinalIgnoreCase));
        }

        static string HelperString(LevelPlayHelper helper, string property)
        {
            if (helper == null) return "";
            using var so = new SerializedObject(helper);
            return so.FindProperty(property)?.stringValue ?? "";
        }
    }
}
