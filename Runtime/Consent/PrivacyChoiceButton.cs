using UnityEngine;
using UnityEngine.UI;

namespace Wagenheimer.LevelPlayHelper
{
    /// <summary>
    /// Ready-made "Change my privacy choice" button for an Options/Extras screen.
    /// Drop it on the <see cref="Button"/> of that screen: it wires itself, so the game needs no code and no
    /// <c>onClick</c> entry (consent must be as easy to withdraw as to give, and the game must never open the
    /// dialog on its own - see docs/STARTUP_SEQUENCE.md).
    /// <list type="bullet">
    /// <item>Where ads are served (Android, iOS, Editor) a tap reopens the <see cref="ConsentGate"/> dialog.</item>
    /// <item>Where there is no ad consent (desktop, Steam, builds with <c>LEVELPLAYHELPER_NO_ADS</c>) a tap opens
    /// <see cref="fallbackUrl"/> (the privacy policy page) instead. Leave it empty to do nothing there.</item>
    /// </list>
    /// Because the dialog only opens when the player taps this button, it can never bypass the
    /// <see cref="StartupModalCoordinator"/> queue; the build guard does not flag it.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Button))]
    public sealed class PrivacyChoiceButton : MonoBehaviour
    {
        [Tooltip("Opened when the platform has no ad consent dialog (desktop/Steam/paid edition), usually the privacy policy page.")]
        [SerializeField] private string fallbackUrl = "";

        private Button button;

        private void Awake() => button = GetComponent<Button>();

        // Subscribe on enable / unsubscribe on disable so a pooled or re-enabled button never ends up with two listeners.
        private void OnEnable() => button.onClick.AddListener(Open);

        private void OnDisable() => button.onClick.RemoveListener(Open);

        /// <summary>Reopens the consent dialog, or the fallback page where no ad consent applies. Also callable from code.</summary>
        public void Open()
        {
            var gate = ConsentGate.Instance;
            if (ConsentGate.AppliesOnThisPlatform && gate != null)
            {
                gate.ShowDialog();
                return;
            }

            if (!string.IsNullOrEmpty(fallbackUrl))
                Application.OpenURL(fallbackUrl);
        }
    }
}
