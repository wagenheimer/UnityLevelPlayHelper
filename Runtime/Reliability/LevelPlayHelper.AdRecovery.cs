using System;
using System.Collections;

using Unity.Services.LevelPlay;

using UnityEngine;

namespace Wagenheimer.LevelPlayHelper
{
    /// <summary>
    /// Keeps the loaded ads usable: replaces the old ones before they are shown, recovers a rewarded ad that expired
    /// under the player's tap, and pays a reward that the network confirms late.
    /// </summary>
    public partial class LevelPlayHelper
    {
        /// <summary>
        /// Minutes. LevelPlay does not publish how long an ad stays valid; networks commonly say one hour, and the
        /// failure seen in production (Unity Ads 52200) had the app open for about four.
        /// </summary>
        [Tooltip("Replace a loaded interstitial or rewarded ad that was not shown after this many minutes, because networks refuse old ads. 0 = never.")]
        [SerializeField, Min(0f)] private float maxAdAgeMinutes = 55f;

        // One replacement per tap: a second expired ad in a row is a real failure, not an old ad.
        private bool expiredRetryUsed;
        private Coroutine expiredRecovery;

        // Rewarded ad closed, reward not confirmed yet, OnAdClosed not raised yet.
        private Coroutine rewardGrace;

        // Callback of a request already reported as closed or timed out, still paid until the deadline
        // (Time.realtimeSinceStartup).
        private Action lateRewardCallback;
        private float lateRewardDeadline;

        private NetworkReachability loadReachability;

        /// <summary>True while an expired rewarded ad is being replaced; the player still sees "Loading ad...".</summary>
        private bool IsRecoveringExpiredAd => expiredRecovery != null;

        // ── Age ──────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Replaces ads that waited too long. Runs every 5 s (load watchdog) and on resume, never around a
        /// full-screen ad, and never offline: an old ad that may still work is better than none.
        /// </summary>
        private void ReplaceStaleAds()
        {
            if (!CanLoadAds || isPaused || IsFullscreenBusy || IsRecoveringExpiredAd || rewardGrace != null ||
                ConnectivityProbe.Reachability() == NetworkReachability.NotReachable)
                return;

            ReplaceIfStale(interstitialDiagnostics);
            ReplaceIfStale(rewardedDiagnostics);
        }

        private void ReplaceIfStale(AdFormatDiagnostics diag)
        {
            if (diag.State != AdFormatState.Ready || !ReliabilityRules.IsStale(diag.LastLoadedAtUtc, DateTime.UtcNow, maxAdAgeMinutes))
                return;

            LogAd(AdLogLevel.Info, $"{diag.Format} ad is {(DateTime.UtcNow - diag.LastLoadedAtUtc.Value).TotalMinutes:F0} min old - replacing it before it expires.");
            diag.StaleAdsReplaced++;
            ReplaceAd(diag);
        }

        /// <summary>
        /// Destroys the ad object, creates a new one and loads it. LoadAd() on the same object is not enough: the SDK
        /// still considers it loaded.
        /// </summary>
        private void ReplaceAd(AdFormatDiagnostics diag)
        {
            if (diag == rewardedDiagnostics)
            {
                CancelInvoke(nameof(LoadRewardedWithRetry));
                DestroyRewardedObject();
                isRewardedLoading = false;
                rewardedRetryAttempt = 0;
                CreateRewardedObject();
                RequestRewardedLoad();
            }
            else
            {
                CancelInvoke(nameof(LoadInterstitialWithRetry));
                DestroyInterstitialObject();
                isInterstitialLoading = false;
                interstitialRetryAttempt = 0;
                CreateInterstitialObject();
                RequestInterstitialLoad();
            }
        }

        /// <summary>One frame later, so the object is not destroyed inside its own callback.</summary>
        private IEnumerator ReplaceAdNextFrame(AdFormatDiagnostics diag)
        {
            yield return null;
            ReplaceAd(diag);
        }

        // ── Expired under the player's tap ───────────────────────────────────────────

        /// <summary>
        /// The rewarded ad the player asked for had expired: keeps the request alive, loads another and shows it.
        /// Returns false when there is nothing to save and the normal failure path must run.
        /// </summary>
        private bool TryRecoverExpiredRewarded()
        {
            if (expiredRetryUsed || onRewardSuccessCallback == null || !CanLoadAds)
                return false;

            expiredRetryUsed = true;
            MarkFullscreenFree();
            BeginAdLoading(); // restarts the safety timer of the "Loading ad..." indicator
            expiredRecovery = StartCoroutine(RecoverExpiredRewardedRoutine());
            return true;
        }

        private IEnumerator RecoverExpiredRewardedRoutine()
        {
            yield return null; // see ReplaceAdNextFrame
            ReplaceAd(rewardedDiagnostics);

            float waited = 0f;
            while (waited < ReliabilityRules.ExpiredReplacementSeconds && !IsRewardedAdReady() && rewardedDiagnostics.State != AdFormatState.Failed)
            {
                yield return null;
                if (!isPaused)
                    waited += ForegroundDelta;
            }

            expiredRecovery = null;

            if (IsRewardedAdReady())
            {
                LogAd(AdLogLevel.Success, $"New rewarded ad ready after {waited:F1}s - showing it in place of the expired one.");
                StartShow(RewardedFormat, rewardedDiagnostics, () => rewardedAd.ShowAd());
                yield break;
            }

            EndAdLoading();
            onRewardSuccessCallback = null;

            // Error, because the ads did not come back after the retry. Offline it is the player's connection.
            bool offline = ConnectivityProbe.Reachability() == NetworkReachability.NotReachable;
            LogAd(offline ? AdLogLevel.Warning : AdLogLevel.Error, "Rewarded ad expired and no replacement loaded in time.");
            Raise(OnAdDisplayFailed, RewardedFormat, "ad expired", nameof(OnAdDisplayFailed));
        }

        // ── Late reward ──────────────────────────────────────────────────────────────

        /// <summary>
        /// The ad closed without a reward so far. Either the player skipped it or the confirmation is on its way, so the
        /// game hears about the close a moment later, or as soon as the reward arrives.
        /// </summary>
        private IEnumerator RewardGraceRoutine()
        {
            float waited = 0f;
            while (waited < ReliabilityRules.RewardGraceSeconds)
            {
                yield return null;
                if (!isPaused)
                    waited += ForegroundDelta;
            }

            SettleRewardedClose();
        }

        /// <summary>Ends the grace period: raises OnAdClosed and keeps an unpaid callback for a late reward.</summary>
        private void SettleRewardedClose()
        {
            if (rewardGrace != null)
                StopCoroutine(rewardGrace);
            rewardGrace = null;

            if (onRewardSuccessCallback != null)
            {
                KeepForLateReward(ReliabilityRules.LateRewardSeconds);
                LogAd(AdLogLevel.Info, "Rewarded ad closed without a reward.");
            }

            Raise(OnAdClosed, RewardedFormat, nameof(OnAdClosed));
        }

        private void KeepForLateReward(float seconds)
        {
            lateRewardCallback = onRewardSuccessCallback;
            lateRewardDeadline = Time.realtimeSinceStartup + seconds;
            onRewardSuccessCallback = null;
        }

        /// <summary>Returns the callback this reward belongs to and forgets it, so it is never paid twice.</summary>
        private Action TakeRewardCallback()
        {
            var callback = onRewardSuccessCallback;
            onRewardSuccessCallback = null;

            if (callback == null && lateRewardCallback != null && Time.realtimeSinceStartup <= lateRewardDeadline)
            {
                callback = lateRewardCallback;
                LogAd(AdLogLevel.Info, "Reward confirmed after the ad was reported as closed or timed out - paying it.");
            }

            lateRewardCallback = null;
            return callback;
        }

        // ── Late "displayed" ─────────────────────────────────────────────────────────

        /// <summary>
        /// Some networks report "displayed" after "closed" (LevelPlay 9.4.3 release notes). The ad is gone: pausing the
        /// audio or telling the game to pause would leave it silent or stuck.
        /// </summary>
        private bool IgnoreDisplayedAfterClose(AdFormatDiagnostics diag, LevelPlayAdInfo adInfo)
        {
            if (!diag.ClosedSinceShow)
                return false;

            networkStats.RecordDisplay(diag.Format, adInfo);
            diag.ShowsDisplayed++;
            LogAd(AdLogLevel.Info, $"{diag.Format} reported as displayed after it closed - ignored.");
            return true;
        }

        // ── Network ──────────────────────────────────────────────────────────────────

        /// <summary>A network came back or changed: forget the failures and load now instead of at the next slow retry.</summary>
        private void ReloadOnNetworkChange()
        {
            var current = ConnectivityProbe.Reachability();
            if (current == loadReachability)
                return;

            loadReachability = current;
            if (current == NetworkReachability.NotReachable || !CanLoadAds)
                return;

            ResetRetryBudget();
            LoadAllAds();
        }
    }
}
