using UnityEngine.UIElements;

namespace PuckReplayMod
{
    internal static class ReplayCaptureSettingsSection
    {
        public static void AddCaptureSettings(ReplayModUiService ui, VisualElement parent)
        {
            parent.Add(ReplayUiTools.CreateHeader("Hidden While Active"));

            parent.Add(ReplayUiTools.CreateToggleRow(
                "Playback controls",
                "Hides the replay timeline, pause, seek, speed, and POV controls.",
                ui.Settings.CaptureModeHidePlaybackControls,
                delegate(bool value)
            {
                ui.Settings.CaptureModeHidePlaybackControls = value;
                ui.SaveSettings();
                ui.RefreshCaptureModeVisibility();
            }));

            parent.Add(ReplayUiTools.CreateToggleRow(
                "Replay status and time",
                "Hides Replay Mod's status badge and replay time overlay.",
                ui.Settings.CaptureModeHideReplayOverlays,
                delegate(bool value)
            {
                ui.Settings.CaptureModeHideReplayOverlays = value;
                ui.SaveSettings();
                ui.RefreshCaptureModeVisibility();
            }));

            parent.Add(ReplayUiTools.CreateToggleRow(
                "Scoreboard and speed HUD",
                "Hides the vanilla score/time display, speed readout, and scoreboard panel.",
                ui.Settings.CaptureModeHideGameHud,
                delegate(bool value)
            {
                ui.Settings.CaptureModeHideGameHud = value;
                ui.SaveSettings();
                ui.RefreshCaptureModeVisibility();
            }));

            parent.Add(ReplayUiTools.CreateToggleRow(
                "Chat",
                "Hides recorded chat while Capture Mode is active.",
                ui.Settings.CaptureModeHideChat,
                delegate(bool value)
            {
                ui.Settings.CaptureModeHideChat = value;
                ui.SaveSettings();
                ui.RefreshCaptureModeVisibility();
            }));

            parent.Add(ReplayUiTools.CreateToggleRow(
                "Minimap",
                "Optional. Capture Mode (Alt) leaves the minimap visible unless you turn this on.",
                ui.Settings.CaptureModeHideMinimap,
                delegate(bool value)
            {
                ui.Settings.CaptureModeHideMinimap = value;
                ui.SaveSettings();
                ui.RefreshCaptureModeVisibility();
            }));

            parent.Add(ReplayUiTools.CreateToggleRow(
                "Player names and announcements",
                "Hides floating player names and large vanilla announcements such as goals.",
                ui.Settings.CaptureModeHidePlayerNames,
                delegate(bool value)
            {
                ui.Settings.CaptureModeHidePlayerNames = value;
                ui.SaveSettings();
                ui.RefreshCaptureModeVisibility();
            }));

            parent.Add(ReplayUiTools.CreateHeader("World Visibility"));
            parent.Add(ReplayUiTools.CreateNote("Also available as a button next to the camera on the playback bar. Player bodies and sticks stay visible."));

            parent.Add(ReplayUiTools.CreateToggleRow(
                "Only bodies and sticks",
                "Hides the rink, boards, glass, props, and other world meshes during playback.",
                ui.Settings.CaptureModeBodiesAndSticksOnly,
                delegate(bool value)
            {
                ui.Settings.CaptureModeBodiesAndSticksOnly = value;
                ui.SaveSettings();
                ui.RefreshCaptureModeVisibility();
            }));

            parent.Add(ReplayUiTools.CreateToggleRow(
                "Keep puck visible",
                "When Only bodies and sticks is on, leave the puck visible too.",
                ui.Settings.CaptureModeKeepPuckVisible,
                delegate(bool value)
            {
                ui.Settings.CaptureModeKeepPuckVisible = value;
                ui.SaveSettings();
                ui.RefreshCaptureModeVisibility();
            }));
        }
    }
}
