using System;
using UnityEngine;

namespace PuckReplayMod
{
    public enum ReplayOverlayPosition
    {
        TopRight,
        TopLeft,
        BottomRight,
        BottomLeft
    }

    public enum ReplayIndicatorVisibility
    {
        Always,
        RecordingAndPlayback,
        RecordingOnly,
        ScoreboardOnly,
        Hidden
    }

    public enum ReplayPlaybackCameraMode
    {
        Free,
        FirstPerson,
        ThirdPerson
    }

    public enum ReplayRecordingMode
    {
        AutomaticSave,
        ManualOnly
    }

    public class ReplayModSettings
    {
        private const string Prefix = "PuckReplayMod.";
        private const int HotkeyDefaultProfileVersion = 3;
        private const string HotkeyDefaultProfileVersionKey = Prefix + "HotkeyDefaultProfileVersion";
        private const KeyCode DefaultManualRecordingKey = KeyCode.F9;
        private const KeyCode DefaultInstantReplayKey = KeyCode.F10;
        private const KeyCode DefaultMarkerKey = KeyCode.F4;
        private const KeyCode DefaultToggleStatusBadgeKey = KeyCode.F2;
        private const KeyCode DefaultToggleReplayTimeKey = KeyCode.F3;
        private const KeyCode DefaultCaptureModeKey = KeyCode.LeftAlt;
        private const KeyCode DefaultScreenshotKey = KeyCode.Print;

        public ReplayRecordingMode RecordingMode = ReplayRecordingMode.AutomaticSave;
        public bool SaveOnDisconnect = true;
        public bool SplitRecordingsByGameEnd = false;
        public int CaptureTickRate = 30;
        public bool CompressNewRecordings = true;
        public bool UseDeltaTransformEncoding = true;
        public bool EnableInstantReplay = false;
        public int InstantReplayLengthSeconds = 120;
        public int MinimumPlayersToAutoRecord = 1;
        public int StorageLimitMb = 2048;
        public int MinimumReplayLengthSeconds = 10;
        public KeyCode ManualRecordingKey = DefaultManualRecordingKey;
        public KeyCode InstantReplayKey = DefaultInstantReplayKey;
        public KeyCode MarkerKey = DefaultMarkerKey;
        public KeyCode ToggleStatusBadgeKey = DefaultToggleStatusBadgeKey;
        public KeyCode ToggleReplayTimeKey = DefaultToggleReplayTimeKey;
        public KeyCode CaptureModeKey = DefaultCaptureModeKey;
        public KeyCode ScreenshotKey = DefaultScreenshotKey;
        public ReplayHotkey ManualRecordingHotkey = ReplayHotkey.FromKey(DefaultManualRecordingKey);
        public ReplayHotkey InstantReplayHotkey = ReplayHotkey.FromKey(DefaultInstantReplayKey);
        public ReplayHotkey MarkerHotkey = ReplayHotkey.FromKey(DefaultMarkerKey);
        public ReplayHotkey ToggleStatusBadgeHotkey = ReplayHotkey.FromKey(DefaultToggleStatusBadgeKey);
        public ReplayHotkey ToggleReplayTimeHotkey = ReplayHotkey.FromKey(DefaultToggleReplayTimeKey);
        public ReplayHotkey CaptureModeHotkey = ReplayHotkey.FromKey(DefaultCaptureModeKey);
        public ReplayHotkey ScreenshotHotkey = ReplayHotkey.FromKey(DefaultScreenshotKey);
        public bool EnableDebugProfiling = false;
        public bool EnableKeyframeSeeking = true;
        public bool ShowStatusIndicator = true;
        public ReplayIndicatorVisibility StatusIndicatorVisibility = ReplayIndicatorVisibility.Always;
        public ReplayOverlayPosition StatusIndicatorPosition = ReplayOverlayPosition.BottomLeft;
        public bool ShowPlaybackTimeline = true;
        public ReplayOverlayPosition PlaybackTimelinePosition = ReplayOverlayPosition.BottomLeft;
        public bool ShowReplayChat = true;
        public bool ClearChatOnPlaybackStart = true;
        public float PlaybackThirdPersonCameraDistance = 4.25f;
        public float PlaybackFirstPersonFov = 90f;
        public float PlaybackLmbDragLookSensitivity = 0.6f;
        public bool EnableSlowMotionInterpolation = true;
        public bool EnableFirstPersonCameraSmoothing = true;
        public float FirstPersonCameraSmoothingSpeed = 18f;
        public float ManagerUiScale = 1f;
        public float ManagerWindowWidthPercent = 72f;
        public float ManagerWindowHeightPercent = 76f;
        public bool CaptureModeHidePlaybackControls = true;
        public bool CaptureModeHideReplayOverlays = true;
        public bool CaptureModeHideGameHud = true;
        public bool CaptureModeHideChat = true;
        public bool CaptureModeHideMinimap = false;
        public bool CaptureModeHidePlayerNames = true;
        public bool CaptureModeBodiesAndSticksOnly = false;
        public bool CaptureModeKeepPuckVisible = true;
        public bool PhlAutoDeleteAfterPlayback = true;
        public string PhlLibrarySeason = ReplayModConstants.PhlLibrarySeasonS5;

        public static ReplayModSettings Load()
        {
            bool legacyAutoRecord = PlayerPrefs.GetInt(Prefix + "AutoRecord", 1) == 1;
            ReplayRecordingMode loadedRecordingMode = PlayerPrefs.HasKey(Prefix + "RecordingMode")
                ? LoadEnum(Prefix + "RecordingMode", ReplayRecordingMode.AutomaticSave)
                : (legacyAutoRecord ? ReplayRecordingMode.AutomaticSave : ReplayRecordingMode.ManualOnly);
            bool splitRecordingsByGameEnd = PlayerPrefs.GetInt(Prefix + "SplitRecordingsByGameEnd", 0) == 1;
            bool legacyRequireSaveConfirmation = PlayerPrefs.GetInt(Prefix + "RequireSaveConfirmation", 0) == 1 && !splitRecordingsByGameEnd;
            bool saveOnDisconnect = PlayerPrefs.HasKey(Prefix + "SaveOnDisconnect")
                ? PlayerPrefs.GetInt(Prefix + "SaveOnDisconnect", 1) == 1
                : !legacyRequireSaveConfirmation;

            ReplayModSettings settings = new ReplayModSettings
            {
                RecordingMode = loadedRecordingMode,
                SaveOnDisconnect = saveOnDisconnect,
                SplitRecordingsByGameEnd = splitRecordingsByGameEnd,
                CaptureTickRate = Mathf.Clamp(PlayerPrefs.GetInt(Prefix + "CaptureTickRate", 30), 5, 120),
                CompressNewRecordings = PlayerPrefs.GetInt(Prefix + "CompressNewRecordings", 1) == 1,
                UseDeltaTransformEncoding = PlayerPrefs.GetInt(Prefix + "UseDeltaTransformEncoding", 1) == 1,
                EnableInstantReplay = PlayerPrefs.GetInt(Prefix + "EnableInstantReplay", 0) == 1,
                InstantReplayLengthSeconds = Mathf.Clamp(PlayerPrefs.GetInt(Prefix + "InstantReplayLengthSeconds", 120), 30, 300),
                MinimumPlayersToAutoRecord = Mathf.Clamp(PlayerPrefs.GetInt(Prefix + "MinimumPlayersToAutoRecord", 1), 1, 64),
                StorageLimitMb = Mathf.Max(0, PlayerPrefs.GetInt(Prefix + "StorageLimitMb", 2048)),
                MinimumReplayLengthSeconds = Mathf.Max(0, PlayerPrefs.GetInt(Prefix + "MinimumReplayLengthSeconds", 10)),
                EnableDebugProfiling = PlayerPrefs.GetInt(Prefix + "EnableDebugProfiling", 0) == 1,
                EnableKeyframeSeeking = PlayerPrefs.GetInt(Prefix + "EnableKeyframeSeeking", 1) == 1,
                StatusIndicatorVisibility = LoadEnum(Prefix + "StatusIndicatorVisibility", ReplayIndicatorVisibility.Always),
                StatusIndicatorPosition = LoadEnum(Prefix + "StatusIndicatorPosition", ReplayOverlayPosition.BottomLeft),
                ShowPlaybackTimeline = PlayerPrefs.GetInt(Prefix + "ShowPlaybackTimeline", 1) == 1,
                PlaybackTimelinePosition = LoadEnum(Prefix + "PlaybackTimelinePosition", ReplayOverlayPosition.BottomLeft),
                ShowReplayChat = PlayerPrefs.GetInt(Prefix + "ShowReplayChat", 1) == 1,
                ClearChatOnPlaybackStart = PlayerPrefs.GetInt(Prefix + "ClearChatOnPlaybackStart", 1) == 1,
                PlaybackThirdPersonCameraDistance = Mathf.Clamp(PlayerPrefs.GetFloat(Prefix + "PlaybackThirdPersonCameraDistance", 4.25f), 1.5f, 12f),
                PlaybackFirstPersonFov = Mathf.Clamp(PlayerPrefs.GetFloat(Prefix + "PlaybackFirstPersonFov", 90f), 60f, 120f),
                PlaybackLmbDragLookSensitivity = Mathf.Clamp(PlayerPrefs.GetFloat(Prefix + "PlaybackLmbDragLookSensitivity", 0.6f), 0.1f, 2f),
                EnableSlowMotionInterpolation = PlayerPrefs.GetInt(Prefix + "EnableSlowMotionInterpolation", 1) == 1,
                EnableFirstPersonCameraSmoothing = PlayerPrefs.GetInt(Prefix + "EnableFirstPersonCameraSmoothing", 1) == 1,
                FirstPersonCameraSmoothingSpeed = Mathf.Clamp(PlayerPrefs.GetFloat(Prefix + "FirstPersonCameraSmoothingSpeed", 18f), 1f, 60f),
                ManagerUiScale = Mathf.Clamp(PlayerPrefs.GetFloat(Prefix + "ManagerUiScale", 1f), 0.85f, 1.3f),
                ManagerWindowWidthPercent = Mathf.Clamp(PlayerPrefs.GetFloat(Prefix + "ManagerWindowWidthPercent", 72f), 58f, 94f),
                ManagerWindowHeightPercent = Mathf.Clamp(PlayerPrefs.GetFloat(Prefix + "ManagerWindowHeightPercent", 76f), 58f, 92f),
                CaptureModeHidePlaybackControls = PlayerPrefs.GetInt(Prefix + "CaptureModeHidePlaybackControls", 1) == 1,
                CaptureModeHideReplayOverlays = PlayerPrefs.GetInt(Prefix + "CaptureModeHideReplayOverlays", 1) == 1,
                CaptureModeHideGameHud = PlayerPrefs.GetInt(Prefix + "CaptureModeHideGameHud", 1) == 1,
                CaptureModeHideChat = PlayerPrefs.GetInt(Prefix + "CaptureModeHideChat", 1) == 1,
                CaptureModeHideMinimap = PlayerPrefs.GetInt(Prefix + "CaptureModeHideMinimap", 0) == 1,
                CaptureModeHidePlayerNames = PlayerPrefs.GetInt(Prefix + "CaptureModeHidePlayerNames", 1) == 1,
                CaptureModeBodiesAndSticksOnly = PlayerPrefs.GetInt(Prefix + "CaptureModeBodiesAndSticksOnly", 0) == 1,
                CaptureModeKeepPuckVisible = PlayerPrefs.GetInt(Prefix + "CaptureModeKeepPuckVisible", 1) == 1,
                PhlAutoDeleteAfterPlayback = PlayerPrefs.GetInt(Prefix + "PhlAutoDeleteAfterPlayback", 1) == 1,
                PhlLibrarySeason = NormalizePhlLibrarySeason(
                    PlayerPrefs.GetString(Prefix + "PhlLibrarySeason", ReplayModConstants.PhlLibrarySeasonS5))
            };

            string manualRecordingKey = PlayerPrefs.GetString(Prefix + "ManualRecordingKey", DefaultManualRecordingKey.ToString());
            KeyCode manualParsed;
            if (Enum.TryParse(manualRecordingKey, true, out manualParsed))
            {
                settings.ManualRecordingKey = manualParsed;
            }

            string markerKey = PlayerPrefs.GetString(Prefix + "MarkerKey", DefaultMarkerKey.ToString());
            KeyCode parsed;
            if (Enum.TryParse(markerKey, true, out parsed))
            {
                settings.MarkerKey = parsed;
            }

            string instantReplayKey = PlayerPrefs.GetString(Prefix + "InstantReplayKey", DefaultInstantReplayKey.ToString());
            if (Enum.TryParse(instantReplayKey, true, out parsed))
            {
                settings.InstantReplayKey = parsed;
            }

            string toggleStatusBadgeKey = PlayerPrefs.GetString(Prefix + "ToggleStatusBadgeKey", DefaultToggleStatusBadgeKey.ToString());
            if (Enum.TryParse(toggleStatusBadgeKey, true, out parsed))
            {
                settings.ToggleStatusBadgeKey = parsed;
            }

            string toggleReplayTimeKey = PlayerPrefs.GetString(Prefix + "ToggleReplayTimeKey", DefaultToggleReplayTimeKey.ToString());
            if (Enum.TryParse(toggleReplayTimeKey, true, out parsed))
            {
                settings.ToggleReplayTimeKey = parsed;
            }

            string captureModeKey = PlayerPrefs.GetString(Prefix + "CaptureModeKey", DefaultCaptureModeKey.ToString());
            if (Enum.TryParse(captureModeKey, true, out parsed))
            {
                settings.CaptureModeKey = parsed;
            }

            string screenshotKey = PlayerPrefs.GetString(Prefix + "ScreenshotKey", DefaultScreenshotKey.ToString());
            if (Enum.TryParse(screenshotKey, true, out parsed))
            {
                settings.ScreenshotKey = parsed;
            }

            settings.ManualRecordingHotkey = LoadHotkey("ManualRecordingHotkey", settings.ManualRecordingKey);
            settings.InstantReplayHotkey = LoadHotkey("InstantReplayHotkey", settings.InstantReplayKey);
            settings.MarkerHotkey = LoadHotkey("MarkerHotkey", settings.MarkerKey);
            settings.ToggleStatusBadgeHotkey = LoadHotkey("ToggleStatusBadgeHotkey", settings.ToggleStatusBadgeKey);
            settings.ToggleReplayTimeHotkey = LoadHotkey("ToggleReplayTimeHotkey", settings.ToggleReplayTimeKey);
            settings.CaptureModeHotkey = LoadHotkey("CaptureModeHotkey", settings.CaptureModeKey);
            settings.ScreenshotHotkey = LoadHotkey("ScreenshotHotkey", settings.ScreenshotKey);
            settings.ApplyHotkeyDefaultMigration();
            settings.ApplyCaptureModeMinimapDefaultMigration();
            settings.SyncLegacyKeysFromHotkeys();
            settings.ShowStatusIndicator = PlayerPrefs.GetInt(Prefix + "ShowStatusIndicator", 1) == 1;
            if (settings.StatusIndicatorVisibility == ReplayIndicatorVisibility.Hidden)
            {
                settings.ShowStatusIndicator = false;
                settings.StatusIndicatorVisibility = ReplayIndicatorVisibility.Always;
            }

            return settings;
        }

        public void Save()
        {
            this.SyncLegacyKeysFromHotkeys();

            PlayerPrefs.SetString(Prefix + "RecordingMode", this.RecordingMode.ToString());
            PlayerPrefs.SetInt(Prefix + "AutoRecord", this.RecordingMode == ReplayRecordingMode.AutomaticSave ? 1 : 0);
            PlayerPrefs.SetInt(Prefix + "SaveOnDisconnect", this.SaveOnDisconnect ? 1 : 0);
            PlayerPrefs.SetInt(Prefix + "SplitRecordingsByGameEnd", this.SplitRecordingsByGameEnd ? 1 : 0);
            PlayerPrefs.SetInt(Prefix + "CaptureTickRate", Mathf.Clamp(this.CaptureTickRate, 5, 120));
            PlayerPrefs.SetInt(Prefix + "CompressNewRecordings", this.CompressNewRecordings ? 1 : 0);
            PlayerPrefs.SetInt(Prefix + "UseDeltaTransformEncoding", this.UseDeltaTransformEncoding ? 1 : 0);
            PlayerPrefs.SetInt(Prefix + "EnableInstantReplay", this.EnableInstantReplay ? 1 : 0);
            PlayerPrefs.SetInt(Prefix + "InstantReplayLengthSeconds", Mathf.Clamp(this.InstantReplayLengthSeconds, 30, 300));
            PlayerPrefs.SetInt(Prefix + "MinimumPlayersToAutoRecord", Mathf.Clamp(this.MinimumPlayersToAutoRecord, 1, 64));
            PlayerPrefs.SetInt(Prefix + "StorageLimitMb", Mathf.Max(0, this.StorageLimitMb));
            PlayerPrefs.SetInt(Prefix + "MinimumReplayLengthSeconds", Mathf.Max(0, this.MinimumReplayLengthSeconds));
            PlayerPrefs.SetString(Prefix + "ManualRecordingKey", this.ManualRecordingKey.ToString());
            PlayerPrefs.SetString(Prefix + "InstantReplayKey", this.InstantReplayKey.ToString());
            PlayerPrefs.SetString(Prefix + "MarkerKey", this.MarkerKey.ToString());
            PlayerPrefs.SetString(Prefix + "ToggleStatusBadgeKey", this.ToggleStatusBadgeKey.ToString());
            PlayerPrefs.SetString(Prefix + "ToggleReplayTimeKey", this.ToggleReplayTimeKey.ToString());
            PlayerPrefs.SetString(Prefix + "CaptureModeKey", this.CaptureModeKey.ToString());
            PlayerPrefs.SetString(Prefix + "ScreenshotKey", this.ScreenshotKey.ToString());
            PlayerPrefs.SetString(Prefix + "ManualRecordingHotkey", SafeSerializeHotkey(this.ManualRecordingHotkey, DefaultManualRecordingKey));
            PlayerPrefs.SetString(Prefix + "InstantReplayHotkey", SafeSerializeHotkey(this.InstantReplayHotkey, DefaultInstantReplayKey));
            PlayerPrefs.SetString(Prefix + "MarkerHotkey", SafeSerializeHotkey(this.MarkerHotkey, DefaultMarkerKey));
            PlayerPrefs.SetString(Prefix + "ToggleStatusBadgeHotkey", SafeSerializeHotkey(this.ToggleStatusBadgeHotkey, DefaultToggleStatusBadgeKey));
            PlayerPrefs.SetString(Prefix + "ToggleReplayTimeHotkey", SafeSerializeHotkey(this.ToggleReplayTimeHotkey, DefaultToggleReplayTimeKey));
            PlayerPrefs.SetString(Prefix + "CaptureModeHotkey", SafeSerializeHotkey(this.CaptureModeHotkey, DefaultCaptureModeKey));
            PlayerPrefs.SetString(Prefix + "ScreenshotHotkey", SafeSerializeHotkey(this.ScreenshotHotkey, DefaultScreenshotKey));
            PlayerPrefs.SetInt(HotkeyDefaultProfileVersionKey, HotkeyDefaultProfileVersion);
            PlayerPrefs.SetInt(Prefix + "EnableDebugProfiling", this.EnableDebugProfiling ? 1 : 0);
            PlayerPrefs.SetInt(Prefix + "EnableKeyframeSeeking", this.EnableKeyframeSeeking ? 1 : 0);
            PlayerPrefs.SetInt(Prefix + "ShowStatusIndicator", this.ShowStatusIndicator ? 1 : 0);
            PlayerPrefs.SetString(Prefix + "StatusIndicatorVisibility", this.StatusIndicatorVisibility.ToString());
            PlayerPrefs.SetString(Prefix + "StatusIndicatorPosition", this.StatusIndicatorPosition.ToString());
            PlayerPrefs.SetInt(Prefix + "ShowPlaybackTimeline", this.ShowPlaybackTimeline ? 1 : 0);
            PlayerPrefs.SetString(Prefix + "PlaybackTimelinePosition", this.PlaybackTimelinePosition.ToString());
            PlayerPrefs.SetInt(Prefix + "ShowReplayChat", this.ShowReplayChat ? 1 : 0);
            PlayerPrefs.SetInt(Prefix + "ClearChatOnPlaybackStart", this.ClearChatOnPlaybackStart ? 1 : 0);
            PlayerPrefs.SetFloat(Prefix + "PlaybackThirdPersonCameraDistance", Mathf.Clamp(this.PlaybackThirdPersonCameraDistance, 1.5f, 12f));
            PlayerPrefs.SetFloat(Prefix + "PlaybackFirstPersonFov", Mathf.Clamp(this.PlaybackFirstPersonFov, 60f, 120f));
            PlayerPrefs.SetFloat(Prefix + "PlaybackLmbDragLookSensitivity", Mathf.Clamp(this.PlaybackLmbDragLookSensitivity, 0.1f, 2f));
            PlayerPrefs.SetInt(Prefix + "EnableSlowMotionInterpolation", this.EnableSlowMotionInterpolation ? 1 : 0);
            PlayerPrefs.SetInt(Prefix + "EnableFirstPersonCameraSmoothing", this.EnableFirstPersonCameraSmoothing ? 1 : 0);
            PlayerPrefs.SetFloat(Prefix + "FirstPersonCameraSmoothingSpeed", Mathf.Clamp(this.FirstPersonCameraSmoothingSpeed, 1f, 60f));
            PlayerPrefs.SetFloat(Prefix + "ManagerUiScale", Mathf.Clamp(this.ManagerUiScale, 0.85f, 1.3f));
            PlayerPrefs.SetFloat(Prefix + "ManagerWindowWidthPercent", Mathf.Clamp(this.ManagerWindowWidthPercent, 58f, 94f));
            PlayerPrefs.SetFloat(Prefix + "ManagerWindowHeightPercent", Mathf.Clamp(this.ManagerWindowHeightPercent, 58f, 92f));
            PlayerPrefs.SetInt(Prefix + "CaptureModeHidePlaybackControls", this.CaptureModeHidePlaybackControls ? 1 : 0);
            PlayerPrefs.SetInt(Prefix + "CaptureModeHideReplayOverlays", this.CaptureModeHideReplayOverlays ? 1 : 0);
            PlayerPrefs.SetInt(Prefix + "CaptureModeHideGameHud", this.CaptureModeHideGameHud ? 1 : 0);
            PlayerPrefs.SetInt(Prefix + "CaptureModeHideChat", this.CaptureModeHideChat ? 1 : 0);
            PlayerPrefs.SetInt(Prefix + "CaptureModeHideMinimap", this.CaptureModeHideMinimap ? 1 : 0);
            PlayerPrefs.SetInt(Prefix + "CaptureModeHidePlayerNames", this.CaptureModeHidePlayerNames ? 1 : 0);
            PlayerPrefs.SetInt(Prefix + "CaptureModeBodiesAndSticksOnly", this.CaptureModeBodiesAndSticksOnly ? 1 : 0);
            PlayerPrefs.SetInt(Prefix + "CaptureModeKeepPuckVisible", this.CaptureModeKeepPuckVisible ? 1 : 0);
            PlayerPrefs.SetInt(Prefix + "PhlAutoDeleteAfterPlayback", this.PhlAutoDeleteAfterPlayback ? 1 : 0);
            PlayerPrefs.SetString(Prefix + "PhlLibrarySeason", NormalizePhlLibrarySeason(this.PhlLibrarySeason));
            PlayerPrefs.Save();
        }

        private static T LoadEnum<T>(string key, T fallback) where T : struct
        {
            string value = PlayerPrefs.GetString(key, fallback.ToString());
            T parsed;
            if (Enum.TryParse(value, true, out parsed))
            {
                return parsed;
            }

            return fallback;
        }

        private static ReplayHotkey LoadHotkey(string key, KeyCode legacyKey)
        {
            ReplayHotkey fallback = ReplayHotkey.FromKey(legacyKey);
            string value = PlayerPrefs.GetString(Prefix + key, fallback.Serialize());
            return ReplayHotkey.Parse(value, fallback);
        }

        private static string SafeSerializeHotkey(ReplayHotkey hotkey, KeyCode fallback)
        {
            return (hotkey ?? ReplayHotkey.FromKey(fallback)).Serialize();
        }

        private void ApplyCaptureModeMinimapDefaultMigration()
        {
            const string migratedKey = Prefix + "CaptureModeHideMinimapDefaultOff";
            if (PlayerPrefs.GetInt(migratedKey, 0) == 1)
            {
                return;
            }

            this.CaptureModeHideMinimap = false;
            PlayerPrefs.SetInt(Prefix + "CaptureModeHideMinimap", 0);
            PlayerPrefs.SetInt(migratedKey, 1);
        }

        private void ApplyHotkeyDefaultMigration()
        {
            int currentVersion = PlayerPrefs.GetInt(HotkeyDefaultProfileVersionKey, 0);
            if (currentVersion >= HotkeyDefaultProfileVersion)
            {
                return;
            }

            MigrateHotkeyIfOldDefault(ref this.ManualRecordingHotkey, KeyCode.F5, DefaultManualRecordingKey);
            MigrateHotkeyIfOldDefault(ref this.InstantReplayHotkey, KeyCode.F6, DefaultInstantReplayKey);
            MigrateHotkeyIfOldDefault(ref this.MarkerHotkey, KeyCode.F4, DefaultMarkerKey);
            MigrateHotkeyIfOldDefault(ref this.ToggleStatusBadgeHotkey, KeyCode.F7, DefaultToggleStatusBadgeKey);
            MigrateHotkeyIfOldDefault(ref this.ToggleReplayTimeHotkey, KeyCode.F8, DefaultToggleReplayTimeKey);
            MigrateHotkeyIfOldDefault(ref this.CaptureModeHotkey, KeyCode.F1, DefaultCaptureModeKey);
            MigrateHotkeyIfOldDefault(ref this.CaptureModeHotkey, KeyCode.F10, DefaultCaptureModeKey);
            PlayerPrefs.SetInt(HotkeyDefaultProfileVersionKey, HotkeyDefaultProfileVersion);
        }

        private static void MigrateHotkeyIfOldDefault(ref ReplayHotkey hotkey, KeyCode oldDefault, KeyCode newDefault)
        {
            ReplayHotkey oldHotkey = ReplayHotkey.FromKey(oldDefault);
            if (hotkey == null || hotkey.EqualsHotkey(oldHotkey))
            {
                hotkey = ReplayHotkey.FromKey(newDefault);
            }
        }

        private void SyncLegacyKeysFromHotkeys()
        {
            this.ManualRecordingHotkey = this.ManualRecordingHotkey ?? ReplayHotkey.FromKey(this.ManualRecordingKey);
            this.InstantReplayHotkey = this.InstantReplayHotkey ?? ReplayHotkey.FromKey(this.InstantReplayKey);
            this.MarkerHotkey = this.MarkerHotkey ?? ReplayHotkey.FromKey(this.MarkerKey);
            this.ToggleStatusBadgeHotkey = this.ToggleStatusBadgeHotkey ?? ReplayHotkey.FromKey(this.ToggleStatusBadgeKey);
            this.ToggleReplayTimeHotkey = this.ToggleReplayTimeHotkey ?? ReplayHotkey.FromKey(this.ToggleReplayTimeKey);
            this.CaptureModeHotkey = this.CaptureModeHotkey ?? ReplayHotkey.FromKey(this.CaptureModeKey);
            this.ScreenshotHotkey = this.ScreenshotHotkey ?? ReplayHotkey.FromKey(this.ScreenshotKey);

            this.ManualRecordingKey = this.ManualRecordingHotkey.Key;
            this.InstantReplayKey = this.InstantReplayHotkey.Key;
            this.MarkerKey = this.MarkerHotkey.Key;
            this.ToggleStatusBadgeKey = this.ToggleStatusBadgeHotkey.Key;
            this.ToggleReplayTimeKey = this.ToggleReplayTimeHotkey.Key;
            this.CaptureModeKey = this.CaptureModeHotkey.Key;
            this.ScreenshotKey = this.ScreenshotHotkey.Key;
        }

        public static string NormalizePhlLibrarySeason(string value)
        {
            if (string.Equals(value, ReplayModConstants.PhlLibrarySeasonS4, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(value, "4", StringComparison.OrdinalIgnoreCase))
            {
                return ReplayModConstants.PhlLibrarySeasonS4;
            }

            return ReplayModConstants.PhlLibrarySeasonS5;
        }

        public static int PhlLibrarySeasonNumber(string value)
        {
            return string.Equals(NormalizePhlLibrarySeason(value), ReplayModConstants.PhlLibrarySeasonS4, StringComparison.Ordinal)
                ? 4
                : 5;
        }
    }
}
