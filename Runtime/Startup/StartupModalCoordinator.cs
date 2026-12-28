using System;
using System.Collections.Generic;
using UnityEngine;

namespace Wagenheimer.LevelPlayHelper
{
    /// <summary>
    /// One startup modal to be considered by the <see cref="StartupModalCoordinator"/>.
    /// </summary>
    public sealed class StartupModalRequest
    {
        /// <summary>Unique id. Enqueuing the same id again replaces the pending request.</summary>
        public string Id;

        /// <summary>Higher shows first. Use the <c>StartupModalCoordinator.Priority*</c> constants.</summary>
        public int Priority;

        /// <summary>When this returns true the modal is skipped (already answered / nothing to ask).</summary>
        public Func<bool> IsResolved;

        /// <summary>
        /// Optional: when it returns false the modal is not eligible yet (it waits, it is not skipped).
        /// Used to keep a strict order, for example ATT only after the consent answer.
        /// </summary>
        public Func<bool> IsReady;

        /// <summary>Opens the modal. Called once, on the main thread.</summary>
        public Action Show;

        /// <summary>True while the modal is visible. The coordinator waits for it to become false.</summary>
        public Func<bool> IsOpen;

        /// <summary>Allow opening while a screen is loading (default false: never on top of loading).</summary>
        public bool CanShowWhileLoading;

        /// <summary>If <see cref="IsOpen"/> stays false this long after <see cref="Show"/>, give up and continue.</summary>
        public float OpenTimeoutSeconds = 5f;
    }

    /// <summary>
    /// Single owner of startup modals (consent, legal terms, create player, rate...).
    ///
    /// Shows one modal at a time, by priority, and only when no screen is loading and no other
    /// modal is open (see <see cref="AppModalState"/> and <see cref="ExternalModalOpen"/>).
    /// Exists from before the first scene loads ({@code RuntimeInitializeOnLoadMethod}) and
    /// survives scene changes.
    ///
    /// Example:
    /// <code>
    /// StartupModalCoordinator.Enqueue(new StartupModalRequest
    /// {
    ///     Id = "create-player",
    ///     Priority = StartupModalCoordinator.PriorityCreatePlayer,
    ///     IsResolved = () => HasPlayer(),
    ///     Show = () => Dialogs.ShowDialog(formCreatePlayer),
    ///     IsOpen = () => Dialogs.HasModals,
    /// });
    /// </code>
    /// </summary>
    [AddComponentMenu("")]
    [DisallowMultipleComponent]
    public sealed class StartupModalCoordinator : MonoBehaviour
    {
        public const int PriorityConsent = 100;
        public const int PriorityTerms = 90;
        public const int PriorityCreatePlayer = 50;
        public const int PriorityRate = 10;

        /// <summary>The running coordinator (created automatically before the first scene).</summary>
        public static StartupModalCoordinator Instance { get; private set; }

        /// <summary>
        /// Optional hook to an external modal system (for example the game's <c>Dialogs.HasModals</c>).
        /// When it returns true the coordinator does not show anything.
        /// </summary>
        public static Func<bool> ExternalModalOpen;

        /// <summary>
        /// Optional game rule on top of the automatic detection (see <see cref="AppModalState"/>), for example
        /// "a player profile exists" so no modal covers a Create Player form. Return false to keep waiting.
        /// </summary>
        public static Func<bool> SafeMomentProvider;

        /// <summary>
        /// How long the app must stay calm (no loading, no modal, safe moment) before the next modal opens.
        /// </summary>
        public static float CalmSeconds = 1f;

        /// <summary>True when the last <c>Update</c> found a safe moment (debug overlay and checker use it).</summary>
        public static bool IsSafeNow { get; private set; }

        /// <summary>Id of the modal on screen now, or null.</summary>
        public static string CurrentId => Instance != null && Instance._current != null ? Instance._current.Id : null;

        /// <summary>Ids waiting in the queue (not yet shown, not resolved).</summary>
        public static int PendingCount
        {
            get
            {
                if (Instance == null)
                    return 0;

                var count = 0;
                foreach (var request in Instance._queue)
                {
                    if (!Instance._handled.Contains(request.Id))
                        count++;
                }

                return count;
            }
        }

        private float _calmFor;

        /// <summary>Logs show/finish/skip lines with the prefix <c>[StartupModal]</c>.</summary>
        public static bool Verbose = true;

        private readonly List<StartupModalRequest> _queue = new List<StartupModalRequest>();
        private readonly HashSet<string> _handled = new HashSet<string>();
        private StartupModalRequest _current;
        private float _shownAt;
        private bool _opened;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Boot()
        {
            if (Instance != null)
                return;

            var host = new GameObject("[StartupModalCoordinator]");
            DontDestroyOnLoad(host);
            Instance = host.AddComponent<StartupModalCoordinator>();
            AppModalState.InstallAutoDetection();
            StartupSequence.Install();
        }

        /// <summary>True when the coordinator is running (always after the first scene load).</summary>
        public static bool IsAvailable => Instance != null;

        /// <summary>Registers a modal. Re-enqueuing the same id replaces the pending request.</summary>
        public static void Enqueue(StartupModalRequest request)
        {
            if (request == null || string.IsNullOrEmpty(request.Id))
                return;

            if (Instance == null)
                Boot();

            if (Instance == null)
                return;

            Instance._queue.RemoveAll(r => r.Id == request.Id);
            Instance._queue.Add(request);
        }

        /// <summary>Forgets a request id (so it can be enqueued and shown again).</summary>
        public static void Forget(string id)
        {
            if (Instance == null || string.IsNullOrEmpty(id))
                return;

            Instance._queue.RemoveAll(r => r.Id == id);
            Instance._handled.Remove(id);
        }

        private void OnDestroy()
        {
            if (Instance == this)
                Instance = null;
        }

        /// <summary>Longest frame counted as play time, so a stall or a return from the background is not.</summary>
        private const float MaxCountedFrameSeconds = 0.5f;

        private bool _validated;
        private float _playableFor;

        private void Update()
        {
            // Only time on a usable screen counts: with the app in the background (for example under the Play Games
            // sign-in) or still loading, the game has had no chance to create the gate yet.
            if (!_validated && !AppModalState.IsScreenBusy)
            {
                _playableFor += Mathf.Min(Time.unscaledDeltaTime, MaxCountedFrameSeconds);
                if (_playableFor > StartupSequence.MissingGateReportSeconds)
                {
                    _validated = true;
                    StartupSequence.ValidateRuntime();
                }
            }

            if (_current != null)
            {
                bool open = false;
                try { open = _current.IsOpen != null && _current.IsOpen(); }
                catch (Exception e) { Log("IsOpen threw for '" + _current.Id + "': " + e.Message); }

                if (open)
                {
                    _opened = true;
                    return;
                }

                if (_opened)
                {
                    Log("finish '" + _current.Id + "'");
                    _current = null;
                    return;
                }

                if (Time.unscaledTime - _shownAt < _current.OpenTimeoutSeconds)
                    return;

                Log("'" + _current.Id + "' did not open within " + _current.OpenTimeoutSeconds + "s; continuing");
                _current = null;
                return;
            }

            var safe = !AppModalState.IsModalOpen && !ExternalOpen() && SafeMoment();
            _calmFor = safe && !AppModalState.IsScreenBusy ? _calmFor + Time.unscaledDeltaTime : 0f;
            IsSafeNow = _calmFor >= CalmSeconds;

            if (!safe)
                return;

            StartupModalRequest next = null;
            for (var i = 0; i < _queue.Count; i++)
            {
                var candidate = _queue[i];
                if (_handled.Contains(candidate.Id))
                    continue;

                if (!candidate.CanShowWhileLoading && !IsSafeNow)
                    continue;

                if (!IsEligible(candidate))
                    continue;

                bool resolved = false;
                try { resolved = candidate.IsResolved != null && candidate.IsResolved(); }
                catch (Exception e) { Log("IsResolved threw for '" + candidate.Id + "': " + e.Message); }

                if (resolved)
                {
                    _handled.Add(candidate.Id);
                    continue;
                }

                if (next == null || candidate.Priority > next.Priority)
                    next = candidate;
            }

            if (next == null)
                return;

            _handled.Add(next.Id);
            _current = next;
            _opened = false;
            _shownAt = Time.unscaledTime;

            Log("show '" + next.Id + "' (priority " + next.Priority + ")");

            try { next.Show?.Invoke(); }
            catch (Exception e)
            {
                Log("Show threw for '" + next.Id + "': " + e.Message);
                _current = null;
            }
        }

        private static bool SafeMoment()
        {
            try { return SafeMomentProvider == null || SafeMomentProvider(); }
            catch (Exception e)
            {
                Log("SafeMomentProvider threw: " + e.Message);
                return true;
            }
        }

        private static bool IsEligible(StartupModalRequest request)
        {
            try { return request.IsReady == null || request.IsReady(); }
            catch (Exception e)
            {
                Log("IsReady threw for '" + request.Id + "': " + e.Message);
                return true;
            }
        }

        private static bool ExternalOpen()
        {
            try { return ExternalModalOpen != null && ExternalModalOpen(); }
            catch (Exception e)
            {
                Log("ExternalModalOpen threw: " + e.Message);
                return false;
            }
        }

        private static void Log(string message)
        {
            if (Verbose)
                Debug.Log("[StartupModal] " + message);
        }
    }
}
