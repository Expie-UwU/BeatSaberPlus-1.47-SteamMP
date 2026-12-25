using CP_SDK.XUI;
using UnityEngine;

namespace CP_SDK.UI.Views
{
    /// <summary>
    /// Main left view controller
    /// </summary>
    public sealed class MainLeftView : ViewController<MainLeftView>
    {
        /// <summary>
        /// On view creation
        /// </summary>
        protected override sealed void OnViewCreation()
        {
            Templates.FullRectLayout(
                Templates.TitleBar("Information"),

                Templates.ScrollableInfos(50,
                    XUIText.Make($"<b>Welcome to {FlowCoordinators.MainFlowCoordinator.Instance().Title}</b>\nBeat Saber 1.47.0 Co-op & Tweaks Suite\nBy Expie-UwU, neon, hydrogen & helium\n\n<color=#AAAAAA>Based on open-source BeatSaberPlus (MIT)</color>")
                        .SetAlign(TMPro.TextAlignmentOptions.CaplineLeft)
                ),

                Templates.ExpandedButtonsLine(
                    XUIPrimaryButton.Make("GitHub", OnGitHubButton),
                    XUISecondaryButton.Make("Releases", OnReleasesButton)
                )
            )
            .SetBackground(true, null, true)
            .BuildUI(transform);
        }

        ////////////////////////////////////////////////////////////////////////////
        ////////////////////////////////////////////////////////////////////////////

        /// <summary>
        /// Open GitHub repository
        /// </summary>
        private void OnGitHubButton()
        {
            ShowMessageModal("URL opened in your web browser.");
            Application.OpenURL("https://github.com/Expie-UwU/BeatSaberPlus-1.47-SteamMP");
        }
        /// <summary>
        /// Open GitHub releases page
        /// </summary>
        private void OnReleasesButton()
        {
            ShowMessageModal("URL opened in your web browser.");
            Application.OpenURL("https://github.com/Expie-UwU/BeatSaberPlus-1.47-SteamMP/releases");
        }
    }
}
