#if WAGENHEIMER_DEBUGKIT
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using UnityEngine;
using UnityEngine.UIElements;

using Wagenheimer.DebugKit;

namespace Wagenheimer.LevelPlayHelper.UI
{
    /// <summary>
    /// In-game runtime debug overlay for inspecting and testing LevelPlay ads, shown as the "Ads"
    /// page of the shared Wagenheimer DebugKit.
    ///
    /// Scrollable / filterable event log, copy-to-clipboard diagnostics and per-format
    /// "why is this not ready?" detail. Active in the Unity Editor and Development Builds.
    /// </summary>
    [AddComponentMenu("Tools/Wagenheimer/Level Play/Level Play Debug Overlay")]
    [DisallowMultipleComponent]
    public partial class LevelPlayDebugOverlay : DebugModule
    {
        private const int MaxRenderedLogLines = 300;

        #region State

        private Label _diagnosisLabel;

        private Label _consentLine;
        private Label _consentMuted;
        private VisualElement _consentLanguagesRow;
        private ConsentGate _consentGate;
        private ConsentLocalization _consentLocalization;

        private Label _sdkBadge;
        private Label _platformBadge;
        private Label _appKeyBadge;
        private Label _statusLine;
        private Label _statusMutedLine;

        private FormatRow _rewardedRow;
        private FormatRow _interstitialRow;
        private FormatRow _bannerRow;

        private VisualElement _logBox;
        private Label _logEmpty;
        private TextField _logFilter;

        private int _renderedLogCount = -1;
        private string _renderedFilter;

        #endregion

        #region Module

        public LevelPlayDebugOverlay()
        {
            toggleKey = KeyCode.F8;
        }

        public override string Title => "Ads";
        public override string Hint => "LevelPlay: SDK, consent, formats, networks and event log";
        public override int Order => 40;
        public override float PreferredWidth => 520f;
        public override float RefreshInterval => 0.25f;

        public override string Badge
        {
            get
            {
                var helper = LevelPlayHelper.Instance;
                if (helper == null)
                    return null;

                int failed = FailedFormats(helper);
                if (failed > 0)
                    return $"{failed} failed";

                return helper.IsAdsSupported && !helper.IsSdkInitialized ? "SDK pending" : null;
            }
        }

        public override Color BadgeColor
        {
            get
            {
                var helper = LevelPlayHelper.Instance;
                return helper != null && FailedFormats(helper) > 0 ? DebugUi.Red : DebugUi.Amber;
            }
        }

        private static int FailedFormats(LevelPlayHelper helper)
        {
            int failed = 0;
            if (helper.InterstitialDiagnostics.State == AdFormatState.Failed) failed++;
            if (helper.RewardedDiagnostics.State == AdFormatState.Failed) failed++;
            if (helper.BannerDiagnostics.State == AdFormatState.Failed) failed++;
            return failed;
        }

        #endregion

        #region UI construction

        protected override void BuildContent(VisualElement content)
        {
            _diagnosisLabel = DebugUi.Label(DebugUi.Card(content), string.Empty, 12);
            BuildStatusCard(content);
            BuildConsentCard(content);
            BuildFormatsCard(content);
            BuildNetworksCard(content);
            BuildTestToolsCard(content);
            BuildActionsCard(content);
            BuildLogCard(content);
        }

        private void BuildStatusCard(VisualElement content)
        {
            var card = DebugUi.Card(content, "STATUS");

            var badges = DebugUi.ButtonRow(card);
            _sdkBadge = StatusBadge(badges);
            _platformBadge = StatusBadge(badges);
            _appKeyBadge = StatusBadge(badges);

            _statusLine = DebugUi.Label(card, string.Empty, 12);
            _statusMutedLine = Muted(card);
        }

        private void BuildConsentCard(VisualElement content)
        {
            var card = DebugUi.Card(content, "CONSENT GATE");

            _consentLine = DebugUi.Label(card, string.Empty, 12);
            _consentMuted = Muted(card);

            var actions = DebugUi.ButtonRow(card);
            DebugUi.Button(actions, "Show Dialog", () => WithGate(gate => gate.ShowDialog()));
            DebugUi.Button(actions, "Grant", () => WithGate(gate => gate.Grant()), DebugButtonStyle.Primary);
            DebugUi.Button(actions, "Deny", () => WithGate(gate => gate.Deny()), DebugButtonStyle.Danger);
            DebugUi.Button(actions, "Reset", () => WithGate(gate => gate.ResetConsent()));

            DebugUi.Button(DebugUi.ButtonRow(card), "Copy Consent Report", CopyConsentReport);

            _consentLanguagesRow = DebugUi.ButtonRow(card);

            // The page was just created: forget which gate the language buttons belonged to.
            _consentGate = null;
            _consentLocalization = null;
        }

        private static void WithGate(Action<ConsentGate> action)
        {
            var gate = ConsentGate.Instance;
            if (gate != null) action(gate);
        }

        private void BuildFormatsCard(VisualElement content)
        {
            var card = DebugUi.Card(content, "AD FORMATS");

            _rewardedRow = new FormatRow(card, "Rewarded", "Show (grants reward)", helper =>
                helper.ShowRewardedAd(() => helper.LogAd(AdLogLevel.Success, "Reward granted via the overlay.")));

            _interstitialRow = new FormatRow(card, "Interstitial", "Show", helper => helper.ShowInterstitial());

            _bannerRow = new FormatRow(card, "Banner", "Show", helper => helper.ShowBanner(),
                ("Hide", helper => helper.HideBanner()),
                ("Destroy", helper => helper.DestroyBanner()));
        }

        private void BuildActionsCard(VisualElement content)
        {
            var card = DebugUi.Card(content, "ACTIONS & QA TRIGGERS");

            var row1 = DebugUi.ButtonRow(card);
            ActionButton(row1, "Force Init", helper =>
            {
                helper.Initialize();
                helper.LogAd(AdLogLevel.Info, "Initialize() called from the overlay.");
            });
            ActionButton(row1, "Force Reload", helper =>
            {
                helper.ForceReloadAds();
                helper.LogAd(AdLogLevel.Info, "ForceReloadAds() called from the overlay.");
            });

            ActionButton(DebugUi.ButtonRow(card), "Try Show Any", helper =>
            {
                bool shown = helper.TryShowAd(() => helper.LogAd(AdLogLevel.Success, "Reward granted via TryShowAd()."));
                helper.LogAd(shown ? AdLogLevel.Success : AdLogLevel.Warning, $"TryShowAd() => {shown}");
            }, DebugButtonStyle.Primary);

            var row3 = DebugUi.ButtonRow(card);
            ActionButton(row3, "Copy Report", helper => helper.CopyDiagnosticReportToClipboard(), DebugButtonStyle.Primary);
            ActionButton(row3, "Copy Log", CopyLogToClipboard);
            ActionButton(row3, "Clear Log", helper =>
            {
                helper.ClearLog();
                _renderedLogCount = -1;
            });
        }

        private void BuildLogCard(VisualElement content)
        {
            var card = DebugUi.Card(content, "EVENT LOG");

            _logFilter = new TextField("Filter");
            _logFilter.style.marginBottom = 4;
            _logFilter.style.fontSize = 11;
            _logFilter.RegisterValueChangedCallback(_ => _renderedLogCount = -1);
            card.Add(_logFilter);

            _logBox = DebugUi.LogBox(card);
            _logBox.style.display = DisplayStyle.None;

            _logEmpty = Muted(card);
            _logEmpty.text = "No ad events yet.";
            _renderedLogCount = -1;
        }

        private static Label Muted(VisualElement parent) =>
            DebugUi.Label(parent, string.Empty, 11, DebugUi.Muted);

        private static Label StatusBadge(VisualElement parent)
        {
            var badge = DebugUi.Badge(parent, "-", DebugUi.ButtonColor);
            badge.style.marginRight = 6;
            return badge;
        }

        /// <summary>Button that does nothing while there is no live LevelPlayHelper instance.</summary>
        private static Button ActionButton(VisualElement parent, string text, Action<LevelPlayHelper> onClick,
            DebugButtonStyle style = DebugButtonStyle.Normal)
        {
            return DebugUi.Button(parent, text, () =>
            {
                var helper = LevelPlayHelper.Instance;
                if (helper != null) onClick(helper);
            }, style);
        }

        #endregion

        #region Refresh

        protected override void RefreshContent()
        {
            RefreshConsent();

            var helper = LevelPlayHelper.Instance;
            if (helper == null)
            {
                ShowHelperMissing();
                return;
            }

            // ── Diagnosis banner ────────────────────────────────────────────────
            var diagnosis = helper.Diagnose();
            if (!string.IsNullOrEmpty(diagnosis))
            {
                _diagnosisLabel.text = "WHY NOT LOADING: " + diagnosis;
                _diagnosisLabel.style.color = FailedFormats(helper) > 0 ? DebugUi.Red : DebugUi.Amber;
            }
            else
            {
                _diagnosisLabel.text = "Ads look healthy.";
                _diagnosisLabel.style.color = DebugUi.Green;
            }

            RefreshStatus(helper);

            _rewardedRow.Bind(helper.RewardedDiagnostics, helper.EffectiveHasRewardedAdUnit, helper.IsRewardedAdReady());
            _interstitialRow.Bind(helper.InterstitialDiagnostics, helper.EffectiveHasInterstitialAdUnit, helper.IsInterstitialReady());
            _bannerRow.Bind(helper.BannerDiagnostics, helper.EffectiveHasBannerAdUnit, helper.IsBannerCreated);

            RefreshNetworks(helper);
            RefreshTestTools(helper);
            RefreshLog(helper);
        }

        private void ShowHelperMissing()
        {
            _diagnosisLabel.text = "LevelPlayHelper.Instance is null - the helper has not been created yet. " +
                                   "The helper is instantiated on demand by the game's monetization service.";
            _diagnosisLabel.style.color = DebugUi.Red;

            DebugUi.SetBadge(_sdkBadge, "HELPER MISSING", DebugUi.Red);
            DebugUi.SetBadge(_platformBadge, "PLATFORM -", DebugUi.ButtonColor);
            DebugUi.SetBadge(_appKeyBadge, "APP KEY -", DebugUi.ButtonColor);
            _statusLine.text = string.Empty;
            _statusMutedLine.text = string.Empty;

            _rewardedRow.SetUnavailable();
            _interstitialRow.SetUnavailable();
            _bannerRow.SetUnavailable();

            _logEmpty.style.display = DisplayStyle.Flex;
            _logEmpty.text = "Waiting for LevelPlayHelper...";
        }

        private void RefreshStatus(LevelPlayHelper helper)
        {
            bool sdkReady = helper.IsSdkInitialized;
            bool callbackMissing = helper.InitState == SdkInitState.CallbackMissing;

            DebugUi.SetBadge(_sdkBadge,
                sdkReady ? "SDK READY" : callbackMissing ? "SDK NOT ANSWERING" : "SDK PENDING",
                sdkReady ? DebugUi.Green : callbackMissing ? DebugUi.Orange : DebugUi.Amber);

            DebugUi.SetBadge(_platformBadge,
                helper.IsAdsSupported ? "PLATFORM OK" : "NO ADS HERE",
                helper.IsAdsSupported ? DebugUi.Green : DebugUi.ButtonColor);

            DebugUi.SetBadge(_appKeyBadge,
                helper.EffectiveHasAppKey ? (helper.UsesMockAppKey ? "APP KEY: MOCK" : "APP KEY SET") : "NO APP KEY",
                helper.EffectiveHasAppKey ? (helper.UsesMockAppKey ? DebugUi.Orange : DebugUi.PrimaryColor) : DebugUi.Red);

            var elapsed = helper.InitElapsedSeconds;
            _statusLine.text =
                $"Platform: {Application.platform}    Init: {helper.InitState}{(elapsed.HasValue ? $" ({elapsed.Value:F0}s)" : string.Empty)}    " +
                $"GDPR: {(helper.ConsentConfig != null && helper.ConsentConfig.enableGDPRConsent ? "on" : "off")}    " +
                $"CCPA: {(helper.ConsentConfig != null && helper.ConsentConfig.ccpaOptOut ? "on" : "off")}    " +
                $"COPPA: {(helper.ConsentConfig != null && helper.ConsentConfig.coppaChildDirected ? "on" : "off")}";

            var muted = new StringBuilder();
            muted.Append("Plugin: ").Append(Unity.Services.LevelPlay.LevelPlay.PluginVersion);
            muted.Append("    App Key: ").Append(Mask(helper.EffectiveAppKey));
            muted.Append("    Banner: ").Append(helper.IsBannerCreated ? "created" : "not created");
            if (!string.IsNullOrEmpty(helper.LastInitError))
                muted.Append("    Last init error: ").Append(helper.LastInitError);
            if (helper.InitProblem != LevelPlayInitProblem.None)
                muted.Append("    Cause: ").Append(helper.InitProblem).Append(" (Init() x").Append(helper.InitCallCount).Append(')');
            _statusMutedLine.text = muted.ToString();
        }

        // ---------------------------------------------------------------- consent

        private void RefreshConsent()
        {
            var gate = ConsentGate.Instance;
            if (gate == null)
            {
                _consentLine.text = "No ConsentGate in the running scene. Add it next to LevelPlayHelper.";
                _consentLine.style.color = DebugUi.Red;
                _consentMuted.text = "Without a gate the SDK can initialize before the player answers.";
                _consentMuted.style.color = DebugUi.Amber;
                _consentLanguagesRow.Clear();
                _consentGate = null;
                _consentLocalization = null;
                return;
            }

            var localization = gate.Localization;
            var entry = gate.ResolveEntry();
            bool resolved = ConsentGate.IsResolved;
            bool consent = ConsentGate.HasConsent;
            string stored = PlayerPrefs.HasKey(ConsentGate.ConsentPrefKey)
                ? PlayerPrefs.GetInt(ConsentGate.ConsentPrefKey, 0).ToString()
                : "not set";
            string gateState = LevelPlayHelper.InitializationGate == null
                ? "not set"
                : (LevelPlayHelper.InitializationGate() ? "OPEN" : "WAITING");

            _consentLine.text =
                $"Resolved: {(resolved ? "YES" : "NO")}    Consent: {(consent ? "YES" : "NO")}    " +
                $"Stored: {stored}    Init gate: {gateState}";
            _consentLine.style.color = !resolved ? DebugUi.Red : consent ? DebugUi.Green : DebugUi.Amber;

            if (localization == null)
            {
                _consentMuted.text = "Localization: MISSING - the dialog falls back to English.";
                _consentMuted.style.color = DebugUi.Red;
            }
            else
            {
                var missing = localization.MissingRequiredLanguages();
                var available = localization.entries == null
                    ? "none"
                    : string.Join(", ", localization.entries
                        .Where(e => e != null && !string.IsNullOrWhiteSpace(e.languageCode))
                        .Select(e => e.languageCode.Trim()));

                _consentMuted.text =
                    $"Localization: {localization.name}    Resolved: {(entry != null ? entry.languageCode : "?")}    " +
                    $"Available: {available}" +
                    (missing.Count > 0
                        ? $"    MISSING: {string.Join(", ", missing)}"
                        : "    translations OK");
                _consentMuted.style.color = missing.Count > 0 ? DebugUi.Red : DebugUi.Muted;
            }

            if (_consentGate != gate || _consentLocalization != localization)
            {
                _consentGate = gate;
                _consentLocalization = localization;
                RebuildConsentLanguages(gate, localization);
            }
        }

        private void RebuildConsentLanguages(ConsentGate gate, ConsentLocalization localization)
        {
            _consentLanguagesRow.Clear();
            if (localization == null || localization.entries == null)
                return;

            Muted(_consentLanguagesRow).text = "Preview:";

            foreach (var entry in localization.entries)
            {
                if (entry == null || string.IsNullOrWhiteSpace(entry.languageCode))
                    continue;

                string code = entry.languageCode.Trim();
                var button = DebugUi.Button(_consentLanguagesRow, code,
                    () => ConsentDialog.ShowPreview(gate, code), DebugButtonStyle.Mini);
                button.style.minWidth = 46;
                if (!localization.HasCompleteEntry(code))
                    button.style.backgroundColor = DebugUi.DangerColor;
            }
        }

        private void CopyConsentReport()
        {
            var sb = new StringBuilder();
            sb.AppendLine("LevelPlay consent report");

            var gate = ConsentGate.Instance;
            if (gate == null)
            {
                sb.AppendLine("ConsentGate: missing");
            }
            else
            {
                sb.AppendLine("Gate: " + gate.gameObject.name);
                sb.AppendLine("Resolved: " + (ConsentGate.IsResolved ? "yes" : "no")
                              + "    Consent: " + (ConsentGate.HasConsent ? "yes" : "no"));
                sb.AppendLine("PlayerPrefs UserConsent: "
                              + (PlayerPrefs.HasKey(ConsentGate.ConsentPrefKey)
                                  ? PlayerPrefs.GetInt(ConsentGate.ConsentPrefKey, 0).ToString()
                                  : "not set"));
                sb.AppendLine("InitializationGate: "
                              + (LevelPlayHelper.InitializationGate == null
                                  ? "not set"
                                  : (LevelPlayHelper.InitializationGate() ? "open" : "waiting")));

                var localization = gate.Localization;
                if (localization == null)
                {
                    sb.AppendLine("Localization: missing");
                }
                else
                {
                    var entry = gate.ResolveEntry();
                    sb.AppendLine("Localization: " + localization.name);
                    sb.AppendLine("Resolved language: " + (entry != null ? entry.languageCode : "?"));
                    sb.AppendLine("Required: " + (localization.requiredLanguageCodes == null
                        ? "none"
                        : string.Join(", ", localization.requiredLanguageCodes)));
                    sb.AppendLine("Missing: " + string.Join(", ", localization.MissingRequiredLanguages()));
                    sb.AppendLine("Available: " + (localization.entries == null
                        ? "none"
                        : string.Join(", ", localization.entries
                            .Where(e => e != null && !string.IsNullOrWhiteSpace(e.languageCode))
                            .Select(e => e.languageCode.Trim()))));
                }
            }

            GUIUtility.systemCopyBuffer = sb.ToString();
            if (LevelPlayHelper.Instance != null)
                LevelPlayHelper.Instance.LogAd(AdLogLevel.Info, "Consent report copied to the clipboard.");
        }

        // ---------------------------------------------------------------- log

        private void RefreshLog(LevelPlayHelper helper)
        {
            string filter = _logFilter.value;

            if (helper.LogCount == _renderedLogCount && filter == _renderedFilter)
                return;

            _renderedLogCount = helper.LogCount;
            _renderedFilter = filter;

            var entries = helper.SnapshotLog(MaxRenderedLogLines);
            var matches = new List<AdLogEntry>();

            // Newest first.
            for (int i = entries.Count - 1; i >= 0 && matches.Count < MaxRenderedLogLines; i--)
            {
                if (MatchesFilter(entries[i], filter))
                    matches.Add(entries[i]);
            }

            _logBox.Clear();
            _logBox.style.display = matches.Count == 0 ? DisplayStyle.None : DisplayStyle.Flex;
            _logEmpty.style.display = matches.Count == 0 ? DisplayStyle.Flex : DisplayStyle.None;
            _logEmpty.text = entries.Count == 0 ? "No ad events yet." : "No entries match the filter.";

            foreach (var entry in matches)
                DebugUi.LogLine(_logBox, entry.ToLine(), LevelColor(entry.Level));
        }

        private static bool MatchesFilter(AdLogEntry entry, string filter)
        {
            if (string.IsNullOrEmpty(filter))
                return true;

            return entry.Message.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0
                   || entry.Level.ToString().IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static Color LevelColor(AdLogLevel level)
        {
            switch (level)
            {
                case AdLogLevel.Success: return DebugUi.Green;
                case AdLogLevel.Warning: return DebugUi.Amber;
                case AdLogLevel.Error: return DebugUi.Red;
                case AdLogLevel.Revenue: return DebugUi.Orange;
                default: return DebugUi.Text;
            }
        }

        private void CopyLogToClipboard(LevelPlayHelper helper)
        {
            var sb = new StringBuilder();
            foreach (var entry in helper.SnapshotLog(MaxRenderedLogLines))
                sb.AppendLine(entry.ToLine());

            try
            {
                GUIUtility.systemCopyBuffer = sb.ToString();
                helper.LogAd(AdLogLevel.Info, "Event log copied to the clipboard.");
            }
            catch (Exception e)
            {
                helper.LogAd(AdLogLevel.Warning, $"Could not copy the log: {e.Message}");
            }
        }

        private static string Mask(string value)
        {
            if (string.IsNullOrEmpty(value)) return "(none)";
            if (value.Length <= 8) return value;
            return value.Substring(0, 4) + "..." + value.Substring(value.Length - 4);
        }

        #endregion

        #region Nested widgets

        /// <summary>One ad format block: name, state badge, ad unit id, last error and action buttons.</summary>
        private sealed class FormatRow
        {
            private readonly Label _state;
            private readonly Label _detail;
            private readonly Label _error;
            private readonly Button _showButton;

            public FormatRow(VisualElement parent, string format, string showLabel, Action<LevelPlayHelper> onShow,
                params (string label, Action<LevelPlayHelper> action)[] extraActions)
            {
                var element = new VisualElement();
                element.style.marginBottom = 6;
                parent.Add(element);

                var header = new VisualElement();
                header.style.flexDirection = FlexDirection.Row;
                header.style.alignItems = Align.Center;
                element.Add(header);

                var name = DebugUi.Label(header, format, 12, DebugUi.Cyan);
                name.style.unityFontStyleAndWeight = FontStyle.Bold;
                name.style.flexGrow = 1;
                _state = DebugUi.Badge(header, "-", DebugUi.ButtonColor);

                _detail = Muted(element);
                _error = DebugUi.Label(element, string.Empty, 11, DebugUi.Red);
                _error.style.display = DisplayStyle.None;

                var buttons = DebugUi.ButtonRow(element);
                _showButton = ActionButton(buttons, showLabel, onShow, DebugButtonStyle.Primary);
                foreach (var extra in extraActions)
                    ActionButton(buttons, extra.label, extra.action);
            }

            public void SetUnavailable()
            {
                DebugUi.SetBadge(_state, "NO HELPER", DebugUi.ButtonColor);
                _detail.text = string.Empty;
                _error.style.display = DisplayStyle.None;
                _showButton.SetEnabled(false);
            }

            public void Bind(AdFormatDiagnostics diag, bool configured, bool ready)
            {
                if (!configured)
                    DebugUi.SetBadge(_state, "NOT CONFIGURED", DebugUi.ButtonColor);
                else if (ready)
                    DebugUi.SetBadge(_state, "READY", DebugUi.Green);
                else if (diag.IsLoading)
                {
                    var loadingFor = diag.LoadingForSeconds;
                    DebugUi.SetBadge(_state,
                        loadingFor.HasValue ? $"LOADING ({loadingFor.Value:F0}s)" : "LOADING...", DebugUi.Amber);
                }
                else if (diag.State == AdFormatState.Failed)
                    DebugUi.SetBadge(_state, "FAILED", DebugUi.Red);
                else
                    DebugUi.SetBadge(_state, diag.State.ToString().ToUpperInvariant(), DebugUi.ButtonColor);

                var id = string.IsNullOrEmpty(diag.AdUnitId) ? "(none)" : diag.AdUnitId;
                if (diag.UsesMockId)
                    id += " (MOCK)";

                var detail = new StringBuilder();
                detail.Append("Ad Unit ID: ").Append(id);
                detail.Append("    Retries: ").Append(diag.RetryAttempt);

                var nextRetry = diag.NextRetryInSeconds;
                if (nextRetry.HasValue)
                    detail.Append("    Next retry: ").Append(nextRetry.Value.ToString("F0")).Append('s');

                if (!string.IsNullOrEmpty(diag.LastAdNetwork))
                    detail.Append("    Network: ").Append(diag.LastAdNetwork);
                if (!string.IsNullOrEmpty(diag.LastPlacementName))
                    detail.Append("    Placement: ").Append(diag.LastPlacementName);
                if (diag.LastRevenue.HasValue)
                    detail.Append("    Revenue: $").Append(diag.LastRevenue.Value.ToString("F4"));

                _detail.text = detail.ToString();

                if (!string.IsNullOrEmpty(diag.LastErrorMessage))
                {
                    _error.text = $"Last error {diag.LastErrorCode}: {diag.LastErrorMessage}";
                    _error.style.display = DisplayStyle.Flex;
                }
                else
                {
                    _error.style.display = DisplayStyle.None;
                }

                _showButton.SetEnabled(configured);
            }
        }

        #endregion

        #region Factory Method

        /// <summary>
        /// Creates a LevelPlayDebugOverlay GameObject at runtime if one does not already exist.
        /// </summary>
        public static LevelPlayDebugOverlay CreateOverlay()
        {
            var existing = FindObjectOfType<LevelPlayDebugOverlay>();
            if (existing != null) return existing;

            var go = new GameObject("LevelPlayDebugOverlay", typeof(LevelPlayDebugOverlay));
            return go.GetComponent<LevelPlayDebugOverlay>();
        }

        #endregion
    }
}
#else
using UnityEngine;

namespace Wagenheimer.LevelPlayHelper.UI
{
    /// <summary>
    /// No-op stand-in used when <c>com.wagenheimer.debugkit</c> is not installed.
    /// </summary>
    [AddComponentMenu("Tools/Wagenheimer/Level Play/Level Play Debug Overlay")]
    [DisallowMultipleComponent]
    public class LevelPlayDebugOverlay : MonoBehaviour
    {
        [Tooltip("Hot key that opens and closes this overlay. None disables it.")]
        public KeyCode toggleKey = KeyCode.F8;

        [Tooltip("Also run in release builds. Keep off for production.")]
        public bool enableInReleaseBuilds;

        public bool IsOpen => false;

        public void SetOpen(bool open) { }

        /// <summary>
        /// Creates a LevelPlayDebugOverlay GameObject at runtime if one does not already exist.
        /// </summary>
        public static LevelPlayDebugOverlay CreateOverlay()
        {
            var existing = FindObjectOfType<LevelPlayDebugOverlay>();
            if (existing != null) return existing;

            var go = new GameObject("LevelPlayDebugOverlay", typeof(LevelPlayDebugOverlay));
            return go.GetComponent<LevelPlayDebugOverlay>();
        }
    }
}
#endif

/// <summary>
/// Global namespace alias for convenience in inspector and prefab references.
/// </summary>
public class LevelPlayDebugOverlay : Wagenheimer.LevelPlayHelper.UI.LevelPlayDebugOverlay
{
}
