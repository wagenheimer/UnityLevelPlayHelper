using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Wagenheimer.LevelPlayHelper.Editor
{
    /// <summary>
    /// "Ad Units" tab: for each platform, the App Key and Ad Unit IDs stored in the game (bound to the
    /// helper with Undo) next to the values of the matching app in the LevelPlay account, with a
    /// mismatch highlight and one-click "use the account value" buttons.
    /// </summary>
    internal sealed class LevelPlayCredentialsPanel
    {
        const string AdUnitsUrl = "https://platform.ironsrc.com/partners/next/mediation/instances/";

        static readonly (string format, string label, bool optional)[] Units =
        {
            ("rewarded", "Rewarded", false),
            ("interstitial", "Interstitial", false),
            ("banner", "Banner", true),
        };

        static bool autoSyncTried;

        public VisualElement Root { get; }

        readonly ScrollView scroll;
        readonly VisualElement body;
        readonly Action<LevelPlayDashboardView.Tab> navigate;
        SerializedObject serializedObject;
        LevelPlayHelper helper;

        /// <summary>Account app picked per platform ("Android"/"iOS"); empty = automatic match.</summary>
        readonly Dictionary<string, string> pickedAppKey = new Dictionary<string, string>();

        readonly List<Action> validators = new List<Action>();

        public LevelPlayCredentialsPanel(SerializedObject serialized = null, Action<LevelPlayDashboardView.Tab> navigate = null)
        {
            this.navigate = navigate;

            Root = new VisualElement();
            Root.AddToClassList("lp-root");
            LevelPlayUIStyle.Apply(Root);

            scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.style.flexGrow = 1;
            Root.Add(scroll);
            body = scroll.contentContainer;

            Root.RegisterCallback<AttachToPanelEvent>(_ => LevelPlayAccountSync.Synced += OnSynced);
            Root.RegisterCallback<DetachFromPanelEvent>(_ => LevelPlayAccountSync.Synced -= OnSynced);

            SetTarget(serialized);
        }

        public void SetTarget(SerializedObject serialized)
        {
            if (serialized != null && serialized.targetObject is LevelPlayHelper h)
            {
                serializedObject = serialized;
                helper = h;
            }
            else
            {
                helper = LevelPlayHelperLocator.FindPreferred();
                serializedObject = helper != null ? new SerializedObject(helper) : null;
            }

            Reload();
        }

        void OnSynced() => Reload();

        public void Reload()
        {
            body.Clear();
            validators.Clear();

            if (!LevelPlayHelperLocator.Resolve(ref helper, ref serializedObject))
            {
                body.Add(LevelPlayUIStyle.CreateMissingHelperCallout(Reload));
                return;
            }

            serializedObject.Update();

            TryAutoSync();

            body.Add(BuildIntro());
            body.Add(BuildAccountBar());
            body.Add(BuildPlatformCard("Android"));
            body.Add(BuildPlatformCard("iOS"));
            body.Add(BuildBannerPositionFoldout());

            foreach (var validate in validators) validate();
        }

        // ------------------------------------------------------------------ top

        VisualElement BuildIntro()
        {
            var location = LevelPlayHelperLocator.LocationOf(helper);
            var box = LevelPlayUIStyle.CreateCallout(
                "These IDs are stored on " + (string.IsNullOrEmpty(location) ? helper.gameObject.name : location) +
                ". Edits save to that prefab and support Undo. Leave a format empty to turn it off on that platform.",
                "info");

            var row = new VisualElement();
            row.AddToClassList("lp-actions-row");
            row.Add(SmallButton("Select prefab", () =>
            {
                Selection.activeObject = helper.gameObject;
                EditorGUIUtility.PingObject(helper.gameObject);
            }));
            row.Add(SmallButton("Open ad units in LevelPlay", () => Application.OpenURL(AdUnitsUrl)));
            box.Add(row);
            return box;
        }

        VisualElement BuildAccountBar()
        {
            var bar = new VisualElement();
            bar.AddToClassList("lp-account-bar");

            string text;
            string type;
            if (!LevelPlayApiCredentials.HasCredentials)
            {
                text = "LevelPlay account not connected: the IDs below cannot be compared with the dashboard.";
                type = "warn";
            }
            else if (LevelPlayAccountSync.IsBusy)
            {
                text = "Loading apps and ad units from your LevelPlay account...";
                type = "info";
            }
            else if (!LevelPlayCloudCache.HasData)
            {
                text = string.IsNullOrEmpty(LevelPlayAccountSync.LastError)
                    ? "LevelPlay account connected. Load its apps to compare them with this game."
                    : "Could not load the account: " + LevelPlayAccountSync.LastError;
                type = string.IsNullOrEmpty(LevelPlayAccountSync.LastError) ? "info" : "fail";
            }
            else
            {
                text = $"Compared with your LevelPlay account (loaded {LevelPlayCloudCache.LastFetchUtc.ToLocalTime():HH:mm}).";
                type = "ok";
            }

            var dot = LevelPlayUIStyle.CreateBadge(type == "ok" ? "Account" : type == "warn" ? "Not connected" : type == "fail" ? "Error" : "Account", type);
            bar.Add(dot);

            var label = new Label(text);
            label.AddToClassList("lp-account-bar-text");
            bar.Add(label);

            if (!LevelPlayApiCredentials.HasCredentials)
            {
                var connect = SmallButton("Connect account", () => navigate?.Invoke(LevelPlayDashboardView.Tab.Account));
                connect.AddToClassList("lp-action-btn--primary");
                connect.SetEnabled(navigate != null);
                bar.Add(connect);
            }
            else
            {
                var load = SmallButton(LevelPlayCloudCache.HasData ? "Reload" : "Load from account", () => _ = LevelPlayAccountSync.SyncAsync(helper));
                if (!LevelPlayCloudCache.HasData) load.AddToClassList("lp-action-btn--primary");
                load.SetEnabled(!LevelPlayAccountSync.IsBusy);
                bar.Add(load);
            }

            return bar;
        }

        void TryAutoSync()
        {
            if (autoSyncTried || LevelPlayAccountSync.IsBusy || LevelPlayCloudCache.HasData || !LevelPlayApiCredentials.HasCredentials)
                return;

            autoSyncTried = true;
            _ = LevelPlayAccountSync.SyncAsync(helper);
        }

        // ------------------------------------------------------------------ platform card

        LevelPlayApiClient.AppDto AccountApp(string platform)
        {
            if (pickedAppKey.TryGetValue(platform, out var key) && !string.IsNullOrEmpty(key))
            {
                var picked = LevelPlayCloudCache.FindAppByKey(key);
                if (picked != null) return picked;
            }

            return LevelPlayAccountSync.MatchApp(platform, helper);
        }

        VisualElement BuildPlatformCard(string platform)
        {
            var prefix = LevelPlayAccountSync.PrefixFor(platform);
            var app = AccountApp(platform);
            var hasAccount = LevelPlayCloudCache.HasData;

            var badge = LevelPlayUIStyle.CreateBadge("Checking", "info");
            var card = LevelPlayUIStyle.CreateCard(platform, null, badge);

            if (hasAccount)
                card.Add(BuildAppPicker(platform, app));

            var header = new VisualElement();
            header.AddToClassList("lp-map-row");
            header.AddToClassList("lp-map-row--header");
            header.Add(Cell("", "lp-map-name"));
            header.Add(Cell("In this game", "lp-map-game"));
            if (hasAccount)
            {
                header.Add(Cell("In LevelPlay account", "lp-map-account"));
                header.Add(Cell("", "lp-map-action"));
            }
            card.Add(header);

            var mismatches = new List<(SerializedProperty prop, string value)>();

            AddMappingRow(card, "App Key", serializedObject.FindProperty(prefix + "AppKey"), true, false,
                hasAccount, app != null ? app.appKey : null, app == null ? "no " + platform + " app in the account" : null, mismatches);

            foreach (var (format, label, optional) in Units)
            {
                var unit = LevelPlayAccountSync.UnitFor(app, format);
                var units = app != null ? LevelPlayCloudCache.UnitsFor(app.appKey) : null;
                string missing = app == null ? "" : units == null ? "ad units not loaded" : unit == null ? "not created" : null;

                AddMappingRow(card, optional ? label + " (optional)" : label,
                    serializedObject.FindProperty(prefix + char.ToUpperInvariant(format[0]) + format.Substring(1) + "AdUnitId"),
                    false, optional, hasAccount, unit?.mediationAdUnitId, missing, mismatches,
                    unit != null ? unit.mediationAdUnitName + (unit.isPaused ? " (paused)" : "") : null);
            }

            AddUnityAdsGameIdRow(card, prefix, hasAccount, app);

            if (hasAccount && mismatches.Count > 0)
            {
                var actions = new VisualElement();
                actions.AddToClassList("lp-actions-row");
                var applyAll = new Button(() => ApplyValues(mismatches))
                {
                    text = $"Use all {mismatches.Count} value(s) from the account"
                };
                applyAll.AddToClassList("lp-action-btn");
                applyAll.AddToClassList("lp-action-btn--primary");
                actions.Add(applyAll);
                card.Add(actions);
            }

            validators.Add(() => EvaluateBadge(prefix, badge, mismatches.Count, hasAccount && app == null));
            return card;
        }

        VisualElement BuildAppPicker(string platform, LevelPlayApiClient.AppDto current)
        {
            var apps = LevelPlayAccountSync.AppsFor(platform);
            var row = new VisualElement();
            row.AddToClassList("lp-map-picker");

            if (apps.Count == 0)
            {
                row.Add(new Label($"The LevelPlay account has no {platform} app. Create it in the Account tab or in the LevelPlay dashboard.")
                {
                    style = { whiteSpace = WhiteSpace.Normal }
                });
                return row;
            }

            var choices = apps.Select(Describe).ToList();
            var dropdown = new DropdownField("Account app", choices, current != null ? Math.Max(0, apps.IndexOf(current)) : 0);
            dropdown.tooltip = "The app in your LevelPlay account that this game uses on " + platform +
                               ". Picked automatically from the App Key on the prefab, then from the bundle id.";
            dropdown.RegisterValueChangedCallback(e =>
            {
                var index = choices.IndexOf(e.newValue);
                if (index < 0) return;
                pickedAppKey[platform] = apps[index].appKey;
                var picked = apps[index];
                if (LevelPlayCloudCache.UnitsFor(picked.appKey) == null && !LevelPlayAccountSync.IsBusy)
                    _ = LoadUnitsAsync(picked.appKey);
                else
                    Reload();
            });
            dropdown.AddToClassList("lp-map-dropdown");
            row.Add(dropdown);

            var bundle = LevelPlayAccountSync.BundleIdFor(platform);
            if (current != null && !string.IsNullOrEmpty(bundle) && !string.Equals(current.bundleId, bundle, StringComparison.OrdinalIgnoreCase))
            {
                var note = new Label($"Bundle id in Player Settings is {bundle}; this app is {current.bundleId}. Fine when a build profile changes the bundle id.");
                note.AddToClassList("lp-field-help");
                note.style.marginLeft = 0;
                row.Add(note);
            }

            return row;
        }

        async System.Threading.Tasks.Task LoadUnitsAsync(string appKey)
        {
            var (result, units) = await LevelPlayApiClient.GetAdUnitsAsync(appKey);
            if (result.Ok) LevelPlayCloudCache.SetUnits(appKey, units);
            else Debug.LogWarning("[LevelPlayHelper] Could not load ad units: " + result.Error);
            Reload();
        }

        static string Describe(LevelPlayApiClient.AppDto app) =>
            $"{app.appName}  |  {app.bundleId}  |  {app.appKey}";

        void AddMappingRow(VisualElement card, string label, SerializedProperty prop, bool isAppKey, bool optional,
            bool hasAccount, string accountValue, string accountMissing,
            List<(SerializedProperty prop, string value)> mismatches, string accountHint = null)
        {
            var row = new VisualElement();
            row.AddToClassList("lp-map-row");

            row.Add(Cell(label, "lp-map-name"));

            var gameCell = new VisualElement();
            gameCell.AddToClassList("lp-map-game");
            gameCell.style.flexDirection = FlexDirection.Row;
            gameCell.style.alignItems = Align.Center;

            var input = new TextField();
            input.AddToClassList("lp-field-input");
            input.style.flexGrow = 1;
            if (prop != null) input.BindProperty(prop);
            gameCell.Add(input);

            var status = new Label("●");
            status.AddToClassList("lp-field-status");
            gameCell.Add(status);
            row.Add(gameCell);

            var gameValue = prop?.stringValue ?? "";
            var differs = hasAccount && !string.IsNullOrEmpty(accountValue) &&
                          !string.Equals(gameValue.Trim(), accountValue, StringComparison.OrdinalIgnoreCase);

            if (hasAccount)
            {
                var accountText = !string.IsNullOrEmpty(accountValue)
                    ? accountValue + (string.IsNullOrEmpty(accountHint) ? "" : "  " + accountHint)
                    : accountMissing ?? "-";
                var accountLabel = Cell(accountText, "lp-map-account");
                if (string.IsNullOrEmpty(accountValue)) accountLabel.AddToClassList("lp-map-account--missing");
                accountLabel.tooltip = accountText;
                row.Add(accountLabel);

                var actionCell = new VisualElement();
                actionCell.AddToClassList("lp-map-action");
                if (differs && prop != null)
                {
                    var use = SmallButton("Use", () => ApplyValues(new List<(SerializedProperty, string)> { (prop, accountValue) }));
                    use.tooltip = "Write " + accountValue + " into the prefab.";
                    actionCell.Add(use);
                    mismatches.Add((prop, accountValue));
                }
                else if (!string.IsNullOrEmpty(accountValue))
                {
                    actionCell.Add(Cell("✓", "lp-map-match"));
                }
                row.Add(actionCell);
            }

            if (differs) row.AddToClassList("lp-map-row--mismatch");

            var help = new Label();
            help.AddToClassList("lp-map-help");

            var wrapper = new VisualElement();
            wrapper.Add(row);
            wrapper.Add(help);
            card.Add(wrapper);

            void Validate()
            {
                var value = input.value;
                if (!CredentialValidation.IsSet(value))
                {
                    SetStatus(status, optional ? "○" : "!", optional ? Dim : Fail);
                    help.text = optional ? "Empty: this format is off on this platform." : "Empty: this format is off on this platform and its ads never load.";
                }
                else if (CredentialValidation.IsPlaceholder(value))
                {
                    SetStatus(status, "!", Warn);
                    help.text = "Placeholder value: replace it with the real ID from LevelPlay.";
                }
                else
                {
                    var problem = CredentialValidation.DescribeProblem(value, isAppKey);
                    if (problem != null)
                    {
                        SetStatus(status, "!", CredentialValidation.IsHardProblem(problem) ? Fail : Warn);
                        help.text = problem;
                    }
                    else
                    {
                        SetStatus(status, "✓", Ok);
                        help.text = "";
                    }
                }

                // Re-evaluated on every edit so typing the account value clears the highlight at once.
                var differsNow = hasAccount && !string.IsNullOrEmpty(accountValue) &&
                                 !string.Equals((value ?? "").Trim(), accountValue, StringComparison.OrdinalIgnoreCase);
                row.EnableInClassList("lp-map-row--mismatch", differsNow);
                if (differsNow && string.IsNullOrEmpty(help.text))
                    help.text = "Different from the LevelPlay account.";

                help.style.display = string.IsNullOrEmpty(help.text) ? DisplayStyle.None : DisplayStyle.Flex;
            }

            input.RegisterValueChangedCallback(_ => Validate());
            validators.Add(Validate);
        }

        /// <summary>
        /// The Unity Ads Monetization Game ID the checker and Set up Unity Ads compare the dashboard against.
        /// No "Use" button on purpose: the account value is the one that has been wrong (a project UUID, an MMP Game ID).
        /// </summary>
        void AddUnityAdsGameIdRow(VisualElement card, string prefix, bool hasAccount, LevelPlayApiClient.AppDto app)
        {
            var prop = serializedObject.FindProperty(LevelPlayUnityAds.GameIdProperty(prefix));
            if (prop == null) return;

            var row = new VisualElement();
            row.AddToClassList("lp-map-row");
            var name = Cell("Unity Ads Game ID", "lp-map-name");
            name.tooltip = LevelPlayUnityAds.GameIdHelp;
            row.Add(name);

            var gameCell = new VisualElement();
            gameCell.AddToClassList("lp-map-game");
            gameCell.style.flexDirection = FlexDirection.Row;
            gameCell.style.alignItems = Align.Center;

            var input = new TextField { tooltip = LevelPlayUnityAds.GameIdHelp };
            input.AddToClassList("lp-field-input");
            input.style.flexGrow = 1;
            input.BindProperty(prop);
            gameCell.Add(input);

            var status = new Label("●");
            status.AddToClassList("lp-field-status");
            gameCell.Add(status);
            row.Add(gameCell);

            var dashboard = DashboardGameIds(app);
            if (hasAccount)
            {
                var text = dashboard == null ? "instances not loaded"
                    : dashboard.Count == 0 ? "no Unity Ads instance"
                    : string.Join(", ", dashboard);
                var accountLabel = Cell(text, "lp-map-account");
                if (dashboard == null || dashboard.Count == 0) accountLabel.AddToClassList("lp-map-account--missing");
                accountLabel.tooltip = "Game ID (appConfig1) of the Unity Ads instances in the LevelPlay dashboard.";
                row.Add(accountLabel);
                row.Add(Cell("", "lp-map-action"));
            }

            var help = new Label();
            help.AddToClassList("lp-map-help");

            var wrapper = new VisualElement();
            wrapper.Add(row);
            wrapper.Add(help);
            card.Add(wrapper);

            void Validate()
            {
                var value = (input.value ?? "").Trim();
                var problems = new List<string>();

                if (value.Length == 0)
                {
                    SetStatus(status, "!", Warn);
                    problems.Add("Empty: the checker cannot confirm the Game ID in the dashboard. " + LevelPlayUnityAds.GameIdHelp);
                }
                else
                {
                    var problem = LevelPlayUnityAds.DescribeGameIdProblem(value);
                    if (problem != null) problems.Add("This value " + problem + ". " + LevelPlayUnityAds.GameIdHelp);
                    SetStatus(status, problem == null ? "✓" : "!", problem == null ? Ok : Fail);
                }

                foreach (var config in dashboard ?? new List<string>())
                {
                    var dashboardProblem = LevelPlayUnityAds.DescribeGameIdProblem(config);
                    if (dashboardProblem != null)
                        problems.Add("The LevelPlay dashboard is WRONG: its Game ID " + dashboardProblem + ". Fix it with Set up Unity Ads in the Account tab.");
                    else if (value.Length > 0 && config != value)
                        problems.Add($"The LevelPlay dashboard has {config}, different from this value. Fix it with Set up Unity Ads in the Account tab.");
                }

                row.EnableInClassList("lp-map-row--mismatch", problems.Count > 0 && value.Length > 0);
                help.text = string.Join("\n", problems);
                help.style.display = problems.Count == 0 ? DisplayStyle.None : DisplayStyle.Flex;
            }

            input.RegisterValueChangedCallback(_ => Validate());
            validators.Add(Validate);
        }

        static List<string> DashboardGameIds(LevelPlayApiClient.AppDto app)
        {
            var instances = app != null ? LevelPlayCloudCache.InstancesFor(app.appKey) : null;
            return instances?
                .Where(LevelPlayUnityAds.IsUnityAds)
                .Select(i => (i.appConfig1 ?? "").Trim())
                .Distinct()
                .ToList();
        }

        void ApplyValues(List<(SerializedProperty prop, string value)> values)
        {
            if (serializedObject == null || values.Count == 0) return;

            serializedObject.Update();
            foreach (var (prop, value) in values)
            {
                var live = serializedObject.FindProperty(prop.propertyPath);
                if (live != null) live.stringValue = value;
            }

            serializedObject.ApplyModifiedProperties();
            if (helper != null)
            {
                EditorUtility.SetDirty(helper);
                AssetDatabase.SaveAssets();
            }

            Debug.Log($"[LevelPlayHelper] Copied {values.Count} value(s) from the LevelPlay account into {LevelPlayHelperLocator.LocationOf(helper)}.");
            Reload();
        }

        void EvaluateBadge(string prefix, Label badge, int mismatchCount, bool noAccountApp)
        {
            serializedObject.Update();
            var appKey = serializedObject.FindProperty(prefix + "AppKey")?.stringValue;
            var interstitial = serializedObject.FindProperty(prefix + "InterstitialAdUnitId")?.stringValue;
            var rewarded = serializedObject.FindProperty(prefix + "RewardedAdUnitId")?.stringValue;

            if (!CredentialValidation.IsSet(appKey) || CredentialValidation.IsPlaceholder(appKey))
            {
                var anyUnit = CredentialValidation.IsSet(interstitial) || CredentialValidation.IsSet(rewarded);
                LevelPlayUIStyle.SetBadge(badge, anyUnit ? "Missing App Key" : "Not used", anyUnit ? "fail" : "info");
                return;
            }

            if (noAccountApp)
            {
                LevelPlayUIStyle.SetBadge(badge, "App not in account", "fail");
                return;
            }

            if (mismatchCount > 0)
            {
                LevelPlayUIStyle.SetBadge(badge, $"{mismatchCount} differ from account", "warn");
                return;
            }

            if (!CredentialValidation.IsSet(interstitial) && !CredentialValidation.IsSet(rewarded))
            {
                LevelPlayUIStyle.SetBadge(badge, "No ad units", "warn");
                return;
            }

            LevelPlayUIStyle.SetBadge(badge, LevelPlayCloudCache.HasData ? "Matches account" : "Ready", "ok");
        }

        // ------------------------------------------------------------------ banner

        VisualElement BuildBannerPositionFoldout()
        {
            var foldout = new Foldout { text = "Banner position (only used when a banner ID is set)", value = false };
            foldout.AddToClassList("lp-foldout");

            var bannerPosProp = serializedObject.FindProperty("bannerPosition");
            if (bannerPosProp != null)
            {
                var field = new PropertyField(bannerPosProp, "Banner Position");
                field.Bind(serializedObject);
                foldout.Add(field);
            }

            return foldout;
        }

        // ------------------------------------------------------------------ helpers

        static readonly Color Ok = new Color(0.3f, 0.8f, 0.4f);
        static readonly Color Warn = new Color(1f, 0.65f, 0.15f);
        static readonly Color Fail = new Color(0.9f, 0.3f, 0.3f);
        static readonly Color Dim = new Color(0.6f, 0.6f, 0.6f);

        static void SetStatus(Label status, string glyph, Color color)
        {
            status.text = glyph;
            status.style.color = color;
        }

        static Label Cell(string text, string cls)
        {
            var label = new Label(text);
            label.AddToClassList(cls);
            return label;
        }

        static Button SmallButton(string text, Action onClick)
        {
            var button = new Button(onClick) { text = text };
            button.AddToClassList("lp-action-btn");
            return button;
        }
    }
}
