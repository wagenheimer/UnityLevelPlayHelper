using System;

using UnityEngine;

namespace Wagenheimer.LevelPlayHelper
{
    /// <summary>What a failed ShowAd() means for the ad object, which decides how the helper recovers.</summary>
    internal enum DisplayErrorKind
    {
        /// <summary>A failure with no special recovery: report it and load another ad.</summary>
        Other,

        /// <summary>The ad was loaded too long ago. The object must be replaced, because it may still say "ready".</summary>
        Expired,

        /// <summary>A pacing or capping rule refused the show. The ad stays loaded and must not be reloaded.</summary>
        KeepLoaded,

        /// <summary>Another ad is on screen: that ad (and its reward) is still in progress.</summary>
        AlreadyShowing,

        /// <summary>Android killed the ad WebView under memory pressure.</summary>
        KilledBySystem
    }

    /// <summary>
    /// The numbers and decisions behind the retries, with no Unity object or SDK call, so they can be unit tested.
    /// Error codes come from the LevelPlay "Troubleshoot initialization / show errors" pages.
    /// </summary>
    internal static class ReliabilityRules
    {
        // ── Initialization ───────────────────────────────────────────────────────────

        /// <summary>Foreground seconds without an answer before the first notice (Editor: before the mock fallback).</summary>
        public const float FirstNoticeSeconds = 6f;

        /// <summary>
        /// Shortest gap between two Init() calls made because something changed (resume, network back,
        /// Initialize() called again), so a burst of events cannot hammer the SDK.
        /// </summary>
        public const float MinSecondsBetweenInitCalls = 10f;

        /// <summary>Foreground seconds of waiting after which the cause goes to the crash reporter as a warning.</summary>
        public const float WarnAfterSeconds = 55f;

        /// <summary>
        /// Foreground seconds after which a silent SDK on a working connection becomes an error. By then Init() was
        /// called four times (at 0, 30, 60 and 120 s), so it is no longer a slow network.
        /// </summary>
        public const float ErrorAfterSeconds = 240f;

        /// <summary>Longest wait between two Init() calls. The helper never stops trying.</summary>
        public const float MaxInitDelaySeconds = 300f;

        // Wait after the 1st, 2nd, 3rd... unanswered call; the last value repeats.
        private static readonly float[] UnansweredDelays = { 30f, 30f, 60f, 120f, 240f, MaxInitDelaySeconds };

        /// <summary>Seconds to wait for an answer after the <paramref name="call"/>-th Init() of the current round (1-based).</summary>
        public static float UnansweredInitDelay(int call) =>
            UnansweredDelays[Mathf.Clamp(call - 1, 0, UnansweredDelays.Length - 1)];

        /// <summary>Seconds to wait after the SDK reported <paramref name="failures"/> init errors in a row: 5, 10, 20... 300.</summary>
        public static float FailedInitDelay(int failures) =>
            Mathf.Min(MaxInitDelaySeconds, 5f * Mathf.Pow(2f, Mathf.Clamp(failures - 1, 0, 10)));

        /// <summary>
        /// 2010 = invalid App Key, 2110 = bad request. LevelPlay itself does not retry these: the fix is in the dashboard.
        /// </summary>
        public static bool IsConfigurationError(int initErrorCode) => initErrorCode == 2010 || initErrorCode == 2110;

        /// <summary>Turns the connection check into the cause of a stalled init.</summary>
        public static LevelPlayInitProblem Classify(ConnectivityStatus status, int initErrorCode)
        {
            if (IsConfigurationError(initErrorCode))
                return LevelPlayInitProblem.InvalidConfiguration;

            switch (status)
            {
                case ConnectivityStatus.Offline: return LevelPlayInitProblem.Offline;
                case ConnectivityStatus.NoInternet: return LevelPlayInitProblem.NoInternet;
                case ConnectivityStatus.AdServerUnreachable: return LevelPlayInitProblem.AdServerBlocked;
                case ConnectivityStatus.AdServerError: return LevelPlayInitProblem.AdServerError;
                case ConnectivityStatus.Ok: return initErrorCode != 0 ? LevelPlayInitProblem.SdkError : LevelPlayInitProblem.SdkNotAnswering;
                default: return LevelPlayInitProblem.NotChecked;
            }
        }

        /// <summary>
        /// True when the cause is worth an Error: only what the developer can act on. A blocked or missing
        /// connection stays a warning however long it lasts.
        /// </summary>
        public static bool IsInitError(LevelPlayInitProblem problem, float waitedSeconds)
        {
            if (problem == LevelPlayInitProblem.InvalidConfiguration)
                return true;

            return waitedSeconds >= ErrorAfterSeconds &&
                   (problem == LevelPlayInitProblem.SdkNotAnswering || problem == LevelPlayInitProblem.SdkError);
        }

        // ── Loading ──────────────────────────────────────────────────────────────────

        /// <summary>
        /// Pause between loads once the quick retries are spent. Slow enough not to drain battery or hurt the fill
        /// rate, and it means a long session on a bad network still gets its ads back without a tap.
        /// </summary>
        public const float SlowLoadRetrySeconds = 300f;

        // ── Showing ──────────────────────────────────────────────────────────────────

        /// <summary>How long a player who tapped a rewarded button waits for the replacement of an expired ad.</summary>
        public const float ExpiredReplacementSeconds = 8f;

        /// <summary>
        /// LevelPlay documents OnAdRewarded and OnAdClosed as asynchronous: the reward may come second. The close
        /// is reported to the game after this wait when no reward arrived yet, so it is not taken for a skipped ad.
        /// </summary>
        public const float RewardGraceSeconds = 1f;

        /// <summary>A reward that comes after the close was reported is still paid within this time.</summary>
        public const float LateRewardSeconds = 10f;

        /// <summary>
        /// The same for a show that timed out: the ad can appear afterwards and be watched to the end, so the window
        /// covers a slow start plus a long ad.
        /// </summary>
        public const float LateRewardAfterTimeoutSeconds = 300f;

        /// <summary>
        /// Longest frame counted as waiting time. The first frame after the app returns from the background can
        /// report the whole absence as its delta.
        /// </summary>
        public const float MaxCountedFrameSeconds = 0.25f;

        /// <summary>Classifies a failed show from the LevelPlay code and the network's message.</summary>
        public static DisplayErrorKind ClassifyDisplayError(int code, string message)
        {
            // 628 = "Show called on expired ad" (LevelPlay). 52200 = "Ad expired" (Unity Ads), which LevelPlay
            // forwards either as the code or only inside the text, hence the search for the word.
            if (code == 628 || code == 52200 || Contains(message, "expired"))
                return DisplayErrorKind.Expired;

            // 524 = placement capped, 530 = ad unit capped. The docs say: "Don't reload the ad. It stays loaded."
            if (code == 524 || code == 530)
                return DisplayErrorKind.KeepLoaded;

            if (code == 630)
                return DisplayErrorKind.AlreadyShowing;

            if (Contains(message, "Render process was killed"))
                return DisplayErrorKind.KilledBySystem;

            return DisplayErrorKind.Other;
        }

        /// <summary>
        /// True when an ad loaded at <paramref name="loadedAtUtc"/> is too old to be shown. Zero or less disables
        /// the rule. Wall-clock time, because Unity's own clocks can stop while the phone sleeps; a clock set
        /// back gives a negative age, which counts as fresh.
        /// </summary>
        public static bool IsStale(DateTime? loadedAtUtc, DateTime nowUtc, float maxAgeMinutes) =>
            maxAgeMinutes > 0f && loadedAtUtc.HasValue && (nowUtc - loadedAtUtc.Value).TotalMinutes >= maxAgeMinutes;

        private static bool Contains(string text, string value) =>
            text != null && text.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0;
    }
}
