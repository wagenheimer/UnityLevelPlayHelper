using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

using UnityEditor;
using UnityEngine;

namespace Wagenheimer.LevelPlayHelper.Editor
{
    /// <summary>
    /// One-click Unity Ads setup for the apps on the helper. Plans, asks, then applies:
    /// <list type="number">
    /// <item>PUT the Game ID on EVERY Unity Ads instance of the app in one request (LevelPlay demands the same
    /// app config on all instances of a network, ERR-1401), plus isLive / placement fixes;</item>
    /// <item>POST the missing Unity Ads bidding instances (UnityAds_Rewarded / UnityAds_Interstitial, BP_* placements);</item>
    /// <item>PUT the mediation groups so they hold ironSource + Unity Ads. The instances array REPLACES the group
    /// list, so the ids already there are always resent.</item>
    /// </list>
    /// It cannot create Unity Cloud placements: those are made in Unity Cloud > Monetization > Placements.
    /// </summary>
    internal static class LevelPlayUnityAdsSetup
    {
        internal sealed class AppPlan
        {
            public string Label = "";
            public string Prefix = "";
            public string AppKey = "";
            public string AppName = "";
            public string GameId = "";
            /// <summary>Why nothing can be done for this app (e.g. no valid Game ID on the prefab).</summary>
            public string Blocked;
            public readonly Dictionary<string, string> AdUnitIds = new Dictionary<string, string>();
            public readonly Dictionary<int, Dictionary<string, object>> InstanceUpdates = new Dictionary<int, Dictionary<string, object>>();
            public readonly List<string> CreateFormats = new List<string>();
            public readonly List<GroupChange> GroupChanges = new List<GroupChange>();
            public readonly List<string> Changes = new List<string>();
            public readonly List<string> Notes = new List<string>();

            public bool HasChanges => InstanceUpdates.Count > 0 || CreateFormats.Count > 0 || GroupChanges.Count > 0;
        }

        internal sealed class GroupChange
        {
            public int GroupId;
            public string GroupName = "";
            public string Format = "";
            public readonly List<int> Ids = new List<int>();
            public readonly List<string> Added = new List<string>();
        }

        internal sealed class Plan
        {
            public readonly List<AppPlan> Apps = new List<AppPlan>();
            public string Error = "";

            public bool HasChanges => Apps.Any(a => a.HasChanges);

            public string Describe()
            {
                var sb = new StringBuilder();
                if (!string.IsNullOrEmpty(Error)) sb.AppendLine("ERROR: " + Error);

                foreach (var app in Apps)
                {
                    sb.AppendLine($"{app.Label} - {app.AppName} ({app.AppKey}), Game ID {(string.IsNullOrEmpty(app.GameId) ? "-" : app.GameId)}:");
                    if (!string.IsNullOrEmpty(app.Blocked)) sb.AppendLine("  BLOCKED: " + app.Blocked);
                    foreach (var change in app.Changes) sb.AppendLine("  • " + change);
                    if (string.IsNullOrEmpty(app.Blocked) && !app.HasChanges) sb.AppendLine("  nothing to change");
                    foreach (var note in app.Notes) sb.AppendLine("  note: " + note);
                }

                return sb.ToString().TrimEnd();
            }
        }

        // ------------------------------------------------------------------ entry points

        /// <summary>True while a setup run is planning or writing; a second run is refused.</summary>
        public static bool IsBusy { get; private set; }

        /// <summary>Fetches fresh account data and shows the plan; applies it only after the user confirms.</summary>
        public static async Task<string> RunInteractiveAsync(UnityEngine.Object helper, Action<string> log = null)
        {
            if (IsBusy)
            {
                Report(log, "Set up Unity Ads is already running - wait for it to finish.");
                return "Already running.";
            }

            IsBusy = true;
            try
            {
                return await RunInteractiveCoreAsync(helper, log);
            }
            catch (Exception e)
            {
                Report(log, "Set up Unity Ads failed: " + e.Message);
                return "Failed: " + e.Message;
            }
            finally
            {
                IsBusy = false;
            }
        }

        static async Task<string> RunInteractiveCoreAsync(UnityEngine.Object helper, Action<string> log)
        {
            var plan = await BuildPlanAsync(helper);
            var text = plan.Describe();
            Report(log, "Unity Ads setup plan:\n" + text);

            if (!plan.HasChanges)
            {
                EditorUtility.DisplayDialog("Set up Unity Ads", "Nothing to change.\n\n" + text, "OK");
                return text;
            }

            if (!EditorUtility.DisplayDialog("Set up Unity Ads",
                    "These changes will be written to your LevelPlay account:\n\n" + text +
                    "\n\nThe BP_* placements must exist in " + LevelPlayUnityAds.PlacementsHelp + ".",
                    "Apply", "Cancel"))
            {
                Report(log, "Unity Ads setup cancelled - nothing was written.");
                return text + "\n\nCancelled.";
            }

            return text + "\n\n" + await ApplyAsync(plan, log);
        }

        /// <summary>Reads the helper and fetches the account state, then works out what is missing. Writes nothing.</summary>
        public static async Task<Plan> BuildPlanAsync(UnityEngine.Object helper)
        {
            var plan = new Plan();
            if (helper == null)
            {
                plan.Error = "No LevelPlayHelper found in the project.";
                return plan;
            }

            // Read the prefab on the main thread before any await.
            var apps = new List<AppPlan>();
            using (var so = new SerializedObject(helper))
            {
                foreach (var prefix in new[] { "android", "ios" })
                {
                    var app = new AppPlan
                    {
                        Prefix = prefix,
                        Label = LevelPlayUnityAds.PlatformLabel(prefix),
                        AppKey = (so.FindProperty(prefix + "AppKey")?.stringValue ?? "").Trim(),
                        GameId = (so.FindProperty(LevelPlayUnityAds.GameIdProperty(prefix))?.stringValue ?? "").Trim()
                    };
                    foreach (var format in LevelPlayUnityAds.Formats)
                        app.AdUnitIds[format] = (so.FindProperty(LevelPlayUnityAds.AdUnitProperty(prefix, format))?.stringValue ?? "").Trim();
                    if (app.AppKey.Length > 0) apps.Add(app);
                }
            }

            if (!LevelPlayApiCredentials.HasCredentials)
            {
                plan.Error = "No LevelPlay API credentials on this machine.";
                return plan;
            }

            if (!LevelPlayCloudCache.HasData)
            {
                var (result, list) = await LevelPlayApiClient.GetApplicationsAsync();
                if (!result.Ok)
                {
                    plan.Error = "Could not load the applications: " + result.Error;
                    return plan;
                }
                LevelPlayCloudCache.SetApps(list);
            }

            foreach (var app in apps)
            {
                plan.Apps.Add(app);
                app.AppName = LevelPlayCloudCache.FindAppByKey(app.AppKey)?.appName ?? "?";

                var error = await LevelPlayAccountSync.FetchAppDetailsAsync(app.AppKey);
                if (!string.IsNullOrEmpty(error))
                {
                    app.Blocked = "could not read the account: " + error;
                    continue;
                }

                ComputeAppPlan(app, LevelPlayCloudCache.InstancesFor(app.AppKey), LevelPlayCloudCache.GroupsFor(app.AppKey));
            }

            return plan;
        }

        /// <summary>Applies a plan from <see cref="BuildPlanAsync"/>, logs every answer and re-fetches the account.</summary>
        public static async Task<string> ApplyAsync(Plan plan, Action<string> log = null)
        {
            var sb = new StringBuilder();
            void Out(string line)
            {
                sb.AppendLine(line);
                Report(log, line);
            }

            foreach (var app in plan.Apps.Where(a => string.IsNullOrEmpty(a.Blocked) && a.HasChanges))
            {
                if (app.InstanceUpdates.Count > 0)
                {
                    var json = InstanceUpdatesJson(app.InstanceUpdates);
                    var res = await LevelPlayApiClient.UpdateInstancesJsonAsync(app.AppKey, json);
                    Out($"{app.Label}: update {app.InstanceUpdates.Count} Unity Ads instance(s) -> {(res.Ok ? "OK" : res.Error)}");
                    if (!res.Ok)
                    {
                        Out($"{app.Label}: stopped - the instances were not changed, so the rest is skipped.");
                        continue;
                    }
                }

                if (app.CreateFormats.Count > 0)
                {
                    var json = CreateJson(app);
                    var res = await LevelPlayApiClient.CreateInstancesJsonAsync(app.AppKey, json);
                    Out($"{app.Label}: create {string.Join(", ", app.CreateFormats.Select(LevelPlayUnityAds.ExpectedInstanceName))} -> {(res.Ok ? "OK" : res.Error)}");
                    if (!res.Ok)
                    {
                        Out($"{app.Label}: if the error is about the placement, create {string.Join(" and ", app.CreateFormats.Select(f => LevelPlayUnityAds.ExpectedPlacement(app.Prefix, f)))} " +
                            $"in {LevelPlayUnityAds.PlacementsHelp} and run this again.");
                        continue;
                    }
                }

                // Group ids of new instances are only known now: recompute the groups against fresh data.
                var (readInstances, instances) = await LevelPlayApiClient.GetInstancesAsync(app.AppKey);
                var (readGroups, groups) = await LevelPlayApiClient.GetGroupsAsync(app.AppKey);
                if (!readInstances.Ok || !readGroups.Ok)
                {
                    Out($"{app.Label}: could not re-read the account to update the groups: {readInstances.Error} {readGroups.Error}".TrimEnd());
                    continue;
                }

                var changes = ComputeGroupChanges(app, instances, groups, Array.Empty<string>(), Out);
                if (changes.Count > 0)
                {
                    var res = await LevelPlayApiClient.UpdateGroupsJsonAsync(app.AppKey, GroupsJson(changes));
                    foreach (var change in changes)
                        Out($"{app.Label}: group '{change.GroupName}' ({change.GroupId}, {change.Format}) add {string.Join(", ", change.Added)} -> {(res.Ok ? "OK" : res.Error)}");
                }
            }

            foreach (var app in plan.Apps)
                await LevelPlayAccountSync.FetchAppDetailsAsync(app.AppKey);

            Out("Unity Ads setup done. Account data re-fetched.");
            return sb.ToString().TrimEnd();
        }

        // ------------------------------------------------------------------ planning (pure, no I/O)

        internal static void ComputeAppPlan(AppPlan app, List<LevelPlayApiClient.InstanceDto> instances, List<LevelPlayApiClient.GroupDto> groups)
        {
            var gameIdProblem = LevelPlayUnityAds.DescribeGameIdProblem(app.GameId);
            if (gameIdProblem != null)
            {
                app.Blocked = $"the Unity Ads Game ID on the prefab {gameIdProblem}. Set {app.Label} > Unity Ads Game ID in the Ad Units tab first. " +
                              LevelPlayUnityAds.GameIdHelp;
                return;
            }

            instances = instances ?? new List<LevelPlayApiClient.InstanceDto>();
            groups = groups ?? new List<LevelPlayApiClient.GroupDto>();
            var unityAds = instances.Where(LevelPlayUnityAds.IsUnityAds).ToList();

            // 1. Game ID on every Unity Ads instance of the app (one request, ERR-1401 otherwise).
            var wrongConfig = unityAds.Where(i => !string.Equals((i.appConfig1 ?? "").Trim(), app.GameId, StringComparison.Ordinal)).ToList();
            if (wrongConfig.Count > 0)
            {
                foreach (var instance in unityAds)
                    Field(app, instance.instanceId)["appConfig1"] = app.GameId;
                foreach (var instance in wrongConfig)
                    app.Changes.Add($"set Game ID of {instance.instanceName} ({instance.instanceId}) from '{instance.appConfig1}' to {app.GameId}");
            }

            foreach (var format in LevelPlayUnityAds.Formats)
            {
                if (string.IsNullOrEmpty(app.AdUnitIds[format])) continue;

                var placement = LevelPlayUnityAds.ExpectedPlacement(app.Prefix, format);
                var unitGroups = LevelPlayUnityAds.GroupsOf(groups, app.AdUnitIds[format]);
                var instance = LevelPlayUnityAds.Pick(
                    unityAds.Where(i => string.Equals(i.adFormat, format, StringComparison.OrdinalIgnoreCase)), unitGroups);

                if (instance == null)
                {
                    app.CreateFormats.Add(format);
                    app.Changes.Add($"create {LevelPlayUnityAds.ExpectedInstanceName(format)} (unityAds bidder, {format}, Game ID {app.GameId}, placement {placement}, live)");
                    app.Notes.Add($"{placement} must exist in {LevelPlayUnityAds.PlacementsHelp}; the API cannot create it.");
                }
                else
                {
                    if (!instance.isLive)
                    {
                        Field(app, instance.instanceId)["isLive"] = true;
                        app.Changes.Add($"turn {instance.instanceName} ({instance.instanceId}) live");
                    }

                    if (!string.Equals((instance.instanceConfig1 ?? "").Trim(), placement, StringComparison.Ordinal))
                    {
                        Field(app, instance.instanceId)["instanceConfig1"] = placement;
                        app.Changes.Add($"set placement of {instance.instanceName} ({instance.instanceId}) from '{instance.instanceConfig1}' to {placement}");
                        app.Notes.Add($"{placement} must exist in {LevelPlayUnityAds.PlacementsHelp}; the API cannot create it.");
                    }
                }

                if (unitGroups.Count == 0)
                    app.Notes.Add($"{format}: the ad unit has no mediation group - create one in the LevelPlay dashboard, then run this again.");
            }

            foreach (var change in ComputeGroupChanges(app, instances, groups, app.CreateFormats, app.Notes.Add))
            {
                app.GroupChanges.Add(change);
                app.Changes.Add($"add {string.Join(" + ", change.Added)} to mediation group '{change.GroupName}' ({change.GroupId}, {change.Format})");
            }
        }

        /// <summary>
        /// Groups whose instance list misses the format's ironSource or Unity Ads instance. Each change carries the
        /// FULL id list to send (existing + added), because the PUT replaces the list.
        /// <paramref name="pendingCreates"/> are formats whose Unity Ads instance is about to be created (no id yet).
        /// </summary>
        internal static List<GroupChange> ComputeGroupChanges(AppPlan app, List<LevelPlayApiClient.InstanceDto> instances,
            List<LevelPlayApiClient.GroupDto> groups, IReadOnlyCollection<string> pendingCreates, Action<string> warn)
        {
            var result = new List<GroupChange>();

            foreach (var format in LevelPlayUnityAds.Formats)
            {
                if (string.IsNullOrEmpty(app.AdUnitIds[format])) continue;

                var unitGroups = LevelPlayUnityAds.GroupsOf(groups, app.AdUnitIds[format]);
                var ofFormat = instances.Where(i => string.Equals(i.adFormat, format, StringComparison.OrdinalIgnoreCase)).ToList();
                var picks = new[]
                    {
                        LevelPlayUnityAds.Pick(ofFormat.Where(LevelPlayUnityAds.IsIronSource), unitGroups),
                        LevelPlayUnityAds.Pick(ofFormat.Where(LevelPlayUnityAds.IsUnityAds), unitGroups)
                    }
                    .Where(i => i != null)
                    .ToList();

                foreach (var group in unitGroups)
                {
                    // The PUT replaces the list. If the GET did not give it to us, never guess: skip the group.
                    if (group.instances == null)
                    {
                        warn?.Invoke($"group '{group.groupName}' ({group.groupId}) came back without an instance list - not touched, fix it in the dashboard.");
                        continue;
                    }

                    var change = new GroupChange { GroupId = group.groupId, GroupName = group.groupName, Format = format };
                    change.Ids.AddRange(group.instances.Select(i => i.id));

                    // Members the instance side lists under this group are resent too, even if the group side missed them.
                    foreach (var listed in instances.Where(i => i.groups != null && i.groups.Contains(group.groupId) && !change.Ids.Contains(i.instanceId)))
                    {
                        change.Ids.Add(listed.instanceId);
                        change.Added.Add($"{listed.networkName} {listed.instanceName} ({listed.instanceId}, listed on the instance but missing from the group)");
                    }

                    foreach (var add in picks.Where(p => !change.Ids.Contains(p.instanceId)))
                    {
                        change.Ids.Add(add.instanceId);
                        change.Added.Add($"{add.networkName} {add.instanceName} ({add.instanceId})");
                    }

                    if (pendingCreates.Contains(format))
                        change.Added.Add(LevelPlayUnityAds.ExpectedInstanceName(format) + " (new)");

                    if (change.Added.Count > 0) result.Add(change);
                }
            }

            return result;
        }

        static Dictionary<string, object> Field(AppPlan app, int instanceId)
        {
            if (!app.InstanceUpdates.TryGetValue(instanceId, out var fields))
                app.InstanceUpdates[instanceId] = fields = new Dictionary<string, object>();
            return fields;
        }

        // ------------------------------------------------------------------ JSON

        internal static string InstanceUpdatesJson(Dictionary<int, Dictionary<string, object>> updates) =>
            "[" + string.Join(",", updates.Select(u =>
                "{\"instanceId\":" + u.Key + string.Concat(u.Value.Select(f => "," + Quote(f.Key) + ":" + Value(f.Value))) + "}")) + "]";

        internal static string CreateJson(AppPlan app) =>
            "[" + string.Join(",", app.CreateFormats.Select(format =>
                "{\"instanceName\":" + Quote(LevelPlayUnityAds.ExpectedInstanceName(format)) +
                ",\"networkName\":" + Quote(LevelPlayUnityAds.NetworkName) +
                ",\"adFormat\":" + Quote(format) +
                ",\"isBidder\":true,\"isLive\":true" +
                ",\"appConfig1\":" + Quote(app.GameId) +
                ",\"instanceConfig1\":" + Quote(LevelPlayUnityAds.ExpectedPlacement(app.Prefix, format)) + "}")) + "]";

        internal static string GroupsJson(IEnumerable<GroupChange> changes) =>
            "[" + string.Join(",", changes.Select(c =>
                "{\"groupId\":" + c.GroupId + ",\"instances\":[" + string.Join(",", c.Ids.Select(id => "{\"id\":" + id + "}")) + "]}")) + "]";

        static string Value(object value) => value is bool b ? (b ? "true" : "false") : Quote(Convert.ToString(value));

        static string Quote(string value)
        {
            var sb = new StringBuilder("\"");
            foreach (var c in value ?? "")
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    default:
                        if (c < ' ') sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            return sb.Append('"').ToString();
        }

        static void Report(Action<string> log, string message)
        {
            if (log != null) log(message);
            else Debug.Log("[LevelPlayHelper] " + message);
        }
    }
}
