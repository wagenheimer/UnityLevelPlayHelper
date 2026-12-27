using System;
using System.Collections;

using UnityEngine;
using UnityEngine.Networking;

namespace Wagenheimer.LevelPlayHelper
{
    /// <summary>Outcome of <see cref="ConnectivityProbe"/>.</summary>
    public enum ConnectivityStatus
    {
        NotChecked,

        /// <summary>The device reports no network.</summary>
        Offline,

        /// <summary>None of the general addresses answered as expected.</summary>
        NoInternet,

        /// <summary>The internet works, the ad server did not answer twice in a row.</summary>
        AdServerUnreachable,

        /// <summary>The ad server answered with a 5xx.</summary>
        AdServerError,

        /// <summary>The internet and the ad server both answer.</summary>
        Ok
    }

    /// <summary>
    /// Finds out why LevelPlay cannot start: is there internet, and does the LevelPlay init server answer?
    /// <see cref="LevelPlayHelper"/> runs it only while an init is stalled, which is always after the consent gate.
    ///
    /// Privacy: plain GET requests with no body, query string, cookie or id. The servers see what any web request
    /// shows (IP address and the Unity user agent). Turn it off with "Check Connection When Init Fails".
    /// </summary>
    public sealed class ConnectivityProbe
    {
        /// <summary>Google's connectivity address: answers 204 with an empty body. A sign-in page answers something else.</summary>
        public static string GeneralUrl { get; set; } = "https://www.gstatic.com/generate_204";

        /// <summary>Apple's connectivity page, tried when the first address fails (Google is blocked in some countries).</summary>
        public static string FallbackUrl { get; set; } = "https://www.apple.com/library/test/success.html";

        /// <summary>
        /// Server the LevelPlay SDK asks for its configuration (address found in mediation-sdk 9.8.0 for Android). Its root
        /// answers 404: any HTTP answer proves it is reachable. If a later SDK moves it, change it here.
        /// </summary>
        public static string AdServerUrl { get; set; } = "https://i-sdk.mediation.unity3d.com/";

        // Seconds per request. A healthy mobile connection answers in under 2 s; ad blockers usually fail at once.
        private const int TimeoutSeconds = 8;

        /// <summary>HTTP status (0 when nothing answered) and the transport error of one request.</summary>
        internal struct Response
        {
            public long Code;
            public string Error;
        }

        /// <summary>Runs one GET. Replaced by the tests.</summary>
        internal static Func<string, Action<Response>, IEnumerator> Fetch = FetchWithUnity;

        /// <summary>Lets the tests simulate a device with a network while the build machine has none, and the reverse.</summary>
        internal static Func<NetworkReachability> Reachability = () => Application.internetReachability;

        internal static void ResetSeams()
        {
            Fetch = FetchWithUnity;
            Reachability = () => Application.internetReachability;
        }

        public ConnectivityStatus Status { get; private set; } = ConnectivityStatus.NotChecked;

        /// <summary>Short technical summary with no personal data, e.g. "general=204, adServer=Cannot resolve destination host".</summary>
        public string Detail { get; private set; } = "not checked";

        /// <summary>Coroutine: fills <see cref="Status"/> and <see cref="Detail"/>. Takes 32 s in the worst case.</summary>
        public IEnumerator Run()
        {
            if (Reachability() == NetworkReachability.NotReachable)
            {
                Status = ConnectivityStatus.Offline;
                Detail = "device offline";
                yield break;
            }

            Response general = default;
            yield return Fetch(GeneralUrl, r => general = r);
            bool online = general.Code == 204;

            if (!online)
            {
                // Redirects are refused, so a sign-in page shows up as a 30x and not as success.
                yield return Fetch(FallbackUrl, r => general = r);
                online = general.Code == 200;
            }

            if (!online)
            {
                Status = ConnectivityStatus.NoInternet;
                Detail = "general=" + Describe(general);
                yield break;
            }

            Response server = default;
            yield return Fetch(AdServerUrl, r => server = r);

            // A single failure on a weak signal must not be blamed on an ad blocker.
            if (server.Code == 0)
                yield return Fetch(AdServerUrl, r => server = r);

            Status = server.Code == 0 ? ConnectivityStatus.AdServerUnreachable
                : server.Code >= 500 ? ConnectivityStatus.AdServerError
                : ConnectivityStatus.Ok;
            Detail = $"general={Describe(general)}, adServer={Describe(server)}";
        }

        private static string Describe(Response response) =>
            response.Code != 0 ? response.Code.ToString() : response.Error ?? "no answer";

        private static IEnumerator FetchWithUnity(string url, Action<Response> done)
        {
            using (var request = UnityWebRequest.Get(url))
            {
                request.timeout = TimeoutSeconds;
                request.redirectLimit = 0;
                yield return request.SendWebRequest();
                done(new Response { Code = request.responseCode, Error = request.error });
            }
        }
    }
}
