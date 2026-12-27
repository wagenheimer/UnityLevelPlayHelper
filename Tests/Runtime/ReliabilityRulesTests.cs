using System;
using System.Collections;
using System.Collections.Generic;

using NUnit.Framework;

using UnityEngine;

namespace Wagenheimer.LevelPlayHelper.Tests
{
    /// <summary>Retry waits, error classification and the connection check, with no SDK and no real network.</summary>
    public class ReliabilityRulesTests
    {
        [TearDown]
        public void TearDown() => ConnectivityProbe.ResetSeams();

        [TestCase(1, 30f)]
        [TestCase(2, 30f)]
        [TestCase(3, 60f)]
        [TestCase(4, 120f)]
        [TestCase(5, 240f)]
        [TestCase(6, 300f)]
        [TestCase(500, 300f)]
        public void UnansweredInitDelay_GrowsAndNeverStops(int call, float expected) =>
            Assert.AreEqual(expected, ReliabilityRules.UnansweredInitDelay(call));

        [TestCase(1, 5f)]
        [TestCase(3, 20f)]
        [TestCase(500, 300f)]
        public void FailedInitDelay_DoublesUpToTheCap(int failures, float expected) =>
            Assert.AreEqual(expected, ReliabilityRules.FailedInitDelay(failures));

        [TestCase(628, "Show called on expired ad", "Expired")]
        [TestCase(52200, "Ad expired", "Expired")]
        [TestCase(1000, "UnityAds: 52200 the ad has EXPIRED", "Expired")]
        [TestCase(524, "placement capped", "KeepLoaded")]
        [TestCase(530, "ad unit capped", "KeepLoaded")]
        [TestCase(630, "Ad is already showing", "AlreadyShowing")]
        [TestCase(509, "Render process was killed by the system", "KilledBySystem")]
        [TestCase(509, "Ad not ready", "Other")]
        [TestCase(0, null, "Other")]
        public void ClassifyDisplayError_ReadsCodeAndMessage(int code, string message, string expected) =>
            Assert.AreEqual(expected, ReliabilityRules.ClassifyDisplayError(code, message).ToString());

        [Test]
        public void IsStale_UsesTheAgeLimit()
        {
            var now = new DateTime(2026, 12, 27, 12, 0, 0, DateTimeKind.Utc);
            Assert.IsFalse(ReliabilityRules.IsStale(now.AddMinutes(-54), now, 55f));
            Assert.IsTrue(ReliabilityRules.IsStale(now.AddMinutes(-55), now, 55f));
            Assert.IsFalse(ReliabilityRules.IsStale(now.AddHours(-9), now, 0f), "0 turns the rule off");
            Assert.IsFalse(ReliabilityRules.IsStale(null, now, 55f));
            Assert.IsFalse(ReliabilityRules.IsStale(now.AddHours(3), now, 55f), "device clock set back");
        }

        [Test]
        public void IsInitError_OnlyForWhatTheDeveloperCanFix()
        {
            Assert.IsTrue(ReliabilityRules.IsInitError(LevelPlayInitProblem.InvalidConfiguration, 0f));
            Assert.IsFalse(ReliabilityRules.IsInitError(LevelPlayInitProblem.SdkNotAnswering, 60f));
            Assert.IsTrue(ReliabilityRules.IsInitError(LevelPlayInitProblem.SdkNotAnswering, 240f));
            Assert.IsFalse(ReliabilityRules.IsInitError(LevelPlayInitProblem.AdServerBlocked, 9999f));
            Assert.IsFalse(ReliabilityRules.IsInitError(LevelPlayInitProblem.NoInternet, 9999f));
        }

        // general / fallback / ad server: HTTP status, 0 = no answer.
        [TestCase(204, 0, 404, ConnectivityStatus.Ok)]
        [TestCase(0, 200, 404, ConnectivityStatus.Ok)]
        [TestCase(204, 0, 0, ConnectivityStatus.AdServerUnreachable)]
        [TestCase(204, 0, 503, ConnectivityStatus.AdServerError)]
        [TestCase(0, 0, 404, ConnectivityStatus.NoInternet)]
        [TestCase(302, 302, 404, ConnectivityStatus.NoInternet)] // sign-in page of a hotel or airport Wi-Fi
        public void Probe_FindsTheCause(int general, int fallback, int adServer, ConnectivityStatus expected)
        {
            var asked = FakeNetwork(general, fallback, adServer);

            var probe = new ConnectivityProbe();
            Drain(probe.Run());

            Assert.AreEqual(expected, probe.Status, probe.Detail);
            foreach (var url in asked)
                StringAssert.DoesNotContain("?", url, "no data may travel in the address");
        }

        [Test]
        public void Probe_AsksTheAdServerTwiceBeforeBlamingIt()
        {
            var asked = FakeNetwork(204, 0, 0);
            Drain(new ConnectivityProbe().Run());
            Assert.AreEqual(2, asked.FindAll(u => u == ConnectivityProbe.AdServerUrl).Count);
        }

        [Test]
        public void Probe_SendsNothingWhileOffline()
        {
            var asked = FakeNetwork(204, 200, 404);
            ConnectivityProbe.Reachability = () => NetworkReachability.NotReachable;

            var probe = new ConnectivityProbe();
            Drain(probe.Run());

            Assert.AreEqual(ConnectivityStatus.Offline, probe.Status);
            Assert.IsEmpty(asked);
        }

        private static List<string> FakeNetwork(int general, int fallback, int adServer)
        {
            var asked = new List<string>();
            ConnectivityProbe.Reachability = () => NetworkReachability.ReachableViaLocalAreaNetwork;
            ConnectivityProbe.Fetch = (url, done) =>
            {
                asked.Add(url);
                int code = url == ConnectivityProbe.GeneralUrl ? general : url == ConnectivityProbe.FallbackUrl ? fallback : adServer;
                done(new ConnectivityProbe.Response { Code = code, Error = code == 0 ? "Cannot connect to destination host" : null });
                return Nothing();
            };
            return asked;
        }

        private static IEnumerator Nothing() { yield break; }

        /// <summary>Runs a coroutine and its nested ones to the end without a scene.</summary>
        private static void Drain(IEnumerator routine)
        {
            while (routine.MoveNext())
                if (routine.Current is IEnumerator nested)
                    Drain(nested);
        }
    }
}
