namespace PuckReplayMod
{
    public static class ReplayModConstants
    {
        public const string ModName = "Replay Mod";
        public const string ModGuid = "puck.replaymod.client";
        public const string ModVersion = "1.0.5";
        public const string TargetGameVersion = "1572";
        public const string ReplayFileExtension = ".puckreplay";
        public const string ReplaySummaryFileSuffix = ".summary.json";
        public const string ReplayMagic = "PUCK_REPLAY_V2";
        public const string ReplayBinaryMagic = "PRB1";
        public const string RecordingSourceRecording = "Recording";
        public const string RecordingSourceInstantReplay = "InstantReplay";
        public const string RecordingSourceServerReplay = "ServerReplay";
        public const int ReplayDtoFormatVersion = 6;
        public const int ReplayBinaryFormatVersion = 8;
        /// <summary>Container version that first stores goalie pad channels on body transforms.</summary>
        public const int ReplayBinaryLegPadChannelVersion = 8;
        public const int ReplaySummaryCacheVersion = 10;
        public const string UpdateManifestUrl = "https://raw.githubusercontent.com/JohnEaganFS/Replay-Mod/main/update-manifest.json";
        public const string UpdateDownloadUrl = "https://steamcommunity.com/sharedfiles/filedetails/?id=3726818657";
        public const string PhlApiBaseUrl = "https://phlstats.com";
        public const string PhlPremiumUrl = "https://phlstats.com/premium";
        public const string PhlPhotosUrl = "https://phlstats.com/photos";
        public const string PhlPhotosUploadPath = "/api/puck/photos";
        public const int PhlDefaultLibrarySeason = 5;
        public const string PhlLibrarySeasonS4 = "S4";
        public const string PhlLibrarySeasonS5 = "S5";
        public static readonly string[] PhlReplayDivisions = new string[] { "D1", "D2", "D3", "PUG" };
        public static readonly string[] PhlLibrarySeasonChoices = new string[] { PhlLibrarySeasonS4, PhlLibrarySeasonS5 };
    }
}
