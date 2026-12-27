using UnityEngine;

namespace Wagenheimer.LevelPlayHelper
{
    /// <summary>Why the LevelPlay SDK has not initialized yet, as far as the helper can tell from the device.</summary>
    public enum LevelPlayInitProblem
    {
        /// <summary>No problem found (or the SDK initialized).</summary>
        None,

        /// <summary>The device reports no network at all (airplane mode, no signal).</summary>
        Offline,

        /// <summary>There is a network, but nothing answers through it (no data left, sign-in page, broken Wi-Fi).</summary>
        NoInternet,

        /// <summary>The internet works and the LevelPlay server does not: ad-blocking DNS, VPN, firewall or proxy.</summary>
        AdServerBlocked,

        /// <summary>The LevelPlay server answered with a 5xx error: an outage on their side.</summary>
        AdServerError,

        /// <summary>The internet and the LevelPlay server both answer, but the SDK never called back.</summary>
        SdkNotAnswering,

        /// <summary>The internet and the LevelPlay server both answer, and the SDK reported an init error.</summary>
        SdkError,

        /// <summary>LevelPlay refused the App Key or the request. No retry can fix it: check the dashboard.</summary>
        InvalidConfiguration,

        /// <summary>The connection was not checked (disabled in the Inspector).</summary>
        NotChecked
    }

    /// <summary>
    /// What <see cref="LevelPlayHelper.OnInitProblem"/> hands to a crash reporter. Every field describes the
    /// connection or the SDK; none identifies the player (no advertising id, IP, user id, consent answer or App Key).
    /// </summary>
    public sealed class LevelPlayInitReport
    {
        public LevelPlayInitProblem Problem { get; internal set; }

        /// <summary>
        /// False for a warning (usually the player's connection). True when it needs the developer: a rejected
        /// configuration, or an SDK that stays silent for minutes on a connection that works.
        /// </summary>
        public bool IsError { get; internal set; }

        /// <summary>How many times <c>LevelPlay.Init()</c> has been called this session.</summary>
        public int InitCalls { get; internal set; }

        /// <summary>Seconds spent waiting with the app in the foreground.</summary>
        public float WaitedSeconds { get; internal set; }

        /// <summary>Connection type reported by the device.</summary>
        public NetworkReachability Reachability { get; internal set; }

        /// <summary>Outcome of the connection check, e.g. "general=ok, adServer=Cannot resolve destination host".</summary>
        public string ConnectionDetail { get; internal set; }

        /// <summary>Last LevelPlay init error code (0 when the SDK reported none).</summary>
        public int ErrorCode { get; internal set; }

        /// <summary>LevelPlay plugin version.</summary>
        public string PluginVersion { get; internal set; }

        /// <summary>
        /// One constant sentence per <see cref="Problem"/>, so a crash reporter groups by cause and not by numbers.
        /// </summary>
        public string Summary => Describe(Problem);

        internal static string Describe(LevelPlayInitProblem problem)
        {
            switch (problem)
            {
                case LevelPlayInitProblem.Offline: return "the device is offline";
                case LevelPlayInitProblem.NoInternet: return "connected to a network without working internet";
                case LevelPlayInitProblem.AdServerBlocked: return "internet works but the LevelPlay server is unreachable (ad blocker, DNS, VPN or firewall)";
                case LevelPlayInitProblem.AdServerError: return "the LevelPlay server is answering with an error";
                case LevelPlayInitProblem.SdkNotAnswering: return "internet and the LevelPlay server work but the SDK never answered";
                case LevelPlayInitProblem.SdkError: return "internet and the LevelPlay server work but the SDK reported an error";
                case LevelPlayInitProblem.InvalidConfiguration: return "LevelPlay rejected the App Key or the init request";
                case LevelPlayInitProblem.NotChecked: return "the connection was not checked";
                default: return "no problem found";
            }
        }
    }
}
