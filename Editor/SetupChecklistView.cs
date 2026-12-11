using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

using UnityEditor;
using UnityEditor.Build;

using UnityEngine;
using UnityEngine.UIElements;

using Wagenheimer.LevelPlayHelper.TrackingBootstrap;

namespace Wagenheimer.LevelPlayHelper.Editor
{
    /// <summary>
    /// "Overview" tab of the LevelPlay Manager: inspects the project and reports whether every step of
    /// the LevelPlay integration is done. Checks follow the official LevelPlay Unity integration workflow
    /// (package, native dependency resolution, credentials, initialization, privacy, Android/iOS build
    /// prerequisites and the release validation list).
    ///
    /// Layout: one status summary with the next step as a primary button, then the open items
    /// (failures first, then warnings) each with its fix, then every check grouped by area (collapsed).
    /// A plain class (not an <see cref="EditorWindow"/>) hosted by <see cref="LevelPlayDashboardView"/>.
    /// Re-run every check with <see cref="Refresh"/>.
    /// </summary>
    internal sealed partial class SetupChecklistView
    {
        // ---------------------------------------------------------------- model

        internal enum CheckStatus
        {
            Pass,
            Warning,
            Fail,
            Manual,
            Info
        }

        internal sealed class CheckResult
        {
            public string Title = "";
            public CheckStatus Status = CheckStatus.Info;
            public string Detail = "";

            /// <summary>Title of the area (section) the check belongs to.</summary>
            public string Area = "";

            /// <summary>Extra, per-check evidence (paths, detected values, versions).</summary>
            public readonly List<string> Facts = new List<string>();

            /// <summary>Adds several evidence lines at once (List&lt;T&gt;.Add returns void, so chains must not be used).</summary>
            public CheckResult WithFacts(params string[] facts)
            {
                Facts.AddRange(facts);
                return this;
            }

            public string DocsUrl;
            public string ActionLabel;
            public Action Action;

            /// <summary>
            /// Ready-to-paste task for an AI coding agent, built from this check's own evidence.
            /// Rendered as a "Copy AI prompt" button.
            /// </summary>
            public string Prompt;

            /// <summary>Optional jump to the Manager tab where the user fixes this by hand.</summary>
            public string GoToLabel;
            public LevelPlayDashboardView.Tab? GoToTab;

            /// <summary>Optional custom control rendered under the row (used by the Editor test mode switch).</summary>
            public Func<VisualElement> CustomControl;

            public bool IsOpen => Status == CheckStatus.Fail || Status == CheckStatus.Warning;
        }

        internal sealed class Section
        {
            public string Title = "";
            public string Subtitle = "";
            public readonly List<CheckResult> Items = new List<CheckResult>();

            public int AutomatedTotal => Items.Count(i => i.Status == CheckStatus.Pass
                                                        || i.Status == CheckStatus.Warning
                                                        || i.Status == CheckStatus.Fail);
            public int AutomatedPassed => Items.Count(i => i.Status == CheckStatus.Pass);
            public bool HasFail => Items.Any(i => i.Status == CheckStatus.Fail);
            public bool HasWarning => Items.Any(i => i.Status == CheckStatus.Warning);

            public CheckStatus WorstStatus
            {
                get
                {
                    if (HasFail) return CheckStatus.Fail;
                    if (HasWarning) return CheckStatus.Warning;
                    return CheckStatus.Pass;
                }
            }
        }

        // ---------------------------------------------------------------- palette

        static readonly Color ColPass = new Color(0.298f, 0.686f, 0.314f);
        static readonly Color ColWarn = new Color(1.000f, 0.690f, 0.125f);
        static readonly Color ColFail = new Color(0.898f, 0.282f, 0.302f);
        static readonly Color ColManual = new Color(0.620f, 0.620f, 0.620f);
        static readonly Color ColInfo = new Color(0.290f, 0.565f, 0.851f);
        static readonly Color ColTextDim = new Color(0.65f, 0.65f, 0.65f);

        // ---------------------------------------------------------------- state

        readonly List<Section> sections = new List<Section>();
        Section active;
        DateTime lastRun;

        readonly ScrollView scroll;
        readonly VisualElement bodyHost;
        readonly Action<LevelPlayDashboardView.Tab> navigate;

        /// <summary>Group foldouts the user opened, kept across refreshes.</summary>
        readonly HashSet<string> expandedGroups = new HashSet<string>();

        // Project-wide source scans, computed once per refresh and shared by several checks.
        Dictionary<string, List<string>> apiUsage;
        List<HelperInstance> helpers;
        string sdkVersion;
        string helperVersion;
        SerializedObject mediationSettings;
        SerializedObject networkSettings;

        sealed class HelperInstance
        {
            public LevelPlayHelper Component;
            public string Location;      // asset path (prefab) or scene path
            public bool IsPrefab;
        }

        // ---------------------------------------------------------------- entry points

        /// <summary>Root element to add to the host window.</summary>
        public VisualElement Root { get; }

        /// <summary>Raised after every run with the number of failures and warnings.</summary>
        public event Action<int, int> SummaryChanged;

        public SetupChecklistView(Action<LevelPlayDashboardView.Tab> navigate = null)
        {
            this.navigate = navigate;

            Root = new VisualElement();
            Root.style.flexGrow = 1;
            LevelPlayUIStyle.Apply(Root);

            scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.style.flexGrow = 1;
            Root.Add(scroll);

            bodyHost = new VisualElement();
            scroll.Add(bodyHost);
        }

        /// <summary>Re-runs every check and repaints. Safe to call on a tab switch.</summary>
        public void Refresh() => RunChecks();

        // ---------------------------------------------------------------- UI

        void Rebuild()
        {
            bodyHost.Clear();

            var all = AllItems();
            var failures = all.Where(i => i.Status == CheckStatus.Fail).ToList();
            var warnings = all.Where(i => i.Status == CheckStatus.Warning).ToList();
            var open = failures.Concat(warnings).ToList();

            bodyHost.Add(SummaryCard(open, failures.Count, warnings.Count));

            if (open.Count > 0)
            {
                bodyHost.Add(SectionTitle($"To do ({open.Count})"));
                foreach (var item in open)
                    bodyHost.Add(Row(item, showArea: true));
            }

            bodyHost.Add(SectionTitle("All checks by area"));
            foreach (var section in sections)
                bodyHost.Add(GroupFoldout(section));

            bodyHost.Add(Footer());

            SummaryChanged?.Invoke(failures.Count, warnings.Count);
        }

        VisualElement SummaryCard(List<CheckResult> open, int failures, int warnings)
        {
            int total = sections.Sum(s => s.AutomatedTotal);
            int pass = sections.Sum(s => s.AutomatedPassed);

            var card = new VisualElement();
            card.AddToClassList("lp-summary");
            card.AddToClassList(failures > 0 ? "lp-summary--fail" : warnings > 0 ? "lp-summary--warn" : "lp-summary--ok");

            var titleRow = new VisualElement();
            titleRow.style.flexDirection = FlexDirection.Row;
            titleRow.style.alignItems = Align.Center;
            card.Add(titleRow);

            var title = new Label(failures > 0
                ? (failures == 1 ? "1 problem blocks ads or the build" : $"{failures} problems block ads or the build")
                : warnings > 0
                    ? (warnings == 1 ? "Almost ready: 1 item to review" : $"Almost ready: {warnings} items to review")
                    : "Ready: every automatic check passed");
            title.AddToClassList("lp-summary-title");
            title.style.flexShrink = 1;
            titleRow.Add(title);

            var spacer = new VisualElement();
            spacer.style.flexGrow = 1;
            titleRow.Add(spacer);

            titleRow.Add(Chip($"{pass}/{total} OK", failures > 0 ? ColFail : warnings > 0 ? ColWarn : ColPass));

            var text = new Label(open.Count > 0
                ? (failures > 0 && warnings > 0 ? $"{warnings} more item(s) to review after that. " : "") +
                  "Fix the items under To do, top to bottom. Checked at " + lastRun.ToString("HH:mm:ss") + "."
                : "Before shipping, go through the manual items in Before you ship and test on a real device. Checked at " +
                  lastRun.ToString("HH:mm:ss") + ".");
            text.AddToClassList("lp-summary-text");
            card.Add(text);

            if (open.Count > 0)
                card.Add(NextStep(open[0]));

            var tools = new VisualElement();
            tools.AddToClassList("lp-actions-row");
            card.Add(tools);

            var fixable = open.Where(i => i.Action != null).ToList();
            if (fixable.Count > 1)
            {
                var fixAll = ActionButton($"Fix all automatic ({fixable.Count})", () => FixAll(fixable));
                fixAll.tooltip = "Runs every one-click fix below after a confirmation. Items that need dashboard values or code changes are left for you.";
                tools.Add(fixAll);
            }

            if (open.Count > 0)
            {
                var copyAll = ActionButton("Copy to-do list as AI prompt", () => CopyPendingPrompts(open));
                copyAll.tooltip = "Copies every open item, with its evidence, as one task for an AI coding agent.";
                tools.Add(copyAll);
            }

            var copyReport = ActionButton("Copy full report", CopyReport);
            copyReport.tooltip = "Copies every check as Markdown (for an issue or a review).";
            tools.Add(copyReport);

            return card;
        }

        VisualElement NextStep(CheckResult item)
        {
            var box = new VisualElement();
            box.AddToClassList("lp-next-step");

            box.Add(L("NEXT STEP", "lp-next-step-label"));

            var title = new Label(item.Title);
            title.AddToClassList("lp-next-step-title");
            box.Add(title);

            var primary = PrimaryButton(item);
            if (primary != null)
            {
                box.Add(primary);
            }
            else
            {
                box.Add(ActionButton("Show me", () => FocusItem(item), primary: true));
            }

            return box;
        }

        /// <summary>The one obvious action for an item: its fix, else the tab where it is fixed, else an AI prompt.</summary>
        Button PrimaryButton(CheckResult item)
        {
            if (item.Action != null)
                return ActionButton(item.ActionLabel, item.Action, primary: true);
            if (item.GoToTab.HasValue && navigate != null)
                return ActionButton(item.GoToLabel, () => navigate(item.GoToTab.Value), primary: true);
            if (!string.IsNullOrEmpty(item.Prompt))
                return ActionButton("Copy AI prompt", () => CopyPrompt(item), primary: true);
            return null;
        }

        void FocusItem(CheckResult item)
        {
            var row = bodyHost.Query<VisualElement>(className: "lp-check-row").Where(r => r.userData == item).First();
            if (row == null) return;
            scroll.ScrollTo(row);
            row.AddToClassList("lp-check-row--highlight");
            row.schedule.Execute(() => row.RemoveFromClassList("lp-check-row--highlight")).StartingIn(1500);
        }

        static Label L(string text, string cls)
        {
            var label = new Label(text);
            label.AddToClassList(cls);
            return label;
        }

        static Label SectionTitle(string text)
        {
            var label = new Label(text);
            label.AddToClassList("lp-section-title");
            return label;
        }

        VisualElement GroupFoldout(Section section)
        {
            var color = section.HasFail ? ColFail
                : section.HasWarning ? ColWarn
                : section.AutomatedTotal == 0 ? ColManual
                : ColPass;

            var foldout = new Foldout { value = expandedGroups.Contains(section.Title) };
            foldout.AddToClassList("lp-group");
            foldout.RegisterValueChangedCallback(e =>
            {
                if (e.target != foldout) return;
                if (e.newValue) expandedGroups.Add(section.Title);
                else expandedGroups.Remove(section.Title);
            });

            // Header: title + count chip inside the foldout toggle.
            foldout.text = section.Title;
            var toggle = foldout.Q<Toggle>();
            var count = section.AutomatedTotal == 0
                ? (section.Items.All(i => i.Status == CheckStatus.Manual) ? $"{section.Items.Count} to check by hand" : "info")
                : section.HasFail || section.HasWarning
                    ? $"{section.Items.Count(i => i.IsOpen)} open  ·  {section.AutomatedPassed}/{section.AutomatedTotal} OK"
                    : $"{section.AutomatedPassed}/{section.AutomatedTotal} OK";
            var chip = Chip(count, color);
            chip.AddToClassList("lp-group-count");
            toggle?.Q(className: "unity-toggle__input")?.Add(chip);

            if (!string.IsNullOrEmpty(section.Subtitle))
            {
                var note = new Label(section.Subtitle);
                note.AddToClassList("lp-check-detail");
                note.style.marginBottom = 4;
                foldout.Add(note);
            }

            // Open items first, then informational/manual ones, then the passed ones.
            foreach (var item in section.Items.OrderBy(Rank))
                foldout.Add(Row(item, showArea: false));

            return foldout;
        }

        static int Rank(CheckResult item)
        {
            switch (item.Status)
            {
                case CheckStatus.Fail: return 0;
                case CheckStatus.Warning: return 1;
                case CheckStatus.Info: return 2;
                case CheckStatus.Manual: return 3;
                default: return 4;
            }
        }

        VisualElement Row(CheckResult item, bool showArea)
        {
            var accent = StatusColor(item.Status);

            var row = new VisualElement { userData = showArea ? item : null };
            row.AddToClassList("lp-check-row");
            row.style.borderLeftColor = accent;

            var glyph = new Label(Glyph(item.Status));
            glyph.AddToClassList("lp-check-glyph");
            glyph.style.color = accent;
            row.Add(glyph);

            var column = new VisualElement();
            column.AddToClassList("lp-check-body");
            row.Add(column);

            if (showArea && !string.IsNullOrEmpty(item.Area))
                column.Add(L(item.Area.ToUpperInvariant(), "lp-check-area"));

            column.Add(L(item.Title, "lp-check-title"));

            if (!string.IsNullOrEmpty(item.Detail))
                column.Add(L(item.Detail, "lp-check-detail"));

            if (item.CustomControl != null && !showArea)
            {
                var custom = item.CustomControl();
                if (custom != null)
                {
                    custom.style.marginTop = 6;
                    column.Add(custom);
                }
            }

            // Secondary links: evidence, docs, prompt (when it is not already the primary action).
            var links = new VisualElement();
            links.AddToClassList("lp-check-links");

            VisualElement facts = null;
            if (item.Facts.Count > 0)
            {
                facts = new VisualElement();
                facts.style.marginTop = 4;
                facts.style.display = DisplayStyle.None;
                foreach (var fact in item.Facts)
                    facts.Add(L("- " + fact, "lp-check-fact"));

                var visible = false;
                var toggleFacts = LinkButton($"Details ({item.Facts.Count})", null);
                toggleFacts.clicked += () =>
                {
                    visible = !visible;
                    facts.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
                    toggleFacts.text = visible ? "Hide details" : $"Details ({item.Facts.Count})";
                };
                links.Add(toggleFacts);
            }

            var primary = item.IsOpen || item.Action != null ? PrimaryButton(item) : null;
            var primaryIsPrompt = primary != null && item.Action == null && !(item.GoToTab.HasValue && navigate != null);

            if (!string.IsNullOrEmpty(item.Prompt) && !primaryIsPrompt)
                links.Add(LinkButton("Copy AI prompt", () => CopyPrompt(item)));

            if (item.GoToTab.HasValue && navigate != null && item.Action != null)
                links.Add(LinkButton(item.GoToLabel, () => navigate(item.GoToTab.Value)));

            if (!string.IsNullOrEmpty(item.DocsUrl))
                links.Add(LinkButton("Docs", () => Application.OpenURL(item.DocsUrl)));

            if (links.childCount > 0)
                column.Add(links);
            if (facts != null)
                column.Add(facts);

            if (primary != null)
            {
                var actions = new VisualElement();
                actions.AddToClassList("lp-check-actions");
                if (!item.IsOpen) primary.RemoveFromClassList("lp-action-btn--primary");
                actions.Add(primary);
                row.Add(actions);
            }

            return row;
        }

        void CopyPrompt(CheckResult item)
        {
            EditorGUIUtility.systemCopyBuffer = item.Prompt;
            Debug.Log("[LevelPlayHelper] Prompt copied to the clipboard:\n" + item.Prompt);
        }

        VisualElement Footer()
        {
            var footer = new VisualElement();
            footer.style.marginTop = 10;
            footer.style.flexDirection = FlexDirection.Row;
            footer.style.flexWrap = Wrap.Wrap;
            footer.style.alignItems = Align.Center;

            footer.Add(Chip("✕ Blocks", ColFail));
            footer.Add(Legend("ads or the build fail"));
            footer.Add(Chip("! Review", ColWarn));
            footer.Add(Legend("fix before release"));
            footer.Add(Chip("✓ OK", ColPass));
            footer.Add(Legend("done"));
            footer.Add(Chip("• By hand", ColManual));
            footer.Add(Legend("cannot be checked from the Editor"));

            var hint = new Label("Mock ads work in the Editor with any IDs; real ads need a device build.");
            hint.style.fontSize = 9.5f;
            hint.style.color = ColTextDim;
            hint.style.whiteSpace = WhiteSpace.Normal;
            hint.style.marginTop = 4;
            hint.style.width = Length.Percent(100);
            footer.Add(hint);

            return footer;
        }

        static Button ActionButton(string text, Action onClick, bool primary = false)
        {
            var button = new Button(onClick) { text = text };
            button.AddToClassList("lp-action-btn");
            if (primary) button.AddToClassList("lp-action-btn--primary");
            return button;
        }

        static Button LinkButton(string text, Action onClick)
        {
            var button = onClick != null ? new Button(onClick) : new Button();
            button.text = text;
            button.AddToClassList("lp-link-btn");
            return button;
        }

        static VisualElement Legend(string text)
        {
            var label = new Label(text);
            label.style.fontSize = 9.5f;
            label.style.color = ColTextDim;
            label.style.marginLeft = 4;
            label.style.marginRight = 10;
            return label;
        }

        static Label Chip(string text, Color color)
        {
            var chip = new Label(text);
            chip.style.fontSize = 9.5f;
            chip.style.unityFontStyleAndWeight = FontStyle.Bold;
            chip.style.color = color;
            chip.style.backgroundColor = new Color(color.r, color.g, color.b, 0.16f);
            chip.style.paddingLeft = 6;
            chip.style.paddingRight = 6;
            chip.style.paddingTop = 2;
            chip.style.paddingBottom = 2;
            chip.style.marginLeft = 4;
            chip.style.borderTopLeftRadius = 8;
            chip.style.borderTopRightRadius = 8;
            chip.style.borderBottomLeftRadius = 8;
            chip.style.borderBottomRightRadius = 8;
            return chip;
        }

        static Color StatusColor(CheckStatus status)
        {
            switch (status)
            {
                case CheckStatus.Pass: return ColPass;
                case CheckStatus.Warning: return ColWarn;
                case CheckStatus.Fail: return ColFail;
                case CheckStatus.Manual: return ColManual;
                default: return ColInfo;
            }
        }

        static string Glyph(CheckStatus status)
        {
            switch (status)
            {
                case CheckStatus.Pass: return "✓";
                case CheckStatus.Warning: return "!";
                case CheckStatus.Fail: return "✕";
                case CheckStatus.Manual: return "•";
                default: return "i";
            }
        }

        // ---------------------------------------------------------------- orchestration

        void RunChecks()
        {
            apiUsage = null;
            mediationSettings = null;
            networkSettings = null;

            sdkVersion = GetPackageVersion("com.unity.services.levelplay");
            helperVersion = GetHelperPackageVersion();
            helpers = FindHelperInstances();
            apiUsage = ScanProjectSources();

            sections.Clear();

            // Grouped by what the user does, not by internals. Every check still runs, in any order:
            // checks only read the shared scans above and remedies find items by title.
            BeginSection("SDK & packages", "The Ads Mediation package, its network adapters and the native libraries it needs on Android and iOS.");
            CheckSdkInstalled();
            CheckSdkVersion();
            CheckNetworkAdapters();
            CheckLegacyFolders();
            CheckAdvertisementLegacy();
            CheckMavenCentral();
            CheckAutoInitConflict();
            CheckDependencyManager();
            CheckAndroidResolvedDependencies();
            CheckAdapterDescriptors();
            CheckAndroidGradleTemplate();
            CheckIosCocoaPods();

            BeginSection("Account & ad units", "The helper prefab, its App Keys and Ad Unit IDs, and whether they match your LevelPlay account (Ad Units tab).");
            CheckHelperInstances();
            CheckHelperReachability();
            CheckHelperDuplicates();
            CheckAppKeys();
            CheckAdUnitMatrix();
            CheckFormatCoverage();
            CheckPlaceholders();
            CheckCredentialFormat();
            CheckCloudConsistency();

            BeginSection("Privacy & consent", "GDPR/CCPA/COPPA flags, the consent dialog and App Tracking Transparency on iOS (Ads & Privacy tab).");
            CheckConsentConfiguration();
            CheckConsentGate();
            CheckConsentTranslations();
            CheckTrackingPackage();
            CheckFirebaseAnalytics();

            BeginSection("Android & iOS build settings", "Player and mediation settings the LevelPlay SDK needs in a device build.");
            CheckInternetPermission();
            CheckAndroidBackend();
            CheckAndroidArchitectures();
            CheckAndroidAdIdPermission();
            CheckAndroidMinSdk();
            CheckIosSkAdNetwork();
            CheckAdmobSettings();

            BeginSection("Game code", "How the game calls ads: rewarded and interstitial flows, pacing, ad revenue (ILRD) and deprecated APIs.");
            CheckRewardedUsage();
            CheckInterstitialUsage();
            CheckBannerUsage();
            CheckCadenceConfiguration();
            CheckIlrdUsage();
            CheckPrivacyApiUsage();
            CheckDeprecatedApiUsage();
            CheckBidFloorUsage();

            BeginSection("Release flags", "Debug options that must be off in a store build (Testing tab).");
            CheckDeveloperFlags();
            CheckSdkDeveloperSettings();
            CheckTestSuiteFlag();
            CheckDebugOverlay();

            BeginSection("Testing in the Editor", "Play mode can serve LevelPlay mock ads and the Unity IAP fake store: no device, no IDs needed.");
            CheckEditorTestMode();
            CheckEditorMockAds();
            CheckIapFakeStore();

            BeginSection("Before you ship", "Cannot be checked from the Editor: go through these on a device before releasing.");
            ManualReleaseItems();

            ApplyRemedies();
            ApplyNavigation();

            lastRun = DateTime.Now;
            Rebuild();
        }

        void BeginSection(string title, string subtitle)
        {
            active = new Section { Title = title, Subtitle = subtitle };
            sections.Add(active);
        }

        CheckResult Add(CheckStatus status, string title, string detail = null, string docs = null, string actionLabel = null, Action action = null)
        {
            var item = new CheckResult
            {
                Title = title,
                Status = status,
                Detail = detail ?? "",
                Area = active.Title,
                DocsUrl = docs,
                ActionLabel = actionLabel,
                Action = action
            };
            active.Items.Add(item);
            return item;
        }

        CheckResult Manual(string title, string detail, string docs = null) => Add(CheckStatus.Manual, title, detail, docs);

        /// <summary>
        /// Points open items that are fixed by hand in another Manager tab to that tab, and gives every
        /// open item without any remedy a generic AI prompt, so no Warning/Fail is left without a next action.
        /// </summary>
        void ApplyNavigation()
        {
            GoTo("App Key set", "Open Ad Units", LevelPlayDashboardView.Tab.AdUnits);
            GoTo("Ad Unit IDs configured", "Open Ad Units", LevelPlayDashboardView.Tab.AdUnits);
            GoTo("Every ad format used by the code has IDs", "Open Ad Units", LevelPlayDashboardView.Tab.AdUnits);
            GoTo("No placeholder credentials", "Open Ad Units", LevelPlayDashboardView.Tab.AdUnits);
            GoTo("Credential format", "Open Ad Units", LevelPlayDashboardView.Tab.AdUnits);
            GoTo("Consent configuration", "Open Ads & Privacy", LevelPlayDashboardView.Tab.AdsAndPrivacy);
            GoTo("NSUserTrackingUsageDescription", "Open Ads & Privacy", LevelPlayDashboardView.Tab.AdsAndPrivacy);
            GoTo("Ad cadence configuration sane", "Open Ads & Privacy", LevelPlayDashboardView.Tab.AdsAndPrivacy);
            GoTo("Test Suite disabled for release", "Open Testing", LevelPlayDashboardView.Tab.Testing);
            GoTo("Enabled on Editor", "Open Testing", LevelPlayDashboardView.Tab.Testing);

            var cross = Find("Dashboard cross-check");
            if (cross != null)
            {
                if (!LevelPlayApiCredentials.HasCredentials)
                {
                    cross.GoToLabel = "Connect account";
                    cross.GoToTab = LevelPlayDashboardView.Tab.Account;
                }
                else if (cross.Status == CheckStatus.Info && cross.Action == null)
                {
                    if (!string.IsNullOrEmpty(LevelPlayAccountSync.LastError))
                        cross.Detail += " Last attempt failed: " + LevelPlayAccountSync.LastError;
                    cross.ActionLabel = "Load from account";
                    cross.Action = async () =>
                    {
                        await LevelPlayAccountSync.SyncAsync(helpers.Select(h => h.Component).FirstOrDefault());
                        RunChecks();
                    };
                }
                else if (cross.IsOpen)
                {
                    cross.GoToLabel = "Compare in Ad Units";
                    cross.GoToTab = LevelPlayDashboardView.Tab.AdUnits;
                }
            }

            foreach (var item in AllItems().Where(i => i.IsOpen))
            {
                if (item.Action == null && !item.GoToTab.HasValue && string.IsNullOrEmpty(item.Prompt))
                    item.Prompt = BuildPrompt(item, "Fix this so the check passes, keeping the change minimal. Read the evidence above and the project first.");
            }
        }

        void GoTo(string titlePrefix, string label, LevelPlayDashboardView.Tab tab)
        {
            foreach (var item in AllItems().Where(i => i.IsOpen && i.Title.StartsWith(titlePrefix, StringComparison.Ordinal)))
            {
                item.GoToLabel = label;
                item.GoToTab = tab;
            }
        }

        // ---------------------------------------------------------------- section 0: editor play mode

        void CheckEditorTestMode()
        {
            var wanted = LevelPlayEditorTestMode.EffectiveDefines;
            var enabled = LevelPlayEditorTestMode.Enabled;
            var consistent = LevelPlayEditorTestMode.IsConsistent(out var consistencyDetail);

            CheckStatus status;
            string detail;

            if (enabled && consistent)
            {
                status = CheckStatus.Pass;
                detail = "Active: your monetization assembly compiles in Play mode, so mock ads and the IAP fake store are available.";
            }
            else if (enabled)
            {
                status = CheckStatus.Warning;
                detail = consistencyDetail;
            }
            else if (!consistent)
            {
                status = CheckStatus.Warning;
                detail = consistencyDetail + " Use the switch in the Testing tab (or under Testing in the Editor below) to make the state consistent again.";
            }
            else if (wanted.Count > 0)
            {
                status = CheckStatus.Info;
                detail = "Off: Play mode keeps the no-op monetization service until you enable it.";
            }
            else
            {
                status = CheckStatus.Info;
                detail = "Nothing to enable: no project define gates your monetization assembly. Type one below if your code is gated.";
            }

            var item = Add(status, "Enabled on Editor", detail, null);
            item.Facts.Add(LevelPlayEditorTestMode.StatusText);
            item.Facts.Add("active build target: " + LevelPlayEditorTestMode.ActiveTargetName);
            item.Facts.Add("block builds while enabled: " + LevelPlayEditorTestMode.BlockBuilds);

            var candidates = LevelPlayEditorTestMode.DetectCandidates();
            item.Facts.Add(candidates.Count > 0
                ? "asmdef defineConstraints detected: " + string.Join(", ", candidates)
                : "no defineConstraints found in project asmdefs");

            item.CustomControl = BuildEditorTestModeControls;
        }

        VisualElement BuildEditorTestModeControls()
        {
            var box = new VisualElement();

            var toggle = new Toggle("Enabled on Editor") { value = LevelPlayEditorTestMode.Enabled };
            toggle.style.unityFontStyleAndWeight = FontStyle.Bold;
            toggle.RegisterValueChangedCallback(evt =>
            {
                LevelPlayEditorTestMode.SetEnabled(evt.newValue);
                RunChecks();
            });
            box.Add(toggle);

            var defines = new TextField("Defines") { value = LevelPlayEditorTestMode.ConfiguredDefinesText };
            defines.tooltip = "Separate with ';'. Leave empty to auto-detect the project's asmdef defineConstraints.";
            defines.style.marginTop = 4;
            defines.RegisterValueChangedCallback(evt => LevelPlayEditorTestMode.ConfiguredDefinesText = evt.newValue);
            box.Add(defines);

            var block = new Toggle("Block builds while enabled") { value = LevelPlayEditorTestMode.BlockBuilds };
            block.style.marginTop = 2;
            block.RegisterValueChangedCallback(evt => LevelPlayEditorTestMode.BlockBuilds = evt.newValue);
            box.Add(block);

            var note = new Label("Mock ads accept any credential, so the App Key and Ad Unit IDs can stay empty while you iterate. Real mediation only happens on a device build.");
            note.style.fontSize = 10;
            note.style.color = ColTextDim;
            note.style.whiteSpace = WhiteSpace.Normal;
            note.style.marginTop = 4;
            box.Add(note);

            return box;
        }

        void CheckEditorMockAds()
        {
            Add(CheckStatus.Info, "Editor mock ads",
                "In Play mode the LevelPlay SDK serves mock ads and the helper falls back to mock credentials when the Inspector is empty, so the rewarded/interstitial flows can be exercised without a device. " +
                "OnAdLoadFailed, clicks and ILRD only happen on a device build.",
                "https://docs.unity.com/en-us/grow/levelplay/sdk/unity/test-suite");
        }

        void CheckIapFakeStore()
        {
            var version = GetPackageVersion("com.unity.purchasing");
            if (string.IsNullOrEmpty(version))
            {
                Add(CheckStatus.Info, "In-app purchases (Editor fake store)",
                    "com.unity.purchasing is not installed, so there is no store to mock.");
                return;
            }

            Add(CheckStatus.Pass, "In-app purchases (Editor fake store)",
                $"Unity IAP {version} uses its built-in fake store in Play mode, so purchase, restore and entitlement flows run without Play Billing or the App Store. Real receipts require a device build.")
                .WithFacts("receipt validation is skipped in the Editor by design");
        }

        // ---------------------------------------------------------------- section 1: package & SDK

        void CheckSdkInstalled()
        {
            var type = Type.GetType("Unity.Services.LevelPlay.LevelPlay, Unity.LevelPlay");
            if (type == null)
            {
                Add(CheckStatus.Fail, "Ads Mediation package installed",
                    "Unity.Services.LevelPlay is not resolvable. Install it via Window > Package Manager > search 'Ads Mediation'. Without it every LevelPlay API fails with CS0246.",
                    "https://docs.unity.com/en-us/grow/levelplay/sdk/unity/unity-sdk-installation");
                return;
            }

            var item = Add(CheckStatus.Pass, "Ads Mediation package installed",
                "Unity.Services.LevelPlay assembly resolved.",
                "https://docs.unity.com/en-us/grow/levelplay/sdk/unity/unity-sdk-installation");
            if (!string.IsNullOrEmpty(sdkVersion)) item.Facts.Add("com.unity.services.levelplay " + sdkVersion);
            item.Facts.Add("assembly: " + type.Assembly.GetName().Name);
        }

        void CheckSdkVersion()
        {
            if (string.IsNullOrEmpty(sdkVersion))
            {
                Add(CheckStatus.Warning, "SDK version meets the privacy / ILRD minimums",
                    "Could not read the resolved package version, so the 9.4.0 (privacy) and 9.5.0 (per-instance ILRD) thresholds could not be verified.");
                return;
            }

            var parsed = ParseVersion(sdkVersion);
            if (parsed == null)
            {
                Add(CheckStatus.Warning, "SDK version meets the privacy / ILRD minimums", "Unparsable version: " + sdkVersion);
                return;
            }

            var min = new Version(9, 4, 0);
            var ilrd = new Version(9, 5, 0);

            if (parsed < min)
            {
                Add(CheckStatus.Fail, "SDK version meets the privacy / ILRD minimums",
                    $"LevelPlay {sdkVersion} is below 9.4.0: neither SetGDPRConsent nor SetGDPRConsents compile. Upgrade through Ads Mediation > Network Manager.")
                    .Facts.Add("required: >= 9.4.0 for privacy APIs, >= 9.5.0 for per-instance OnAdImpressionDataReady");
                return;
            }

            if (parsed < ilrd)
            {
                Add(CheckStatus.Warning, "SDK version meets the privacy / ILRD minimums",
                    $"LevelPlay {sdkVersion}: privacy APIs are available, but ILRD still uses the global OnImpressionDataReady (deprecated on 9.5.0+).")
                    .Facts.Add("SetGDPRConsent(bool): available");
                return;
            }

            Add(CheckStatus.Pass, "SDK version meets the privacy / ILRD minimums",
                $"LevelPlay {sdkVersion}: boolean GDPR consent and per-ad-instance OnAdImpressionDataReady are both available.")
                .Facts.Add("SetGDPRConsent(bool) / SetCCPA / SetCOPPA: available");
        }

        void CheckNetworkAdapters()
        {
            var editorDir = "Assets/LevelPlay/Editor";
            if (!Directory.Exists(editorDir))
            {
                Add(CheckStatus.Warning, "Mediation adapters present",
                    "Assets/LevelPlay/Editor does not exist yet - it is created by the Ads Mediation package. Open Ads Mediation > Network Manager once so the adapter descriptors are generated.",
                    "https://docs.unity.com/en-us/grow/levelplay/sdk/unity/unity-sdk-installation");
                return;
            }

            string[] files;
            try { files = Directory.GetFiles(editorDir, "*Dependencies.xml"); }
            catch (Exception e)
            {
                Add(CheckStatus.Warning, "Mediation adapters present", "Could not read " + editorDir + ": " + e.Message);
                return;
            }

            var adapters = files
                .Select(Path.GetFileNameWithoutExtension)
                .Where(n => n != null && n.IndexOf("Adapter", StringComparison.OrdinalIgnoreCase) >= 0)
                .Distinct()
                .OrderBy(n => n)
                .ToArray();

            var item = Add(adapters.Length > 0 ? CheckStatus.Pass : CheckStatus.Warning,
                "Mediation adapters present",
                adapters.Length > 0
                    ? $"{adapters.Length} adapter dependency descriptor(s) found. At least one network (Unity Ads ships with the package) must be active for ads to fill."
                    : "No adapter descriptors found. Add at least one network in Ads Mediation > Network Manager, otherwise no ad can fill on device.",
                "https://docs.unity.com/en-us/grow/levelplay/sdk/unity/unity-sdk-installation");
            foreach (var adapter in adapters)
                item.Facts.Add(adapter);
        }

        /// <summary>
        /// com.unity.ads ("Advertisement Legacy") next to Ads Mediation: Unity Ads demand already comes through
        /// LevelPlay's UnityAds adapter, so the legacy package ships a second Unity Ads SDK (duplicate classes on
        /// Android, double init, two consent paths). The calls have to move to LevelPlayHelper first.
        /// </summary>
        void CheckAdvertisementLegacy()
        {
#if LEVELPLAYHELPER_HAS_UNITY_ADS_LEGACY
            var users = new List<string>();
            try
            {
                foreach (var file in Directory.GetFiles("Assets", "*.cs", SearchOption.AllDirectories))
                {
                    var text = File.ReadAllText(file);
                    if (text.IndexOf("UnityEngine.Advertisements", StringComparison.Ordinal) >= 0 ||
                        text.IndexOf("Advertisement.Initialize", StringComparison.Ordinal) >= 0)
                        users.Add(file.Replace('\\', '/'));
                }
            }
            catch (Exception e)
            {
                users.Add("(scan failed: " + e.Message + ")");
            }

            var item = Add(CheckStatus.Warning, "No Advertisement Legacy package (com.unity.ads)",
                "com.unity.ads is installed next to Ads Mediation. LevelPlay already serves Unity Ads through its UnityAds adapter, " +
                "so this ships a second Unity Ads SDK (duplicate classes on Android, two inits, consent applied twice). " +
                (users.Count > 0
                    ? "Move the calls below to LevelPlayHelper (ShowRewardedAd/ShowInterstitial), then remove com.unity.ads."
                    : "No script uses it any more: remove com.unity.ads from Packages/manifest.json."));
            foreach (var user in users.Take(15))
                item.Facts.Add("uses Unity Ads directly: " + user);
            if (users.Count == 0)
                Fix(item, "Remove com.unity.ads", () =>
                {
                    UnityEditor.PackageManager.Client.Remove("com.unity.ads");
                    Debug.Log("[LevelPlayHelper] Removing com.unity.ads (Advertisement Legacy).");
                });
#else
            Add(CheckStatus.Pass, "No Advertisement Legacy package (com.unity.ads)",
                "Unity Ads demand comes only through LevelPlay's UnityAds adapter.");
#endif
        }

        void CheckLegacyFolders()
        {
            if (Directory.Exists("Assets/IronSource"))
            {
                Add(CheckStatus.Warning, "No legacy SDK copy left in Assets",
                    "Assets/IronSource exists. With the UPM distribution the old folder must be deleted - it duplicates the SDK and breaks the Android/iOS build.",
                    "https://docs.unity.com/grow/levelplay/sdk/unity/migrate-to-9-0-0/")
                    .Facts.Add("found: Assets/IronSource");
                return;
            }

            Add(CheckStatus.Pass, "No legacy SDK copy left in Assets",
                "No Assets/IronSource folder. (Assets/LevelPlay is expected: the UPM package writes its adapter descriptors and settings there.)");
        }

        void CheckMavenCentral()
        {
            var editorDir = "Assets/LevelPlay/Editor";
            if (!Directory.Exists(editorDir))
            {
                Add(CheckStatus.Info, "Android dependencies served from Maven Central",
                    "Adapter descriptors not generated yet - nothing to scan.");
                return;
            }

            var hits = new List<string>();
            try
            {
                foreach (var file in Directory.GetFiles(editorDir, "*Dependencies.xml"))
                {
                    var text = File.ReadAllText(file);
                    if (text.Contains("android-sdk.is.com"))
                        hits.Add(Path.GetFileName(file));
                }
            }
            catch (Exception e)
            {
                Add(CheckStatus.Warning, "Android dependencies served from Maven Central", "Scan failed: " + e.Message);
                return;
            }

            if (hits.Count > 0)
            {
                var item = Add(CheckStatus.Fail, "Android dependencies served from Maven Central",
                    "Descriptor(s) still point at android-sdk.is.com, which was retired. Android builds fail on dependency resolution. Update the Ads Mediation package so the descriptors use com.unity3d.ads-mediation artifacts.",
                    "https://docs.unity.com/en-us/grow/levelplay/sdk/unity/unity-sdk-installation");
                foreach (var hit in hits) item.Facts.Add(hit);
                return;
            }

            Add(CheckStatus.Pass, "Android dependencies served from Maven Central",
                "No android-sdk.is.com reference in the adapter descriptors.");
        }

        void CheckAutoInitConflict()
        {
            var settings = MediationSettingsAsset();
            if (settings == null)
            {
                Add(CheckStatus.Info, "SDK auto-init disabled",
                    "Assets/LevelPlay/Resources/LevelPlayMediationSettings.asset not found yet - it is created the first time the Ads Mediation settings are opened.");
                return;
            }

            var autoInit = GetBool(settings, "EnableIronsourceSDKInitAPI", false);
            var hasManualInit = apiUsage.ContainsKey("LevelPlay.Init") || helpers.Count > 0;

            if (autoInit && hasManualInit)
            {
                Add(CheckStatus.Warning, "SDK auto-init disabled",
                    "EnableIronsourceSDKInitAPI is ON while the project also initializes LevelPlay itself. Both paths run and the App Key can diverge - pick one (LevelPlayHelper needs its own Initialize()).",
                    "https://docs.unity.com/grow/levelplay/sdk/unity/developer-tools/")
                    .Facts.Add("EnableIronsourceSDKInitAPI = true");
                return;
            }

            Add(CheckStatus.Pass, "SDK auto-init disabled",
                autoInit
                    ? "Auto-init is ON and no manual initializer was detected - consistent."
                    : "Auto-init is OFF; initialization is driven by your own code (LevelPlayHelper).");
        }

        void CheckDeveloperFlags()
        {
            var settings = MediationSettingsAsset();
            if (settings == null)
            {
                Add(CheckStatus.Info, "Developer flags off for release", "Settings asset not present yet.");
                return;
            }

            var adapterDebug = GetBool(settings, "EnableAdapterDebug", false);
            var integrationHelper = GetBool(settings, "EnableIntegrationHelper", false);

            if (adapterDebug || integrationHelper)
            {
                var item = Add(CheckStatus.Warning, "Developer flags off for release",
                    "EnableAdapterDebug / EnableIntegrationHelper should be OFF for production. Turn them on only while diagnosing on device.");
                if (adapterDebug) item.Facts.Add("EnableAdapterDebug = true");
                if (integrationHelper) item.Facts.Add("EnableIntegrationHelper = true");
                return;
            }

            Add(CheckStatus.Pass, "Developer flags off for release",
                "EnableAdapterDebug and EnableIntegrationHelper are both off.");
        }

        void CheckSdkDeveloperSettings()
        {
            var settings = MediationSettingsAsset();
            if (settings == null)
            {
                Add(CheckStatus.Info, "Developer Settings App Keys filled",
                    "LevelPlay Mediation Settings asset not found yet.");
                return;
            }

            var android = GetString(settings, "AndroidAppKey");
            var ios = GetString(settings, "IOSAppKey");
            var bothEmpty = string.IsNullOrEmpty(android) && string.IsNullOrEmpty(ios);

            Add(bothEmpty ? CheckStatus.Info : CheckStatus.Pass, "Developer Settings App Keys filled",
                bothEmpty
                    ? "Ads Mediation > Developer Settings has no App Keys. That is fine while the helper supplies the App Key; the SDK only needs them for networks configured outside the helper (for example AdMob mediation)."
                    : "App Keys are present in Ads Mediation > Developer Settings.")
                .Facts.Add("Android: " + (string.IsNullOrEmpty(android) ? "empty" : Mask(android)));
        }

        // ---------------------------------------------------------------- section 2: native dependencies

        void CheckDependencyManager()
        {
            var edm4uPackage = GetPackageVersion("com.google.external-dependency-manager") != null;
            var jarResolver = Type.GetType("Google.JarResolver.PlayServicesSupport, Google.JarResolver") != null;

            var folders = new[]
            {
                "Assets/ExternalDependencyManager",
                "Assets/MobileDependencyResolver",
                "Assets/Mobile Dependency Resolver",
                "Assets/External Dependency Manager"
            }.Where(Directory.Exists).ToArray();

            var present = edm4uPackage || jarResolver || folders.Length > 0;
            var item = Add(present ? CheckStatus.Pass : CheckStatus.Warning, "Native dependency manager installed (EDM4U / UEDM / MDR)",
                present
                    ? "A dependency manager is available to resolve the LevelPlay native libraries."
                    : "No EDM4U / UEDM / MDR detected. Android/iOS builds fail without it (the code still compiles in the Editor). Restart Unity and accept the Mobile Dependency Resolver prompt, or install EDM4U.",
                "https://docs.unity.com/en-us/grow/levelplay/sdk/unity/unity-sdk-installation");
            if (edm4uPackage) item.Facts.Add("com.google.external-dependency-manager " + GetPackageVersion("com.google.external-dependency-manager"));
            if (jarResolver) item.Facts.Add("Google.JarResolver.PlayServicesSupport resolved");
            foreach (var folder in folders) item.Facts.Add(folder);
        }

        void CheckAndroidResolvedDependencies()
        {
            const string resolverXml = "ProjectSettings/AndroidResolverDependencies.xml";
            var hasGradleOutput = Directory.Exists("Assets/Plugins/Android")
                                  && Directory.GetFiles("Assets/Plugins/Android", "*", SearchOption.AllDirectories).Length > 0;

            if (!File.Exists(resolverXml))
            {
                Add(CheckStatus.Warning, "Android native dependencies resolved",
                    hasGradleOutput
                        ? "ProjectSettings/AndroidResolverDependencies.xml not found, but Assets/Plugins/Android already has content. Re-run Assets > External Dependency Manager > Android Resolver > Resolve so the resolved set is recorded and reproducible."
                        : "ProjectSettings/AndroidResolverDependencies.xml not found, so no Android resolve has been recorded. Run Assets > External Dependency Manager > Android Resolver > Resolve (newer MDR resolves automatically on build).");
                return;
            }

            var packages = ReadResolverPackages(resolverXml);
            var hasMediation = packages.Any(p => p.IndexOf("ads-mediation", StringComparison.OrdinalIgnoreCase) >= 0
                                                 || p.IndexOf("levelplay", StringComparison.OrdinalIgnoreCase) >= 0);
            var hasUnityAds = packages.Any(p => p.IndexOf("unity-ads", StringComparison.OrdinalIgnoreCase) >= 0);
            var hasAdsIdentifier = packages.Any(p => p.IndexOf("ads-identifier", StringComparison.OrdinalIgnoreCase) >= 0);

            var status = hasMediation ? CheckStatus.Pass : CheckStatus.Warning;
            var item = Add(status, "Android native dependencies resolved",
                hasMediation
                    ? "The LevelPlay mediation SDK and at least one adapter are recorded as resolved."
                    : "No LevelPlay mediation artifact in the recorded Android dependencies. Re-run the Android Resolver so the mediation SDK and adapters are pulled.",
                "https://docs.unity.com/en-us/grow/levelplay/sdk/unity/unity-sdk-installation");
            item.Facts.Add("mediation artifacts: " + (hasMediation ? "yes" : "no"));
            item.Facts.Add("unity-ads adapter: " + (hasUnityAds ? "yes" : "no"));
            item.Facts.Add("play-services-ads-identifier: " + (hasAdsIdentifier ? "yes" : "no"));
            foreach (var package in packages)
                item.Facts.Add("package: " + package);
        }

        void CheckAdapterDescriptors()
        {
            var editorDir = "Assets/LevelPlay/Editor";
            var xml = Directory.Exists(editorDir) ? Directory.GetFiles(editorDir, "*Dependencies.xml") : Array.Empty<string>();

            Add(xml.Length > 0 ? CheckStatus.Pass : CheckStatus.Warning, "Adapter dependency descriptors committed",
                xml.Length > 0
                    ? "The EDM4U descriptors that pull the adapter AARs/Pods are present in the project."
                    : "No *Dependencies.xml under Assets/LevelPlay/Editor. Open Ads Mediation > Network Manager once to generate them.",
                "https://docs.unity.com/en-us/grow/levelplay/sdk/unity/unity-sdk-installation")
                .Facts.Add(xml.Length + " descriptor(s)");
        }

        void CheckAndroidGradleTemplate()
        {
            var hasMainTemplate = File.Exists("Assets/Plugins/Android/mainTemplate.gradle");
            var hasLauncher = File.Exists("Assets/Plugins/Android/launcherTemplate.gradle");
            var hasProperties = File.Exists("Assets/Plugins/Android/gradleTemplate.properties");

            Add(CheckStatus.Info, "Android Gradle templates",
                hasMainTemplate || hasLauncher
                    ? "Custom Gradle template(s) are enabled - required by older LevelPlay packages and harmless with the current one."
                    : "No custom Gradle template. Current LevelPlay packages do not need one; only enable it if a build error asks for it.")
                .WithFacts(
                    "mainTemplate.gradle: " + (hasMainTemplate ? "present" : "absent"),
                    "launcherTemplate.gradle: " + (hasLauncher ? "present" : "absent"),
                    "gradleTemplate.properties: " + (hasProperties ? "present" : "absent"));
        }

        void CheckIosCocoaPods()
        {
            var podfile = File.Exists("Assets/Plugins/iOS/Podfile");
            var iosPlugins = Directory.Exists("Assets/Plugins/iOS");

            Add(podfile ? CheckStatus.Pass : CheckStatus.Info, "iOS CocoaPods installed",
                podfile
                    ? "A Podfile was generated for the iOS resolver output."
                    : "No Podfile under Assets/Plugins/iOS. Required only for iOS builds - run Assets > External Dependency Manager > iOS Resolver > Install Cocoapods.",
                "https://docs.unity.com/en-us/grow/levelplay/sdk/unity/unity-sdk-installation")
                .Facts.Add("Assets/Plugins/iOS: " + (iosPlugins ? "present" : "absent"));
        }

        void CheckInternetPermission()
        {
            var forced = PlayerSettings.Android.forceInternetPermission;
            const string manifest = "Assets/Plugins/Android/AndroidManifest.xml";
            var declared = File.Exists(manifest) && File.ReadAllText(manifest).Contains("android.permission.INTERNET");

            Add(forced || declared ? CheckStatus.Pass : CheckStatus.Warning, "Android INTERNET permission",
                forced || declared
                    ? "Internet access is granted for the Android build (ads require it)."
                    : "Android INTERNET permission was not detected. Enable Player Settings > Android > Internet Access (Force internet permission) or declare android.permission.INTERNET in the manifest.",
                null)
                .WithFacts(
                    "forceInternetPermission: " + forced,
                    "declared in custom manifest: " + declared);
        }

        // ---------------------------------------------------------------- section 3: helper component

        void CheckHelperInstances()
        {
            if (helpers.Count > 0)
            {
                var item = Add(CheckStatus.Pass, "LevelPlayHelper component present",
                    $"Found {helpers.Count} instance(s) across prefabs and open scenes.");
                foreach (var helper in helpers)
                    item.Facts.Add(helper.Location + (helper.IsPrefab ? " (prefab)" : " (scene)"));
                return;
            }

            Add(CheckStatus.Fail, "LevelPlayHelper component present",
                "No LevelPlayHelper (or subclass) found on any prefab or open scene. Add it to a persistent GameObject that exists before the first ad call.",
                "https://docs.unity.com/en-us/grow/levelplay/sdk/unity/unity-sdk-installation");
        }

        void CheckHelperReachability()
        {
            if (helpers.Count == 0)
                return;

            var firstScene = FirstEnabledScene();
            var reachable = new List<string>();
            var unreachable = new List<string>();

            foreach (var helper in helpers)
            {
                if (helper.IsPrefab)
                {
                    if (helper.Location.Replace('\\', '/').Contains("/Resources/"))
                        reachable.Add(helper.Location + " (Resources - instantiable at runtime)");
                    else
                        unreachable.Add(helper.Location + " (prefab outside a Resources folder)");
                    continue;
                }

                if (!string.IsNullOrEmpty(firstScene) && helper.Location == firstScene)
                    reachable.Add(helper.Location + " (first enabled build scene)");
                else
                    unreachable.Add(helper.Location + (string.IsNullOrEmpty(firstScene) ? "" : " (scene is not the first in Build Settings)"));
            }

            var item = Add(reachable.Count > 0 ? CheckStatus.Pass : CheckStatus.Warning, "Helper reachable at runtime",
                reachable.Count > 0
                    ? "At least one helper instance will exist at runtime before the first ad call."
                    : "The helper only exists in places the runtime will not load it from. Put it in the first enabled build scene, or in a prefab under a Resources folder that you instantiate at boot.",
                null);
            foreach (var entry in reachable) item.Facts.Add("ok: " + entry);
            foreach (var entry in unreachable) item.Facts.Add("unreachable: " + entry);
            if (!string.IsNullOrEmpty(firstScene)) item.Facts.Add("first enabled build scene: " + firstScene);
        }

        void CheckHelperDuplicates()
        {
            if (helpers.Count <= 1)
            {
                if (helpers.Count == 1)
                    Add(CheckStatus.Pass, "Single helper instance", "Exactly one LevelPlayHelper instance, so the singleton is unambiguous.");
                return;
            }

            Add(CheckStatus.Warning, "Single helper instance",
                $"{helpers.Count} LevelPlayHelper instances found. The component is a singleton (the second one destroys itself), which hides configuration mistakes - keep one, and make sure the surviving one (the prefab you instantiate) holds the credentials.")
                .Facts.Add("instances: " + helpers.Count);
        }

        void CheckDebugOverlay()
        {
            if (helpers.Count == 0)
                return;

            var helper = helpers.Select(h => h.Component).FirstOrDefault();
            if (helper == null)
                return;

            var so = new SerializedObject(helper);
            var enabled = GetBool(so, "enableDebugOverlay", true);

            var item = Add(enabled ? CheckStatus.Pass : CheckStatus.Info, "In-game debug overlay",
                enabled
                    ? "LevelPlayDebugOverlay auto-attaches in the Editor and Development Builds. It shows SDK state, per-format readiness, load retries and a live ad event log, and can force init/reload and show each format."
                    : "enableDebugOverlay is off. Turn it on to attach the in-game Ads debug page in dev builds (needs com.wagenheimer.debugkit); it is compiled out of release builds either way.",
                "https://docs.unity.com/en-us/grow/levelplay/sdk/unity/test-suite");
            item.Facts.Add("toggle key: F8 (or the DEBUG button); needs com.wagenheimer.debugkit");
            item.Facts.Add("enableDebugOverlay: " + enabled);
            item.Facts.Add("active in: Editor + Development Builds");
        }

        // ---------------------------------------------------------------- section 4: configuration

        void CheckAppKeys()
        {
            if (helpers.Count == 0)
                return;

            foreach (var helper in helpers.Select(h => h.Component).Distinct())
            {
                var so = new SerializedObject(helper);
                var android = GetString(so, "androidAppKey");
                var ios = GetString(so, "iosAppKey");

                var androidSet = !string.IsNullOrEmpty(android);
                var iosSet = !string.IsNullOrEmpty(ios);
                var androidPlaceholder = androidSet && IsPlaceholder(android);
                var iosPlaceholder = iosSet && IsPlaceholder(ios);

                CheckStatus status;
                string detail;
                if ((!androidSet && !iosSet) || androidPlaceholder || iosPlaceholder)
                {
                    status = CheckStatus.Fail;
                    detail = androidPlaceholder || iosPlaceholder
                        ? "The App Key still looks like a placeholder. Copy the real App Key from the LevelPlay dashboard (Apps > your app)."
                        : "Both App Key fields are empty. LevelPlay.Init cannot succeed without the App Key.";
                }
                else
                {
                    status = CheckStatus.Pass;
                    detail = "App Key is set per platform. Mock ads accept any value, but device builds need the real key from the dashboard.";
                }

                Add(status, "App Key set (" + helper.gameObject.name + ")", detail,
                    "https://docs.unity.com/en-us/grow/levelplay/platform/get-started/add-app")
                    .WithFacts(
                        "Android: " + Describe(android),
                        "iOS: " + Describe(ios));
            }
        }

        void CheckAdUnitMatrix()
        {
            if (helpers.Count == 0)
                return;

            foreach (var helper in helpers.Select(h => h.Component).Distinct())
            {
                var so = new SerializedObject(helper);
                var rows = new[]
                {
                    ("Android", "interstitial", GetString(so, "androidInterstitialAdUnitId")),
                    ("Android", "rewarded", GetString(so, "androidRewardedAdUnitId")),
                    ("Android", "banner", GetString(so, "androidBannerAdUnitId")),
                    ("iOS", "interstitial", GetString(so, "iosInterstitialAdUnitId")),
                    ("iOS", "rewarded", GetString(so, "iosRewardedAdUnitId")),
                    ("iOS", "banner", GetString(so, "iosBannerAdUnitId"))
                };

                var filled = rows.Count(r => !string.IsNullOrEmpty(r.Item3));
                var item = Add(filled > 0 ? CheckStatus.Pass : CheckStatus.Fail,
                    "Ad Unit IDs configured (" + helper.gameObject.name + ")",
                    filled > 0
                        ? "At least one ad format has an Ad Unit ID. An empty field disables that format on that platform."
                        : "No Ad Unit ID configured on either platform, so no ad format can load.",
                    "https://docs.unity.com/en-us/grow/levelplay/platform/get-started/ad-units");

                foreach (var (platform, format, value) in rows)
                    item.Facts.Add($"{platform} {format}: " + (string.IsNullOrEmpty(value) ? "empty (format disabled)" : Mask(value)));
            }
        }

        void CheckFormatCoverage()
        {
            if (helpers.Count == 0)
                return;

            var helper = helpers[0].Component;
            var so = new SerializedObject(helper);

            var usesRewarded = apiUsage.ContainsKey("ShowRewarded");
            var usesInterstitial = apiUsage.ContainsKey("ShowInterstitial");
            var usesBanner = apiUsage.ContainsKey("ShowBanner") || apiUsage.ContainsKey("CreateBanner");

            // Per-platform: an ID missing on only one platform used to pass silently because the
            // old check required BOTH platforms to be empty before warning.
            var missingAndroid = new List<string>();
            var missingIos = new List<string>();

            if (usesRewarded)
            {
                if (string.IsNullOrEmpty(GetString(so, "androidRewardedAdUnitId"))) missingAndroid.Add("rewarded");
                if (string.IsNullOrEmpty(GetString(so, "iosRewardedAdUnitId"))) missingIos.Add("rewarded");
            }
            if (usesInterstitial)
            {
                if (string.IsNullOrEmpty(GetString(so, "androidInterstitialAdUnitId"))) missingAndroid.Add("interstitial");
                if (string.IsNullOrEmpty(GetString(so, "iosInterstitialAdUnitId"))) missingIos.Add("interstitial");
            }
            if (usesBanner)
            {
                if (string.IsNullOrEmpty(GetString(so, "androidBannerAdUnitId"))) missingAndroid.Add("banner");
                if (string.IsNullOrEmpty(GetString(so, "iosBannerAdUnitId"))) missingIos.Add("banner");
            }

            var facts = new[]
            {
                "rewarded used: " + usesRewarded,
                "interstitial used: " + usesInterstitial,
                "banner used: " + usesBanner,
                "missing on Android: " + (missingAndroid.Count == 0 ? "none" : string.Join(", ", missingAndroid)),
                "missing on iOS: " + (missingIos.Count == 0 ? "none" : string.Join(", ", missingIos))
            };

            if (missingAndroid.Count == 0 && missingIos.Count == 0)
            {
                Add(CheckStatus.Pass, "Every ad format used by the code has IDs on both platforms",
                    $"Project code uses: {DescribeUsage(usesRewarded, usesInterstitial, usesBanner)}.")
                    .WithFacts(facts);
                return;
            }

            var detail = "A format the project calls has no Ad Unit ID for a platform:";
            if (missingAndroid.Count > 0) detail += " Android needs " + string.Join(", ", missingAndroid) + ".";
            if (missingIos.Count > 0) detail += " iOS needs " + string.Join(", ", missingIos) + ".";
            detail += " An empty field disables that format on that platform; the Editor mock ads hide this, so it only shows up on a device build.";

            Add(CheckStatus.Warning, "Every ad format used by the code has IDs on both platforms",
                detail,
                "https://docs.unity.com/en-us/grow/levelplay/platform/get-started/ad-units")
                .WithFacts(facts);
        }

        void CheckConsentConfiguration()
        {
            if (helpers.Count == 0)
                return;

            foreach (var helper in helpers.Select(h => h.Component).Distinct())
            {
                var so = new SerializedObject(helper);
                var consent = so.FindProperty("consentConfig");
                var gdpr = GetNestedBool(consent, "enableGDPRConsent", true);
                var ccpa = GetNestedBool(consent, "ccpaOptOut", false);
                var coppa = GetNestedBool(consent, "coppaChildDirected", false);

                Add(CheckStatus.Info, "Consent configuration (" + helper.gameObject.name + ")",
                    "Privacy flags are applied before LevelPlay.Init(). Whether GDPR/CCPA/COPPA applies to your app is a legal question - review it with counsel.",
                    "https://docs.unity.com/en-us/grow/levelplay/sdk/unity/regulation-advanced-settings")
                    .WithFacts(
                        "enableGDPRConsent: " + gdpr + " (reads PlayerPrefs 'UserConsent', 1 = consented)",
                        "ccpaOptOut: " + ccpa,
                        "coppaChildDirected: " + coppa);

                if (apiUsage.ContainsKey("SetUserConsent"))
                    Add(CheckStatus.Pass, "Consent collected then re-applied",
                        "SetUserConsent(...) is called from project code, so the consent answer is persisted and re-applied on the next launch.")
                        .Facts.Add("uses: SetUserConsent");
            }
        }

        void CheckCadenceConfiguration()
        {
            if (helpers.Count == 0)
                return;

            foreach (var helper in helpers.Select(h => h.Component).Distinct())
            {
                var so = new SerializedObject(helper);
                var ads = so.FindProperty("adsConfig");
                var min = GetNestedInt(ads, "minAdInterval", 2);
                var initial = GetNestedInt(ads, "initialAdInterval", 5);
                var reduce = GetNestedInt(ads, "adsNeededToReduceInterval", 3);

                var ok = min > 0 && initial > 0 && reduce > 0 && initial >= min;
                Add(ok ? CheckStatus.Pass : CheckStatus.Warning, "Ad cadence configuration sane",
                    ok
                        ? "Cadence values are positive and the initial interval is not shorter than the minimum interval."
                        : "Cadence values look inconsistent (zero/negative, or initialAdInterval below minAdInterval). Interstitial pacing is what protects retention.",
                    "https://docs.unity.com/en-us/grow/levelplay/sdk/unity/unity-sdk-installation")
                    .WithFacts(
                        $"minAdInterval: {min}",
                        $"initialAdInterval: {initial}",
                        $"adsNeededToReduceInterval: {reduce}");
            }
        }

        void CheckTestSuiteFlag()
        {
            if (helpers.Count == 0)
                return;

            foreach (var helper in helpers.Select(h => h.Component).Distinct())
            {
                var so = new SerializedObject(helper);
                var enabled = GetBool(so, "enableTestSuite", false);

                Add(enabled ? CheckStatus.Warning : CheckStatus.Pass, "Test Suite disabled for release",
                    enabled
                        ? "Enable Test Suite is ON. That is what you want while validating on device - turn it OFF before shipping."
                        : "Test Suite is off. Turn it on temporarily to validate the integration on a physical device.",
                    "https://docs.unity.com/en-us/grow/levelplay/sdk/unity/test-suite");
            }
        }

        void CheckPlaceholders()
        {
            if (helpers.Count == 0)
                return;

            var suspicious = new List<string>();
            foreach (var helper in helpers.Select(h => h.Component).Distinct())
            {
                var so = new SerializedObject(helper);
                foreach (var field in new[]
                         {
                             "androidAppKey", "iosAppKey", "androidInterstitialAdUnitId", "androidRewardedAdUnitId",
                             "androidBannerAdUnitId", "iosInterstitialAdUnitId", "iosRewardedAdUnitId", "iosBannerAdUnitId"
                         })
                {
                    var value = GetString(so, field);
                    if (!string.IsNullOrEmpty(value) && IsPlaceholder(value))
                        suspicious.Add(field + " = " + value);
                }
            }

            if (suspicious.Count > 0)
            {
                var item = Add(CheckStatus.Fail, "No placeholder credentials",
                    "Editor mock ads accept any value, so dummies are easy to ship by accident. Replace these with the real dashboard values.",
                    "https://platform.ironsrc.com/");
                foreach (var entry in suspicious) item.Facts.Add(entry);
                return;
            }

            Add(CheckStatus.Pass, "No placeholder credentials",
                "No test/editor/YOUR_* placeholder detected in the helper credentials.");
        }

        /// <summary>
        /// Validates the shape of the App Keys and Ad Unit IDs. LevelPlay credentials are plain
        /// lowercase alphanumeric strings, so whitespace, uppercase, separators, URLs or an AdMob
        /// unit id pasted into the wrong field are detectable here - and each of them makes the SDK
        /// reject the ad unit at runtime ("invalid ad unit id") even though the field is not empty.
        /// </summary>
        void CheckCredentialFormat()
        {
            if (helpers.Count == 0)
                return;

            foreach (var helper in helpers.Select(h => h.Component).Distinct())
            {
                var so = new SerializedObject(helper);
                var rows = new[]
                {
                    ("androidAppKey", "Android App Key", true),
                    ("iosAppKey", "iOS App Key", true),
                    ("androidInterstitialAdUnitId", "Android interstitial", false),
                    ("androidRewardedAdUnitId", "Android rewarded", false),
                    ("androidBannerAdUnitId", "Android banner", false),
                    ("iosInterstitialAdUnitId", "iOS interstitial", false),
                    ("iosRewardedAdUnitId", "iOS rewarded", false),
                    ("iosBannerAdUnitId", "iOS banner", false)
                };

                var invalid = new List<string>();
                var suspect = new List<string>();

                foreach (var (field, label, isAppKey) in rows)
                {
                    var value = GetString(so, field);
                    if (string.IsNullOrEmpty(value) || IsPlaceholder(value))
                        continue;

                    var reason = CredentialValidation.DescribeProblem(value, isAppKey);
                    if (reason == null)
                        continue;

                    var entry = $"{label}: {reason} ({Mask(value)})";
                    if (reason.StartsWith("length")) suspect.Add(entry);
                    else invalid.Add(entry);
                }

                var item = Add(
                    invalid.Count > 0 ? CheckStatus.Fail
                    : suspect.Count > 0 ? CheckStatus.Warning
                    : CheckStatus.Pass,
                    "Credential format (" + helper.gameObject.name + ")",
                    invalid.Count > 0
                        ? "One or more credentials are not shaped like LevelPlay values. The SDK rejects such an ad unit at runtime with 'invalid ad unit id', so ads never load even though the field looks filled."
                        : suspect.Count > 0
                            ? "The credentials are alphanumeric but an unusual length was found - double-check they were copied from the right app in the LevelPlay dashboard."
                            : "App Keys and Ad Unit IDs look like LevelPlay credentials (plain lowercase alphanumeric).",
                    "https://docs.unity.com/en-us/grow/levelplay/platform/get-started/add-app");

                foreach (var entry in invalid) item.Facts.Add("invalid: " + entry);
                foreach (var entry in suspect) item.Facts.Add("check length: " + entry);
            }
        }

        /// <summary>
        /// Cross-checks the credentials on the helper against the account state. Delegates to
        /// <see cref="LevelPlayVerifier"/> so the Cloud tab's Verify button and this row always
        /// report identical findings - this is what catches the runtime "invalid ad unit id".
        /// </summary>
        void CheckCloudConsistency()
        {
            if (helpers.Count == 0)
                return;

            var report = LevelPlayVerifier.Verify(new SerializedObject(helpers[0].Component));

            if (!report.HasAccountData)
            {
                if (!LevelPlayApiCredentials.HasCredentials)
                {
                    var api = Add(CheckStatus.Warning, "Dashboard cross-check",
                        "LevelPlay API access is not set up on this machine, so the App Key and Ad Unit IDs cannot be checked " +
                        "against the account (a wrong ID only shows up on device as \"invalid ad unit\"). In the LevelPlay platform " +
                        "open My Account > API, copy the Secret Key and the Refresh Token, paste them in LevelPlay Manager > LevelPlay Account " +
                        "and press Connect & load apps. They are stored in EditorPrefs only, never in the project.",
                        "https://platform.ironsrc.com/");
                    api.Facts.Add("API credentials: none on this machine");
                    return;
                }

                Add(CheckStatus.Info, "Dashboard cross-check",
                    "API credentials are set but nothing was fetched yet. Press Load from account here (or Reload in the Ad Units tab).",
                    null);
                return;
            }

            var status = report.Errors > 0 ? CheckStatus.Fail
                : report.Warnings > 0 ? CheckStatus.Warning
                : CheckStatus.Pass;

            var detail = report.Errors > 0
                ? "The credentials do not match the account: those ad units fail or never fill on device."
                : report.Warnings > 0
                    ? "The credentials match the account, but something below will keep ads from filling."
                    : $"Everything matches the account ({report.OkCount} check(s) passed).";

            var item = Add(status, "Dashboard cross-check", detail, "https://platform.ironsrc.com/");
            item.Facts.Add("fetched at: " + LevelPlayCloudCache.LastFetchUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm"));

            foreach (var finding in report.Findings)
            {
                var prefix = finding.Level == LevelPlayVerifier.Level.Error ? "error: "
                    : finding.Level == LevelPlayVerifier.Level.Warning ? "warning: "
                    : "ok: ";
                item.Facts.Add(prefix + finding.Text);
            }

            if (report.Findings.Any(f => f.UnityAds && f.Level == LevelPlayVerifier.Level.Error))
            {
                var helper = helpers[0].Component;
                item.ActionLabel = "Set up Unity Ads...";
                item.Action = async () =>
                {
                    await LevelPlayUnityAdsSetup.RunInteractiveAsync(helper);
                    await LevelPlayAccountSync.SyncAsync(helper);
                    RunChecks();
                };
            }
        }

        // ---------------------------------------------------------------- section 5: Android build

        void CheckAndroidBackend()
        {
            var backend = PlayerSettings.GetScriptingBackend(NamedBuildTarget.Android);
            Add(backend == ScriptingImplementation.IL2CPP ? CheckStatus.Pass : CheckStatus.Warning, "Android scripting backend is IL2CPP",
                backend == ScriptingImplementation.IL2CPP
                    ? "IL2CPP is set, which the native LevelPlay libraries require."
                    : "Android is using Mono. Switch to IL2CPP (Player Settings > Android > Other Settings); the mediation SDK targets IL2CPP builds.")
                .Facts.Add("ScriptingBackend: " + backend);
        }

        void CheckAndroidArchitectures()
        {
            var architectures = PlayerSettings.Android.targetArchitectures;
            var hasArm64 = (architectures & AndroidArchitecture.ARM64) != 0;

            Add(hasArm64 ? CheckStatus.Pass : CheckStatus.Warning, "Android target includes ARM64",
                hasArm64
                    ? "ARM64 is included - required by Google Play and by the LevelPlay native libraries."
                    : "ARM64 is missing from Target Architectures. Google Play rejects new uploads without it, and the mediation AARs are arm64-only for some networks.")
                .Facts.Add("targetArchitectures: " + architectures);
        }

        void CheckAndroidAdIdPermission()
        {
            var target = (int)PlayerSettings.Android.targetSdkVersion;
            var api33Plus = target == 0 || target >= 33;

            const string customManifest = "Assets/Plugins/Android/AndroidManifest.xml";
            var declaredInManifest = File.Exists(customManifest)
                                     && File.ReadAllText(customManifest).Contains("com.google.android.gms.permission.AD_ID");

            var settings = MediationSettingsAsset();
            var sdkDeclares = settings != null && GetBool(settings, "DeclareAD_IDPermission", false);

            var resolverProvides = ReadResolverPackages("ProjectSettings/AndroidResolverDependencies.xml")
                .Any(p => p.IndexOf("ads-identifier", StringComparison.OrdinalIgnoreCase) >= 0
                          || p.IndexOf("play-services-ads", StringComparison.OrdinalIgnoreCase) >= 0);

            var item = Add(CheckStatus.Info, "Android AD_ID permission (API 33+)", "");

            if (!api33Plus)
            {
                item.Status = CheckStatus.Pass;
                item.Detail = $"Target API is {target}, below 33 - the AD_ID permission is not required.";
                return;
            }

            item.Facts.Add("targetSdk: " + (target == 0 ? "Automatic (33+)" : target.ToString()));
            item.Facts.Add("declared in custom AndroidManifest.xml: " + declaredInManifest);
            item.Facts.Add("LevelPlay DeclareAD_IDPermission flag: " + sdkDeclares);
            item.Facts.Add("play-services-ads-identifier resolved (AAR declares it): " + resolverProvides);

            if (declaredInManifest || sdkDeclares || resolverProvides)
            {
                item.Status = CheckStatus.Pass;
                item.Detail = declaredInManifest
                    ? "Declared in the project's AndroidManifest.xml."
                    : sdkDeclares
                        ? "The LevelPlay SDK declares it during the build (DeclareAD_IDPermission is ON)."
                        : "Provided by the resolved play-services-ads-identifier AAR, whose manifest is merged into the build - no custom manifest needed.";
                return;
            }

            item.Status = CheckStatus.Fail;
            item.Detail = "Targeting API 33+ without com.google.android.gms.permission.AD_ID. Advertising ID access fails on Android 13+, which hurts attribution and eCPM. Declare it in a custom AndroidManifest.xml or enable DeclareAD_IDPermission in Ads Mediation settings.";
            item.DocsUrl = "https://docs.unity.com/en-us/grow/levelplay/sdk/unity/unity-sdk-installation";
        }

        void CheckAndroidMinSdk()
        {
            var min = (int)PlayerSettings.Android.minSdkVersion;
            Add(CheckStatus.Info, "Android min SDK reported",
                "LevelPlay's native SDK declares its own minimum; make sure the project minimum is at or above it (see the Android SDK integration docs).")
                .Facts.Add("minSdkVersion: " + (min == 0 ? "Automatic" : min.ToString()));
        }

        // ---------------------------------------------------------------- section 6: iOS build

        const string TrackingCheckerMenu = "Tools/Wagenheimer/Tracking/Tracking Checker...";
        const string TrackingPackageTitle = "App Tracking Transparency: com.wagenheimer.tracking";

        /// <summary>
        /// The tracking package is required: it owns ATT and the Info.plist purpose string, and
        /// LevelPlay.Init() waits for its answer. Its own checker covers the ATT details.
        /// </summary>
        void CheckTrackingPackage()
        {
            var installed = TrackingPackageInstaller.FindInstalled();
            if (installed == null || !TrackingPackageInstaller.MeetsMinimum(installed.version))
            {
                var missing = Add(CheckStatus.Fail, TrackingPackageTitle,
                    (installed == null
                        ? "The tracking package is not installed. "
                        : "The installed tracking package (" + installed.version + ") is older than " + TrackingPackageInstaller.MinimumVersion + ". ") +
                    "LevelPlayHelper requires it: it owns App Tracking Transparency and the NSUserTrackingUsageDescription purpose string, " +
                    "and LevelPlay.Init() waits for its answer." +
                    (TrackingPackageInstaller.IsInstalling ? " Installing now..." : string.Empty),
                    "https://github.com/wagenheimer/UnityTracking");
                missing.Facts.Add("required: " + TrackingPackageInstaller.PackageName + " >= " + TrackingPackageInstaller.MinimumVersion);
                missing.Facts.Add("install: " + TrackingPackageInstaller.GitUrl);
                Fix(missing, installed == null ? "Install tracking package" : "Update tracking package",
                    () => TrackingPackageInstaller.EnsureInstalled(true));
                return;
            }

            var item = Add(CheckStatus.Pass, TrackingPackageTitle,
                "Installed. The tracking package owns ATT: it shows the alert, writes the purpose string only into the builds that " +
                "declare tracking, and the helper waits for its answer before LevelPlay.Init() (InitializationGate). " +
                "Open its checker for the ATT settings, purpose string and build profiles.",
                "https://github.com/wagenheimer/UnityTracking");
            item.Facts.Add("version: " + installed.version + " (minimum " + TrackingPackageInstaller.MinimumVersion + ")");
            item.Facts.Add("gate: TrackingConsent.IsResolved before LevelPlay.Init()");
            Fix(item, "Open Tracking Checker", () =>
            {
                if (!EditorApplication.ExecuteMenuItem(TrackingCheckerMenu))
                    Debug.LogWarning("[LevelPlayHelper] Menu not found: " + TrackingCheckerMenu);
            });
        }

        const string FirebaseAnalyticsPackage = "com.google.firebase.analytics";
        const string FirebaseAnalyticsTitle = "Firebase Analytics (Unity Ads optimization): com.google.firebase.analytics";
        const string FirebaseDisableDefine = "LEVELPLAYHELPER_DISABLE_FIREBASE_CONSENT";
        const string FirebaseSetupDocs = "https://firebase.google.com/docs/unity/setup";

        /// <summary>
        /// Firebase Analytics is the GA4 property Unity Ads uses to optimize ad delivery, so it is needed for a game that
        /// serves Unity Ads on Android/iOS. The package never builds its Firebase bridge for desktop players: a sandboxed
        /// macOS app aborts at launch on the first Firebase call, which no try/catch can stop.
        /// </summary>
        void CheckFirebaseAnalytics()
        {
            var platforms = new[]
            {
                "Android: used (bridge assembly built, config google-services.json)",
                "iOS: used (bridge assembly built, config GoogleService-Info.plist)",
                "Editor: used (the bridge runs in Play mode)",
                "Windows / macOS / Linux players: NOT used, the bridge is never built and no Firebase call runs " +
                "(a Firebase call in a sandboxed macOS app aborts at launch: \"Firebase failed to create semaphore\")"
            };

            var installed = UnityEditor.PackageManager.PackageInfo.FindForPackageName(FirebaseAnalyticsPackage);
            if (installed == null)
            {
                var missing = Add(CheckStatus.Warning, FirebaseAnalyticsTitle,
                    "Not installed. Unity Ads uses the Firebase Analytics (GA4) data of your game to optimize which ads it serves, so a " +
                    "game that shows Unity Ads on Android/iOS should have it. Install the Firebase Unity SDK (FirebaseApp + FirebaseAnalytics " +
                    "packages) and add the config files; LevelPlayHelper then starts it by itself and keeps collection off until the " +
                    "player consents. No code or scene setup is needed.",
                    FirebaseSetupDocs);
                missing.Facts.Add("required packages: com.google.firebase.app + " + FirebaseAnalyticsPackage);
                foreach (var line in platforms) missing.Facts.Add(line);
                return;
            }

            var problems = new List<string>();
            var facts = new List<string>
            {
                "version: " + installed.version,
                "bridge: FirebaseAnalyticsConsent (assembly Wagenheimer.LevelPlayHelper.Firebase), created automatically after the first scene",
                "consent: collection stays off until ConsentGate has a yes, and goes off again on opt-out"
            };
            facts.AddRange(platforms);

            if (!FirebaseConfigExists("google-services.json", "Assets"))
                problems.Add("Android config Assets/google-services.json is missing: Firebase stays unavailable on Android and analytics stay off.");
            if (!FirebaseConfigExists("GoogleService-Info.plist", "Assets"))
                problems.Add("iOS config Assets/GoogleService-Info.plist is missing: Firebase stays unavailable on iOS and analytics stay off.");

            foreach (var target in new[] { NamedBuildTarget.Android, NamedBuildTarget.iOS })
            {
                var defines = PlayerSettings.GetScriptingDefineSymbols(target);
                if (defines.Split(';').Contains(FirebaseDisableDefine))
                    problems.Add("The define " + FirebaseDisableDefine + " is set for " + target.TargetName + ": the Firebase bridge is turned off there.");
            }

            var item = Add(problems.Count == 0 ? CheckStatus.Pass : CheckStatus.Warning, FirebaseAnalyticsTitle,
                problems.Count == 0
                    ? "Installed and wired. The package starts Firebase Analytics on Android/iOS (and in the Editor) and ties it to the " +
                      "consent gate; desktop players never touch Firebase. Do not call Firebase from desktop code in your game either."
                    : string.Join(" ", problems),
                FirebaseSetupDocs);
            foreach (var fact in facts) item.Facts.Add(fact);
        }

        static bool FirebaseConfigExists(string fileName, string root)
        {
            try { return Directory.GetFiles(root, fileName, SearchOption.AllDirectories).Length > 0; }
            catch (Exception) { return false; }
        }

        void CheckIosSkAdNetwork()
        {
            var so = NetworkSettingsAsset();
            if (so == null)
            {
                Add(CheckStatus.Info, "iOS SKAdNetwork IDs automated",
                    "Network Manager settings asset not found - open Ads Mediation > Network Manager once to generate it.");
                return;
            }

            var enabled = GetBool(so, "AddNetworksSkadnetworkID", false);

            Add(enabled ? CheckStatus.Pass : CheckStatus.Warning, "iOS SKAdNetwork IDs automated",
                enabled
                    ? "The SDK injects the networks' SKAdNetwork IDs into Info.plist at build time."
                    : "SKAdNetwork automation is OFF in the Network Manager. Enable it so the mediated networks' SKAdNetwork IDs land in Info.plist.",
                "https://docs.unity.com/en-us/grow/levelplay/sdk/unity/unity-sdk-installation")
                .Facts.Add("asset: " + so.targetObject.name);
        }

        void CheckAdmobSettings()
        {
            const string knownPath = "Assets/LevelPlay/Resources/LevelPlayMediatedNetworkSettings.asset";
            var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(knownPath);
            var path = knownPath;

            if (asset == null)
            {
                var assets = AssetDatabase.FindAssets("t:LevelPlayMediationNetworkSettings");
                if (assets.Length > 0)
                {
                    path = AssetDatabase.GUIDToAssetPath(assets[0]);
                    asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(path);
                }
            }

            if (asset == null)
            {
                Add(CheckStatus.Info, "AdMob mediation settings (only if AdMob is used)",
                    "No LevelPlayMediatedNetworkSettings asset yet - created when AdMob is enabled in Ads Mediation settings.");
                return;
            }

            var so = new SerializedObject(asset);
            var enabled = GetBool(so, "EnableAdmob", false);
            var androidId = GetString(so, "AdmobAndroidAppId");
            var iosId = GetString(so, "AdmobIOSAppId");

            if (!enabled)
            {
                Add(CheckStatus.Pass, "AdMob mediation settings (only if AdMob is used)",
                    "AdMob mediation is disabled - nothing to configure.");
                return;
            }

            var missing = new List<string>();
            if (string.IsNullOrEmpty(androidId) || !androidId.StartsWith("ca-app-pub-")) missing.Add("AdmobAndroidAppId");
            if (string.IsNullOrEmpty(iosId) || !iosId.StartsWith("ca-app-pub-")) missing.Add("AdmobIOSAppId");

            var item = Add(missing.Count == 0 ? CheckStatus.Pass : CheckStatus.Fail, "AdMob mediation settings (only if AdMob is used)",
                missing.Count == 0
                    ? "AdMob is enabled and both app IDs look valid."
                    : "AdMob is enabled but these IDs are missing or malformed (they start with ca-app-pub-): " + string.Join(", ", missing) + ".");
            if (!string.IsNullOrEmpty(androidId)) item.Facts.Add("Android: " + Mask(androidId));
            if (!string.IsNullOrEmpty(iosId)) item.Facts.Add("iOS: " + Mask(iosId));
        }

        // ---------------------------------------------------------------- section 7: project code

        void CheckRewardedUsage()
        {
            var uses = apiUsage.ContainsKey("ShowRewarded") || apiUsage.ContainsKey("ShowRewardedAd");
            if (!uses)
            {
                Add(CheckStatus.Info, "Rewarded flow", "No rewarded call found in project code. LevelPlayHelper already handles load/reload, placement checks and the reward callback.");
                return;
            }

            var loadGuard = apiUsage.ContainsKey("IsRewardedAdReady") || apiUsage.ContainsKey("RewardedReady");
            Add(loadGuard ? CheckStatus.Pass : CheckStatus.Warning, "Rewarded flow",
                loadGuard
                    ? "The rewarded button path checks readiness before showing, so the UI can degrade gracefully when inventory is empty."
                    : "Rewarded ads are shown without any readiness check in project code. Gate the button on IsRewardedAdReady()/RewardedReady so the player never taps into a dead end.",
                "https://docs.unity.com/en-us/grow/levelplay/sdk/unity/unity-sdk-installation");
        }

        void CheckInterstitialUsage()
        {
            if (!apiUsage.ContainsKey("ShowInterstitial"))
            {
                Add(CheckStatus.Info, "Interstitial pacing", "No interstitial call found in project code.");
                return;
            }

            var pacing = apiUsage.ContainsKey("AdInterval") || apiUsage.ContainsKey("EventsToShowAd") || apiUsage.ContainsKey("lastAdTime");
            Add(pacing ? CheckStatus.Pass : CheckStatus.Warning, "Interstitial pacing",
                pacing
                    ? "Interstitial shows are gated by a pacing counter/interval, which is the recommended way to protect retention."
                    : "Interstitials are shown without a pacing counter in project code. Cap them (every N events / 3-7 minutes) - frequency capping is part of the production checklist.",
                "https://docs.unity.com/en-us/grow/levelplay/sdk/unity/unity-sdk-installation");
        }

        void CheckBannerUsage()
        {
            var uses = apiUsage.ContainsKey("ShowBanner") || apiUsage.ContainsKey("CreateBanner");
            if (!uses)
            {
                Add(CheckStatus.Info, "Banner usage", "No banner call found - the banner Ad Unit IDs can stay empty (levelplayhelper treats an empty ID as 'format disabled').");
                return;
            }

            Add(CheckStatus.Pass, "Banner usage",
                "Banner calls found. One banner per ad unit, destroyed when leaving the screen that shows it.",
                "https://docs.unity.com/en-us/grow/levelplay/sdk/unity/unity-sdk-installation");
        }

        void CheckIlrdUsage()
        {
            var uses = apiUsage.ContainsKey("AdRevenuePaid") || apiUsage.ContainsKey("OnImpressionDataReady") || apiUsage.ContainsKey("OnAdImpressionDataReady");
            Add(uses ? CheckStatus.Pass : CheckStatus.Warning, "Impression-level revenue (ILRD) forwarded",
                uses
                    ? "Ad revenue callbacks are consumed by project code, so eCPM can be reconciled with the analytics platform."
                    : "No ILRD consumer found. Subscribe to LevelPlayHelper.OnAdRevenuePaid (or OnImpressionDataReady) and forward it to analytics - it only fires on a device build, never with mock ads.",
                "https://docs.unity.com/en-us/grow/levelplay/sdk/unity/unity-sdk-installation")
                .Facts.Add("OnImpressionDataReady fires on a background thread: marshal before touching Unity APIs.");
        }

        void CheckPrivacyApiUsage()
        {
            var uses = apiUsage.ContainsKey("SetGDPRConsent") || apiUsage.ContainsKey("SetGDPRConsents")
                       || apiUsage.ContainsKey("SetCCPA") || apiUsage.ContainsKey("SetCOPPA");
            if (helpers.Count > 0 && !uses)
            {
                Add(CheckStatus.Info, "Privacy APIs reachable",
                    "The helper applies GDPR/CCPA/COPPA from its own settings before Init, so project code does not need to call the privacy APIs directly. Only call them yourself if a CMP or your own dialog collects the answer.")
                    .Facts.Add("helper consentConfig is applied before LevelPlay.Init()");
                return;
            }

            Add(uses ? CheckStatus.Pass : CheckStatus.Info, "Privacy APIs reachable",
                uses ? "Project code calls the LevelPlay privacy APIs." : "No direct privacy API usage in project code.");
        }

        void CheckDeprecatedApiUsage()
        {
            var found = new List<string>();
            foreach (var key in new[]
                     {
                         "IronSource.Agent", "com.unity3d.mediation", "OnImpressionDataReadyEvent",
                         "SetConsent(", "do_not_sell", "is_child_directed"
                     })
                if (apiUsage.ContainsKey(key))
                    found.Add(key);

            if (found.Count > 0)
            {
                var item = Add(CheckStatus.Fail, "No deprecated / removed LevelPlay APIs",
                    "These symbols no longer exist in LevelPlay 9.x and either fail to compile or silently do nothing (IronSource.Agent also has no equivalent for onApplicationPause - delete that override). Migrate to the LevelPlay / LevelPlayPrivacySettings APIs.",
                    "https://docs.unity.com/grow/levelplay/sdk/unity/migrate-to-9-0-0/");
                foreach (var symbol in found)
                {
                    item.Facts.Add(symbol);
                    if (apiUsage.TryGetValue(symbol, out var files))
                        foreach (var file in files)
                            item.Facts.Add("   " + file);
                }
                return;
            }

            Add(CheckStatus.Pass, "No deprecated / removed LevelPlay APIs",
                "No IronSource.Agent, com.unity3d.mediation, OnImpressionDataReadyEvent, SetConsent, do_not_sell or onApplicationPause usage found.");
        }

        void CheckBidFloorUsage()
        {
            Add(apiUsage.ContainsKey("SetBidFloor") ? CheckStatus.Pass : CheckStatus.Info, "Bid floors (optional)",
                apiUsage.ContainsKey("SetBidFloor")
                    ? "Bid floors are configured, raising eCPM at the cost of fill rate - watch the fill reports after release."
                    : "No bid floors set. Safe to skip initially and add later once you have real dashboard data (starting ranges: rewarded $0.50-2.00, interstitial $0.20-1.00, banner $0.05-0.20).");
        }

        // ---------------------------------------------------------------- section 8: release validation

        void ManualReleaseItems()
        {
            Manual("Dashboard: app and ad units created",
                "Each store listing (bundle id) needs its own LevelPlay app, and every ad unit must have active network instances or it will not fill on device.",
                "https://docs.unity.com/en-us/grow/levelplay/platform/get-started/add-app");

            Manual("Credentials match the dashboard",
                "Confirm the App Key and Ad Unit IDs in the helper are the values from the dashboard for this exact app.",
                "https://platform.ironsrc.com/");

            Manual("Test Suite validated on a real device",
                "Mock ads in the Editor never exercise load/display failures. Enable Test Suite, build to a physical device, and run every implemented format.",
                "https://docs.unity.com/en-us/grow/levelplay/sdk/unity/test-suite");

            Manual("Development build used while testing on device",
                "Without a Development Build the SDK console output is not visible, which makes ad failures very hard to diagnose.",
                "https://docs.unity.com/en-us/grow/levelplay/sdk/unity/test-suite");

            Manual("Tested on multiple devices / OS versions",
                "Different screen sizes, notches and OS versions affect banner layout and ad availability.");

            Manual("Error handling verified in airplane mode",
                "With no network the game must keep playing: no crash, no blocked UI, and the ad-dependent feature must fall back gracefully.",
                "https://docs.unity.com/en-us/grow/levelplay/sdk/unity/unity-sdk-installation");

            Manual("iOS: privacy manifest and store declarations",
                "Align the app's PrivacyInfo.xcprivacy and App Store privacy answers with the data the mediation SDK collects.",
                "https://developer.apple.com/app-store/user-privacy-and-data-use/");

            Manual("Mock ads vs real ads expectations understood",
                "Mock ads fire OnAdLoaded/OnAdDisplayed/OnAdRewarded/OnAdClosed only; failures, clicks and ILRD require a device build.",
                "https://docs.unity.com/en-us/grow/levelplay/sdk/unity/test-suite");
        }

        // ---------------------------------------------------------------- remedies (fix buttons + AI prompts)

        const string AdsMediationPackageName = "com.unity.services.levelplay";

        List<CheckResult> AllItems() => sections.SelectMany(s => s.Items).ToList();

        CheckResult Find(string titlePrefix, CheckStatus? status = null) =>
            AllItems().FirstOrDefault(i => i.Title.StartsWith(titlePrefix, StringComparison.Ordinal)
                                           && (status == null || i.Status == status.Value));

        void Fix(CheckResult item, string label, Action action)
        {
            item.ActionLabel = label;
            item.Action = () =>
            {
                try
                {
                    action();
                }
                catch (Exception e)
                {
                    Debug.LogError($"[LevelPlayHelper] Fix '{label}' failed: {e.Message}");
                }
            };
        }

        string ProjectLabel() =>
            $"Unity {Application.unityVersion}, com.unity.services.levelplay " +
            $"{(string.IsNullOrEmpty(sdkVersion) ? "not installed" : sdkVersion)}, " +
            $"com.wagenheimer.levelplayhelper {(string.IsNullOrEmpty(helperVersion) ? "unknown" : helperVersion)}, " +
            $"active build target {LevelPlayEditorTestMode.ActiveTargetName}";

        string BuildPrompt(CheckResult item, string task)
        {
            var sb = new StringBuilder();
            sb.AppendLine("Context: " + ProjectLabel() + ".");
            sb.AppendLine($"LevelPlay setup checklist item: {item.Title} ({item.Status}).");
            sb.AppendLine("Detected: " + item.Detail);
            if (item.Facts.Count > 0)
            {
                sb.AppendLine("Evidence:");
                foreach (var fact in item.Facts)
                    sb.AppendLine("- " + fact);
            }
            if (!string.IsNullOrEmpty(item.DocsUrl))
                sb.AppendLine("Docs: " + item.DocsUrl);
            sb.AppendLine();
            sb.AppendLine("Task: " + task);
            sb.AppendLine("Verify the result in Tools > Wagenheimer > Level Play Helper > LevelPlay Manager > Overview.");
            return sb.ToString();
        }

        void Prompt(string titlePrefix, string task)
        {
            var item = Find(titlePrefix, CheckStatus.Fail) ?? Find(titlePrefix, CheckStatus.Warning);
            if (item != null)
                item.Prompt = BuildPrompt(item, task);
        }

        void CopyPendingPrompts(List<CheckResult> pending)
        {
            var sb = new StringBuilder();
            sb.AppendLine("Fix the LevelPlay integration problems found by the setup checklist in this Unity project.");
            sb.AppendLine("Context: " + ProjectLabel() + ".");
            sb.AppendLine("Work through the items one at a time, keep each change minimal, and press Refresh in Tools > Wagenheimer > Level Play Helper > LevelPlay Manager > Overview after each fix.");
            sb.AppendLine("Rules:");
            sb.AppendLine("- Read the project before changing it (Packages/packages-lock.json, the LevelPlayHelper prefab, the scripts named in the evidence). If the levelplay-unity-integration skill is available, follow it.");
            sb.AppendLine("- Dashboard data: do not ask for App Keys or Ad Unit IDs. The Editor class Wagenheimer.LevelPlayHelper.Editor.LevelPlayApiClient " +
                          "(GetApplicationsAsync, GetAdUnitsAsync, GetInstancesAsync) reads the LevelPlay account with the credentials already in EditorPrefs " +
                          (LevelPlayApiCredentials.HasCredentials ? "(present on this machine)" : "(missing: ask the user to paste Secret Key + Refresh Token in LevelPlay Manager > LevelPlay Account)") +
                          ". Reading is fine; ask the user before creating or changing apps, ad units or instances in the account.");
            sb.AppendLine("- ATT: com.wagenheimer.tracking owns App Tracking Transparency and the Info.plist purpose string (configure it in its settings asset / Tracking Checker); the helper waits for it automatically. Do not add ATT code or a second purpose-string writer.");
            sb.AppendLine("- Never commit production keys to a public repository; legal choices (GDPR/CCPA/COPPA) stay with the user.");
            sb.AppendLine("- Finish with: what you changed (files), what the checklist shows now, and what still needs a device test.");
            sb.AppendLine();

            for (var i = 0; i < pending.Count; i++)
            {
                var item = pending[i];
                sb.AppendLine($"{i + 1}) [{item.Status}] {item.Title}");
                sb.AppendLine("   detected: " + item.Detail);
                foreach (var fact in item.Facts)
                    sb.AppendLine("   - " + fact);

                if (!string.IsNullOrEmpty(item.Prompt))
                {
                    var idx = item.Prompt.IndexOf("Task: ", StringComparison.Ordinal);
                    if (idx >= 0)
                        sb.AppendLine("   task: " + item.Prompt.Substring(idx + 6).Replace("\n", " ").Trim());
                }
                if (!string.IsNullOrEmpty(item.DocsUrl))
                    sb.AppendLine("   docs: " + item.DocsUrl);
                sb.AppendLine();
            }

            EditorGUIUtility.systemCopyBuffer = sb.ToString();
            Debug.Log($"[LevelPlayHelper] Copied {pending.Count} pending item(s) as a prompt:\n" + sb);
        }

        /// <summary>
        /// Runs every pending item that exposes a safe one-click fix, after a confirmation listing
        /// exactly what will change. Fixes that need real dashboard values or code edits have no
        /// Action and are intentionally skipped - those stay as "Copy prompt" items.
        /// </summary>
        void FixAll(List<CheckResult> fixable)
        {
            if (fixable.Count == 0)
                return;

            var preview = new StringBuilder();
            foreach (var item in fixable)
                preview.AppendLine("- " + (string.IsNullOrEmpty(item.ActionLabel) ? item.Title : item.ActionLabel + ": " + item.Title));

            if (!EditorUtility.DisplayDialog("LevelPlay Helper",
                    $"Apply {fixable.Count} automatic fix(es)?\n\n{preview}\nFixes that need dashboard values or code edits are not included.",
                    "Fix all", "Cancel"))
                return;

            var applied = 0;
            foreach (var item in fixable)
            {
                try
                {
                    item.Action?.Invoke();
                    applied++;
                }
                catch (Exception e)
                {
                    Debug.LogError($"[LevelPlayHelper] Fix '{item.Title}' failed: {e.Message}");
                }
            }

            Debug.Log($"[LevelPlayHelper] Applied {applied}/{fixable.Count} automatic fix(es).");
            RunChecks();
        }

        /// <summary>
        /// Copies the whole checklist as Markdown, for issue reports or pasting into an AI agent
        /// that is not driven by the per-item prompts.
        /// </summary>
        void CopyReport()
        {
            var sb = new StringBuilder();
            sb.AppendLine("# LevelPlay setup report");
            sb.AppendLine();
            sb.AppendLine("- " + ProjectLabel());
            sb.AppendLine($"- checked {lastRun:yyyy-MM-dd HH:mm:ss}");

            int autoTotal = sections.Sum(s => s.AutomatedTotal);
            int autoPass = sections.Sum(s => s.AutomatedPassed);
            sb.AppendLine($"- automated: {autoPass}/{autoTotal}");
            sb.AppendLine();

            foreach (var section in sections)
            {
                sb.AppendLine($"## {section.Title} ({section.AutomatedPassed}/{section.AutomatedTotal})");
                sb.AppendLine();
                foreach (var item in section.Items)
                {
                    sb.AppendLine($"- **[{item.Status}]** {item.Title}");
                    if (!string.IsNullOrEmpty(item.Detail))
                        sb.AppendLine($"  - {item.Detail}");
                    foreach (var fact in item.Facts)
                        sb.AppendLine($"  - {fact}");
                    if (!string.IsNullOrEmpty(item.DocsUrl))
                        sb.AppendLine($"  - docs: {item.DocsUrl}");
                }
                sb.AppendLine();
            }

            EditorGUIUtility.systemCopyBuffer = sb.ToString();
            Debug.Log("[LevelPlayHelper] Setup report copied to the clipboard.");
        }

        /// <summary>Attaches one-click fixes where a fix is safe, and AI prompts everywhere else.</summary>
        void ApplyRemedies()
        {
            // ---------------- one-click fixes

            var item = Find("Ads Mediation package installed", CheckStatus.Fail);
            if (item != null)
                Fix(item, "Install", () => InstallPackage(AdsMediationPackageName));

            item = Find("SDK version meets", CheckStatus.Fail) ?? Find("SDK version meets", CheckStatus.Warning);
            if (item != null)
                Fix(item, "Upgrade", () => InstallPackage(AdsMediationPackageName));

            item = Find("No legacy SDK copy left in Assets", CheckStatus.Warning);
            if (item != null)
                Fix(item, "Delete folder", DeleteLegacyIronSourceFolder);

            item = Find("SDK auto-init disabled", CheckStatus.Warning);
            if (item != null)
                Fix(item, "Disable auto-init", () => SetMediationBool("EnableIronsourceSDKInitAPI", false));

            item = Find("Developer flags off for release", CheckStatus.Warning);
            if (item != null)
                Fix(item, "Turn flags off", DisableDeveloperFlags);

            item = Find("Android native dependencies resolved", CheckStatus.Warning);
            if (item != null)
                Fix(item, "Run Android Resolver", () => RunMenu("Assets/External Dependency Manager/Android Resolver/Resolve"));

            item = Find("Adapter dependency descriptors committed", CheckStatus.Warning);
            if (item != null)
                Fix(item, "Open Network Manager", () => RunMenu("Ads Mediation/Network Manager"));

            item = Find("Android INTERNET permission", CheckStatus.Warning);
            if (item != null)
                Fix(item, "Enable Internet Access", () =>
                {
                    PlayerSettings.Android.forceInternetPermission = true;
                    Debug.Log("[LevelPlayHelper] Android Internet Access enabled.");
                    RunChecks();
                });

            item = Find("LevelPlayHelper component present", CheckStatus.Fail);
            if (item != null)
                Fix(item, "Create prefab", CreateHelperPrefab);

            item = Find("Ad cadence configuration sane", CheckStatus.Warning);
            if (item != null)
                Fix(item, "Normalize intervals", NormalizeCadence);

            item = Find("Test Suite disabled for release", CheckStatus.Warning);
            if (item != null)
                Fix(item, "Turn Test Suite off", () => SetHelperBool("enableTestSuite", false));

            item = Find("In-game debug overlay", CheckStatus.Info);
            if (item != null)
                Fix(item, "Enable overlay", () => SetHelperBool("enableDebugOverlay", true));

            item = Find("Android scripting backend is IL2CPP", CheckStatus.Warning);
            if (item != null)
                Fix(item, "Use IL2CPP", () =>
                {
                    PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
                    Debug.Log("[LevelPlayHelper] Android scripting backend set to IL2CPP.");
                    RunChecks();
                });

            item = Find("Android target includes ARM64", CheckStatus.Warning);
            if (item != null)
                Fix(item, "Add ARM64", () =>
                {
                    PlayerSettings.Android.targetArchitectures |= AndroidArchitecture.ARM64;
                    Debug.Log("[LevelPlayHelper] ARM64 added to the Android target architectures.");
                    RunChecks();
                });

            item = Find("Android AD_ID permission", CheckStatus.Fail);
            if (item != null)
                Fix(item, "Declare via SDK", () => SetMediationBool("DeclareAD_IDPermission", true));

            item = Find("iOS SKAdNetwork IDs automated", CheckStatus.Warning);
            if (item != null)
                Fix(item, "Enable automation", () => SetNetworkBool("AddNetworksSkadnetworkID", true));

            // ---------------- AI prompts (real credentials, code changes, legal or layout decisions)

            Prompt("No Advertisement Legacy package",
                "Migrate every Unity Ads call listed in the evidence (UnityEngine.Advertisements: Advertisement.Initialize/Load/Show, " +
                "IUnityAds* listeners) to LevelPlayHelper: rewarded -> LevelPlayHelper.Instance.ShowRewardedAd(onReward) gated on " +
                "IsRewardedAdReady(), interstitial -> ShowInterstitial() gated on IsInterstitialReady(), keep the reward granted only from the reward callback, " +
                "and delete the old init/consent code (LevelPlayHelper and the tracking package own init, consent and ATT). " +
                "Then remove com.unity.ads from Packages/manifest.json (keep com.unity.ads.ios-support), re-run Ads Mediation > " +
                "Network Manager so the UnityAds adapter is installed, resolve Android dependencies, and confirm the project compiles.");

            Prompt("Consent gate not found",
                "Ask the user whether the game ships to the EEA/UK (GDPR). If yes: press \"Add consent gate\" on this item (or call " +
                "Wagenheimer.LevelPlayHelper.Editor.ConsentSetup.AddGate on the helper): it adds the ConsentGate next to LevelPlayHelper, " +
                "creates a ConsentLocalization translated for the languages in the evidence, and copies the privacy/terms links the game " +
                "code already opens. Then re-run the checklist and fix what is left (links not found, languages with no built-in " +
                "translation, fonts for Korean/Japanese/Chinese, a privacy button that reopens the dialog). The gate keeps " +
                "LevelPlay.Init() waiting until the player answers. If no: turn off enableGDPRConsent on LevelPlayHelper instead. " +
                "Do not decide the legal question yourself.");

            Prompt("App Key set",
                "Get the App Key for this app from the LevelPlay dashboard (Apps, select the app, copy the alphanumeric key under the app title) and set androidAppKey and iosAppKey on the LevelPlayHelper instance. Treat keys as secrets: never commit production keys to a public repository.");

            Prompt("Ad Unit IDs configured",
                "Create the ad units in the LevelPlay dashboard (Setup > Ad Units) for every format and platform this build ships, then fill androidInterstitialAdUnitId, androidRewardedAdUnitId, iosInterstitialAdUnitId and iosRewardedAdUnitId on the LevelPlayHelper instance. Leaving a field empty disables that format on that platform.");

            Prompt("Every ad format used by the code has IDs",
                "The game calls ad formats that have no Ad Unit ID on either platform (see the evidence). For each one, either create the ad unit in the LevelPlay dashboard and fill the matching field on the LevelPlayHelper instance, or stop calling that format in the game code.");

            Prompt("No placeholder credentials",
                "Replace the placeholder credentials listed in the evidence with the real values from the LevelPlay dashboard. Editor mock ads accept anything, which is how placeholders reach a device build unnoticed.");

            Prompt("Consent configuration",
                "Review the GDPR/CCPA/COPPA flags with legal counsel. If a consent dialog collects the answer, call LevelPlayHelper.Instance.SetUserConsent(bool) as soon as the player answers and before the SDK initializes, so the SDK is told before Init.");

            Prompt("Single helper instance",
                "Keep exactly one LevelPlayHelper instance: decide which prefab or scene object holds the credentials, delete the others, and make sure the surviving one is the instance the runtime creates.");

            Prompt("Native dependency manager installed",
                "Install a native dependency manager: add the OpenUPM scoped registry https://package.openupm.com with scope com.google.external-dependency-manager to Packages/manifest.json and add com.google.external-dependency-manager, or import the Mobile Dependency Resolver that ships with the Ads Mediation package. Android builds fail without it.");

            Prompt(TrackingPackageTitle,
                "Install or update com.wagenheimer.tracking: add \"" + TrackingPackageInstaller.PackageName + "\": \"" + TrackingPackageInstaller.GitUrl + "\" to Packages/manifest.json (keep the file without a UTF-8 BOM), let Unity resolve it, then open Tools > Wagenheimer > Tracking > Tracking Checker and fix what it reports. Do not write ATT code or an Info.plist post-build step in the project.");

            Prompt("AdMob mediation settings",
                "Set the AdMob app ids (they start with ca-app-pub-) for both platforms in Ads Mediation > Developer Settings > LevelPlay Mediation Settings, or disable AdMob mediation if this game does not use it.");

            Prompt("Rewarded flow",
                "Make the rewarded flow robust: gate the reward button on the readiness flag (RewardedReady / IsRewardedAdReady()) and grant the reward only from the ad callback, never when the button is pressed, so an ad that fails to load cannot hand out a free reward.");

            Prompt("Interstitial pacing",
                "Add a frequency cap before showing an interstitial (for example every N level events, or 5 to 7 minutes) so retention is not hurt. Frequency capping is part of the LevelPlay production checklist.");

            Prompt("Impression-level revenue (ILRD) forwarded",
                "Subscribe to LevelPlayHelper.OnAdRevenuePaid, or OnImpressionDataReady when you need the full payload (it fires on a background thread, so marshal to the main thread), and forward the revenue and ad source to the analytics platform so ad revenue can be reconciled.");

            Prompt("No deprecated / removed LevelPlay APIs",
                "Migrate the symbols listed in the evidence to LevelPlay 9.x: IronSource.Agent becomes LevelPlay.Init with LevelPlayRewardedAd, LevelPlayInterstitialAd and LevelPlayBannerAd; the com.unity3d.mediation namespace becomes Unity.Services.LevelPlay; do_not_sell and is_child_directed become LevelPlayPrivacySettings calls; delete any OnApplicationPause override that only forwarded to IronSource.");
        }

        // ---------------- fix implementations

        static void InstallPackage(string package)
        {
            Debug.Log($"[LevelPlayHelper] Installing {package}. Package Manager resolves it in the background - re-run the checklist when it finishes.");
            UnityEditor.PackageManager.Client.Add(package);
        }

        void DeleteLegacyIronSourceFolder()
        {
            const string path = "Assets/IronSource";
            if (!AssetDatabase.IsValidFolder(path))
                return;

            if (!EditorUtility.DisplayDialog("LevelPlay Helper",
                    "Delete " + path + "?\n\nThe UPM Ads Mediation package replaces it. Keeping both duplicates the SDK and breaks Android/iOS builds.",
                    "Delete", "Cancel"))
                return;

            AssetDatabase.DeleteAsset(path);
            Debug.Log("[LevelPlayHelper] Deleted Assets/IronSource.");
            RunChecks();
        }

        void DisableDeveloperFlags()
        {
            var so = MediationSettingsAsset();
            if (so == null)
            {
                Debug.LogWarning("[LevelPlayHelper] LevelPlayMediationSettings.asset not found - open Ads Mediation > Developer Settings once.");
                return;
            }

            SetBoolProperty(so, "EnableAdapterDebug", false);
            SetBoolProperty(so, "EnableIntegrationHelper", false);
            so.ApplyModifiedProperties();
            AssetDatabase.SaveAssets();
            Debug.Log("[LevelPlayHelper] Disabled EnableAdapterDebug and EnableIntegrationHelper.");
            RunChecks();
        }

        void SetMediationBool(string property, bool value)
        {
            var so = MediationSettingsAsset();
            if (so == null)
            {
                Debug.LogWarning("[LevelPlayHelper] LevelPlayMediationSettings.asset not found - open Ads Mediation > Developer Settings once.");
                return;
            }

            if (!SetBoolProperty(so, property, value))
                return;

            so.ApplyModifiedProperties();
            AssetDatabase.SaveAssets();
            Debug.Log($"[LevelPlayHelper] {property} set to {value}.");
            RunChecks();
        }

        void SetNetworkBool(string property, bool value)
        {
            var so = NetworkSettingsAsset();
            if (so == null)
            {
                Debug.LogWarning("[LevelPlayHelper] Network Manager settings asset not found - open Ads Mediation > Network Manager once.");
                return;
            }

            if (!SetBoolProperty(so, property, value))
                return;

            so.ApplyModifiedProperties();
            AssetDatabase.SaveAssets();
            Debug.Log($"[LevelPlayHelper] {property} set to {value}.");
            RunChecks();
        }

        static bool SetBoolProperty(SerializedObject so, string property, bool value)
        {
            var prop = so.FindProperty(property);
            if (prop == null)
            {
                Debug.LogWarning($"[LevelPlayHelper] Property '{property}' not found on {so.targetObject.GetType().Name}.");
                return false;
            }

            prop.boolValue = value;
            return true;
        }

        void SetHelperBool(string property, bool value)
        {
            var helper = helpers.Select(h => h.Component).FirstOrDefault();
            if (helper == null)
            {
                Debug.LogWarning("[LevelPlayHelper] No LevelPlayHelper instance to edit.");
                return;
            }

            var so = new SerializedObject(helper);
            if (!SetBoolProperty(so, property, value))
                return;

            so.ApplyModifiedProperties();
            AssetDatabase.SaveAssets();
            Debug.Log($"[LevelPlayHelper] {property} set to {value} on {helper.gameObject.name}.");
            RunChecks();
        }

        void NormalizeCadence()
        {
            var helper = helpers.Select(h => h.Component).FirstOrDefault();
            if (helper == null)
                return;

            var so = new SerializedObject(helper);
            var ads = so.FindProperty("adsConfig");
            var min = ads?.FindPropertyRelative("minAdInterval");
            var initial = ads?.FindPropertyRelative("initialAdInterval");
            var reduce = ads?.FindPropertyRelative("adsNeededToReduceInterval");
            if (min == null || initial == null || reduce == null)
                return;

            min.intValue = Mathf.Max(1, min.intValue);
            initial.intValue = Mathf.Max(min.intValue, initial.intValue);
            reduce.intValue = Mathf.Max(1, reduce.intValue);
            so.ApplyModifiedProperties();
            AssetDatabase.SaveAssets();
            Debug.Log("[LevelPlayHelper] Ad cadence normalized.");
            RunChecks();
        }

        void RunMenu(string menuPath)
        {
            if (EditorApplication.ExecuteMenuItem(menuPath))
                Debug.Log($"[LevelPlayHelper] Ran menu item: {menuPath}.");
            else
                Debug.LogWarning($"[LevelPlayHelper] Menu item not found: {menuPath}. Open it manually from the menu bar.");

            RunChecks();
        }

        void CreateHelperPrefab()
        {
            LevelPlayHelperLocator.CreateOrRepairPrefab();
            RunChecks();
        }

        // ---------------------------------------------------------------- scanners

        Dictionary<string, List<string>> ScanProjectSources()
        {
            var map = new Dictionary<string, List<string>>(StringComparer.Ordinal);

            string[] guids;
            try { guids = AssetDatabase.FindAssets("t:MonoScript"); }
            catch { return map; }

            // Symbols worth reporting, and how they appear in source.
            var symbols = new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                { "LevelPlay.Init", new[] { "LevelPlay.Init(" } },
                { "ShowRewarded", new[] { ".ShowRewarded(" } },
                { "ShowRewardedAd", new[] { ".ShowRewardedAd(" } },
                { "IsRewardedAdReady", new[] { ".IsRewardedAdReady(" } },
                { "RewardedReady", new[] { "RewardedReady" } },
                { "ShowInterstitial", new[] { ".ShowInterstitial(" } },
                { "ShowBanner", new[] { ".ShowBanner(" } },
                { "CreateBanner", new[] { ".CreateBanner(" } },
                { "SetBidFloor", new[] { ".SetBidFloor(" } },
                { "AdInterval", new[] { "AdInterval" } },
                { "EventsToShowAd", new[] { "EventsToShowAd" } },
                { "lastAdTime", new[] { "lastAdTime" } },
                { "AdRevenuePaid", new[] { "AdRevenuePaid" } },
                { "OnImpressionDataReady", new[] { "OnImpressionDataReady" } },
                { "OnAdImpressionDataReady", new[] { "OnAdImpressionDataReady" } },
                { "SetGDPRConsent", new[] { ".SetGDPRConsent(" } },
                { "SetGDPRConsents", new[] { ".SetGDPRConsents(" } },
                { "SetCCPA", new[] { ".SetCCPA(" } },
                { "SetCOPPA", new[] { ".SetCOPPA(" } },
                { "SetUserConsent", new[] { ".SetUserConsent(" } },
                { "ATT", new[] { "ATTrackingStatusBinding", "ATTrackingManager", "ATTRequester" } },
                { "NSUserTrackingUsageDescription", new[] { "NSUserTrackingUsageDescription" } },
                { "IronSource.Agent", new[] { "IronSource.Agent" } },
                { "com.unity3d.mediation", new[] { "com.unity3d.mediation" } },
                { "OnImpressionDataReadyEvent", new[] { "OnImpressionDataReadyEvent" } },
                { "SetConsent(", new[] { "LevelPlay.SetConsent(", "IronSource.SetConsent(" } },
                { "do_not_sell", new[] { "\"do_not_sell\"" } },
                { "is_child_directed", new[] { "\"is_child_directed\"" } }
            };

            var scanned = 0;
            foreach (var guid in guids)
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (string.IsNullOrEmpty(path) || !path.StartsWith("Assets/", StringComparison.Ordinal))
                    continue;                      // never scan packages - only project code
                if (scanned++ > 4000)
                    break;

                string text;
                try
                {
                    var info = new FileInfo(path);
                    if (!info.Exists || info.Length > 1_500_000)
                        continue;
                    text = File.ReadAllText(path);
                }
                catch { continue; }

                foreach (var pair in symbols)
                {
                    var token = pair.Value.FirstOrDefault(t => text.IndexOf(t, StringComparison.Ordinal) >= 0);
                    if (token == null)
                        continue;

                    // A file that declares the method is the abstraction (an interface or a service
                    // wrapper) rather than a consumer, so it must not count as usage. Without this,
                    // declaring ShowBanner() in a monetization interface flags banner as used even
                    // when no game code ever calls it.
                    if (token.StartsWith(".", StringComparison.Ordinal) && DeclaresMethod(text, MethodNameOf(token)))
                        continue;

                    if (!map.TryGetValue(pair.Key, out var list))
                    {
                        list = new List<string>();
                        map[pair.Key] = list;
                    }
                    if (list.Count < 6)
                        list.Add(path);
                }

                // The helper also supports a project-provided consent answer key; treat it as usage.
                if (text.Contains("UserConsent"))
                    map["SetUserConsent"] = map.TryGetValue("SetUserConsent", out var existing) ? existing : new List<string> { path };
            }

            return map;
        }

        static string MethodNameOf(string token)
        {
            var name = token.TrimStart('.');
            var paren = name.IndexOf('(');
            if (paren >= 0)
                name = name.Substring(0, paren);
            var dot = name.LastIndexOf('.');
            return dot >= 0 ? name.Substring(dot + 1) : name;
        }

        static bool DeclaresMethod(string text, string method) =>
            Regex.IsMatch(text, @"\b(?:void|bool|int|float|double|string|Task|Result)\s+" + Regex.Escape(method) + @"\s*\(");

        List<HelperInstance> FindHelperInstances()
        {
            var result = new List<HelperInstance>();
            var seen = new HashSet<LevelPlayHelper>();

            foreach (var guid in AssetDatabase.FindAssets("t:Prefab"))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null)
                    continue;

                foreach (var helper in prefab.GetComponentsInChildren<LevelPlayHelper>(true))
                {
                    if (helper == null || !seen.Add(helper))
                        continue;
                    result.Add(new HelperInstance { Component = helper, Location = path, IsPrefab = true });
                }
            }

            foreach (var helper in Resources.FindObjectsOfTypeAll<LevelPlayHelper>())
            {
                if (helper == null || EditorUtility.IsPersistent(helper) || !helper.gameObject.scene.IsValid())
                    continue;
                if (!seen.Add(helper))
                    continue;

                result.Add(new HelperInstance
                {
                    Component = helper,
                    Location = helper.gameObject.scene.path,
                    IsPrefab = false
                });
            }

            return result;
        }

        SerializedObject MediationSettingsAsset()
        {
            if (mediationSettings != null)
                return mediationSettings;

            const string path = "Assets/LevelPlay/Resources/LevelPlayMediationSettings.asset";
            var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(path);
            if (asset == null)
                return null;

            return mediationSettings = new SerializedObject(asset);
        }

        SerializedObject NetworkSettingsAsset()
        {
            if (networkSettings != null)
                return networkSettings;

            var guids = AssetDatabase.FindAssets("t:NetworkManagerSettings");
            if (guids.Length == 0)
                return null;

            return networkSettings = new SerializedObject(AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(AssetDatabase.GUIDToAssetPath(guids[0])));
        }

        static List<string> ReadResolverPackages(string path)
        {
            var result = new List<string>();
            try
            {
                if (!File.Exists(path))
                    return result;
                foreach (Match match in Regex.Matches(File.ReadAllText(path), @"<package>(.*?)</package>"))
                    result.Add(match.Groups[1].Value.Trim());
            }
            catch { }
            return result;
        }

        static string FirstEnabledScene()
        {
            var scene = EditorBuildSettings.scenes.FirstOrDefault(s => s.enabled);
            return scene?.path;
        }

        static string GetHelperPackageVersion()
        {
            try
            {
                var info = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(LevelPlayHelper).Assembly);
                return info?.version;
            }
            catch { return null; }
        }

        static string GetPackageVersion(string packageName)
        {
            try
            {
                var packages = UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages();
                return packages.FirstOrDefault(p => p.name == packageName)?.version;
            }
            catch { return null; }
        }

        static Version ParseVersion(string version)
        {
            if (string.IsNullOrEmpty(version))
                return null;

            var match = Regex.Match(version, @"(\d+)\.(\d+)\.(\d+)");
            if (!match.Success)
                return null;

            return new Version(
                int.Parse(match.Groups[1].Value),
                int.Parse(match.Groups[2].Value),
                int.Parse(match.Groups[3].Value));
        }

        static bool IsPlaceholder(string value)
        {
            if (string.IsNullOrEmpty(value))
                return false;

            var lower = value.ToLowerInvariant();
            return lower.Contains("your_")
                   || lower.Contains("yourapp")
                   || lower.Contains("placeholder")
                   || lower == "test"
                   || lower == "editor"
                   || lower == "dummy";
        }

        static string Describe(string value) => string.IsNullOrEmpty(value) ? "empty" : Mask(value);

        static string Mask(string value)
        {
            if (string.IsNullOrEmpty(value))
                return "empty";
            if (value.Length <= 4)
                return value;

            return value.Substring(0, 4) + new string('*', Math.Max(1, value.Length - 4));
        }

        static string DescribeUsage(bool rewarded, bool interstitial, bool banner)
        {
            var parts = new List<string>();
            if (rewarded) parts.Add("rewarded");
            if (interstitial) parts.Add("interstitial");
            if (banner) parts.Add("banner");
            return parts.Count == 0 ? "no ad format" : string.Join(", ", parts);
        }

        // ---- SerializedObject helpers (work for SDK types we cannot reference directly) ----

        static string GetString(SerializedObject so, string property)
        {
            var prop = so?.FindProperty(property);
            return prop?.stringValue ?? string.Empty;
        }

        static bool GetBool(SerializedObject so, string property, bool fallback)
        {
            var prop = so?.FindProperty(property);
            return prop != null ? prop.boolValue : fallback;
        }

        static bool GetNestedBool(SerializedProperty parent, string property, bool fallback)
        {
            var prop = parent?.FindPropertyRelative(property);
            return prop != null ? prop.boolValue : fallback;
        }

        static int GetNestedInt(SerializedProperty parent, string property, int fallback)
        {
            var prop = parent?.FindPropertyRelative(property);
            return prop != null ? prop.intValue : fallback;
        }
    }
}
