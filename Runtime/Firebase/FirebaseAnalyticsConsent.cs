using System.Collections;

using Firebase;
using Firebase.Analytics;
using Firebase.Extensions;

using UnityEngine;

namespace Wagenheimer.LevelPlayHelper
{
    /// <summary>
    /// Starts Firebase Analytics (the GA4 property Unity Ads uses to optimize ad delivery) and keeps its data
    /// collection in step with <see cref="ConsentGate"/>: nothing is collected until the player answers, and a later
    /// opt-out switches collection off again.
    ///
    /// Created automatically when <c>com.google.firebase.analytics</c> is installed. To turn it off, add the scripting
    /// define <c>LEVELPLAYHELPER_DISABLE_FIREBASE_CONSENT</c>.
    ///
    /// Runs only on iOS and Android players (and in the Editor). Its assembly is not built for desktop players: on a
    /// sandboxed macOS app any Firebase call (even <c>SetAnalyticsCollectionEnabled</c>) creates the native
    /// <c>FirebaseApp</c>, which aborts the process when no App Group is configured ("Firebase failed to create
    /// semaphore"). That is a native abort, so try/catch cannot stop it.
    /// </summary>
    [AddComponentMenu("")]
    public sealed class FirebaseAnalyticsConsent : MonoBehaviour
    {
        private const float ConsentPollSeconds = 2f;

        private bool firebaseReady;
        private bool? appliedCollection;

        /// <summary>True on the platforms where the Firebase Analytics native SDK is safe to call.</summary>
        public static bool IsSupportedPlatform =>
            Application.platform is RuntimePlatform.Android or RuntimePlatform.IPhonePlayer
            || Application.isEditor;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Create()
        {
            if (!IsSupportedPlatform)
                return;

            var host = new GameObject("FirebaseAnalyticsConsent");
            DontDestroyOnLoad(host);
            host.AddComponent<FirebaseAnalyticsConsent>();
        }

        private void Start()
        {
            // Collection is switched off as soon as Firebase is up and only enabled once the player has consented.
            // (The native SDK auto-starts before Unity code runs; to make it strictly opt-in from the first frame,
            // also set firebase_analytics_collection_enabled=false in the Android manifest / Info.plist.)
            FirebaseApp.CheckAndFixDependenciesAsync().ContinueWithOnMainThread(task =>
            {
                if (this == null)
                    return;

                if (task.IsFaulted || task.Result != DependencyStatus.Available)
                {
                    string reason = task.IsFaulted ? task.Exception?.GetBaseException().Message : task.Result.ToString();
                    Debug.LogWarning($"[LevelPlayHelper] Firebase is unavailable ({reason}); analytics stay off this session.");
                    return;
                }

                firebaseReady = true;
                StartCoroutine(WatchConsent());
            });
        }

        private IEnumerator WatchConsent()
        {
            var wait = new WaitForSecondsRealtime(ConsentPollSeconds);
            while (true)
            {
                ApplyConsent();
                yield return wait;
            }
        }

        private void ApplyConsent()
        {
            if (!firebaseReady)
                return;

            bool allowed = ConsentGate.IsResolved && ConsentGate.HasConsent;
            if (appliedCollection == allowed)
                return;

            appliedCollection = allowed;
            FirebaseAnalytics.SetAnalyticsCollectionEnabled(allowed);
            Debug.Log($"[LevelPlayHelper] Firebase Analytics collection {(allowed ? "enabled" : "disabled")} (consent resolved={ConsentGate.IsResolved}).");
        }
    }
}
