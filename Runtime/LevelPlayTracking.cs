namespace Wagenheimer.LevelPlayHelper
{
    /// <summary>
    /// App Tracking Transparency status as the helper reads it before <c>LevelPlay.Init()</c>. Only iOS can
    /// return anything other than <see cref="NotSupported"/>. The request itself belongs to
    /// <c>com.wagenheimer.tracking</c> (<c>Wagenheimer.Tracking.TrackingConsent</c>).
    /// </summary>
    public enum TrackingAuthorizationState
    {
        /// <summary>The status could not be read.</summary>
        Unknown,

        /// <summary>The native ATT alert has not been answered yet.</summary>
        NotDetermined,

        /// <summary>Tracking is blocked by a device restriction (for example Screen Time).</summary>
        Restricted,

        /// <summary>The player declined tracking (or "Allow Apps to Request to Track" is off).</summary>
        Denied,

        /// <summary>The player allowed tracking; the advertising identifier is available.</summary>
        Authorized,

        /// <summary>Not an iOS build - ATT does not apply.</summary>
        NotSupported
    }
}
