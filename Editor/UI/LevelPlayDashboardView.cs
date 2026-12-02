using System.Collections.Generic;
using UnityEditor;
using UnityEngine.UIElements;

namespace Wagenheimer.LevelPlayHelper.Editor
{
    /// <summary>
    /// Unified UI Toolkit dashboard for LevelPlayHelper, shared by the custom Inspector
    /// (LevelPlayHelperEditor) and the LevelPlay Manager window (LevelPlaySetupWindow).
    ///
    /// Tabs follow what the user does:
    /// Overview (what is done / missing, next step) - Ad Units (game vs account IDs) -
    /// Ads &amp; Privacy (pacing, consent, ATT) - Testing - Account (LevelPlay API connection and tools).
    /// </summary>
    internal sealed class LevelPlayDashboardView
    {
        public enum Tab
        {
            Overview,
            AdUnits,
            AdsAndPrivacy,
            Testing,
            Account
        }

        static readonly (Tab tab, string title)[] TabTitles =
        {
            (Tab.Overview, "Overview"),
            (Tab.AdUnits, "Ad Units"),
            (Tab.AdsAndPrivacy, "Ads & Privacy"),
            (Tab.Testing, "Testing"),
            (Tab.Account, "LevelPlay Account"),
        };

        public VisualElement Root { get; }

        readonly SerializedObject serializedObject;
        readonly VisualElement contentHost;
        readonly Dictionary<Tab, Button> tabButtons = new Dictionary<Tab, Button>();

        Tab currentTab;

        SetupChecklistView overviewPanel;
        LevelPlayCredentialsPanel adUnitsPanel;
        LevelPlayRulesPanel rulesPanel;
        LevelPlayTestingPanel testingPanel;
        LevelPlayCloudPanel accountPanel;

        public LevelPlayDashboardView(SerializedObject serialized = null, bool isInspector = false)
        {
            serializedObject = serialized;

            Root = new VisualElement();
            Root.AddToClassList("lp-root");
            LevelPlayUIStyle.Apply(Root);

            var header = new LevelPlayHeaderView(isInspector, RefreshCurrent);
            Root.Add(header.Root);

            Root.Add(BuildTabBar());

            contentHost = new VisualElement();
            contentHost.style.flexGrow = 1;
            Root.Add(contentHost);

            // The Overview scans the whole project; the Inspector opens on the cheaper Ad Units tab.
            ShowTab(isInspector ? Tab.AdUnits : Tab.Overview);
        }

        VisualElement BuildTabBar()
        {
            var bar = new VisualElement();
            bar.AddToClassList("lp-tab-bar");

            foreach (var (tab, title) in TabTitles)
            {
                var target = tab;
                var btn = new Button(() => ShowTab(target)) { text = title };
                btn.AddToClassList("lp-tab-button");
                tabButtons[tab] = btn;
                bar.Add(btn);
            }

            return bar;
        }

        public void ShowTab(Tab target)
        {
            currentTab = target;
            contentHost.Clear();

            foreach (var pair in tabButtons)
            {
                if (pair.Key == currentTab) pair.Value.AddToClassList("lp-tab-button--active");
                else pair.Value.RemoveFromClassList("lp-tab-button--active");
            }

            switch (currentTab)
            {
                case Tab.Overview:
                    if (overviewPanel == null)
                    {
                        overviewPanel = new SetupChecklistView(ShowTab);
                        overviewPanel.SummaryChanged += UpdateOverviewTabTitle;
                    }
                    overviewPanel.Refresh();
                    contentHost.Add(overviewPanel.Root);
                    break;

                case Tab.AdUnits:
                    adUnitsPanel ??= new LevelPlayCredentialsPanel(serializedObject, ShowTab);
                    adUnitsPanel.Reload();
                    contentHost.Add(adUnitsPanel.Root);
                    break;

                case Tab.AdsAndPrivacy:
                    rulesPanel ??= new LevelPlayRulesPanel(serializedObject);
                    rulesPanel.Reload();
                    contentHost.Add(rulesPanel.Root);
                    break;

                case Tab.Testing:
                    testingPanel ??= new LevelPlayTestingPanel(serializedObject);
                    testingPanel.Reload();
                    contentHost.Add(testingPanel.Root);
                    break;

                case Tab.Account:
                    accountPanel ??= new LevelPlayCloudPanel();
                    contentHost.Add(accountPanel.Root);
                    break;
            }
        }

        void UpdateOverviewTabTitle(int failures, int warnings)
        {
            if (!tabButtons.TryGetValue(Tab.Overview, out var btn)) return;

            var open = failures + warnings;
            btn.text = open > 0 ? $"Overview ({open})" : "Overview";
            if (open > 0) btn.AddToClassList("lp-tab-button--attention");
            else btn.RemoveFromClassList("lp-tab-button--attention");
        }

        public void RefreshCurrent() => ShowTab(currentTab);
    }
}
