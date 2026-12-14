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

        private void Update()
        {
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

            if (AppModalState.IsModalOpen || ExternalOpen())
                return;

            StartupModalRequest next = null;
            for (var i = 0; i < _queue.Count; i++)
            {
                var candidate = _queue[i];
                if (_handled.Contains(candidate.Id))
                    continue;

                if (AppModalState.IsScreenBusy && !candidate.CanShowWhileLoading)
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
