using System;
using System.Collections;

using Unity.Services.LevelPlay;

using UnityEngine;

namespace Wagenheimer.LevelPlayHelper
{
    /// <summary>
    /// Keeps trying to initialize LevelPlay for the whole session and finds out why it does not start.
    ///
    /// One coroutine (<see cref="InitSupervisorRoutine"/>) owns every LevelPlay.Init() call. It counts foreground time
    /// only, calls Init() again after growing waits (<see cref="ReliabilityRules.UnansweredInitDelay"/>) and at once when
    /// the network changes or the app resumes. LevelPlay retries some errors by itself, but it says nothing while
    /// its server is unreachable, so a missing callback is treated like a failure.
    /// </summary>
    public partial class LevelPlayHelper
    {
        /// <summary>
        /// Raised when the SDK does not start, with the likely cause: once as a warning and, only if the developer has
        /// to act, once more with <see cref="LevelPlayInitReport.IsError"/>. Not raised while the device is offline.
        /// With io.sentry.unity installed the helper sends it to Sentry by itself.
        /// </summary>
        public static event Action<LevelPlayInitReport> OnInitProblem;

        /// <summary>
        /// Set by the Sentry assembly; true while Sentry is running. It sends its own event for an init error, so the
        /// console line stays a warning: Sentry also captures Debug.LogError and would count the same problem twice.
        /// </summary>
        internal static Func<bool> CrashReporterReady;

        [Header("Reliability")]
        [Tooltip("When LevelPlay does not start, check if the internet and the LevelPlay server answer, to report the real cause. Plain requests without player data, sent only after the consent gate.")]
        [SerializeField] private bool checkConnectionWhenInitFails = true;

        private Coroutine initSupervisor;

        // Init() calls in the session (reports) and in the current round (chooses the next wait). A resume or a
        // network change starts a new round.
        private int initCalls;
        private int initCallsInRound;

        private float initAttemptSeconds; // foreground seconds since the last Init() call or init error
        private float initWaitedSeconds;  // foreground seconds since the first Init() call
        private float initNextCallSeconds; // value of initAttemptSeconds that triggers the next Init()
        private int lastInitErrorCode;
        private NetworkReachability initReachability;

        private bool initDiagnosisRunning;
        private bool initWarningReported;
        private bool initErrorReported;
        private LevelPlayInitProblem initProblem = LevelPlayInitProblem.None;
        private string initConnectionDetail;

        // Counts pauses, so a connection check interrupted by the background is thrown away: Android and iOS cut
        // the network of a suspended app, and the result would blame the player's internet.
        private int pauseCount;

        /// <summary>Likely cause of the current init stall (<see cref="LevelPlayInitProblem.None"/> when there is none).</summary>
        public LevelPlayInitProblem InitProblem => isSdkInitialized ? LevelPlayInitProblem.None : initProblem;

        /// <summary>How many times <c>LevelPlay.Init()</c> has been called this session.</summary>
        public int InitCallCount => initCalls;

        /// <summary>Calls the SDK. Replaced by the tests, which play the part of a server that never answers.</summary>
        internal static Action<string> SdkInit = appKey => LevelPlay.Init(appKey);

        /// <summary>
        /// Editor only: the mock ads need no init callback, so the helper stops waiting and creates them, and treats a
        /// rewarded ad closed without reward as watched. The tests turn this off to exercise the device behaviour.
        /// </summary>
        internal static bool UseEditorMockRules =
#if UNITY_EDITOR
            true;
#else
            false;
#endif

        /// <summary>Foreground time of this frame, without the jump of the first frame after a pause.</summary>
        private static float ForegroundDelta => Mathf.Min(ReliabilityRules.MaxCountedFrameSeconds, Time.unscaledDeltaTime);

        private void StartInitSupervisor(string appKey)
        {
            if (initSupervisor != null)
                StopCoroutine(initSupervisor);

            initCallsInRound = 0;
            initReachability = ConnectivityProbe.Reachability();

            // Started before the call: a subscriber of an immediate failure may call Initialize() again, which must
            // find the supervisor in place.
            initSupervisor = StartCoroutine(InitSupervisorRoutine());
            CallSdkInit(appKey);
        }

        /// <summary>Calls LevelPlay.Init() and restarts the wait. A throwing SDK counts as a failed attempt.</summary>
        private void CallSdkInit(string appKey)
        {
            initCalls++;
            initCallsInRound++;
            initAttemptSeconds = 0f;
            initNextCallSeconds = ReliabilityRules.UnansweredInitDelay(initCallsInRound);
            initState = SdkInitState.Initializing;
            initStartedUtc = DateTime.UtcNow;
            lastInitErrorCode = 0;

            try
            {
                // Again on every call: the player may have changed the answer since the last one.
                ApplyPrivacySettings();
                SdkInit(appKey);
            }
            catch (Exception e)
            {
                HandleInitFailure(0, $"Init() threw {e.GetType().Name}: {e.Message}");
            }
        }

        private IEnumerator InitSupervisorRoutine()
        {
            while (!isSdkInitialized)
            {
                yield return null;

                if (isSdkInitialized)
                    break;

                if (isPaused)
                    continue;

                initAttemptSeconds += ForegroundDelta;
                initWaitedSeconds += ForegroundDelta;

                RetryInitOnNetworkChange();

                if (initState == SdkInitState.Initializing && initAttemptSeconds >= ReliabilityRules.FirstNoticeSeconds)
                {
                    initState = SdkInitState.CallbackMissing;

                    if (UseEditorMockRules)
                    {
                        StartEditorMockFallback();
                        break;
                    }

                    // Only the first call: the later ones say so when they retry.
                    if (initCalls == 1)
                        LogAd(AdLogLevel.Warning, $"SDK init callback did not arrive after {ReliabilityRules.FirstNoticeSeconds:F0}s (network={ConnectivityProbe.Reachability()}). Still waiting.");
                }

                if (initAttemptSeconds < initNextCallSeconds)
                    continue;

                if (!initDiagnosisRunning && NeedsInitDiagnosis)
                    StartCoroutine(DiagnoseInitRoutine());

                LogAd(AdLogLevel.Warning, $"LevelPlay has not started after {initWaitedSeconds:F0}s ({lastInitError ?? "no answer from the SDK"}). Calling Init() again (call {initCalls + 1}).");
                CallSdkInit(EffectiveAppKey);
            }

            initSupervisor = null;
        }

        private void StartEditorMockFallback()
        {
            usingEditorMockFallback = true;
            LogAd(AdLogLevel.Warning, $"SDK init callback did not arrive after {ReliabilityRules.FirstNoticeSeconds:F0}s. Editor mock ads do not need it - creating ad objects anyway.");
            CreateAdObjects();
        }

        /// <summary>
        /// Moving to another network (or getting one back) is the best moment to try: a Wi-Fi whose DNS blocks ads
        /// stops mattering as soon as the phone goes to mobile data.
        /// </summary>
        private void RetryInitOnNetworkChange()
        {
            var current = ConnectivityProbe.Reachability();
            if (current == initReachability)
                return;

            var previous = initReachability;
            initReachability = current;

            if (current != NetworkReachability.NotReachable)
                RequestInitNow($"network changed ({previous} -> {current})");
        }

        /// <summary>Starts a new round of attempts right away, unless Init() was called a moment ago.</summary>
        private void RequestInitNow(string reason)
        {
            if (isSdkInitialized || initSupervisor == null)
                return;

            if (initAttemptSeconds < ReliabilityRules.MinSecondsBetweenInitCalls)
            {
                // Too soon after the last call: shorten the current wait instead of losing the event.
                initNextCallSeconds = Mathf.Min(initNextCallSeconds, ReliabilityRules.UnansweredInitDelay(1));
                return;
            }

            initCallsInRound = 0;
            initFailureCount = 0;
            LogAd(AdLogLevel.Info, $"Calling LevelPlay.Init() again: {reason}.");
            CallSdkInit(EffectiveAppKey);
        }

        private void OnInitFailed(LevelPlayInitError error)
        {
            // A late error of an earlier call must not take down an SDK that is already running.
            if (isSdkInitialized)
                return;

            HandleInitFailure(error?.ErrorCode ?? 0, error?.ErrorMessage);
        }

        private void HandleInitFailure(int code, string message)
        {
            initState = SdkInitState.Failed;
            initFailureCount++;
            lastInitErrorCode = code;
            lastInitError = $"{code}: {message ?? "no details"}";
            initAttemptSeconds = 0f;

            bool rejected = ReliabilityRules.IsConfigurationError(code);

            // +-20 % so the devices hit by one outage do not all come back in the same second.
            initNextCallSeconds = rejected
                ? ReliabilityRules.MaxInitDelaySeconds
                : ReliabilityRules.FailedInitDelay(initFailureCount) * UnityEngine.Random.Range(0.8f, 1.2f);

            LogAd(AdLogLevel.Warning, $"SDK initialization failed ({lastInitError}), {initFailureCount} in a row. Next try in {initNextCallSeconds:F0}s.");
            Raise(OnSdkInitializeFailed, message ?? "unknown", nameof(OnSdkInitializeFailed));

            if (rejected)
                ReportInitProblem(LevelPlayInitProblem.InvalidConfiguration, "not checked", code);
        }

        // ── Cause ────────────────────────────────────────────────────────────────────

        /// <summary>
        /// A check is useful until the cause was reported and, for a cause that may still become an error, until that
        /// error was sent. After that more requests would tell nothing new.
        /// </summary>
        private bool NeedsInitDiagnosis =>
            !initErrorReported &&
            (!initWarningReported ||
             initProblem == LevelPlayInitProblem.SdkNotAnswering ||
             initProblem == LevelPlayInitProblem.SdkError);

        private IEnumerator DiagnoseInitRoutine()
        {
            initDiagnosisRunning = true;
            int pausesBefore = pauseCount;

            // Taken now: the Init() call made in parallel clears it.
            int errorCode = lastInitErrorCode;

            var probe = new ConnectivityProbe();
            if (checkConnectionWhenInitFails)
                yield return probe.Run();

            initDiagnosisRunning = false;

            if (isSdkInitialized || pausesBefore != pauseCount)
                yield break;

            ReportInitProblem(ReliabilityRules.Classify(probe.Status, errorCode), probe.Detail, errorCode);
        }

        /// <summary>Stores and logs the cause, and raises <see cref="OnInitProblem"/> when it is time to report it.</summary>
        private void ReportInitProblem(LevelPlayInitProblem problem, string connectionDetail, int errorCode)
        {
            initProblem = problem;
            initConnectionDetail = connectionDetail;

            bool isError = ReliabilityRules.IsInitError(problem, initWaitedSeconds);
            string line = $"LevelPlay has not started: {LevelPlayInitReport.Describe(problem)}.";
            string numbers = $"[init calls={initCalls}, waited={initWaitedSeconds:F0}s, {connectionDetail}, last error={lastInitError ?? "none"}]";

            // Offline is the player's choice (airplane mode) and the event could not be sent anyway.
            bool due = isError
                ? !initErrorReported
                : !initWarningReported && initWaitedSeconds >= ReliabilityRules.WarnAfterSeconds && problem != LevelPlayInitProblem.Offline;

            if (!due)
            {
                LogAd(AdLogLevel.Warning, $"{line} {numbers}");
                return;
            }

            initWarningReported = true;
            initErrorReported |= isError;

            // The numbers go first in a line of their own: a crash reporter keeps it as a breadcrumb, and the
            // error line stays constant so the same cause groups into one issue.
            LogAd(AdLogLevel.Info, $"Init problem details {numbers}");
            LogAd(isError && CrashReporterReady?.Invoke() != true ? AdLogLevel.Error : AdLogLevel.Warning, line);

            Raise(OnInitProblem, new LevelPlayInitReport
            {
                Problem = problem,
                IsError = isError,
                InitCalls = initCalls,
                WaitedSeconds = initWaitedSeconds,
                Reachability = ConnectivityProbe.Reachability(),
                ConnectionDetail = connectionDetail,
                ErrorCode = errorCode,
                PluginVersion = LevelPlay.PluginVersion
            }, nameof(OnInitProblem));
        }

        /// <summary>Text for <see cref="Diagnose"/> while the SDK has not started.</summary>
        private string DescribeInitStall()
        {
            string cause = initProblem == LevelPlayInitProblem.None
                ? lastInitError ?? "the SDK has not answered yet"
                : LevelPlayInitReport.Describe(initProblem);
            float next = Mathf.Max(0f, initNextCallSeconds - initAttemptSeconds);
            return $"LevelPlay has not started: {cause}. Init() called {initCalls}x, next try in {next:F0}s.";
        }
    }
}
