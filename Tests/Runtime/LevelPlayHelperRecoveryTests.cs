using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;

using NUnit.Framework;

using Unity.Services.LevelPlay;

using UnityEngine;
using UnityEngine.TestTools;

namespace Wagenheimer.LevelPlayHelper.Tests
{
    /// <summary>
    /// Runs the real component with the SDK's Editor mock ads and plays the part of the device: an SDK that never answers,
    /// callbacks in the wrong order, expired ads. Waits of 30 s and more are skipped by moving the private counters.
    /// </summary>
    public class LevelPlayHelperRecoveryTests
    {
        private LevelPlayHelper helper;
        private int sdkInits;
        private int adServer;
        private NetworkReachability network;
        private readonly List<LevelPlayInitReport> reports = new List<LevelPlayInitReport>();
        private readonly List<string> events = new List<string>();
        private int displayed; // apart from the events: the mock ad reports it inside ShowAd()

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            sdkInits = 0;
            adServer = 404;
            network = NetworkReachability.ReachableViaLocalAreaNetwork;
            reports.Clear();
            events.Clear();
            displayed = 0;

            LevelPlayHelper.InitializationGate = () => true;
            LevelPlayHelper.UseEditorMockRules = false;
            LevelPlayHelper.CrashReporterReady = null;
            LevelPlayHelper.SdkInit = _ => sdkInits++;
            ConnectivityProbe.Reachability = () => network;
            ConnectivityProbe.Fetch = Fetch;

            LevelPlayHelper.OnInitProblem += reports.Add;
            LevelPlayHelper.OnAdClosed += OnClosed;
            LevelPlayHelper.OnAdDisplayed += OnDisplayed;
            LevelPlayHelper.OnAdDisplayFailed += OnDisplayFailed;

            helper = new GameObject("LevelPlayHelper").AddComponent<LevelPlayHelper>();
            helper.enableDebugOverlay = false;
            yield return null;
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            LevelPlayHelper.OnInitProblem -= reports.Add;
            LevelPlayHelper.OnAdClosed -= OnClosed;
            LevelPlayHelper.OnAdDisplayed -= OnDisplayed;
            LevelPlayHelper.OnAdDisplayFailed -= OnDisplayFailed;
            UnityEngine.Object.Destroy(helper.gameObject);
            yield return null;
            AudioListener.pause = false;
            LevelPlayHelper.InitializationGate = null;
            LevelPlayHelper.UseEditorMockRules = true;
            LevelPlayHelper.SdkInit = key => LevelPlay.Init(key);
            ConnectivityProbe.ResetSeams();
        }

        // ── Initialization ───────────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator Init_NeverStopsTrying()
        {
            adServer = 0; // a cause that never becomes an error, so no error line ends the test
            Assert.AreEqual(1, sdkInits);

            for (int call = 2; call <= 12; call++)
            {
                yield return SkipInitWait();
                Assert.AreEqual(call, sdkInits);
            }
        }

        [UnityTest]
        public IEnumerator Init_BlockedAdServer_WarnsOnceWithTheCause()
        {
            adServer = 0;
            for (int i = 0; i < 8; i++)
                yield return SkipInitWait();

            Assert.AreEqual(1, reports.Count);
            Assert.AreEqual(LevelPlayInitProblem.AdServerBlocked, reports[0].Problem);
            Assert.IsFalse(reports[0].IsError);
            StringAssert.Contains("ad blocker", helper.Diagnose());
        }

        [UnityTest]
        public IEnumerator Init_SilentSdkOnGoodConnection_WarnsThenBecomesAnError()
        {
            LogAssert.Expect(LogType.Error, new Regex("the SDK never answered"));
            for (int i = 0; i < 8; i++)
                yield return SkipInitWait();

            Assert.AreEqual(2, reports.Count);
            Assert.IsFalse(reports[0].IsError);
            Assert.IsTrue(reports[1].IsError);
            Assert.AreEqual(LevelPlayInitProblem.SdkNotAnswering, reports[1].Problem);
        }

        [UnityTest]
        public IEnumerator Init_Offline_ReportsNothingAndRetriesWhenTheNetworkReturns()
        {
            network = NetworkReachability.NotReachable;
            yield return null;
            for (int i = 0; i < 5; i++)
                yield return SkipInitWait();
            Assert.IsEmpty(reports);

            int before = sdkInits;
            Set("initAttemptSeconds", 15f); // more than the minimum gap, far from the next scheduled call
            network = NetworkReachability.ReachableViaCarrierDataNetwork;
            yield return null;
            yield return null;
            Assert.AreEqual(before + 1, sdkInits);
        }

        [UnityTest]
        public IEnumerator Init_ResumeAfterSilence_TriesAtOnce()
        {
            Set("initAttemptSeconds", 15f);
            Call("OnApplicationPause", true);
            Call("OnApplicationPause", false);
            yield return null;
            Assert.AreEqual(2, sdkInits);
        }

        [UnityTest]
        public IEnumerator Init_TimeInBackgroundIsNotWaiting()
        {
            Call("OnApplicationPause", true);
            float before = Get<float>("initWaitedSeconds");
            for (int i = 0; i < 20; i++)
                yield return null;
            Assert.AreEqual(before, Get<float>("initWaitedSeconds"));
            Call("OnApplicationPause", false);
        }

        [UnityTest]
        public IEnumerator Init_InvalidAppKey_IsAnErrorAtOnce()
        {
            LogAssert.Expect(LogType.Error, new Regex("rejected the App Key"));
            Call("HandleInitFailure", 2010, "Invalid app key");
            yield return null;
            Assert.AreEqual(1, reports.Count);
            Assert.AreEqual(2010, reports[0].ErrorCode);
            Assert.IsTrue(reports[0].IsError);
        }

        [UnityTest]
        public IEnumerator Init_WithCrashReporter_DoesNotLogASecondError()
        {
            LevelPlayHelper.CrashReporterReady = () => true;
            Call("HandleInitFailure", 2010, "Invalid app key");
            yield return null;
            Assert.IsTrue(reports[0].IsError);
            // An error in the console would fail the test by itself.
        }

        [UnityTest]
        public IEnumerator Init_SubscriberThatCallsInitializeOnFailure_DoesNotLoop()
        {
            Action<string> again = _ => helper.Initialize();
            LevelPlayHelper.OnSdkInitializeFailed += again;
            LevelPlayHelper.SdkInit = _ => { sdkInits++; throw new InvalidOperationException("boom"); };
            yield return SkipInitWait();
            yield return null;
            LevelPlayHelper.OnSdkInitializeFailed -= again;
            Assert.AreEqual(2, sdkInits);
            Assert.AreEqual(SdkInitState.Failed, helper.InitState);
        }

        [UnityTest]
        public IEnumerator Init_SuccessAfterRetries_LoadsAds()
        {
            yield return SkipInitWait();
            yield return SkipInitWait();
            yield return StartSdkAndLoad();
            Assert.AreEqual(SdkInitState.Initialized, helper.InitState);
            Assert.AreEqual(LevelPlayInitProblem.None, helper.InitProblem);

            int calls = sdkInits;
            Set("initAttemptSeconds", 9999f);
            yield return null;
            yield return null;
            Assert.AreEqual(calls, sdkInits, "no Init() after success");
        }

        // ── Rewarded ─────────────────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator Rewarded_RewardAfterClose_IsPaidBeforeTheCloseIsReported()
        {
            yield return StartSdkAndLoad();
            helper.ShowRewardedAd(() => events.Add("reward"));
            Call("OnRewardedClosed", new object[] { null });
            Assert.IsEmpty(events, "the close waits for the reward");
            yield return null;
            Call("OnRewardedReceived", null, null);
            CollectionAssert.AreEqual(new[] { "reward", "closed Rewarded" }, events);
            Assert.IsFalse(AudioListener.pause);
        }

        [UnityTest]
        public IEnumerator Rewarded_Skipped_ReportsTheCloseAndPaysNothing()
        {
            yield return StartSdkAndLoad();
            helper.ShowRewardedAd(() => events.Add("reward"));
            Call("OnRewardedClosed", new object[] { null });
            yield return WaitUntil(() => events.Count > 0, 5f);
            CollectionAssert.AreEqual(new[] { "closed Rewarded" }, events);
        }

        [UnityTest]
        public IEnumerator Rewarded_LateAndDuplicateReward_IsPaidOnce()
        {
            yield return StartSdkAndLoad();
            helper.ShowRewardedAd(() => events.Add("reward"));
            Call("OnRewardedClosed", new object[] { null });
            yield return WaitUntil(() => events.Count > 0, 5f);
            Call("OnRewardedReceived", null, null);
            Call("OnRewardedReceived", null, null);
            CollectionAssert.AreEqual(new[] { "closed Rewarded", "reward" }, events);
        }

        [UnityTest]
        public IEnumerator Rewarded_Expired_IsReplacedAndShown()
        {
            yield return StartSdkAndLoad();
            helper.ShowRewardedAd(() => events.Add("reward"));
            var oldAd = Get<object>("rewardedAd");
            Fail("OnRewardedDisplayFailed", 52200, "Ad expired");

            helper.ShowRewardedAd(() => events.Add("second tap")); // the player taps again while waiting

            yield return WaitUntil(() => helper.RewardedDiagnostics.ShowsRequested == 2, 8f);
            Assert.AreNotSame(oldAd, Get<object>("rewardedAd"));
            Call("OnRewardedReceived", null, null);
            Assert.AreEqual(1, events.FindAll(e => e == "reward").Count);
            Assert.IsFalse(events.Contains("second tap"));
            Assert.IsFalse(events.Exists(e => e.StartsWith("failed")));
        }

        [UnityTest]
        public IEnumerator Rewarded_ExpiredTwice_FailsInsteadOfLooping()
        {
            yield return StartSdkAndLoad();
            helper.ShowRewardedAd(() => events.Add("reward"));
            Fail("OnRewardedDisplayFailed", 628, "Show called on expired ad");
            yield return WaitUntil(() => helper.RewardedDiagnostics.ShowsRequested == 2, 8f);
            Fail("OnRewardedDisplayFailed", 628, "Show called on expired ad");
            Assert.AreEqual(1, events.FindAll(e => e.StartsWith("failed")).Count);
            yield return null;
            yield return null;
            Assert.AreEqual(2, helper.RewardedDiagnostics.ShowsRequested);
        }

        [UnityTest]
        public IEnumerator Rewarded_AlreadyShowing_KeepsTheRewardOfTheAdOnScreen()
        {
            yield return StartSdkAndLoad();
            helper.ShowRewardedAd(() => events.Add("reward"));
            Fail("OnRewardedDisplayFailed", 630, "Ad is already showing");
            Call("OnRewardedReceived", null, null);
            CollectionAssert.Contains(events, "reward");
            Assert.IsFalse(events.Exists(e => e.StartsWith("failed")));
        }

        [UnityTest]
        public IEnumerator Rewarded_RefusedBehindAnInterstitial_FailsWithoutTouchingTheAdOnScreen()
        {
            yield return StartSdkAndLoad();
            helper.InterstitialDiagnostics.State = AdFormatState.Showing;
            helper.ShowRewardedAd(() => events.Add("reward"));
            int watch = Get<int>("showWatchToken");
            Fail("OnRewardedDisplayFailed", 630, "Ad is already showing");
            CollectionAssert.Contains(events, "failed Rewarded");
            Assert.IsNull(Get<Action>("onRewardSuccessCallback"));
            Assert.AreNotEqual(watch, Get<int>("showWatchToken"), "no timeout may fire during the ad on screen");
            Assert.IsTrue(AudioListener.pause);
        }

        [UnityTest]
        public IEnumerator DisplayedAfterClose_DoesNotMuteTheGame()
        {
            yield return StartSdkAndLoad();
            helper.ShowInterstitial();
            Call("OnInterstitialClosedInternal", new object[] { null });
            events.Clear();
            displayed = 0;
            Call("OnInterstitialDisplayed", new object[] { null });
            Assert.IsFalse(AudioListener.pause);
            Assert.AreEqual(0, displayed, "the game must not be told to pause");
        }

        [UnityTest]
        public IEnumerator OldAds_AreReplacedOnResume()
        {
            yield return StartSdkAndLoad();
            var oldAd = Get<object>("rewardedAd");
            Call("OnApplicationPause", true);
            helper.RewardedDiagnostics.LastLoadedAtUtc = DateTime.UtcNow.AddHours(-4);
            Call("OnApplicationPause", false);
            Assert.AreNotSame(oldAd, Get<object>("rewardedAd"));
            Assert.AreEqual(1, helper.RewardedDiagnostics.StaleAdsReplaced);
            Assert.AreEqual(0, helper.InterstitialDiagnostics.StaleAdsReplaced);
            yield return WaitUntil(helper.IsRewardedAdReady, 8f);
        }

        // ── Helpers ──────────────────────────────────────────────────────────────────

        private void OnClosed(string format) => events.Add("closed " + format);
        private void OnDisplayed(string format) => displayed++;
        private void OnDisplayFailed(string format, string error) => events.Add("failed " + format);

        private IEnumerator Fetch(string url, Action<ConnectivityProbe.Response> done)
        {
            int code = url == ConnectivityProbe.AdServerUrl ? adServer : 204;
            done(new ConnectivityProbe.Response { Code = code, Error = code == 0 ? "Cannot connect to destination host" : null });
            yield break;
        }

        /// <summary>Jumps to the end of the current wait, adding it to the total like real time would.</summary>
        private IEnumerator SkipInitWait()
        {
            float left = Get<float>("initNextCallSeconds") - Get<float>("initAttemptSeconds");
            Set("initAttemptSeconds", Get<float>("initNextCallSeconds"));
            Set("initWaitedSeconds", Get<float>("initWaitedSeconds") + left);
            for (int i = 0; i < 6; i++) // the supervisor acts in one frame, the connection check takes a few
                yield return null;
        }

        private IEnumerator StartSdkAndLoad()
        {
            Call("OnInitSuccess", new object[] { null });
            yield return WaitUntil(() => helper.IsRewardedAdReady() && helper.IsInterstitialReady(), 10f);
        }

        private static IEnumerator WaitUntil(Func<bool> condition, float seconds)
        {
            float deadline = Time.realtimeSinceStartup + seconds;
            while (!condition() && Time.realtimeSinceStartup < deadline)
                yield return null;
            Assert.IsTrue(condition(), "timed out");
        }

        private void Fail(string handler, int code, string message)
        {
            // The constructor of LevelPlayAdError is internal to the SDK.
            var error = (LevelPlayAdError)Activator.CreateInstance(typeof(LevelPlayAdError),
                BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { "unit", code, message }, null);
            if (ReliabilityRules.ClassifyDisplayError(code, message) == DisplayErrorKind.Other)
                LogAssert.Expect(LogType.Error, new Regex("DISPLAY FAILED"));
            Call(handler, null, error);
        }

        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

        private void Call(string method, params object[] args) =>
            typeof(LevelPlayHelper).GetMethod(method, Private).Invoke(helper, args);

        private T Get<T>(string field) => (T)typeof(LevelPlayHelper).GetField(field, Private).GetValue(helper);

        private void Set(string field, object value) => typeof(LevelPlayHelper).GetField(field, Private).SetValue(helper, value);
    }
}
