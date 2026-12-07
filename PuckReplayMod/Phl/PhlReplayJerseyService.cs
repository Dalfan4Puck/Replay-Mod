using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Newtonsoft.Json.Linq;

namespace PuckReplayMod
{
    /// <summary>
    /// Downloads PHL jersey PNGs into a synthetic TRL pack and applies kits by the
    /// replay's actual Blue/Red side assignment (not home/away). Swap toggles each
    /// team's own home/away variant (never crosses kits between the two teams).
    /// </summary>
    internal sealed class PhlReplayJerseyService
    {
        internal const string PackId = "phl-replay-jerseys";
        private const string CacheFolderName = "_phl_replay_jerseys";
        private const string ProfileBackupSuffix = ".phlreplay-jersey-backup";

        private readonly PhlPuckApiClient api;
        private readonly object gate = new object();
        private readonly Queue<Action> mainThreadActions = new Queue<Action>();

        private PhlReplayJerseySession activeSession;
        private bool equipInProgress;
        private bool disposed;

        public PhlReplayJerseyService()
        {
            this.api = new PhlPuckApiClient(ReplayModConstants.PhlApiBaseUrl);
        }

        public bool IsEquipped
        {
            get { return this.activeSession != null && this.activeSession.Equipped; }
        }

        public bool CanSwap
        {
            get
            {
                return this.IsEquipped &&
                    this.activeSession.Payload != null &&
                    this.activeSession.Payload.CanVariantSwap;
            }
        }

        public bool Swapped
        {
            get { return this.activeSession != null && this.activeSession.Swapped; }
        }

        public void Dispose()
        {
            this.disposed = true;
            try
            {
                this.Restore();
            }
            catch
            {
            }

            lock (this.gate)
            {
                this.mainThreadActions.Clear();
            }
        }

        public void Tick()
        {
            while (true)
            {
                Action action = null;
                lock (this.gate)
                {
                    if (this.mainThreadActions.Count == 0)
                    {
                        break;
                    }

                    action = this.mainThreadActions.Dequeue();
                }

                try
                {
                    action();
                }
                catch (Exception exception)
                {
                    ReplayModLog.Warning("PHL jersey main-thread action failed: " + exception.Message);
                }
            }
        }

        /// <summary>
        /// Resolve kits, download PNGs, apply TRL preset, then invoke <paramref name="onComplete"/> on the main thread.
        /// Failures are non-fatal — onComplete still runs so playback can start.
        /// </summary>
        public void PrepareAndEquip(PhlLibraryEntry entry, string bearerToken, Action onComplete)
        {
            if (this.disposed)
            {
                if (onComplete != null)
                {
                    onComplete();
                }

                return;
            }

            if (entry == null || this.equipInProgress)
            {
                if (onComplete != null)
                {
                    this.Post(onComplete);
                }

                return;
            }

            this.equipInProgress = true;
            ThreadPool.QueueUserWorkItem(delegate
            {
                PhlReplayJerseyPayload payload = null;
                string prepareError = null;
                try
                {
                    payload = this.ResolvePayload(entry, bearerToken);
                    if (payload != null && payload.HasKits)
                    {
                        this.EnsureAssetsDownloaded(payload, bearerToken);
                    }
                    else
                    {
                        payload = null;
                    }
                }
                catch (Exception exception)
                {
                    prepareError = exception.Message;
                    payload = null;
                }

                PhlReplayJerseyPayload readyPayload = payload;
                string error = prepareError;
                this.Post(delegate
                {
                    this.equipInProgress = false;
                    try
                    {
                        if (readyPayload != null)
                        {
                            this.EquipOnMainThread(readyPayload, false);
                        }
                        else if (!string.IsNullOrEmpty(error))
                        {
                            ReplayModLog.Info("PHL jersey auto-equip skipped: " + error);
                        }
                    }
                    catch (Exception exception)
                    {
                        ReplayModLog.Warning("PHL jersey apply failed: " + exception.Message);
                    }

                    if (onComplete != null)
                    {
                        onComplete();
                    }
                });
            });
        }

        public void ToggleHomeAwaySwap()
        {
            if (!this.CanSwap)
            {
                return;
            }

            try
            {
                bool next = !this.activeSession.Swapped;
                this.EquipOnMainThread(this.activeSession.Payload, next);
            }
            catch (Exception exception)
            {
                ReplayModLog.Warning("PHL jersey swap failed: " + exception.Message);
            }
        }

        public void Restore()
        {
            if (this.activeSession == null || !this.activeSession.Equipped)
            {
                this.activeSession = null;
                return;
            }

            try
            {
                this.RestoreUserProfile();
            }
            catch (Exception exception)
            {
                ReplayModLog.Warning("PHL jersey restore failed: " + exception.Message);
            }
            finally
            {
                this.activeSession = null;
            }
        }

        private void EquipOnMainThread(PhlReplayJerseyPayload payload, bool swapped)
        {
            if (payload == null || !payload.HasKits)
            {
                return;
            }

            if (!PhlTrlBridge.Available)
            {
                ReplayModLog.Info("PHL jersey auto-equip skipped: Toaster Reskin Loader not available.");
                return;
            }

            this.EnsureBackup();

            // Pack files only need writing/reloading once per session; swaps just flip profile slots.
            bool packReady = payload.CachedFileByAssetId != null && payload.CachedFileByAssetId.Count > 0;
            if (packReady)
            {
                if (this.activeSession == null || !this.activeSession.Equipped)
                {
                    this.WritePackManifest(payload);
                    PhlTrlBridge.ReloadPacks();
                }
            }
            else
            {
                this.WritePackManifest(payload);
                PhlTrlBridge.ReloadPacks();
            }

            object preset = this.BuildPreset(payload, swapped);
            PhlTrlBridge.ApplyPreset(preset);
            PhlTrlBridge.RefreshWorld();
            int replayApplied = PhlTrlBridge.ApplyJerseysToReplayPlayers();

            this.activeSession = new PhlReplayJerseySession
            {
                Payload = payload,
                Swapped = swapped,
                Equipped = true
            };

            ReplayModLog.Info(
                "PHL jerseys equipped (" +
                DescribeEquip(payload, swapped) +
                ", replayPlayers=" + replayApplied +
                ").");
        }

        private static string DescribeEquip(PhlReplayJerseyPayload payload, bool swapped)
        {
            string blue = payload != null ? payload.BlueAbbrev : null;
            string red = payload != null ? payload.RedAbbrev : null;
            return (swapped ? "variant swap" : "default") +
                " Blue=" + (blue ?? "?") +
                " Red=" + (red ?? "?");
        }

        private PhlReplayJerseyPayload ResolvePayload(PhlLibraryEntry entry, string bearerToken)
        {
            if (entry == null)
            {
                return null;
            }

            // Catalog rows are schedule-only. Jerseys come from this replay, not the division kit dump.
            PhlReplayJerseyPayload payload = null;
            if (!string.IsNullOrEmpty(entry.ReplayId))
            {
                PhlReplayJerseysResponse response = this.api.GetReplayJerseys(entry.ReplayId, bearerToken);
                payload = PhlReplayJerseyPayload.FromJerseysResponse(response);
            }

            if (payload == null || !payload.HasKits)
            {
                return null;
            }

            this.FillMissingAssetUrls(payload);
            return payload.HasDownloadableAssets ? payload : null;
        }

        private void FillMissingAssetUrls(PhlReplayJerseyPayload payload)
        {
            if (payload == null)
            {
                return;
            }

            HashSet<string> needed = payload.CollectAssetIds();
            if (needed.Count == 0)
            {
                return;
            }

            foreach (string id in needed)
            {
                PhlJerseyAsset asset;
                if (!payload.TryGetAsset(id, out asset) || asset == null)
                {
                    asset = new PhlJerseyAsset
                    {
                        Id = id,
                        Type = GuessTypeFromId(id),
                        Url = BuildDefaultJerseyUrl(id)
                    };
                    payload.Assets.Add(asset);
                    continue;
                }

                if (string.IsNullOrEmpty(asset.Url))
                {
                    asset.Url = BuildDefaultJerseyUrl(id);
                }

                if (string.IsNullOrEmpty(asset.Type))
                {
                    asset.Type = GuessTypeFromId(id);
                }
            }
        }

        private void EnsureAssetsDownloaded(PhlReplayJerseyPayload payload, string bearerToken)
        {
            string cacheDir = this.GetCacheDirectory();
            Directory.CreateDirectory(cacheDir);

            HashSet<string> needed = payload.CollectAssetIds();
            foreach (string id in needed)
            {
                PhlJerseyAsset asset;
                if (!payload.TryGetAsset(id, out asset) || asset == null || string.IsNullOrEmpty(asset.Url))
                {
                    throw new InvalidOperationException("Missing jersey asset URL for " + id);
                }

                string fileName = BuildCacheFileName(asset);
                string destPath = Path.Combine(cacheDir, fileName);
                payload.CachedFileByAssetId[id] = fileName;

                if (File.Exists(destPath) && IsValidImageFile(destPath))
                {
                    if (!string.IsNullOrEmpty(asset.Sha256) && Sha256Matches(destPath, asset.Sha256))
                    {
                        continue;
                    }

                    if (string.IsNullOrEmpty(asset.Sha256) && new FileInfo(destPath).Length > 0L)
                    {
                        continue;
                    }
                }

                if (File.Exists(destPath) && !IsValidImageFile(destPath))
                {
                    try
                    {
                        File.Delete(destPath);
                    }
                    catch
                    {
                    }
                }

                this.api.DownloadToFile(asset.Url, destPath, bearerToken, null);

                if (!IsValidImageFile(destPath))
                {
                    string preview = ReadAsciiPreview(destPath, 80);
                    try
                    {
                        File.Delete(destPath);
                    }
                    catch
                    {
                    }

                    throw new InvalidOperationException(
                        "Jersey download for " + id + " was not an image (got HTML/error page?). " + preview);
                }

                if (!string.IsNullOrEmpty(asset.Sha256) && !Sha256Matches(destPath, asset.Sha256))
                {
                    try
                    {
                        File.Delete(destPath);
                    }
                    catch
                    {
                    }

                    throw new InvalidOperationException("Jersey sha256 mismatch for " + id);
                }
            }
        }

        private static bool IsValidImageFile(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return false;
            }

            try
            {
                using (FileStream stream = File.OpenRead(path))
                {
                    if (stream.Length < 8L)
                    {
                        return false;
                    }

                    byte[] header = new byte[8];
                    int read = stream.Read(header, 0, header.Length);
                    if (read < 8)
                    {
                        return false;
                    }

                    // PNG
                    if (header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E && header[3] == 0x47 &&
                        header[4] == 0x0D && header[5] == 0x0A && header[6] == 0x1A && header[7] == 0x0A)
                    {
                        return true;
                    }

                    // JPEG
                    if (header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF)
                    {
                        return true;
                    }

                    // WebP (RIFF....WEBP)
                    if (header[0] == 0x52 && header[1] == 0x49 && header[2] == 0x46 && header[3] == 0x46)
                    {
                        return true;
                    }

                    return false;
                }
            }
            catch
            {
                return false;
            }
        }

        private static string ReadAsciiPreview(string path, int maxChars)
        {
            try
            {
                using (FileStream stream = File.OpenRead(path))
                using (StreamReader reader = new StreamReader(stream, Encoding.UTF8, true, 256, true))
                {
                    char[] buffer = new char[Math.Max(16, maxChars)];
                    int read = reader.Read(buffer, 0, buffer.Length);
                    if (read <= 0)
                    {
                        return string.Empty;
                    }

                    string text = new string(buffer, 0, read).Replace('\r', ' ').Replace('\n', ' ');
                    return text.Length > maxChars ? text.Substring(0, maxChars) : text;
                }
            }
            catch
            {
                return string.Empty;
            }
        }

        private void WritePackManifest(PhlReplayJerseyPayload payload)
        {
            string cacheDir = this.GetCacheDirectory();
            Directory.CreateDirectory(cacheDir);

            JArray reskins = new JArray();
            foreach (KeyValuePair<string, string> pair in payload.CachedFileByAssetId)
            {
                PhlJerseyAsset asset;
                if (!payload.TryGetAsset(pair.Key, out asset) || asset == null)
                {
                    continue;
                }

                string type = !string.IsNullOrEmpty(asset.Type) ? asset.Type : GuessTypeFromId(pair.Key);
                reskins.Add(new JObject
                {
                    ["name"] = pair.Key,
                    ["type"] = type,
                    ["path"] = pair.Value
                });
            }

            JObject pack = new JObject
            {
                ["name"] = "PHL Replay Jerseys",
                ["unique-id"] = PackId,
                ["version"] = "1",
                ["reskins"] = reskins
            };

            File.WriteAllText(Path.Combine(cacheDir, "reskinpack.json"), pack.ToString(), Encoding.UTF8);
        }

        private object BuildPreset(PhlReplayJerseyPayload payload, bool swapped)
        {
            // Kits are assigned by the replay's actual Blue/Red side ownership.
            // Swap only flips each side's home↔away jersey variant.
            PhlTeamKit blueKit = swapped
                ? (payload.BlueAltKit ?? payload.BlueKit)
                : payload.BlueKit;
            PhlTeamKit redKit = swapped
                ? (payload.RedAltKit ?? payload.RedKit)
                : payload.RedKit;

            JObject fields = new JObject();
            this.TryAddRoleFields(fields, blueKit, "blue");
            this.TryAddRoleFields(fields, redKit, "red");
            return PhlTrlBridge.BuildPreset("PHL Replay Jerseys", fields);
        }

        private void TryAddRoleFields(JObject fields, PhlTeamKit kit, string teamPrefix)
        {
            if (kit == null)
            {
                return;
            }

            string skaterTorso = GetTextureId(kit.Skater != null ? kit.Skater.Torso : null);
            string skaterGroin = GetTextureId(kit.Skater != null ? kit.Skater.Groin : null);
            // S4 catalog only publishes skater kits. TRL goalie torso/groin slots use the same
            // jersey_torso / jersey_groin asset types, so fall back to skater textures when
            // kit.goalie is omitted (production manifests have no separate goalie block).
            string goalieTorso = GetTextureId(kit.Goalie != null ? kit.Goalie.Torso : null);
            string goalieGroin = GetTextureId(kit.Goalie != null ? kit.Goalie.Groin : null);
            if (string.IsNullOrEmpty(goalieTorso))
            {
                goalieTorso = skaterTorso;
            }

            if (string.IsNullOrEmpty(goalieGroin))
            {
                goalieGroin = skaterGroin;
            }

            this.TryAddField(fields, teamPrefix + "SkaterTorso", skaterTorso, "jersey_torso");
            this.TryAddField(fields, teamPrefix + "SkaterGroin", skaterGroin, "jersey_groin");
            this.TryAddField(fields, teamPrefix + "GoalieTorso", goalieTorso, "jersey_torso");
            this.TryAddField(fields, teamPrefix + "GoalieGroin", goalieGroin, "jersey_groin");
        }

        private void TryAddField(JObject fields, string fieldId, string assetId, string reskinType)
        {
            if (string.IsNullOrEmpty(assetId))
            {
                return;
            }

            fields[fieldId] = new JObject
            {
                ["packId"] = PackId,
                ["entryName"] = assetId,
                ["reskinType"] = reskinType,
                ["workshopId"] = 0
            };
        }

        private string GetCacheDirectory()
        {
            string local = null;
            try
            {
                local = PhlTrlBridge.LocalReskinFolder;
            }
            catch
            {
            }

            if (string.IsNullOrEmpty(local))
            {
                string root = null;
                try
                {
                    root = PhlTrlBridge.GameRootFolder;
                }
                catch
                {
                }

                if (string.IsNullOrEmpty(root))
                {
                    throw new InvalidOperationException("TRL paths are unavailable for jersey cache.");
                }

                local = Path.Combine(root, "reskinpacks");
            }

            return Path.Combine(local, CacheFolderName);
        }

        private string ProfilePath
        {
            get
            {
                return Path.Combine(PhlTrlBridge.GameRootFolder, "reskinprofiles", "ReskinProfile.json");
            }
        }

        private string BackupPath
        {
            get { return this.ProfilePath + ProfileBackupSuffix; }
        }

        private void EnsureBackup()
        {
            try
            {
                if (!File.Exists(this.BackupPath) && File.Exists(this.ProfilePath))
                {
                    File.Copy(this.ProfilePath, this.BackupPath);
                    ReplayModLog.Info("Backed up TRL profile before PHL replay jerseys.");
                }
            }
            catch (Exception exception)
            {
                ReplayModLog.Warning("Could not back up TRL profile: " + exception.Message);
            }
        }

        private void RestoreUserProfile()
        {
            if (!PhlTrlBridge.Available)
            {
                return;
            }

            if (!File.Exists(this.BackupPath))
            {
                return;
            }

            File.Copy(this.BackupPath, this.ProfilePath, true);
            File.Delete(this.BackupPath);
            PhlTrlBridge.LoadProfile();
            PhlTrlBridge.RefreshWorld();
            ReplayModLog.Info("Restored TRL profile after PHL replay jerseys.");
        }

        private void Post(Action action)
        {
            if (action == null || this.disposed)
            {
                return;
            }

            lock (this.gate)
            {
                if (this.disposed)
                {
                    return;
                }

                this.mainThreadActions.Enqueue(action);
            }
        }

        private static string GetTextureId(PhlKitTextureRef texture)
        {
            return texture != null ? texture.ResolvedId : null;
        }

        private static string BuildCacheFileName(PhlJerseyAsset asset)
        {
            string key = !string.IsNullOrEmpty(asset.Sha256) ? asset.Sha256 : asset.ResolvedId;
            return SanitizeFileName(key) + ".bin";
        }

        private static string BuildDefaultJerseyUrl(string assetId)
        {
            return ReplayModConstants.PhlApiBaseUrl.TrimEnd('/') +
                "/static/reskin_sync/assets/jerseys/" + Uri.EscapeDataString(assetId) + ".png";
        }

        private static string GuessTypeFromId(string assetId)
        {
            if (string.IsNullOrEmpty(assetId))
            {
                return "jersey_torso";
            }

            string lower = assetId.ToLowerInvariant();
            if (lower.Contains("groin"))
            {
                return "jersey_groin";
            }

            return "jersey_torso";
        }

        private static string SanitizeFileName(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return "asset";
            }

            char[] invalid = Path.GetInvalidFileNameChars();
            char[] chars = value.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                for (int j = 0; j < invalid.Length; j++)
                {
                    if (chars[i] == invalid[j])
                    {
                        chars[i] = '_';
                        break;
                    }
                }
            }

            return new string(chars);
        }

        private static bool Sha256Matches(string path, string expectedHex)
        {
            if (string.IsNullOrEmpty(expectedHex) || !File.Exists(path))
            {
                return false;
            }

            string actual;
            using (FileStream stream = File.OpenRead(path))
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(stream);
                StringBuilder builder = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++)
                {
                    builder.Append(hash[i].ToString("x2"));
                }

                actual = builder.ToString();
            }

            return string.Equals(actual, expectedHex.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        private sealed class PhlReplayJerseySession
        {
            public PhlReplayJerseyPayload Payload;
            public bool Swapped;
            public bool Equipped;
        }
    }

    internal sealed class PhlReplayJerseyPayload
    {
        public string BlueAbbrev;
        public string RedAbbrev;
        public string BlueName;
        public string RedName;
        public string BlueVariant;
        public string RedVariant;

        public PhlTeamKit BlueKit;
        public PhlTeamKit RedKit;

        /// <summary>Same team as <see cref="BlueKit"/>, opposite jersey variant.</summary>
        public PhlTeamKit BlueAltKit;

        /// <summary>Same team as <see cref="RedKit"/>, opposite jersey variant.</summary>
        public PhlTeamKit RedAltKit;

        public readonly List<PhlJerseyAsset> Assets = new List<PhlJerseyAsset>();
        public readonly Dictionary<string, string> CachedFileByAssetId =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public bool HasKits
        {
            get { return this.BlueKit != null || this.RedKit != null; }
        }

        public bool CanVariantSwap
        {
            get
            {
                return KitsDiffer(this.BlueKit, this.BlueAltKit) ||
                    KitsDiffer(this.RedKit, this.RedAltKit);
            }
        }

        public bool HasDownloadableAssets
        {
            get
            {
                HashSet<string> needed = this.CollectAssetIds();
                if (needed.Count == 0)
                {
                    return false;
                }

                foreach (string id in needed)
                {
                    PhlJerseyAsset asset;
                    if (!this.TryGetAsset(id, out asset) || asset == null || string.IsNullOrEmpty(asset.Url))
                    {
                        return false;
                    }
                }

                return true;
            }
        }

        public static PhlReplayJerseyPayload FromEntry(PhlLibraryEntry entry)
        {
            if (entry == null)
            {
                return null;
            }

            PhlReplayJerseyPayload payload = FromSideAssignments(
                entry.Blue,
                entry.Red,
                entry.Teams,
                entry.BlueKit,
                entry.RedKit,
                entry.BlueAbbrev,
                entry.RedAbbrev);
            if (payload == null)
            {
                return null;
            }

            if (entry.JerseyAssets != null)
            {
                payload.MergeAssets(entry.JerseyAssets);
            }

            return payload;
        }

        public static PhlReplayJerseyPayload FromJerseysResponse(PhlReplayJerseysResponse response)
        {
            if (response == null)
            {
                return null;
            }

            if (!string.IsNullOrEmpty(response.Error) && response.Ok == false)
            {
                return null;
            }

            PhlReplayJerseyPayload payload = FromSideAssignments(
                response.Blue,
                response.Red,
                response.Teams,
                response.BlueKit,
                response.RedKit,
                response.BlueAbbrev,
                response.RedAbbrev);
            if (payload == null)
            {
                return null;
            }

            if (response.Assets != null)
            {
                payload.MergeAssets(response.Assets);
            }

            if (response.JerseyAssets != null)
            {
                payload.MergeAssets(response.JerseyAssets);
            }

            return payload;
        }

        private static PhlReplayJerseyPayload FromSideAssignments(
            PhlReplayTeamAssignment blue,
            PhlReplayTeamAssignment red,
            IList<PhlReplayTeamAssignment> teams,
            PhlTeamKit flatBlueKit,
            PhlTeamKit flatRedKit,
            string flatBlueAbbrev,
            string flatRedAbbrev)
        {
            blue = blue ?? FindSide(teams, "Blue");
            red = red ?? FindSide(teams, "Red");

            PhlReplayJerseyPayload payload = new PhlReplayJerseyPayload();

            if (blue != null)
            {
                payload.BlueAbbrev = blue.Abbrev;
                payload.BlueName = blue.Name;
                payload.BlueVariant = blue.Variant;
                payload.BlueKit = MaterializeKit(blue);
            }
            else if (flatBlueKit != null || !string.IsNullOrEmpty(flatBlueAbbrev))
            {
                payload.BlueAbbrev = !string.IsNullOrEmpty(flatBlueAbbrev)
                    ? flatBlueAbbrev
                    : (flatBlueKit != null ? flatBlueKit.TeamAbbrev : null);
                payload.BlueVariant = flatBlueKit != null ? flatBlueKit.Variant : null;
                payload.BlueKit = flatBlueKit ?? new PhlTeamKit { TeamAbbrev = payload.BlueAbbrev };
                if (payload.BlueKit != null && string.IsNullOrEmpty(payload.BlueKit.TeamAbbrev))
                {
                    payload.BlueKit.TeamAbbrev = payload.BlueAbbrev;
                }
            }

            if (red != null)
            {
                payload.RedAbbrev = red.Abbrev;
                payload.RedName = red.Name;
                payload.RedVariant = red.Variant;
                payload.RedKit = MaterializeKit(red);
            }
            else if (flatRedKit != null || !string.IsNullOrEmpty(flatRedAbbrev))
            {
                payload.RedAbbrev = !string.IsNullOrEmpty(flatRedAbbrev)
                    ? flatRedAbbrev
                    : (flatRedKit != null ? flatRedKit.TeamAbbrev : null);
                payload.RedVariant = flatRedKit != null ? flatRedKit.Variant : null;
                payload.RedKit = flatRedKit ?? new PhlTeamKit { TeamAbbrev = payload.RedAbbrev };
                if (payload.RedKit != null && string.IsNullOrEmpty(payload.RedKit.TeamAbbrev))
                {
                    payload.RedKit.TeamAbbrev = payload.RedAbbrev;
                }
            }

            return payload.HasKits ? payload : null;
        }

        private static PhlReplayTeamAssignment FindSide(
            IList<PhlReplayTeamAssignment> teams,
            string side)
        {
            if (teams == null || string.IsNullOrEmpty(side))
            {
                return null;
            }

            for (int i = 0; i < teams.Count; i++)
            {
                PhlReplayTeamAssignment team = teams[i];
                if (team != null &&
                    string.Equals(team.Side, side, StringComparison.OrdinalIgnoreCase))
                {
                    return team;
                }
            }

            return null;
        }

        private static PhlTeamKit MaterializeKit(PhlReplayTeamAssignment assignment)
        {
            if (assignment == null)
            {
                return null;
            }

            PhlTeamKit kit = assignment.Kit;
            if (kit == null)
            {
                if (string.IsNullOrEmpty(assignment.Abbrev))
                {
                    return null;
                }

                kit = new PhlTeamKit();
            }

            if (string.IsNullOrEmpty(kit.TeamAbbrev))
            {
                kit.TeamAbbrev = assignment.Abbrev;
            }

            if (string.IsNullOrEmpty(kit.Variant))
            {
                kit.Variant = assignment.Variant;
            }

            return kit;
        }

        public void MergeAssets(IList<PhlJerseyAsset> assets)
        {
            if (assets == null)
            {
                return;
            }

            for (int i = 0; i < assets.Count; i++)
            {
                PhlJerseyAsset incoming = assets[i];
                if (incoming == null || string.IsNullOrEmpty(incoming.ResolvedId))
                {
                    continue;
                }

                PhlJerseyAsset existing;
                if (this.TryGetAsset(incoming.ResolvedId, out existing) && existing != null)
                {
                    if (string.IsNullOrEmpty(existing.Url) && !string.IsNullOrEmpty(incoming.Url))
                    {
                        existing.Url = incoming.Url;
                    }

                    if (string.IsNullOrEmpty(existing.Sha256) && !string.IsNullOrEmpty(incoming.Sha256))
                    {
                        existing.Sha256 = incoming.Sha256;
                    }

                    if (string.IsNullOrEmpty(existing.Type) && !string.IsNullOrEmpty(incoming.Type))
                    {
                        existing.Type = incoming.Type;
                    }

                    if (string.IsNullOrEmpty(existing.Name) && !string.IsNullOrEmpty(incoming.Name))
                    {
                        existing.Name = incoming.Name;
                    }

                    continue;
                }

                this.Assets.Add(incoming);
            }
        }

        public bool TryGetAsset(string id, out PhlJerseyAsset asset)
        {
            asset = null;
            if (string.IsNullOrEmpty(id))
            {
                return false;
            }

            for (int i = 0; i < this.Assets.Count; i++)
            {
                PhlJerseyAsset candidate = this.Assets[i];
                if (candidate != null &&
                    string.Equals(candidate.ResolvedId, id, StringComparison.OrdinalIgnoreCase))
                {
                    asset = candidate;
                    return true;
                }
            }

            return false;
        }

        public HashSet<string> CollectAssetIds()
        {
            HashSet<string> ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            AddKitIds(ids, this.BlueKit);
            AddKitIds(ids, this.RedKit);
            AddKitIds(ids, this.BlueAltKit);
            AddKitIds(ids, this.RedAltKit);
            return ids;
        }

        private static bool KitsDiffer(PhlTeamKit a, PhlTeamKit b)
        {
            if (a == null || b == null)
            {
                return false;
            }

            string aTorso = GetRoleTorsoId(a.Skater);
            string bTorso = GetRoleTorsoId(b.Skater);
            if (string.IsNullOrEmpty(aTorso) || string.IsNullOrEmpty(bTorso))
            {
                return false;
            }

            return !string.Equals(aTorso, bTorso, StringComparison.OrdinalIgnoreCase);
        }

        private static string GetRoleTorsoId(PhlKitRoleTextures role)
        {
            return role != null && role.Torso != null ? role.Torso.ResolvedId : null;
        }

        private static void AddKitIds(HashSet<string> ids, PhlTeamKit kit)
        {
            if (kit == null)
            {
                return;
            }

            AddRoleIds(ids, kit.Skater);
            AddRoleIds(ids, kit.Goalie);
        }

        private static void AddRoleIds(HashSet<string> ids, PhlKitRoleTextures role)
        {
            if (role == null)
            {
                return;
            }

            string torso = role.Torso != null ? role.Torso.ResolvedId : null;
            string groin = role.Groin != null ? role.Groin.ResolvedId : null;
            if (!string.IsNullOrEmpty(torso))
            {
                ids.Add(torso);
            }

            if (!string.IsNullOrEmpty(groin))
            {
                ids.Add(groin);
            }
        }
    }
}
