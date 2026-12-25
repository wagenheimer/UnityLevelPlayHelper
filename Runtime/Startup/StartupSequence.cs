using UnityEngine;

#if LEVELPLAYHELPER_HAS_TRACKING
using Wagenheimer.Tracking;
#endif

namespace Wagenheimer.LevelPlayHelper
{
    /// <summary>
    /// The one startup sequence every game that uses this package gets, with no game code:
    /// <list type="number">
    /// <item><b>Privacy and ads consent</b> (<see cref="ConsentGate"/> dialog, priority <see cref="StartupModalCoordinator.PriorityConsent"/>).</item>
    /// <item><b>App Tracking Transparency</b> alert (iOS, priority <see cref="PriorityAtt"/>), only after the consent answer.</item>
    /// <item>Then ads, analytics and the other modals of the game (create player, rate...).</item>
    /// </list>
    /// All of them go through <see cref="StartupModalCoordinator"/>: one at a time, never on a loading screen,
    /// never on top of another modal. Ad SDKs stay closed until the sequence is answered.
    /// </summary>
    public static class StartupSequence
    {
        /// <summary>ATT is shown after consent (100) and before the game's own modals (terms 90 is retired).</summary>
        public const int PriorityAtt = 80;

        private const string AttId = "att";

        /// <summary>Seconds outside loading screens to wait before reporting a missing <see cref="ConsentGate"/>.</summary>
        public const float MissingGateReportSeconds = 20f;

        private static bool reported;

        internal static void Install()
        {
            // LEVELPLAYHELPER_NO_ADS: a build without ads has no consent step and no ATT to hold back. The tracking
            // package then decides alone (a build that does not declare tracking never asks).
#if LEVELPLAYHELPER_HAS_TRACKING && !LEVELPLAYHELPER_NO_ADS
            // The tracking package must not send the alert on the first frame: this queue releases it.
            TrackingConsent.DeferPromptToHost = true;

            StartupModalCoordinator.Enqueue(new StartupModalRequest
            {
                Id = AttId,
                Priority = PriorityAtt,
                IsResolved = () => !TrackingConsent.IsRequired || TrackingConsent.IsResolved || TrackingConsent.IsPromptReleased,
                IsReady = () => ConsentAnswered() && TrackingConsent.IsPromptPending,
                Show = TrackingConsent.ReleasePrompt,
                IsOpen = () => TrackingConsent.IsRequesting,
            });
#endif
        }

        /// <summary>
        /// True while consent, ATT or any queued startup modal is still pending or on screen. Games use it to hold their own
        /// optional popups (for example "rate this game") until the sequence is over.
        /// </summary>
        public static bool IsBusy
        {
            get
            {
                if (!ConsentAnswered())
                    return true;

#if LEVELPLAYHELPER_HAS_TRACKING && !LEVELPLAYHELPER_NO_ADS
                if (TrackingConsent.IsPromptPending || TrackingConsent.IsRequesting)
                    return true;
#endif
                return StartupModalCoordinator.CurrentId != null || StartupModalCoordinator.PendingCount > 0;
            }
        }

        /// <summary>True when the consent step is done, or does not exist on this platform.</summary>
        public static bool ConsentAnswered() => !ConsentGate.AppliesOnThisPlatform || ConsentGate.IsResolved;

        /// <summary>
        /// Called once, shortly after boot. A game that uses the helper must have a <see cref="ConsentGate"/> with
        /// <c>deferToCoordinator</c> on; otherwise the sequence cannot work. The Setup Checker and the build guard
        /// report the same problem before the build exists.
        /// </summary>
        internal static void ValidateRuntime()
        {
            if (reported || !ConsentGate.AppliesOnThisPlatform || Application.isEditor)
                return;

            reported = true;

            var gate = ConsentGate.Instance;
            if (gate == null)
            {
                Debug.LogError("[StartupSequence] No ConsentGate found after " + MissingGateReportSeconds + " s outside loading screens. The privacy/ads consent " +
                               "dialog will never appear, ads stay closed and the ATT alert waits for its failsafe. Add the LevelPlayHelper " +
                               "prefab with a ConsentGate (Tools > Wagenheimer > LevelPlay > Setup Checker fixes it).");
                return;
            }

            if (!gate.DefersToCoordinator)
                Debug.LogError("[StartupSequence] ConsentGate.deferToCoordinator is off: the consent dialog can appear on top of loading " +
                               "or another modal. Turn it on in the LevelPlayHelper prefab (the Setup Checker fixes it).");
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => reported = false;
    }
}
