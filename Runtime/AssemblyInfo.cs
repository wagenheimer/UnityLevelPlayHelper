using System.Runtime.CompilerServices;

// The tests drive the SDK callbacks and replace the network and Init() calls; the Sentry assembly announces itself
// through LevelPlayHelper.CrashReporterReady. None of that is public API.
[assembly: InternalsVisibleTo("Wagenheimer.LevelPlayHelper.Tests")]
[assembly: InternalsVisibleTo("Wagenheimer.LevelPlayHelper.Sentry")]
