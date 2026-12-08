using UnityEngine;

namespace PoFootball.Views
{
    /// <summary>
    /// Dual-orientation responsive metrics for Mobile Portrait (9:16-21:9) and
    /// Desktop Landscape (16:9 / ultrawide) layouts (#1).
    /// Computed purely from Screen dimensions on resize — zero per-frame layout queries.
    /// </summary>
    internal static class Systems_ResponsiveLayout
    {
        private const float LANDSCAPE_ASPECT_THRESHOLD = 1.15f;

        internal static bool IsLandscape =>
            Screen.height > 0 && (Screen.width / (float)Screen.height) >= LANDSCAPE_ASPECT_THRESHOLD;

        /// <summary>
        /// Maximum width of centered hero / scorebug / dock columns so desktop
        /// landscape layouts remain symmetrical and never stretch awkwardly edge-to-edge.
        /// </summary>
        internal static float CenteredColumnMaxWidth => IsLandscape ? 920f : 1080f;

        /// <summary>
        /// Side gutter inset on landscape displays so broadcast cards sit cleanly on
        /// mirrored left/right rails flanking the playing field.
        /// </summary>
        internal static float HorizontalRailMargin => IsLandscape ? 32f : Systems_UiTheme.SPACE_M;
    }
}
