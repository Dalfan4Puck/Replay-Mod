using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using UnityEngine;

namespace PuckReplayMod
{
    public class ReplayStorageService
    {
        private const string DefaultStorageDirectoryName = "PuckReplayMod";

        public string RootDirectory { get; private set; }

        public string ReplaysDirectory { get; private set; }

        public string SummariesDirectory { get; private set; }

        public string TempDirectory { get; private set; }

        public string ImportsDirectory { get; private set; }

        public string ExportsDirectory { get; private set; }

        private readonly object saveLock = new object();

        public void Initialize()
        {
            this.Initialize(Path.Combine(Application.persistentDataPath, DefaultStorageDirectoryName));
        }

        public void Initialize(ReplayRuntimeMode runtimeMode)
        {
            if (runtimeMode == ReplayRuntimeMode.DedicatedServer)
            {
                this.Initialize(ResolveServerStorageRootDirectory());
                return;
            }

            this.Initialize();
        }

        public void Initialize(string rootDirectory)
        {
            this.RootDirectory = Path.GetFullPath(rootDirectory);
            this.ReplaysDirectory = Path.Combine(this.RootDirectory, "Replays");
            this.SummariesDirectory = Path.Combine(this.RootDirectory, "Summaries");
            this.TempDirectory = Path.Combine(this.RootDirectory, "Temp");
            this.ImportsDirectory = Path.Combine(this.RootDirectory, "Imports");
            this.ExportsDirectory = Path.Combine(this.RootDirectory, "Exports");

            Directory.CreateDirectory(this.RootDirectory);
            Directory.CreateDirectory(this.ReplaysDirectory);
            Directory.CreateDirectory(this.SummariesDirectory);
            Directory.CreateDirectory(this.TempDirectory);
            Directory.CreateDirectory(this.ImportsDirectory);
            Directory.CreateDirectory(this.ExportsDirectory);
            ReplayModLog.Info("Replay storage initialized at " + this.RootDirectory);
        }

        private static string ResolveServerStorageRootDirectory()
        {
            string explicitPath = GetFirstCommandLineArgument(
                "--puckReplayModStoragePath",
                "--puckReplayModStorageDirectory",
                "--replayModStoragePath",
                "--replayServerStoragePath");

            if (string.IsNullOrEmpty(explicitPath))
            {
                explicitPath = GetFirstEnvironmentVariable(
                    "PUCK_REPLAY_MOD_STORAGE_PATH",
                    "PUCK_REPLAY_MOD_STORAGE_DIR",
                    "PUCK_REPLAY_SERVER_STORAGE_PATH");
            }

            if (!string.IsNullOrEmpty(explicitPath))
            {
                return explicitPath;
            }

            return Path.Combine(Path.GetFullPath("."), DefaultStorageDirectoryName);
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

        public string SaveReplay(ReplaySessionData session)
        {
            ReplaySaveResult result = this.SaveReplayCore(session, 0, 0);
            if (!result.Success)
            {
                throw new IOException(result.ErrorMessage);
            }

            ReplayModLog.Info("Saved replay: " + result.FilePath + " (" + result.SizeBytes + " bytes).");
            return result.FilePath;
        }

        public Task<ReplaySaveResult> SaveReplayAsync(ReplaySessionData session, int minimumLengthSeconds, int storageLimitMb)
        {
            return Task.Run(delegate
            {
                lock (this.saveLock)
                {
                    return this.SaveReplayCore(session, minimumLengthSeconds, storageLimitMb);
                }
            });
        }

        public Task<ReplaySaveResult> SaveChunkedReplayAsync(ReplaySessionData session, int compressionMode, int encodingMode, int minimumLengthSeconds, int storageLimitMb, string recordingSource = ReplayModConstants.RecordingSourceRecording)
        {
            return Task.Run(delegate
            {
                lock (this.saveLock)
                {
                    return this.SaveChunkedReplayCore(session, compressionMode, encodingMode, minimumLengthSeconds, storageLimitMb, recordingSource);
                }
            });
        }

        public ReplayChunkedRecordingWriter CreateChunkedRecordingWriter()
        {
            return this.CreateChunkedRecordingWriter(null);
        }

        public ReplayChunkedRecordingWriter CreateChunkedRecordingWriter(ReplayHeaderDto header)
        {
            return this.CreateChunkedRecordingWriter(header, ReplayBinarySerializer.ChunkCompressionNone);
        }

        public ReplayChunkedRecordingWriter CreateChunkedRecordingWriter(ReplayHeaderDto header, int compressionMode)
        {
            return this.CreateChunkedRecordingWriter(header, compressionMode, ReplayBinarySerializer.ChunkEncodingRawEvents);
        }

        public ReplayChunkedRecordingWriter CreateChunkedRecordingWriter(ReplayHeaderDto header, int compressionMode, int encodingMode)
        {
            string tempName = "recording_" + DateTime.UtcNow.ToString("yyyyMMdd_HHmmss") + "_" + Guid.NewGuid().ToString("N") + ".chunks.tmp";
            return new ReplayChunkedRecordingWriter(Path.Combine(this.TempDirectory, tempName), header, compressionMode, encodingMode);
        }

        public Task<ReplaySaveResult> FinalizeChunkedReplayAsync(ReplayChunkedRecordingWriter writer, ReplayHeaderDto header, int minimumLengthSeconds, int storageLimitMb, string recordingSource = ReplayModConstants.RecordingSourceRecording)
        {
            return Task.Run(delegate
            {
                lock (this.saveLock)
                {
                    return this.FinalizeChunkedReplayCore(writer, header, minimumLengthSeconds, storageLimitMb, recordingSource);
                }
            });
        }

        private ReplaySaveResult SaveReplayCore(ReplaySessionData session, int minimumLengthSeconds, int storageLimitMb)
        {
            Stopwatch stopwatch = Stopwatch.StartNew();
            string stamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss");
            string finalPath = Path.Combine(this.ReplaysDirectory, "replay_" + stamp + ReplayModConstants.ReplayFileExtension);
            string tempPath = Path.Combine(this.TempDirectory, Path.GetFileName(finalPath) + ".tmp");

            if (File.Exists(finalPath))
            {
                File.Delete(finalPath);
            }

            try
            {
                ReplayBinarySerializer.Save(tempPath, session);
                File.Move(tempPath, finalPath);
                new ReplayFileReader().ReadSummary(finalPath, this.SummariesDirectory);

                if (minimumLengthSeconds > 0)
                {
                    this.CleanupShortReplays(minimumLengthSeconds);
                }

                if (storageLimitMb > 0)
                {
                    this.CleanupOldReplays(storageLimitMb);
                }

                FileInfo file = new FileInfo(finalPath);
                stopwatch.Stop();
                return new ReplaySaveResult
                {
                    Success = true,
                    FilePath = finalPath,
                    SizeBytes = file.Length,
                    ElapsedMilliseconds = stopwatch.ElapsedMilliseconds
                };
            }
            catch (Exception exception)
            {
                try
                {
                    if (File.Exists(tempPath))
                    {
                        File.Delete(tempPath);
                    }
                }
                catch
                {
                }

                stopwatch.Stop();
                return new ReplaySaveResult
                {
                    Success = false,
                    FilePath = finalPath,
                    ErrorMessage = exception.Message,
                    ElapsedMilliseconds = stopwatch.ElapsedMilliseconds
                };
            }
        }

        private ReplaySaveResult SaveChunkedReplayCore(ReplaySessionData session, int compressionMode, int encodingMode, int minimumLengthSeconds, int storageLimitMb, string recordingSource)
        {
            Stopwatch stopwatch = Stopwatch.StartNew();
            ReplayHeaderDto header = session != null ? session.Header : null;
            string stamp = header != null && header.StartedUtcTicks > 0L
                ? new DateTime(header.StartedUtcTicks, DateTimeKind.Utc).ToString("yyyyMMdd_HHmmss")
                : DateTime.UtcNow.ToString("yyyyMMdd_HHmmss");
            string normalizedRecordingSource = NormalizeRecordingSource(recordingSource);
            string filePrefix = GetReplayFilePrefix(normalizedRecordingSource);
            string finalPath = this.GetUniqueFilePath(this.ReplaysDirectory, filePrefix + stamp + ReplayModConstants.ReplayFileExtension);
            ReplayChunkedRecordingWriter writer = null;

            try
            {
                if (session == null || header == null)
                {
                    throw new InvalidOperationException("Replay session is missing.");
                }

                writer = this.CreateChunkedRecordingWriter(header, compressionMode, encodingMode);
                if (session.Keyframes != null)
                {
                    for (int i = 0; i < session.Keyframes.Count; i++)
                    {
                        ReplayKeyframeDto keyframe = session.Keyframes[i];
                        if (keyframe != null && keyframe.Snapshot != null)
                        {
                            writer.AddKeyframe(keyframe.Tick, keyframe.Snapshot);
                        }
                    }
                }

                if (session.Events != null)
                {
                    for (int i = 0; i < session.Events.Count; i++)
                    {
                        writer.AppendEvent(session.Events[i]);
                    }
                }

                List<ReplayEventDto> timelineSourceEvents = writer.GetTimelineSourceEvents();
                ReplayStorageProfileSummary storageProfile = writer.GetStorageProfile();
                writer.Complete(finalPath, header);
                writer = null;
                this.WriteFinalizeSummary(finalPath, header, normalizedRecordingSource, timelineSourceEvents, storageProfile);

                if (minimumLengthSeconds > 0)
                {
                    this.CleanupShortReplays(minimumLengthSeconds);
                }

                if (storageLimitMb > 0)
                {
                    this.CleanupOldReplays(storageLimitMb);
                }

                FileInfo file = new FileInfo(finalPath);
                stopwatch.Stop();
                return new ReplaySaveResult
                {
                    Success = true,
                    FilePath = finalPath,
                    SizeBytes = file.Length,
                    ElapsedMilliseconds = stopwatch.ElapsedMilliseconds
                };
            }
            catch (Exception exception)
            {
                try
                {
                    if (writer != null)
                    {
                        writer.Abort();
                    }
                }
                catch
                {
                }

                try
                {
                    if (File.Exists(finalPath))
                    {
                        File.Delete(finalPath);
                    }
                }
                catch
                {
                }

                stopwatch.Stop();
                return new ReplaySaveResult
                {
                    Success = false,
                    FilePath = finalPath,
                    ErrorMessage = exception.Message,
                    ElapsedMilliseconds = stopwatch.ElapsedMilliseconds
                };
            }
        }

        private ReplaySaveResult FinalizeChunkedReplayCore(ReplayChunkedRecordingWriter writer, ReplayHeaderDto header, int minimumLengthSeconds, int storageLimitMb, string recordingSource)
        {
            Stopwatch stopwatch = Stopwatch.StartNew();
            string stamp = header != null && header.StartedUtcTicks > 0L
                ? new DateTime(header.StartedUtcTicks, DateTimeKind.Utc).ToString("yyyyMMdd_HHmmss")
                : DateTime.UtcNow.ToString("yyyyMMdd_HHmmss");
            string normalizedRecordingSource = NormalizeRecordingSource(recordingSource);
            string finalPath = this.GetUniqueFilePath(this.ReplaysDirectory, GetReplayFilePrefix(normalizedRecordingSource) + stamp + ReplayModConstants.ReplayFileExtension);

            try
            {
                if (writer == null)
                {
                    throw new InvalidOperationException("Replay chunk writer is missing.");
                }

                // Capture timeline/profile before Complete disposes the writer. Avoids a full-file
                // Load+decode during GameOver (the previous multi-second CPU spike).
                List<ReplayEventDto> timelineSourceEvents = writer.GetTimelineSourceEvents();
                ReplayStorageProfileSummary storageProfile = writer.GetStorageProfile();
                writer.Complete(finalPath, header);
                this.WriteFinalizeSummary(finalPath, header, normalizedRecordingSource, timelineSourceEvents, storageProfile);

                if (minimumLengthSeconds > 0)
                {
                    this.CleanupShortReplays(minimumLengthSeconds);
                }

                if (storageLimitMb > 0)
                {
                    this.CleanupOldReplays(storageLimitMb);
                }

                FileInfo file = new FileInfo(finalPath);
                stopwatch.Stop();
                ReplayModLog.Info(
                    "Saved chunked replay: " + file.Name + " (" + file.Length + " bytes, " +
                    stopwatch.ElapsedMilliseconds + " ms, source=" + normalizedRecordingSource + ").");
                return new ReplaySaveResult
                {
                    Success = true,
                    FilePath = finalPath,
                    SizeBytes = file.Length,
                    ElapsedMilliseconds = stopwatch.ElapsedMilliseconds
                };
            }
            catch (Exception exception)
            {
                try
                {
                    if (writer != null)
                    {
                        writer.Abort();
                    }
                }
                catch
                {
                }

                try
                {
                    if (File.Exists(finalPath))
                    {
                        File.Delete(finalPath);
                    }
                }
                catch
                {
                }

                stopwatch.Stop();
                return new ReplaySaveResult
                {
                    Success = false,
                    FilePath = finalPath,
                    ErrorMessage = exception.Message,
                    ElapsedMilliseconds = stopwatch.ElapsedMilliseconds
                };
            }
        }

        private void WriteFinalizeSummary(
            string finalPath,
            ReplayHeaderDto header,
            string recordingSource,
            List<ReplayEventDto> timelineSourceEvents,
            ReplayStorageProfileSummary storageProfile)
        {
            try
            {
                FileInfo file = new FileInfo(finalPath);
                int goalCount;
                int markerCount;
                List<ReplayGameSegmentSummary> gameSegments;
                ReplaySessionData timelineSession = new ReplaySessionData
                {
                    Header = header ?? new ReplayHeaderDto(),
                    Events = timelineSourceEvents ?? new List<ReplayEventDto>()
                };
                List<ReplayTimelineEntrySummary> timelineEvents = ReplayTimelineIndexBuilder.Build(
                    timelineSession,
                    out goalCount,
                    out markerCount,
                    out gameSegments);
                storageProfile = storageProfile ?? new ReplayStorageProfileSummary();

                ReplayFileSummary summary = new ReplayFileSummary
                {
                    FilePath = finalPath,
                    FileName = file.Name,
                    SizeBytes = file.Length,
                    FileCreatedUtcTicks = file.CreationTimeUtc.Ticks,
                    LastWriteUtc = file.LastWriteTimeUtc,
                    ServerName = header != null ? header.ServerName : string.Empty,
                    DisplayName = string.Empty,
                    RecordedBy = header != null ? header.RecordedBy : string.Empty,
                    ReplayMagic = header != null ? header.Magic : ReplayModConstants.ReplayMagic,
                    ReplayFormatVersion = header != null ? header.FormatVersion : ReplayModConstants.ReplayDtoFormatVersion,
                    ReplayContainerFormat = ReplayModConstants.ReplayBinaryMagic,
                    ReplayContainerVersion = ReplayModConstants.ReplayBinaryFormatVersion,
                    ModVersion = header != null ? header.ModVersion : ReplayModConstants.ModVersion,
                    GameVersion = header != null ? header.GameVersion : string.Empty,
                    StartedUtcTicks = header != null ? header.StartedUtcTicks : 0L,
                    EndedUtcTicks = header != null ? header.EndedUtcTicks : 0L,
                    TickRate = header != null ? header.TickRate : 0,
                    TotalTicks = header != null ? header.TotalTicks : 0,
                    EventCount = header != null ? header.EventCount : 0,
                    HasScoreboard = header != null && header.HasScoreboard,
                    HasChat = header != null && header.HasChat,
                    HasMarkers = header != null && header.HasMarkers,
                    HasGoals = goalCount > 0,
                    GoalCount = goalCount,
                    MarkerCount = markerCount,
                    TimelineEvents = timelineEvents,
                    GameSegments = gameSegments,
                    IsFavorite = false,
                    IsImported = false,
                    ImportedUtcTicks = 0L,
                    RecordingSource = recordingSource,
                    CompressionProfile = storageProfile.CompressionProfile,
                    ChunkCount = storageProfile.ChunkCount,
                    CompressedChunkCount = storageProfile.CompressedChunkCount,
                    DeltaEncodedChunkCount = storageProfile.DeltaEncodedChunkCount,
                    StoredPayloadBytes = storageProfile.StoredPayloadBytes,
                    UncompressedPayloadBytes = storageProfile.UncompressedPayloadBytes,
                    IsMetadataComplete = true,
                    SummaryCacheVersion = ReplayModConstants.ReplaySummaryCacheVersion,
                    SummaryGeneratedUtcTicks = DateTime.UtcNow.Ticks,
                    SummaryGeneratedByModVersion = ReplayModConstants.ModVersion
                };

                new ReplayFileReader().WriteSummaryCache(summary, this.SummariesDirectory);
            }
            catch (Exception exception)
            {
                ReplayModLog.Warning("Failed to write lightweight finalize summary for " + finalPath + ": " + exception.Message);
            }
        }

        private static string NormalizeRecordingSource(string recordingSource)
        {
            if (string.Equals(recordingSource, ReplayModConstants.RecordingSourceInstantReplay, StringComparison.OrdinalIgnoreCase))
            {
                return ReplayModConstants.RecordingSourceInstantReplay;
            }

            if (string.Equals(recordingSource, ReplayModConstants.RecordingSourceServerReplay, StringComparison.OrdinalIgnoreCase))
            {
                return ReplayModConstants.RecordingSourceServerReplay;
            }

            return ReplayModConstants.RecordingSourceRecording;
        }

        private static string GetReplayFilePrefix(string recordingSource)
        {
            if (string.Equals(recordingSource, ReplayModConstants.RecordingSourceInstantReplay, StringComparison.OrdinalIgnoreCase))
            {
                return "instant_replay_";
            }

            if (string.Equals(recordingSource, ReplayModConstants.RecordingSourceServerReplay, StringComparison.OrdinalIgnoreCase))
            {
                return "server_replay_";
            }

            return "replay_";
        }

        public List<ReplayRecoveryCandidate> GetRecoverableRecordings()
        {
            List<ReplayRecoveryCandidate> candidates = new List<ReplayRecoveryCandidate>();
            if (string.IsNullOrEmpty(this.TempDirectory) || !Directory.Exists(this.TempDirectory))
            {
                return candidates;
            }

            FileInfo[] files = new DirectoryInfo(this.TempDirectory).GetFiles("*.chunks.tmp");
            foreach (FileInfo file in files)
            {
                ReplayRecoveryCandidate candidate;
                List<ReplayRecoveryChunk> chunks;
                ReplayRecoveryManifest manifest;
                if (this.TryReadRecoveryCandidate(file, out candidate, out chunks, out manifest))
                {
                    candidates.Add(candidate);
                }
            }

            return candidates
                .OrderByDescending(candidate => candidate.CreatedUtcTicks)
                .ToList();
        }

        public ReplayRecoveryResult RecoverUnfinishedRecordings()
        {
            ReplayRecoveryResult result = new ReplayRecoveryResult();
            if (string.IsNullOrEmpty(this.TempDirectory) || !Directory.Exists(this.TempDirectory))
            {
                return result;
            }

            FileInfo[] files = new DirectoryInfo(this.TempDirectory).GetFiles("*.chunks.tmp");
            result.FoundCount = files.Length;
            foreach (FileInfo file in files)
            {
                try
                {
                    string recoveredPath = this.RecoverUnfinishedRecording(file);
                    result.RecoveredCount++;
                    result.RecoveredFiles.Add(recoveredPath);
                }
                catch (Exception exception)
                {
                    result.FailedCount++;
                    result.Errors.Add(file.Name + ": " + exception.Message);
                    ReplayModLog.Warning("Failed to recover unfinished replay " + file.FullName + ": " + exception.Message);
                }
            }

            return result;
        }

        public ReplayRecoveryResult DiscardUnfinishedRecordings()
        {
            ReplayRecoveryResult result = new ReplayRecoveryResult();
            if (string.IsNullOrEmpty(this.TempDirectory) || !Directory.Exists(this.TempDirectory))
            {
                return result;
            }

            FileInfo[] files = new DirectoryInfo(this.TempDirectory).GetFiles("*.chunks.tmp");
            result.FoundCount = files.Length;
            foreach (FileInfo file in files)
            {
                try
                {
                    file.Delete();
                    string manifestPath = GetRecoveryManifestPath(file.FullName);
                    if (File.Exists(manifestPath))
                    {
                        File.Delete(manifestPath);
                    }

                    result.DiscardedCount++;
                }
                catch (Exception exception)
                {
                    result.FailedCount++;
                    result.Errors.Add(file.Name + ": " + exception.Message);
                }
            }

            return result;
        }

        private string RecoverUnfinishedRecording(FileInfo file)
        {
            ReplayRecoveryCandidate candidate;
            List<ReplayRecoveryChunk> chunks;
            ReplayRecoveryManifest manifest;
            if (!this.TryReadRecoveryCandidate(file, out candidate, out chunks, out manifest))
            {
                throw new InvalidDataException("No complete replay chunks were found.");
            }

            DateTime startTime = candidate.CreatedUtcTicks > 0L
                ? new DateTime(candidate.CreatedUtcTicks, DateTimeKind.Utc)
                : file.CreationTimeUtc;
            string finalPath = this.GetUniqueFilePath(this.ReplaysDirectory, "replay_" + startTime.ToString("yyyyMMdd_HHmmss") + "_recovered" + ReplayModConstants.ReplayFileExtension);
            int containerVersion = manifest != null && manifest.ContainerVersion > 0
                ? manifest.ContainerVersion
                : ReplayModConstants.ReplayBinaryFormatVersion;
            ReplayHeaderDto header = this.BuildRecoveredHeader(candidate, manifest, chunks, containerVersion);

            Directory.CreateDirectory(this.ReplaysDirectory);
            using (FileStream source = File.Open(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (FileStream finalStream = File.Create(finalPath))
            using (BinaryWriter finalWriter = new BinaryWriter(finalStream))
            {
                ReplayBinarySerializer.WritePrelude(finalWriter, containerVersion);
                ReplayBinarySerializer.WriteHeaderTo(finalWriter, header);

                byte[] buffer = new byte[128 * 1024];
                for (int i = 0; i < chunks.Count; i++)
                {
                    ReplayRecoveryChunk chunk = chunks[i];
                    chunk.FinalOffset = finalStream.Position;
                    source.Seek(chunk.TempOffset, SeekOrigin.Begin);
                    CopyBytes(source, finalStream, chunk.Length, buffer);
                }

                long indexOffset = finalStream.Position;
                ReplayBinarySerializer.WriteFourCharacterCode(finalWriter, ReplayBinarySerializer.IndexMagic);
                finalWriter.Write(chunks.Count);
                for (int i = 0; i < chunks.Count; i++)
                {
                    ReplayRecoveryChunk chunk = chunks[i];
                    finalWriter.Write(chunk.FirstTick);
                    finalWriter.Write(chunk.LastTick);
                    finalWriter.Write(chunk.EventCount);
                    finalWriter.Write(chunk.FinalOffset);
                    finalWriter.Write(chunk.Length);
                    finalWriter.Write(chunk.CompressionMode);
                    finalWriter.Write(chunk.EncodingMode);
                    finalWriter.Write(chunk.StoredLength);
                    finalWriter.Write(chunk.UncompressedLength);
                    finalWriter.Write(chunk.Checksum);
                }

                ReplayBinarySerializer.WriteFourCharacterCode(finalWriter, ReplayBinarySerializer.FooterMagic);
                finalWriter.Write(indexOffset);
                finalWriter.Write(chunks.Count);
            }

            new ReplayFileReader().ReadSummary(finalPath, this.SummariesDirectory);
            file.Delete();
            string manifestPath = GetRecoveryManifestPath(file.FullName);
            if (File.Exists(manifestPath))
            {
                File.Delete(manifestPath);
            }

            ReplayModLog.Info("Recovered unfinished replay: " + finalPath);
            return finalPath;
        }

        public void CleanupOldReplays(int storageLimitMb)
        {
            if (storageLimitMb <= 0 || !Directory.Exists(this.ReplaysDirectory))
            {
                return;
            }

            FileInfo[] files = new DirectoryInfo(this.ReplaysDirectory)
                .GetFiles("*" + ReplayModConstants.ReplayFileExtension)
                .OrderBy(file => file.CreationTimeUtc)
                .ToArray();

            long limitBytes = (long)storageLimitMb * 1024L * 1024L;
            long totalBytes = files.Sum(file => file.Length);
            foreach (FileInfo file in files)
            {
                if (totalBytes <= limitBytes)
                {
                    return;
                }

                try
                {
                    long length = file.Length;
                    this.DeleteReplayFile(file);
                    totalBytes -= length;
                    ReplayModLog.Info("Deleted old replay to enforce storage limit: " + file.FullName);
                }
                catch (Exception e)
                {
                    ReplayModLog.Warning("Failed to delete old replay " + file.FullName + ": " + e.Message);
                }
            }
        }

        public int CleanupShortReplays(int minimumLengthSeconds)
        {
            if (minimumLengthSeconds <= 0 || !Directory.Exists(this.ReplaysDirectory))
            {
                return 0;
            }

            int deletedCount = 0;
            FileInfo[] files = new DirectoryInfo(this.ReplaysDirectory)
                .GetFiles("*" + ReplayModConstants.ReplayFileExtension)
                .ToArray();

            foreach (FileInfo file in files)
            {
                try
                {
                    if (!this.IsReplayShorterThan(file.FullName, minimumLengthSeconds))
                    {
                        continue;
                    }

                    this.DeleteReplayFile(file);
                    deletedCount++;
                    ReplayModLog.Info("Deleted short replay: " + file.FullName);
                }
                catch (Exception e)
                {
                    ReplayModLog.Warning("Failed to check short replay cleanup for " + file.FullName + ": " + e.Message);
                }
            }

            return deletedCount;
        }

        public void DeleteReplay(string filePath)
        {
            FileInfo file = this.GetValidatedReplayFile(filePath, false);
            if (!file.Exists)
            {
                this.DeleteReplaySummary(filePath);
                return;
            }

            this.DeleteReplayFile(file);
            ReplayModLog.Info("Deleted replay: " + file.FullName);
        }

        public void SetReplayDisplayName(string filePath, string displayName)
        {
            FileInfo file = this.GetValidatedReplayFile(filePath, true);
            ReplaySummaryCache cache = this.ReadOrCreateSummaryCache(file);
            cache.DisplayName = (displayName ?? string.Empty).Trim();
            this.WriteSummaryCache(file.FullName, cache);
            ReplayModLog.Info("Updated replay name: " + filePath);
        }

        public void SetReplayFavorite(string filePath, bool isFavorite)
        {
            FileInfo file = this.GetValidatedReplayFile(filePath, true);
            ReplaySummaryCache cache = this.ReadOrCreateSummaryCache(file);
            cache.IsFavorite = isFavorite;
            this.WriteSummaryCache(file.FullName, cache);
            ReplayModLog.Info((isFavorite ? "Favorited replay: " : "Unfavorited replay: ") + filePath);
        }

        public ReplayOptimizationResult OptimizeReplay(string filePath)
        {
            return this.OptimizeReplay(filePath, null, CancellationToken.None);
        }

        public ReplayOptimizationResult OptimizeReplay(string filePath, Action<ReplayOptimizationProgress> progress)
        {
            return this.OptimizeReplay(filePath, progress, CancellationToken.None);
        }

        public ReplayOptimizationResult OptimizeReplay(string filePath, Action<ReplayOptimizationProgress> progress, CancellationToken cancellationToken)
        {
            FileInfo file = this.GetValidatedReplayFile(filePath, true);
            lock (this.saveLock)
            {
                ReplayOptimizationResult result;
                try
                {
                    result = this.OptimizeReplayFile(file, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    result = new ReplayOptimizationResult
                    {
                        FoundCount = 1,
                        SkippedCount = 1,
                        Canceled = true,
                        OriginalBytes = file.Length,
                        OptimizedBytes = file.Length
                    };
                }

                this.ReportOptimizationProgress(progress, 1, 1, result, file.Name, result.Canceled ? "Replay optimization canceled." : (result.OptimizedCount > 0 ? "Optimized replay." : "Replay already optimized."));
                return result;
            }
        }

        public ReplayOptimizationResult OptimizeAllReplays()
        {
            return this.OptimizeAllReplays(null, CancellationToken.None);
        }

        public ReplayOptimizationResult OptimizeAllReplays(Action<ReplayOptimizationProgress> progress)
        {
            return this.OptimizeAllReplays(progress, CancellationToken.None);
        }

        public ReplayOptimizationResult OptimizeAllReplays(Action<ReplayOptimizationProgress> progress, CancellationToken cancellationToken)
        {
            ReplayOptimizationResult result = new ReplayOptimizationResult();
            if (!Directory.Exists(this.ReplaysDirectory))
            {
                this.ReportOptimizationProgress(progress, 0, 0, result, string.Empty, "No replay files found.");
                return result;
            }

            FileInfo[] files = new DirectoryInfo(this.ReplaysDirectory)
                .GetFiles("*" + ReplayModConstants.ReplayFileExtension)
                .OrderByDescending(file => file.LastWriteTimeUtc)
                .ToArray();
            result.FoundCount = files.Length;

            lock (this.saveLock)
            {
                this.ReportOptimizationProgress(progress, files.Length, 0, result, string.Empty, "Preparing replay optimization...");
                for (int i = 0; i < files.Length; i++)
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        result.Canceled = true;
                        this.ReportOptimizationProgress(progress, files.Length, i, result, files[i].Name, "Replay optimization canceled.");
                        break;
                    }

                    this.ReportOptimizationProgress(progress, files.Length, i, result, files[i].Name, "Optimizing " + files[i].Name + "...");
                    try
                    {
                        ReplayOptimizationResult fileResult = this.OptimizeReplayFile(files[i], cancellationToken);
                        result.OptimizedCount += fileResult.OptimizedCount;
                        result.SkippedCount += fileResult.SkippedCount;
                        result.OriginalBytes += fileResult.OriginalBytes;
                        result.OptimizedBytes += fileResult.OptimizedBytes > 0L ? fileResult.OptimizedBytes : fileResult.OriginalBytes;
                    }
                    catch (OperationCanceledException)
                    {
                        result.Canceled = true;
                        result.SkippedCount++;
                        result.OriginalBytes += files[i].Length;
                        result.OptimizedBytes += files[i].Length;
                        this.ReportOptimizationProgress(progress, files.Length, i + 1, result, files[i].Name, "Replay optimization canceled.");
                        break;
                    }
                    catch (Exception exception)
                    {
                        result.FailedCount++;
                        result.Errors.Add(files[i].Name + ": " + exception.Message);
                        ReplayModLog.Warning("Failed to optimize replay " + files[i].FullName + ": " + exception.Message);
                    }

                    this.ReportOptimizationProgress(progress, files.Length, i + 1, result, files[i].Name, "Processed " + files[i].Name + ".");
                }
            }

            return result;
        }

        private ReplayOptimizationResult OptimizeReplayFile(FileInfo file, CancellationToken cancellationToken)
        {
            ReplayOptimizationResult result = new ReplayOptimizationResult
            {
                FoundCount = 1,
                OriginalBytes = file.Length
            };

            cancellationToken.ThrowIfCancellationRequested();
            if (this.IsReplayMarkedOptimized(file))
            {
                result.SkippedCount = 1;
                result.OptimizedBytes = file.Length;
                ReplayModLog.Info("Replay optimization skipped because it is already marked optimized: " + file.FullName);
                return result;
            }

            ReplayChunkedFileIndex index;
            cancellationToken.ThrowIfCancellationRequested();
            if (!ReplayBinarySerializer.IsBinaryReplay(file.FullName) || !ReplayBinarySerializer.TryReadChunkedIndex(file.FullName, out index))
            {
                result.SkippedCount = 1;
                result.OptimizedBytes = file.Length;
                return result;
            }

            string tempPath = Path.Combine(this.TempDirectory, Path.GetFileNameWithoutExtension(file.Name) + "_" + Guid.NewGuid().ToString("N") + ".opt.tmp");
            try
            {
                ReplayOptimizationResult optimized = ReplayBinarySerializer.OptimizeChunkedFile(file.FullName, tempPath, System.IO.Compression.CompressionLevel.Optimal, true, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                FileInfo tempFile = new FileInfo(tempPath);
                result.OptimizedBytes = tempFile.Exists ? tempFile.Length : optimized.OptimizedBytes;
                if (result.OptimizedBytes > 0L && result.OptimizedBytes < result.OriginalBytes)
                {
                    this.ReplaceReplayFile(tempPath, file.FullName);
                    result.OptimizedCount = 1;
                    this.MarkReplayOptimized(file.FullName);
                    ReplayModLog.Info("Optimized replay: " + file.FullName + " (" + result.OriginalBytes + " -> " + result.OptimizedBytes + " bytes)");
                }
                else
                {
                    result.SkippedCount = 1;
                    this.DeleteFileIfExists(tempPath);
                    result.OptimizedBytes = result.OriginalBytes;
                    this.MarkReplayOptimized(file.FullName);
                    ReplayModLog.Info("Replay optimization skipped because it was already at its best known size: " + file.FullName);
                }

                return result;
            }
            catch
            {
                this.DeleteFileIfExists(tempPath);
                throw;
            }
        }

        private bool IsReplayMarkedOptimized(FileInfo file)
        {
            if (file == null || !file.Exists)
            {
                return false;
            }

            string summaryPath = ReplayFileReader.GetSummaryPath(file.FullName, this.SummariesDirectory);
            if (!File.Exists(summaryPath))
            {
                return false;
            }

            try
            {
                ReplaySummaryCache cache = JsonConvert.DeserializeObject<ReplaySummaryCache>(File.ReadAllText(summaryPath));
                if (cache == null ||
                    cache.CacheVersion < ReplayModConstants.ReplaySummaryCacheVersion ||
                    !string.Equals(cache.CompressionProfile, "Optimized", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                bool sizeMatches = cache.SizeBytes <= 0L || cache.SizeBytes == file.Length;
                bool lastWriteMatches = cache.LastWriteUtcTicks <= 0L || cache.LastWriteUtcTicks == file.LastWriteTimeUtc.Ticks;
                return sizeMatches && lastWriteMatches;
            }
            catch (Exception exception)
            {
                ReplayModLog.Warning("Failed to read replay optimization summary for " + file.FullName + ": " + exception.Message);
                return false;
            }
        }

        private void ReportOptimizationProgress(Action<ReplayOptimizationProgress> progress, int foundCount, int processedCount, ReplayOptimizationResult result, string currentFileName, string message)
        {
            if (progress == null)
            {
                return;
            }

            result = result ?? new ReplayOptimizationResult();
            progress(new ReplayOptimizationProgress
            {
                FoundCount = foundCount,
                ProcessedCount = processedCount,
                OptimizedCount = result.OptimizedCount,
                SkippedCount = result.SkippedCount,
                FailedCount = result.FailedCount,
                Canceled = result.Canceled,
                OriginalBytes = result.OriginalBytes,
                OptimizedBytes = result.OptimizedBytes,
                CurrentFileName = currentFileName ?? string.Empty,
                Message = message ?? string.Empty
            });
        }

        public string ImportReplay(string sourcePath)
        {
            return this.ImportReplay(sourcePath, null, null);
        }

        public string ImportReplay(string sourcePath, string preferredFileName, string displayName)
        {
            if (string.IsNullOrEmpty(sourcePath))
            {
                throw new ArgumentException("Replay path is empty.", "sourcePath");
            }

            sourcePath = sourcePath.Trim().Trim('"');
            FileInfo source = new FileInfo(sourcePath);
            if (!source.Exists)
            {
                throw new FileNotFoundException("Replay file not found.", sourcePath);
            }

            if (!string.Equals(source.Extension, ReplayModConstants.ReplayFileExtension, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Only " + ReplayModConstants.ReplayFileExtension + " files can be imported.");
            }

            string replayDirectory = Path.GetFullPath(this.ReplaysDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string sourceFullPath = Path.GetFullPath(source.FullName);
            if (sourceFullPath.StartsWith(replayDirectory, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("That replay is already in the Replay Mod library.");
            }

            Directory.CreateDirectory(this.ReplaysDirectory);
            Directory.CreateDirectory(this.TempDirectory);

            string importFileName = this.ResolveImportFileName(preferredFileName, source.Name);
            string destinationPath = this.GetUniqueFilePath(this.ReplaysDirectory, importFileName);
            string tempPath = this.GetUniqueFilePath(this.TempDirectory, Path.GetFileName(destinationPath));

            try
            {
                File.Copy(source.FullName, tempPath, true);
                new ReplayFileReader().ReadSummary(tempPath, this.TempDirectory);
                this.DeleteSummaryFor(tempPath, this.TempDirectory);
                File.Move(tempPath, destinationPath);
                ReplayFileSummary summary = new ReplayFileReader().ReadSummary(destinationPath, this.SummariesDirectory);
                summary.IsImported = true;
                summary.ImportedUtcTicks = DateTime.UtcNow.Ticks;
                if (!string.IsNullOrWhiteSpace(displayName))
                {
                    summary.DisplayName = displayName.Trim();
                }

                new ReplayFileReader().WriteSummaryCache(summary, this.SummariesDirectory);
                ReplayModLog.Info("Imported replay: " + destinationPath);
                return destinationPath;
            }
            catch
            {
                try
                {
                    if (File.Exists(tempPath))
                    {
                        File.Delete(tempPath);
                    }
                }
                catch
                {
                }

                try
                {
                    this.DeleteSummaryFor(tempPath, this.TempDirectory);
                }
                catch
                {
                }

                throw;
            }
        }

        public string StageTempReplay(string sourcePath, string preferredFileName)
        {
            if (string.IsNullOrEmpty(sourcePath))
            {
                throw new ArgumentException("Replay path is empty.", "sourcePath");
            }

            FileInfo source = new FileInfo(sourcePath.Trim().Trim('"'));
            if (!source.Exists)
            {
                throw new FileNotFoundException("Replay file not found.", sourcePath);
            }

            Directory.CreateDirectory(this.TempDirectory);
            string fileName = this.ResolveImportFileName(preferredFileName, source.Name);
            string destinationPath = this.GetUniqueFilePath(this.TempDirectory, fileName);
            if (string.Equals(Path.GetFullPath(source.FullName), Path.GetFullPath(destinationPath), StringComparison.OrdinalIgnoreCase))
            {
                return destinationPath;
            }

            File.Copy(source.FullName, destinationPath, true);
            try
            {
                // Warm timeline/goal markers for temp PHL playback (summary lives next to Temp/).
                new ReplayFileReader().ReadSummary(destinationPath, this.TempDirectory);
            }
            catch (Exception exception)
            {
                ReplayModLog.Warning("Failed to index temp replay timeline: " + exception.Message);
            }

            return destinationPath;
        }

        public string GetSummaryDirectoryFor(string filePath)
        {
            if (string.IsNullOrEmpty(filePath) || string.IsNullOrEmpty(this.TempDirectory))
            {
                return this.SummariesDirectory;
            }

            try
            {
                string fullPath = Path.GetFullPath(filePath);
                string tempDirectory = Path.GetFullPath(this.TempDirectory)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                if (fullPath.StartsWith(tempDirectory, StringComparison.OrdinalIgnoreCase))
                {
                    return this.TempDirectory;
                }
            }
            catch
            {
            }

            return this.SummariesDirectory;
        }

        public void DeleteManagedReplayFile(string filePath)
        {
            if (string.IsNullOrEmpty(filePath))
            {
                return;
            }

            FileInfo file = new FileInfo(filePath);
            if (!string.Equals(file.Extension, ReplayModConstants.ReplayFileExtension, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            string fullPath = Path.GetFullPath(file.FullName);
            string replayDirectory = Path.GetFullPath(this.ReplaysDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string tempDirectory = Path.GetFullPath(this.TempDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!fullPath.StartsWith(replayDirectory, StringComparison.OrdinalIgnoreCase) &&
                !fullPath.StartsWith(tempDirectory, StringComparison.OrdinalIgnoreCase))
            {
                ReplayModLog.Warning("Refusing to delete replay outside managed folders: " + filePath);
                return;
            }

            try
            {
                this.DeleteSummaryFor(fullPath, this.SummariesDirectory);
            }
            catch
            {
            }

            try
            {
                this.DeleteSummaryFor(fullPath, this.TempDirectory);
            }
            catch
            {
            }

            try
            {
                if (file.Exists)
                {
                    file.Delete();
                }
            }
            catch (Exception exception)
            {
                ReplayModLog.Warning("Failed to delete managed replay: " + exception.Message);
            }
        }

        private string ResolveImportFileName(string preferredFileName, string fallbackFileName)
        {
            string candidate = preferredFileName;
            if (string.IsNullOrWhiteSpace(candidate))
            {
                candidate = fallbackFileName;
            }

            candidate = candidate.Trim();
            if (!candidate.EndsWith(ReplayModConstants.ReplayFileExtension, StringComparison.OrdinalIgnoreCase))
            {
                candidate += ReplayModConstants.ReplayFileExtension;
            }

            string sanitized = this.SanitizeFileName(Path.GetFileNameWithoutExtension(candidate));
            if (string.IsNullOrEmpty(sanitized))
            {
                sanitized = "phl_replay";
            }

            if (sanitized.Length > 80)
            {
                sanitized = sanitized.Substring(0, 80).Trim();
            }

            return sanitized + ReplayModConstants.ReplayFileExtension;
        }

        public ReplayImportBatchResult ImportReplaysFromImportsFolder()
        {
            Directory.CreateDirectory(this.ImportsDirectory);
            FileInfo[] files = new DirectoryInfo(this.ImportsDirectory)
                .GetFiles("*" + ReplayModConstants.ReplayFileExtension, SearchOption.TopDirectoryOnly)
                .OrderBy(file => file.Name)
                .ToArray();

            ReplayImportBatchResult result = new ReplayImportBatchResult
            {
                FoundCount = files.Length
            };

            if (files.Length == 0)
            {
                return result;
            }

            string importedDirectory = Path.Combine(this.ImportsDirectory, "Imported");
            Directory.CreateDirectory(importedDirectory);

            foreach (FileInfo file in files)
            {
                try
                {
                    this.ImportReplay(file.FullName);
                    result.ImportedCount++;
                    string archivePath = this.GetUniqueFilePath(importedDirectory, file.Name);
                    File.Move(file.FullName, archivePath);
                }
                catch (Exception exception)
                {
                    result.FailedCount++;
                    result.Errors.Add(file.Name + ": " + exception.Message);
                    ReplayModLog.Warning("Failed to import replay from Imports folder " + file.FullName + ": " + exception.Message);
                }
            }

            return result;
        }

        public string ExportReplay(string filePath, string displayName)
        {
            FileInfo file = this.GetValidatedReplayFile(filePath, true);
            Directory.CreateDirectory(this.ExportsDirectory);

            string baseName = this.SanitizeFileName(displayName);
            if (string.IsNullOrEmpty(baseName))
            {
                baseName = Path.GetFileNameWithoutExtension(file.Name);
            }

            string destinationPath = this.GetUniqueFilePath(this.ExportsDirectory, baseName + ReplayModConstants.ReplayFileExtension);
            File.Copy(file.FullName, destinationPath, false);
            ReplayModLog.Info("Exported replay: " + destinationPath);
            return destinationPath;
        }

        private bool IsReplayShorterThan(string filePath, int minimumLengthSeconds)
        {
            try
            {
                if (!ReplayBinarySerializer.IsBinaryReplay(filePath))
                {
                    return false;
                }

                ReplayHeaderDto header = ReplayBinarySerializer.ReadHeader(filePath);
                if (header == null || header.TickRate <= 0 || header.TotalTicks <= 0)
                {
                    return false;
                }

                return header.TotalTicks / (float)header.TickRate < minimumLengthSeconds;
            }
            catch
            {
                return false;
            }
        }

        private void WriteReplaySummary(string replayPath, ReplaySessionData session)
        {
            try
            {
                FileInfo file = new FileInfo(replayPath);
                ReplayHeaderDto header = session != null ? session.Header : null;
                int goalCount;
                int markerCount;
                List<ReplayGameSegmentSummary> gameSegments;
                List<ReplayTimelineEntrySummary> timelineEvents = ReplayTimelineIndexBuilder.Build(session, out goalCount, out markerCount, out gameSegments);
                ReplayStorageProfileSummary storageProfile = new ReplayFileReader().ReadStorageProfile(replayPath, null);
                ReplaySummaryCache cache = new ReplaySummaryCache
                {
                    FileName = file.Name,
                    SizeBytes = file.Length,
                    FileCreatedUtcTicks = file.CreationTimeUtc.Ticks,
                    LastWriteUtcTicks = file.LastWriteTimeUtc.Ticks,
                    ServerName = header != null ? header.ServerName : string.Empty,
                    DisplayName = string.Empty,
                    RecordedBy = header != null ? header.RecordedBy : string.Empty,
                    ReplayMagic = header != null ? header.Magic : ReplayModConstants.ReplayMagic,
                    ReplayFormatVersion = header != null ? header.FormatVersion : ReplayModConstants.ReplayDtoFormatVersion,
                    ReplayContainerFormat = ReplayModConstants.ReplayBinaryMagic,
                    ReplayContainerVersion = ReplayModConstants.ReplayBinaryFormatVersion,
                    ModVersion = header != null ? header.ModVersion : ReplayModConstants.ModVersion,
                    GameVersion = header != null ? header.GameVersion : string.Empty,
                    StartedUtcTicks = header != null ? header.StartedUtcTicks : 0L,
                    EndedUtcTicks = header != null ? header.EndedUtcTicks : 0L,
                    TickRate = header != null ? header.TickRate : 0,
                    TotalTicks = header != null ? header.TotalTicks : 0,
                    EventCount = header != null ? header.EventCount : 0,
                    HasScoreboard = header != null && header.HasScoreboard,
                    HasChat = header != null && header.HasChat,
                    HasMarkers = header != null && header.HasMarkers,
                    HasGoals = goalCount > 0,
                    GoalCount = goalCount,
                    MarkerCount = markerCount,
                    TimelineEvents = timelineEvents,
                    GameSegments = gameSegments,
                    IsFavorite = false,
                    IsImported = false,
                    ImportedUtcTicks = 0L,
                    CompressionProfile = storageProfile.CompressionProfile,
                    ChunkCount = storageProfile.ChunkCount,
                    CompressedChunkCount = storageProfile.CompressedChunkCount,
                    DeltaEncodedChunkCount = storageProfile.DeltaEncodedChunkCount,
                    StoredPayloadBytes = storageProfile.StoredPayloadBytes,
                    UncompressedPayloadBytes = storageProfile.UncompressedPayloadBytes,
                    SummaryGeneratedUtcTicks = DateTime.UtcNow.Ticks,
                    SummaryGeneratedByModVersion = ReplayModConstants.ModVersion
                };

                this.WriteSummaryCache(replayPath, cache);
            }
            catch (Exception e)
            {
                ReplayModLog.Warning("Failed to write replay summary cache for " + replayPath + ": " + e.Message);
            }
        }

        private void DeleteReplayFile(FileInfo file)
        {
            file.Delete();
            this.DeleteReplaySummary(file.FullName);
        }

        private void DeleteReplaySummary(string replayPath)
        {
            string summaryPath = ReplayFileReader.GetSummaryPath(replayPath, this.SummariesDirectory);
            if (File.Exists(summaryPath))
            {
                File.Delete(summaryPath);
            }
        }

        private void DeleteSummaryFor(string replayPath, string summaryDirectory)
        {
            string summaryPath = ReplayFileReader.GetSummaryPath(replayPath, summaryDirectory);
            if (File.Exists(summaryPath))
            {
                File.Delete(summaryPath);
            }
        }

        private void MarkReplayOptimized(string replayPath)
        {
            ReplayFileSummary summary = new ReplayFileReader().ReadSummary(replayPath, this.SummariesDirectory);
            if (summary == null)
            {
                return;
            }

            summary.CompressionProfile = "Optimized";
            new ReplayFileReader().WriteSummaryCache(summary, this.SummariesDirectory);
        }

        private void ReplaceReplayFile(string tempPath, string replayPath)
        {
            string backupPath = replayPath + ".bak";
            this.DeleteFileIfExists(backupPath);
            try
            {
                File.Replace(tempPath, replayPath, backupPath, true);
                this.DeleteFileIfExists(backupPath);
            }
            catch
            {
                File.Copy(tempPath, replayPath, true);
                this.DeleteFileIfExists(tempPath);
                this.DeleteFileIfExists(backupPath);
            }
        }

        private void DeleteFileIfExists(string filePath)
        {
            if (!string.IsNullOrEmpty(filePath) && File.Exists(filePath))
            {
                File.Delete(filePath);
            }
        }

        private ReplaySummaryCache ReadOrCreateSummaryCache(FileInfo file)
        {
            string summaryPath = ReplayFileReader.GetSummaryPath(file.FullName, this.SummariesDirectory);
            if (File.Exists(summaryPath))
            {
                ReplaySummaryCache cache = JsonConvert.DeserializeObject<ReplaySummaryCache>(File.ReadAllText(summaryPath));
                if (cache != null)
                {
                    return cache;
                }
            }

            return new ReplaySummaryCache
            {
                FileName = file.Name,
                SizeBytes = file.Length,
                FileCreatedUtcTicks = file.CreationTimeUtc.Ticks,
                LastWriteUtcTicks = file.LastWriteTimeUtc.Ticks,
                ServerName = Path.GetFileNameWithoutExtension(file.Name),
                DisplayName = string.Empty,
                RecordedBy = string.Empty,
                ReplayMagic = ReplayModConstants.ReplayMagic,
                ReplayFormatVersion = 0,
                ReplayContainerFormat = string.Empty,
                ReplayContainerVersion = 0,
                ModVersion = ReplayModConstants.ModVersion,
                GameVersion = string.Empty,
                StartedUtcTicks = 0L,
                EndedUtcTicks = 0L,
                TickRate = 0,
                TotalTicks = 0,
                EventCount = 0,
                HasScoreboard = false,
                HasChat = false,
                HasMarkers = false,
                HasGoals = false,
                GoalCount = 0,
                MarkerCount = 0,
                TimelineEvents = new List<ReplayTimelineEntrySummary>(),
                GameSegments = new List<ReplayGameSegmentSummary>(),
                IsFavorite = false,
                IsImported = false,
                ImportedUtcTicks = 0L,
                CompressionProfile = "Unknown",
                ChunkCount = 0,
                CompressedChunkCount = 0,
                DeltaEncodedChunkCount = 0,
                StoredPayloadBytes = 0L,
                UncompressedPayloadBytes = 0L,
                SummaryGeneratedUtcTicks = DateTime.UtcNow.Ticks,
                SummaryGeneratedByModVersion = ReplayModConstants.ModVersion
            };
        }

        private static void SkipRecoveryPreludeAndHeader(FileStream stream, BinaryReader reader, ref int containerVersion)
        {
            if (stream == null || reader == null || stream.Length < ReplayModConstants.ReplayBinaryMagic.Length + 4)
            {
                return;
            }

            long start = stream.Position;
            try
            {
                byte[] expected = Encoding.ASCII.GetBytes(ReplayModConstants.ReplayBinaryMagic);
                byte[] actual = reader.ReadBytes(expected.Length);
                if (actual.Length != expected.Length)
                {
                    stream.Position = start;
                    return;
                }

                for (int i = 0; i < expected.Length; i++)
                {
                    if (actual[i] != expected[i])
                    {
                        stream.Position = start;
                        return;
                    }
                }

                int version = reader.ReadInt32();
                if (version < 1 || version > ReplayModConstants.ReplayBinaryFormatVersion)
                {
                    stream.Position = start;
                    return;
                }

                containerVersion = version;
                // Consume header so the scan starts at the first RCH1 chunk.
                ReplayBinarySerializer.ReadHeaderFrom(reader);
            }
            catch
            {
                stream.Position = start;
            }
        }

        private bool TryReadRecoveryCandidate(FileInfo file, out ReplayRecoveryCandidate candidate, out List<ReplayRecoveryChunk> chunks, out ReplayRecoveryManifest manifest)
        {
            candidate = null;
            chunks = new List<ReplayRecoveryChunk>();
            manifest = this.TryReadRecoveryManifest(file != null ? file.FullName : null);
            if (file == null || !file.Exists || file.Length <= 0L)
            {
                return false;
            }

            RecoveryScanStats stats = new RecoveryScanStats();
            try
            {
                using (FileStream stream = File.Open(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8))
                {
                    int containerVersion = manifest != null && manifest.ContainerVersion > 0 ? manifest.ContainerVersion : ReplayModConstants.ReplayBinaryFormatVersion;
                    SkipRecoveryPreludeAndHeader(stream, reader, ref containerVersion);
                    while (stream.Position < stream.Length)
                    {
                        long chunkOffset = stream.Position;
                        if (stream.Length - chunkOffset < 20L)
                        {
                            break;
                        }

                        ReplayChunkIndexEntry chunkHeader;
                        if (!ReplayBinarySerializer.TryReadChunkEnvelope(reader, containerVersion, out chunkHeader))
                        {
                            break;
                        }

                        if (chunkHeader.EventCount <= 0 ||
                            stream.Position + chunkHeader.StoredLength > stream.Length)
                        {
                            break;
                        }

                        long payloadOffset = stream.Position;
                        long payloadEnd = payloadOffset + chunkHeader.StoredLength;
                        byte[] payload = reader.ReadBytes(chunkHeader.StoredLength);
                        if (payload.Length != chunkHeader.StoredLength)
                        {
                            break;
                        }

                        bool chunkValid = true;
                        byte[] rawPayload;
                        try
                        {
                            rawPayload = ReplayBinarySerializer.DecodeChunkPayload(chunkHeader, payload, ReplayBinarySerializer.SupportsChunkEnvelope(containerVersion));
                        }
                        catch
                        {
                            break;
                        }

                        List<ReplayEventDto> events;
                        try
                        {
                            events = ReplayBinarySerializer.ReadChunkPayloadEvents(rawPayload, chunkHeader.EventCount, containerVersion, chunkHeader.EncodingMode);
                        }
                        catch
                        {
                            chunkValid = false;
                            events = null;
                        }

                        if (events != null)
                        {
                            for (int eventIndex = 0; eventIndex < events.Count; eventIndex++)
                            {
                                this.UpdateRecoveryStats(stats, events[eventIndex]);
                            }
                        }

                        if (!chunkValid)
                        {
                            break;
                        }

                        chunks.Add(new ReplayRecoveryChunk
                        {
                            FirstTick = chunkHeader.FirstTick,
                            LastTick = chunkHeader.LastTick,
                            EventCount = chunkHeader.EventCount,
                            TempOffset = chunkOffset,
                            Length = (int)(payloadEnd - chunkOffset),
                            PayloadOffset = payloadOffset,
                            CompressionMode = chunkHeader.CompressionMode,
                            EncodingMode = chunkHeader.EncodingMode,
                            StoredLength = chunkHeader.StoredLength,
                            UncompressedLength = chunkHeader.UncompressedLength,
                            Checksum = chunkHeader.Checksum
                        });
                        stream.Position = payloadEnd;
                    }
                }
            }
            catch
            {
                return false;
            }

            if (chunks.Count == 0 || stats.EventCount <= 0)
            {
                return false;
            }

            int tickRate = manifest != null && manifest.Header != null && manifest.Header.TickRate > 0 ? manifest.Header.TickRate : 30;
            long createdTicks = manifest != null && manifest.Header != null && manifest.Header.StartedUtcTicks > 0L ? manifest.Header.StartedUtcTicks : file.CreationTimeUtc.Ticks;
            candidate = new ReplayRecoveryCandidate
            {
                TempPath = file.FullName,
                ManifestPath = GetRecoveryManifestPath(file.FullName),
                CreatedUtcTicks = createdTicks,
                LastWriteUtcTicks = file.LastWriteTimeUtc.Ticks,
                ChunkCount = chunks.Count,
                EventCount = stats.EventCount,
                FirstTick = chunks[0].FirstTick,
                LastTick = Math.Max(stats.LastTick, chunks[chunks.Count - 1].LastTick),
                TickRate = tickRate,
                ServerName = manifest != null && manifest.Header != null ? manifest.Header.ServerName : string.Empty,
                RecordedBy = manifest != null && manifest.Header != null ? manifest.Header.RecordedBy : string.Empty,
                SizeBytes = file.Length
            };
            return true;
        }

        private ReplayHeaderDto BuildRecoveredHeader(ReplayRecoveryCandidate candidate, ReplayRecoveryManifest manifest, List<ReplayRecoveryChunk> chunks, int containerVersion)
        {
            ReplayHeaderDto header = manifest != null && manifest.Header != null ? manifest.Header : new ReplayHeaderDto();
            header.Magic = ReplayModConstants.ReplayMagic;
            if (header.FormatVersion <= 0)
            {
                if (containerVersion >= 8)
                {
                    header.FormatVersion = ReplayModConstants.ReplayDtoFormatVersion;
                }
                else if (containerVersion >= 7)
                {
                    header.FormatVersion = 5;
                }
                else
                {
                    header.FormatVersion = 4;
                }
            }
            header.ModVersion = string.IsNullOrEmpty(header.ModVersion) ? ReplayModConstants.ModVersion : header.ModVersion;
            header.GameVersion = string.IsNullOrEmpty(header.GameVersion) ? ReplayModConstants.TargetGameVersion : header.GameVersion;
            header.StartedUtcTicks = candidate.CreatedUtcTicks > 0L ? candidate.CreatedUtcTicks : DateTime.UtcNow.Ticks;
            header.EndedUtcTicks = candidate.LastWriteUtcTicks > 0L ? candidate.LastWriteUtcTicks : DateTime.UtcNow.Ticks;
            header.TickRate = candidate.TickRate > 0 ? candidate.TickRate : 30;
            header.TotalTicks = Math.Max(0, candidate.LastTick);
            header.EventCount = Math.Max(0, candidate.EventCount);

            RecoveryScanStats stats = new RecoveryScanStats();
            try
            {
                using (FileStream stream = File.Open(candidate.TempPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8))
                {
                    for (int i = 0; i < chunks.Count; i++)
                    {
                        ReplayRecoveryChunk chunk = chunks[i];
                        stream.Seek(chunk.PayloadOffset, SeekOrigin.Begin);
                        byte[] payload = new byte[chunk.StoredLength];
                        int read = stream.Read(payload, 0, payload.Length);
                        if (read != payload.Length)
                        {
                            continue;
                        }

                        byte[] rawPayload;
                        try
                        {
                            rawPayload = ReplayBinarySerializer.DecodeChunkPayload(ToChunkIndexEntry(chunk), payload, ReplayBinarySerializer.SupportsChunkEnvelope(containerVersion));
                        }
                        catch
                        {
                            continue;
                        }

                        List<ReplayEventDto> events = ReplayBinarySerializer.ReadChunkPayloadEvents(rawPayload, chunk.EventCount, containerVersion, chunk.EncodingMode);
                        for (int eventIndex = 0; eventIndex < events.Count; eventIndex++)
                        {
                            this.UpdateRecoveryStats(stats, events[eventIndex]);
                        }
                    }
                }
            }
            catch
            {
            }

            header.HasScoreboard = stats.HasScoreboard;
            header.HasChat = stats.HasChat;
            header.HasMarkers = stats.HasMarkers;
            return header;
        }

        private static ReplayChunkIndexEntry ToChunkIndexEntry(ReplayRecoveryChunk chunk)
        {
            return new ReplayChunkIndexEntry
            {
                FirstTick = chunk.FirstTick,
                LastTick = chunk.LastTick,
                EventCount = chunk.EventCount,
                Offset = chunk.TempOffset,
                Length = chunk.Length,
                CompressionMode = chunk.CompressionMode,
                EncodingMode = chunk.EncodingMode,
                StoredLength = chunk.StoredLength,
                UncompressedLength = chunk.UncompressedLength,
                Checksum = chunk.Checksum
            };
        }

        private void UpdateRecoveryStats(RecoveryScanStats stats, ReplayEventDto replayEvent)
        {
            if (stats == null || replayEvent == null)
            {
                return;
            }

            stats.EventCount++;
            stats.LastTick = Math.Max(stats.LastTick, replayEvent.Tick);
            if (replayEvent.Type == "ScoreboardSnapshot")
            {
                stats.HasScoreboard = true;
            }
            else if (replayEvent.Type == "ChatMessage")
            {
                stats.HasChat = true;
            }
            else if (replayEvent.Type == "Marker")
            {
                stats.HasMarkers = true;
            }
        }

        private ReplayRecoveryManifest TryReadRecoveryManifest(string tempPath)
        {
            if (string.IsNullOrEmpty(tempPath))
            {
                return null;
            }

            string manifestPath = GetRecoveryManifestPath(tempPath);
            if (!File.Exists(manifestPath))
            {
                return null;
            }

            try
            {
                return JsonConvert.DeserializeObject<ReplayRecoveryManifest>(File.ReadAllText(manifestPath));
            }
            catch
            {
                return null;
            }
        }

        private static string GetRecoveryManifestPath(string tempPath)
        {
            return tempPath + ".recovery.json";
        }

        private static string ReadFourCharacterCode(BinaryReader reader)
        {
            byte[] bytes = reader.ReadBytes(4);
            if (bytes.Length != 4)
            {
                throw new EndOfStreamException("Unexpected end of replay recovery chunk file.");
            }

            return Encoding.ASCII.GetString(bytes);
        }

        private static void CopyBytes(Stream source, Stream destination, int byteCount, byte[] buffer)
        {
            int remaining = byteCount;
            while (remaining > 0)
            {
                int read = source.Read(buffer, 0, Math.Min(buffer.Length, remaining));
                if (read <= 0)
                {
                    throw new EndOfStreamException("Unexpected end of replay recovery chunk file.");
                }

                destination.Write(buffer, 0, read);
                remaining -= read;
            }
        }

        private sealed class RecoveryScanStats
        {
            public int EventCount;
            public int LastTick;
            public bool HasScoreboard;
            public bool HasChat;
            public bool HasMarkers;
        }

        private sealed class ReplayRecoveryChunk
        {
            public int FirstTick;
            public int LastTick;
            public int EventCount;
            public long TempOffset;
            public long FinalOffset;
            public int Length;
            public long PayloadOffset;
            public int CompressionMode;
            public int EncodingMode;
            public int StoredLength;
            public int UncompressedLength;
            public uint Checksum;
        }

        private void WriteSummaryCache(string replayPath, ReplaySummaryCache cache)
        {
            string summaryPath = ReplayFileReader.GetSummaryPath(replayPath, this.SummariesDirectory);
            Directory.CreateDirectory(Path.GetDirectoryName(summaryPath));
            File.WriteAllText(summaryPath, JsonConvert.SerializeObject(cache, Formatting.None));
        }

        private FileInfo GetValidatedReplayFile(string filePath, bool requireExists)
        {
            if (string.IsNullOrEmpty(filePath))
            {
                throw new ArgumentException("Replay path is empty.", "filePath");
            }

            FileInfo file = new FileInfo(filePath);
            if (!string.Equals(file.Extension, ReplayModConstants.ReplayFileExtension, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Refusing to manage a file that is not a replay: " + filePath);
            }

            string replayDirectory = Path.GetFullPath(this.ReplaysDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string replayPath = Path.GetFullPath(file.FullName);
            if (!replayPath.StartsWith(replayDirectory, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Refusing to manage a replay outside the replay directory: " + filePath);
            }

            if (requireExists && !file.Exists)
            {
                throw new FileNotFoundException("Replay file not found.", filePath);
            }

            return file;
        }

        private string GetUniqueFilePath(string directory, string fileName)
        {
            string extension = Path.GetExtension(fileName);
            string baseName = Path.GetFileNameWithoutExtension(fileName);
            if (string.IsNullOrEmpty(baseName))
            {
                baseName = "replay";
            }

            string candidate = Path.Combine(directory, baseName + extension);
            int index = 2;
            while (File.Exists(candidate))
            {
                candidate = Path.Combine(directory, baseName + "_" + index + extension);
                index++;
            }

            return candidate;
        }

        private string SanitizeFileName(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            char[] invalidChars = Path.GetInvalidFileNameChars();
            char[] chars = value.Trim().ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                if (Array.IndexOf(invalidChars, chars[i]) >= 0)
                {
                    chars[i] = '_';
                }
            }

            string sanitized = new string(chars).Trim();
            return sanitized.Length > 64 ? sanitized.Substring(0, 64).Trim() : sanitized;
        }
    }

    public class ReplaySaveResult
    {
        public bool Success;
        public string FilePath;
        public long SizeBytes;
        public long ElapsedMilliseconds;
        public string ErrorMessage;
    }

    public class ReplayImportBatchResult
    {
        public int FoundCount;
        public int ImportedCount;
        public int FailedCount;
        public List<string> Errors = new List<string>();
    }
}
