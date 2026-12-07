using System;

using UnityEditor;
using UnityEditor.PackageManager;
using UnityEditor.PackageManager.Requests;

using UnityEngine;

namespace Wagenheimer.LevelPlayHelper.TrackingBootstrap
{
    /// <summary>
    /// Installs <c>com.wagenheimer.tracking</c>, which the helper requires: it owns App Tracking
    /// Transparency and <c>LevelPlay.Init()</c> waits for its answer.
    /// <para>
    /// UPM does not accept a git URL in package.json <c>dependencies</c>, so this assembly adds the package
    /// with <see cref="Client.Add"/> when it is missing or older than <see cref="MinimumVersion"/>. It has
    /// zero references, so it compiles and runs even while the helper's Runtime and Editor assemblies cannot
    /// (they reference <c>Wagenheimer.Tracking</c>). Same pattern as the Package Hub bootstrap.
    /// </para>
    /// </summary>
    [InitializeOnLoad]
    public static class TrackingPackageInstaller
    {
        /// <summary>UPM name of the tracking package.</summary>
        public const string PackageName = "com.wagenheimer.tracking";

        /// <summary>Oldest version with <c>TrackingConsent.IsRequired</c> and <c>TrackingConsent.IsResolved</c>.</summary>
        public const string MinimumVersion = "0.5.0";

        /// <summary>Version installed when the package is missing or too old.</summary>
        public const string InstallVersion = "0.10.0";

        /// <summary>Git URL (with tag) added to Packages/manifest.json.</summary>
        public const string GitUrl = "https://github.com/wagenheimer/UnityTracking.git#v" + InstallVersion;

        private const string AttemptedSessionKey = "Wagenheimer.LevelPlayHelper.TrackingBootstrap.Attempted";

        private static AddRequest addRequest;

        static TrackingPackageInstaller()
        {
            // Also react while the editor stays open: removing the package fails the helper's compile, so no
            // domain reload follows and the static constructor would not run again.
            Events.registeredPackages -= OnRegisteredPackages;
            Events.registeredPackages += OnRegisteredPackages;

            if (SessionState.GetBool(AttemptedSessionKey, false))
                return;

            EditorApplication.delayCall += () => EnsureInstalled(false);
        }

        /// <summary>True while an install started by this class is running.</summary>
        public static bool IsInstalling => addRequest != null && !addRequest.IsCompleted;

        /// <summary>The registered tracking package, or null when it is not installed.</summary>
        public static UnityEditor.PackageManager.PackageInfo FindInstalled()
        {
            foreach (var pkg in UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages())
            {
                if (pkg.name == PackageName)
                    return pkg;
            }

            return null;
        }

        /// <summary>True when <paramref name="version"/> is at least <see cref="MinimumVersion"/>.</summary>
        public static bool MeetsMinimum(string version)
        {
            return TryParse(version, out var installed)
                && TryParse(MinimumVersion, out var minimum)
                && installed >= minimum;
        }

        /// <summary>
        /// Adds <see cref="GitUrl"/> to the project when the tracking package is missing or too old.
        /// <paramref name="force"/> installs even if it was already attempted this session (the setup checker's fix).
        /// </summary>
        public static void EnsureInstalled(bool force)
        {
            if (IsInstalling)
                return;

            var installed = FindInstalled();
            if (installed != null && MeetsMinimum(installed.version))
                return;

            if (!force && SessionState.GetBool(AttemptedSessionKey, false))
                return;

            SessionState.SetBool(AttemptedSessionKey, true);

            Debug.Log(installed == null
                ? $"[LevelPlayHelper] {PackageName} is required and not installed - adding {GitUrl}..."
                : $"[LevelPlayHelper] {PackageName} {installed.version} is older than {MinimumVersion} - updating to {GitUrl}...");

            addRequest = Client.Add(GitUrl);
            EditorApplication.update -= MonitorRequest;
            EditorApplication.update += MonitorRequest;
        }

        private static void OnRegisteredPackages(PackageRegistrationEventArgs args)
        {
            foreach (var pkg in args.removed)
            {
                if (pkg.name != PackageName)
                    continue;

                // Someone removed it in this session: put it back once more, it is required.
                SessionState.SetBool(AttemptedSessionKey, false);
                EditorApplication.delayCall += () => EnsureInstalled(false);
                return;
            }
        }

        private static void MonitorRequest()
        {
            if (addRequest == null || !addRequest.IsCompleted)
                return;

            EditorApplication.update -= MonitorRequest;

            if (addRequest.Status == StatusCode.Success)
                Debug.Log($"[LevelPlayHelper] {PackageName} {addRequest.Result?.version} installed.");
            else
                Debug.LogError($"[LevelPlayHelper] Could not install {PackageName}: {addRequest.Error?.message}. " +
                               $"Add it in Package Manager > + > Add package from git URL: {GitUrl}");

            addRequest = null;
        }

        private static bool TryParse(string version, out Version parsed)
        {
            parsed = null;
            if (string.IsNullOrEmpty(version))
                return false;

            // Drop pre-release / build suffixes ("0.8.0-preview.1").
            var cut = version.IndexOfAny(new[] { '-', '+' });
            return Version.TryParse(cut >= 0 ? version.Substring(0, cut) : version, out parsed);
        }
    }
}
