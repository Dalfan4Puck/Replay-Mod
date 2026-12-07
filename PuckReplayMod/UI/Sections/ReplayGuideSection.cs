using UnityEngine;
using UnityEngine.UIElements;

namespace PuckReplayMod
{
    internal static class ReplayGuideSection
    {
        public static void Create(ReplayModUiService ui, VisualElement parent)
        {
            parent.Add(ReplayUiTools.CreateSectionTitle("Guide"));
            parent.Add(CreateParagraph(
                "Quick start for watching replays: open a file from Library, use the playback bar, " +
                "and fly the free camera. Hotkeys below use your current binds where noted."));

            parent.Add(ReplayUiTools.CreateHeader("Watching a replay"));
            parent.Add(CreateParagraph(
                "1. Open the Replay Mod panel and go to Library.\n" +
                "2. Pick a Local replay, or sign in and browse PHL (phlstats.com) remote games.\n" +
                "3. Press Play on a row. The playback toolbar appears while the manager is closed.\n" +
                "4. Use Space to pause / resume, seek with the arrow keys, and move the free camera with WASD + look."));

            parent.Add(ReplayUiTools.CreateHeader("Playback transport"));
            parent.Add(CreateKeyRow("Space", "Play / pause"));
            parent.Add(CreateKeyRow("← / →", "Seek 5 seconds"));
            parent.Add(CreateKeyRow("Shift + ← / →", "Seek 0.5 seconds"));
            parent.Add(CreateKeyRow("Ctrl + ← / →", "Seek 30 seconds"));
            parent.Add(CreateParagraph(
                "You can also scrub the timeline bar under the playback controls, change speed from the " +
                "dropdown, and switch camera modes (free / follow / first person) from the playback toolbar."));

            parent.Add(ReplayUiTools.CreateHeader("Free camera"));
            parent.Add(CreateKeyRow("W A S D", "Move"));
            parent.Add(CreateKeyRow("E", "Raise camera"));
            parent.Add(CreateKeyRow("Q", "Lower camera"));
            parent.Add(CreateKeyRow("Shift", "Move 2.5x faster"));
            parent.Add(CreateKeyRow("Hold RMB", "Look around (cursor locks while held)"));
            parent.Add(CreateParagraph(
                "Free-cam look sensitivity is under Playback settings and is separate from your in-game look sensitivity."));

            string captureKey = FormatHotkey(ui, ui.Settings != null ? ui.Settings.CaptureModeHotkey : null, "Alt");
            string screenshotKey = FormatHotkey(ui, ui.Settings != null ? ui.Settings.ScreenshotHotkey : null, "F8");
            string statusKey = FormatHotkey(ui, ui.Settings != null ? ui.Settings.ToggleStatusBadgeHotkey : null, "-");
            string timeKey = FormatHotkey(ui, ui.Settings != null ? ui.Settings.ToggleReplayTimeHotkey : null, "-");

            parent.Add(ReplayUiTools.CreateHeader("Capture & overlays"));
            parent.Add(CreateKeyRow(captureKey, "Toggle Capture Mode (clean screen for clips; minimap stays visible)"));
            parent.Add(CreateKeyRow(screenshotKey, "Screenshot / upload photo to phlstats.com"));
            parent.Add(CreateKeyRow(statusKey, "Toggle status badge"));
            parent.Add(CreateKeyRow(timeKey, "Toggle replay time overlay"));
            parent.Add(CreateParagraph(
                "Rebind these under the Hotkeys sidebar. During playback, the on-screen Keys help button " +
                "shows the same shortcuts."));

            parent.Add(ReplayUiTools.CreateHeader("Stream replays from phlstats.com"));
            parent.Add(CreateParagraph(
                "PHL replays live on phlstats.com and can be browsed and streamed from inside the mod. " +
                "You do not need to download files by hand."));
            parent.Add(CreateParagraph(
                "1. Open Library and switch to a PHL source tab (PUGs, Prospect, Contender, or Pro).\n" +
                "2. Click Sign in with Steam in the Library header (or Premium Sign in at the top of this panel).\n" +
                "3. Approve the Steam session when prompted. PUGs only need free Steam sign-in; " +
                "league divisions also need PHL Premium.\n" +
                "4. Pick a season (S5 / S4), optionally filter by team, then hit Play on a game.\n" +
                "5. The mod downloads that replay into a temp/local file and starts native playback. " +
                "Optional Playback setting: auto-delete PHL downloads after watching."));
            parent.Add(CreateParagraph(
                "Save keeps a copy in your Local library. Play streams for watching now. " +
                "If a download fails, use Refresh on the catalog or sign in again if your Steam session expired."));

            VisualElement actions = new VisualElement();
            actions.style.flexDirection = FlexDirection.Row;
            actions.style.flexWrap = Wrap.Wrap;
            actions.style.marginTop = 8f;
            parent.Add(actions);

            Button openSite = ReplayUiTools.CreateButton("OPEN PHLSTATS.COM", delegate
            {
                Application.OpenURL(ReplayModConstants.PhlApiBaseUrl);
            });
            openSite.tooltip = "Open https://phlstats.com in your browser.";
            openSite.style.marginRight = 8f;
            openSite.style.marginBottom = 8f;
            actions.Add(openSite);

            Button openPremium = ReplayUiTools.CreateButton("OPEN PREMIUM PAGE", delegate
            {
                Application.OpenURL(ReplayModConstants.PhlPremiumUrl);
            });
            openPremium.tooltip = "Open https://phlstats.com/premium for league replay access.";
            openPremium.style.marginRight = 8f;
            openPremium.style.marginBottom = 8f;
            actions.Add(openPremium);

            Button openLibrary = ReplayUiTools.CreateButton("GO TO LIBRARY", delegate
            {
                ui.ShowSection("Library");
            });
            openLibrary.tooltip = "Jump to the Replay Library to sign in and play PHL games.";
            openLibrary.style.marginBottom = 8f;
            actions.Add(openLibrary);
        }

        private static string FormatHotkey(ReplayModUiService ui, ReplayHotkey hotkey, string fallback)
        {
            if (hotkey == null || hotkey.Key == KeyCode.None)
            {
                return fallback;
            }

            string formatted = hotkey.Format();
            return string.IsNullOrEmpty(formatted) ? fallback : formatted;
        }

        private static Label CreateParagraph(string text)
        {
            Label label = ReplayUiTools.CreateNote(text);
            label.style.whiteSpace = WhiteSpace.Normal;
            label.style.marginBottom = 10f;
            return label;
        }

        private static VisualElement CreateKeyRow(string keyText, string description)
        {
            VisualElement row = ReplayUiTools.CreateConfigurationRow();
            row.style.alignItems = Align.FlexStart;
            row.style.marginBottom = 4f;

            Label key = ReplayUiTools.CreateConfigurationLabel(keyText);
            key.style.maxWidth = 160f;
            key.style.minWidth = 160f;
            key.style.flexGrow = 0f;
            key.style.color = Color.white;
            key.style.unityFontStyleAndWeight = FontStyle.Bold;
            row.Add(key);

            Label desc = ReplayUiTools.CreateConfigurationLabel(description);
            desc.style.unityTextAlign = TextAnchor.MiddleLeft;
            desc.style.color = ReplayUiTools.MutedTextColor;
            desc.style.whiteSpace = WhiteSpace.Normal;
            row.Add(desc);

            return row;
        }
    }
}
