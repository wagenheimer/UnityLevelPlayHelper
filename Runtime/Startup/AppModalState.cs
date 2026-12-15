using System;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Wagenheimer.LevelPlayHelper
{
    /// <summary>
    /// Global "can a startup modal be shown now?" state.
    ///
    /// It works on its own, without any game code: <see cref="IsScreenBusy"/> is true while the game is in a
    /// startup scene (<see cref="StartupSceneNames"/>), for <see cref="AutoSettleSeconds"/> after any scene
    /// load/switch, and while the app is not focused. That already keeps consent/ATT off the loading screen.
    ///
    /// A game only adds calls when it has state the package cannot see:
    /// <list type="bullet">
    /// <item><see cref="SetScreenBusy"/> from its own loading/fade screen (optional, makes it exact).</item>
    /// <item><see cref="SetModalOpen"/> or <see cref="StartupModalCoordinator.ExternalModalOpen"/> from its dialog system.</item>
    /// <item><see cref="StartupModalCoordinator.SafeMomentProvider"/> for game rules (for example "a player profile exists").</item>
    /// </list>
    /// The Setup Checker searches the project for these hooks and reports what is missing.
    /// </summary>
    public static class AppModalState
    {
        private static bool manualBusy;
        private static bool installed;
        private static float lastSceneChangeAt = float.NegativeInfinity;

        /// <summary>Seconds after a scene load/switch during which the screen still counts as busy.</summary>
        public static float AutoSettleSeconds { get; set; } = 1.5f;

        /// <summary>Scene names (case-insensitive) that are loading/boot scenes, never safe for a modal.</summary>
        public static string[] StartupSceneNames { get; set; } =
            { "bootstrap", "preloading", "preload", "loading", "loadingscreen", "splash", "logo", "boot" };

        /// <summary>Turns the automatic detection off (only tests should).</summary>
        public static bool AutoDetect { get; set; } = true;

        /// <summary>True while a scene is loading, in transition (fade/loading) or the app is not in the foreground.</summary>
        public static bool IsScreenBusy => manualBusy || (AutoDetect && AutoBusy);

        /// <summary>True while some modal of the game is open.</summary>
        public static bool IsModalOpen { get; private set; }

        /// <summary>Why <see cref="IsScreenBusy"/> is true (for the debug overlay and logs). Empty when free.</summary>
        public static string BusyReason
        {
            get
            {
                if (manualBusy) return "the game reported a loading/transition (SetScreenBusy)";
                if (!AutoDetect) return string.Empty;
                if (!Application.isFocused) return "the app is not focused";
                if (IsStartupScene()) return "startup scene '" + SceneManager.GetActiveScene().name + "'";
                if (Time.unscaledTime - lastSceneChangeAt < AutoSettleSeconds) return "a scene just changed";
                return string.Empty;
            }
        }

        /// <summary>Raised when a flag set by the game changes.</summary>
        public static event Action Changed;

        private static bool AutoBusy =>
            !Application.isFocused ||
            IsStartupScene() ||
            Time.unscaledTime - lastSceneChangeAt < AutoSettleSeconds;

        public static void SetScreenBusy(bool busy)
        {
            if (manualBusy == busy)
                return;

            manualBusy = busy;
            Changed?.Invoke();
        }

        public static void SetModalOpen(bool open)
        {
            if (IsModalOpen == open)
                return;

            IsModalOpen = open;
            Changed?.Invoke();
        }

        /// <summary>Clears the game flags (domain reload, tests, returning to a clean state).</summary>
        public static void Reset()
        {
            manualBusy = false;
            IsModalOpen = false;
            lastSceneChangeAt = float.NegativeInfinity;
        }

        /// <summary>Hooks the scene events. Called once by the coordinator; safe to call again.</summary>
        internal static void InstallAutoDetection()
        {
            if (installed)
                return;

            installed = true;
            lastSceneChangeAt = Time.unscaledTime;
            SceneManager.sceneLoaded += (_, __) => lastSceneChangeAt = Time.unscaledTime;
            SceneManager.activeSceneChanged += (_, __) => lastSceneChangeAt = Time.unscaledTime;
            SceneManager.sceneUnloaded += _ => lastSceneChangeAt = Time.unscaledTime;
        }

        private static bool IsStartupScene()
        {
            var name = SceneManager.GetActiveScene().name;
            if (string.IsNullOrEmpty(name))
                return true;

            var names = StartupSceneNames;
            if (names == null)
                return false;

            for (var i = 0; i < names.Length; i++)
            {
                if (string.Equals(names[i], name, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            installed = false;
            manualBusy = false;
            IsModalOpen = false;
            lastSceneChangeAt = float.NegativeInfinity;
            Changed = null;
        }
    }
}
