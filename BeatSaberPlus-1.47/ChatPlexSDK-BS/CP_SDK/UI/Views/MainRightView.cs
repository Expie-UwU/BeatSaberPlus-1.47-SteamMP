using CP_SDK.XUI;

namespace CP_SDK.UI.Views
{
    /// <summary>
    /// Welcome Right View controller
    /// </summary>
    public sealed class MainRightView : ViewController<MainRightView>
    {
        /// <summary>
        /// On view creation
        /// </summary>
        protected override sealed void OnViewCreation()
        {
            Templates.FullRectLayout(
                Templates.TitleBar("SteamMP Suite"),

                Templates.ScrollableInfos(55,
                    XUIText.Make(
                        $"<b>SteamMP Suite v{ChatPlexSDK.ProductVersion}</b>\n\n"
                        + "- Steam Multiplayer (P2P Co-op)\n"
                        + "- Game Tweaker\n"
                        + "- Note Tweaker\n"
                        + "- Menu Music\n"
                        + "- Song Chart Visualizer\n"
                        + "- Song Overlay\n"
                        + "- Camera2 1.47 URP"
                    )
                    .SetAlign(TMPro.TextAlignmentOptions.CaplineLeft)
                )
            )
            .SetBackground(true, null, true)
            .BuildUI(transform);
        }
    }
}
