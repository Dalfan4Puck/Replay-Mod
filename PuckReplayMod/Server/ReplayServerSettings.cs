using System;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace PuckReplayMod
{
    public sealed class ReplayServerSettings
    {
        public const int CurrentConfigVersion = 4;
        public const int DefaultRecordingRate = 30;
        public const int DefaultStorageLimitMb = 10240;
        public const int DefaultVotesToStartRecording = 2;
        public const int DefaultStartRecordingOnGameStartMinimumPlayers = 1;
        public const int DefaultEndRecordingOnGameEndMinimumReplayTimeSeconds = 30;
        public const string DefaultConfigDirectory = "config";
        public const string AlternateConfigDirectory = "Config";
        public const string DefaultConfigFileName = "puck_replay_mod_config.json";
        public const string LegacyConfigFileName = "server-settings.json";

        [JsonProperty("configVersion")]
        public int ConfigVersion = CurrentConfigVersion;

        [JsonProperty("recordingRate")]
        public int RecordingRate = DefaultRecordingRate;

        [JsonProperty("storageLimitMb")]
        public int StorageLimitMb = DefaultStorageLimitMb;

        [JsonProperty("votesToStartRecording")]
        public int VotesToStartRecording = DefaultVotesToStartRecording;

        [JsonProperty("announceRecordingStatus")]
        public bool AnnounceRecordingStatus = true;

        [JsonProperty("startRecordingOnGameStart")]
        public StartRecordingOnGameStartSettings StartRecordingOnGameStart = new StartRecordingOnGameStartSettings();

        [JsonProperty("endRecordingOnGameEnd")]
        public EndRecordingOnGameEndSettings EndRecordingOnGameEnd = new EndRecordingOnGameEndSettings();

        [JsonIgnore]
        public string FilePath { get; private set; }

        public static ReplayServerSettings Load(string legacyRootDirectory)
        {
            string filePath = ResolveConfigFilePath();
            ReplayServerSettings settings = null;
            bool shouldSave = false;

            if (!File.Exists(filePath) && TryMigrateLegacySettings(filePath, legacyRootDirectory))
            {
                shouldSave = true;
            }

            if (!File.Exists(filePath))
            {
                settings = CreateDefault(filePath);
                shouldSave = true;
                ReplayModLog.Info("Server settings file not found; creating defaults at " + filePath);
            }
            else
            {
                try
                {
                    string json = File.ReadAllText(filePath);
                    settings = JsonConvert.DeserializeObject<ReplayServerSettings>(json);
                    if (settings == null)
                    {
                        ReplayModLog.Warning("Server settings file was empty or invalid; using defaults.");
                        settings = CreateDefault(filePath);
                        shouldSave = true;
                    }
                    else
                    {
                        settings.FilePath = filePath;
                        if (HasMissingKnownFields(json))
                        {
                            shouldSave = true;
                        }
                    }
                }
                catch (Exception exception)
                {
                    ReplayModLog.Warning("Failed to load server settings; using defaults. " + exception.Message);
                    TryBackupInvalidConfig(filePath);
                    settings = CreateDefault(filePath);
                    shouldSave = true;
                }
            }

            if (settings.Validate())
            {
                shouldSave = true;
            }

            if (shouldSave)
            {
                settings.Save();
            }

            return settings;
        }

        public void Save()
        {
            if (string.IsNullOrEmpty(this.FilePath))
            {
                return;
            }

            EnsureConfigDirectory(this.FilePath);
            File.WriteAllText(this.FilePath, JsonConvert.SerializeObject(this, Formatting.Indented));
        }

        public string Describe()
        {
            return "recordingRate=" + this.RecordingRate + "hz, storageLimitMb=" + this.StorageLimitMb + ", votesToStartRecording=" + this.VotesToStartRecording + ", announceRecordingStatus=" + this.AnnounceRecordingStatus + ", startRecordingOnGameStart.enabled=" + this.StartRecordingOnGameStart.Enabled + ", startRecordingOnGameStart.minimumPlayersRequired=" + this.StartRecordingOnGameStart.MinimumPlayersRequired + ", endRecordingOnGameEnd.enabled=" + this.EndRecordingOnGameEnd.Enabled + ", endRecordingOnGameEnd.minimumReplayTimeSeconds=" + this.EndRecordingOnGameEnd.MinimumReplayTimeSeconds;
        }

        private static ReplayServerSettings CreateDefault(string filePath)
        {
            return new ReplayServerSettings
            {
                FilePath = filePath
            };
        }

        private static string ResolveConfigFilePath()
        {
            string explicitPath = GetFirstCommandLineArgument(
                "--puckReplayModConfigPath",
                "--replayModConfigPath",
                "--replayServerConfigPath");

            if (string.IsNullOrEmpty(explicitPath))
            {
                explicitPath = GetFirstEnvironmentVariable(
                    "PUCK_REPLAY_MOD_CONFIG_PATH",
                    "PUCK_REPLAY_SERVER_CONFIG_PATH");
            }

            string filePath;
            if (!string.IsNullOrEmpty(explicitPath))
            {
                filePath = explicitPath;
            }
            else
            {
                filePath = Path.Combine(ResolveConfigDirectory(), DefaultConfigFileName);
            }

            return Path.GetFullPath(filePath);
        }

        private static string ResolveConfigDirectory()
        {
            string explicitDirectory = GetFirstCommandLineArgument(
                "--puckReplayModConfigDirectory",
                "--replayModConfigDirectory",
                "--replayServerConfigDirectory");

            if (string.IsNullOrEmpty(explicitDirectory))
            {
                explicitDirectory = GetFirstEnvironmentVariable(
                    "PUCK_REPLAY_MOD_CONFIG_DIR",
                    "PUCK_REPLAY_MOD_CONFIG_DIRECTORY",
                    "PUCK_REPLAY_SERVER_CONFIG_DIR");
            }

            if (!string.IsNullOrEmpty(explicitDirectory))
            {
                return explicitDirectory;
            }

            if (Directory.Exists(DefaultConfigDirectory))
            {
                return DefaultConfigDirectory;
            }

            if (Directory.Exists(AlternateConfigDirectory))
            {
                return AlternateConfigDirectory;
            }

            return DefaultConfigDirectory;
        }

        private static string GetFirstCommandLineArgument(params string[] names)
        {
            for (int i = 0; i < names.Length; i++)
            {
                string value = CommandLineUtils.GetCommandLineArgument(names[i], null);
                if (!string.IsNullOrEmpty(value))
                {
                    return value;
                }
            }

            return null;
        }

        private static string GetFirstEnvironmentVariable(params string[] names)
        {
            for (int i = 0; i < names.Length; i++)
            {
                string value = Environment.GetEnvironmentVariable(names[i]);
                if (!string.IsNullOrEmpty(value))
                {
                    return value;
                }
            }

            return null;
        }

        private static bool TryMigrateLegacySettings(string filePath, string legacyRootDirectory)
        {
            if (string.IsNullOrEmpty(filePath) || string.IsNullOrEmpty(legacyRootDirectory))
            {
                return false;
            }

            try
            {
                string legacyPath = Path.Combine(legacyRootDirectory, LegacyConfigFileName);
                if (!File.Exists(legacyPath) || IsSamePath(filePath, legacyPath))
                {
                    return false;
                }

                EnsureConfigDirectory(filePath);
                File.Copy(legacyPath, filePath, false);
                ReplayModLog.Info("Migrated legacy server settings from " + legacyPath + " to " + filePath);
                return true;
            }
            catch (Exception exception)
            {
                ReplayModLog.Warning("Failed to migrate legacy server settings: " + exception.Message);
                return false;
            }
        }

        private static bool IsSamePath(string first, string second)
        {
            try
            {
                return string.Equals(Path.GetFullPath(first), Path.GetFullPath(second), StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        private static void EnsureConfigDirectory(string filePath)
        {
            string directory = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }
        }

        private static bool HasMissingKnownFields(string json)
        {
            try
            {
                JObject root = JObject.Parse(json);
                JToken startRecordingOnGameStart = root["startRecordingOnGameStart"];
                JToken endRecordingOnGameEnd = root["endRecordingOnGameEnd"];
                return root["configVersion"] == null ||
                    root["recordingRate"] == null ||
                    root["storageLimitMb"] == null ||
                    root["votesToStartRecording"] == null ||
                    root["announceRecordingStatus"] == null ||
                    startRecordingOnGameStart == null ||
                    startRecordingOnGameStart["enabled"] == null ||
                    startRecordingOnGameStart["minimumPlayersRequired"] == null ||
                    endRecordingOnGameEnd == null ||
                    endRecordingOnGameEnd["enabled"] == null ||
                    endRecordingOnGameEnd["minimumReplayTimeSeconds"] == null;
            }
            catch
            {
                return true;
            }
        }

        private bool Validate()
        {
            bool changed = false;

            if (this.ConfigVersion != CurrentConfigVersion)
            {
                ReplayModLog.Info("Updating server settings configVersion " + this.ConfigVersion + " to " + CurrentConfigVersion + ".");
                this.ConfigVersion = CurrentConfigVersion;
                changed = true;
            }

            if (this.RecordingRate != 30 && this.RecordingRate != 60)
            {
                ReplayModLog.Warning("Invalid server recordingRate " + this.RecordingRate + "; expected 30 or 60. Using " + DefaultRecordingRate + ".");
                this.RecordingRate = DefaultRecordingRate;
                changed = true;
            }

            if (this.StorageLimitMb < 0)
            {
                ReplayModLog.Warning("Invalid server storageLimitMb " + this.StorageLimitMb + "; using unlimited storage.");
                this.StorageLimitMb = 0;
                changed = true;
            }

            if (this.VotesToStartRecording < 1)
            {
                ReplayModLog.Warning("Invalid server votesToStartRecording " + this.VotesToStartRecording + "; using " + DefaultVotesToStartRecording + ".");
                this.VotesToStartRecording = DefaultVotesToStartRecording;
                changed = true;
            }

            if (this.StartRecordingOnGameStart == null)
            {
                this.StartRecordingOnGameStart = new StartRecordingOnGameStartSettings();
                changed = true;
            }

            if (this.StartRecordingOnGameStart.MinimumPlayersRequired < 1)
            {
                ReplayModLog.Warning("Invalid server startRecordingOnGameStart.minimumPlayersRequired " + this.StartRecordingOnGameStart.MinimumPlayersRequired + "; using " + DefaultStartRecordingOnGameStartMinimumPlayers + ".");
                this.StartRecordingOnGameStart.MinimumPlayersRequired = DefaultStartRecordingOnGameStartMinimumPlayers;
                changed = true;
            }

            if (this.EndRecordingOnGameEnd == null)
            {
                this.EndRecordingOnGameEnd = new EndRecordingOnGameEndSettings();
                changed = true;
            }

            if (this.EndRecordingOnGameEnd.MinimumReplayTimeSeconds < 0)
            {
                ReplayModLog.Warning("Invalid server endRecordingOnGameEnd.minimumReplayTimeSeconds " + this.EndRecordingOnGameEnd.MinimumReplayTimeSeconds + "; using " + DefaultEndRecordingOnGameEndMinimumReplayTimeSeconds + ".");
                this.EndRecordingOnGameEnd.MinimumReplayTimeSeconds = DefaultEndRecordingOnGameEndMinimumReplayTimeSeconds;
                changed = true;
            }

            return changed;
        }

        private static void TryBackupInvalidConfig(string filePath)
        {
            try
            {
                string directory = Path.GetDirectoryName(filePath);
                string fileName = Path.GetFileNameWithoutExtension(filePath);
                string extension = Path.GetExtension(filePath);
                string backupPath = Path.Combine(directory, fileName + ".invalid." + DateTime.UtcNow.ToString("yyyyMMdd_HHmmss") + extension);
                EnsureConfigDirectory(backupPath);
                File.Copy(filePath, backupPath, false);
                ReplayModLog.Warning("Backed up invalid server settings to " + backupPath);
            }
            catch (Exception exception)
            {
                ReplayModLog.Warning("Failed to back up invalid server settings: " + exception.Message);
            }
        }

        public sealed class StartRecordingOnGameStartSettings
        {
            [JsonProperty("enabled")]
            public bool Enabled = false;

            [JsonProperty("minimumPlayersRequired")]
            public int MinimumPlayersRequired = DefaultStartRecordingOnGameStartMinimumPlayers;
        }

        public sealed class EndRecordingOnGameEndSettings
        {
            [JsonProperty("enabled")]
            public bool Enabled = true;

            [JsonProperty("minimumReplayTimeSeconds")]
            public int MinimumReplayTimeSeconds = DefaultEndRecordingOnGameEndMinimumReplayTimeSeconds;
        }
    }
}
