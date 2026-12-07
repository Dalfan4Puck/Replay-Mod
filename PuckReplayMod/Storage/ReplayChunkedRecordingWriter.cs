using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using Newtonsoft.Json;

namespace PuckReplayMod
{
    /// <summary>
    /// Streams replay events into fixed-size chunks. Events are serialized synchronously on the
    /// calling (game) thread into an in-memory buffer; when a chunk fills, the buffer is handed to
    /// a single background worker that compresses it, appends it to the temp file, and maintains
    /// the recovery manifest. The worker processes chunks strictly in append order.
    ///
    /// Thread ownership:
    ///   Game thread only: active payload buffer, current chunk counters, keyframes,
    ///     timelineSourceEvents, lastTrackedTimelineGameState.
    ///   Worker only (while the worker is alive): tempStream, tempWriter, recoveryManifest
    ///     counters, hard-flush and manifest throttle state. Ownership passes to the caller of
    ///     Complete/Dispose once the worker has been joined.
    ///   Guarded by syncRoot: pendingJobs, chunks, sparePayloadBuffers, stopRequested,
    ///     workerBusy, workerFailure, queueDepthWarningLogged.
    /// </summary>
    public sealed class ReplayChunkedRecordingWriter : IDisposable
    {
        private const int MaxEventsPerChunk = 300;
        private const int MaxChunkPayloadBytes = 1024 * 1024;
        private const int HardFlushEveryChunks = 10;
        private const long HardFlushIntervalTicks = TimeSpan.TicksPerSecond * 5;
        private const long RecoveryManifestIntervalTicks = TimeSpan.TicksPerSecond * 5;
        private const int PendingChunkWarningThreshold = 8;
        private const int MaxSparePayloadBuffers = 3;
        private static readonly TimeSpan CompleteDrainTimeout = TimeSpan.FromSeconds(120);
        private static readonly TimeSpan DisposeDrainTimeout = TimeSpan.FromSeconds(30);
        private readonly string tempPath;
        private readonly FileStream tempStream;
        private readonly BinaryWriter tempWriter;
        private readonly string recoveryPath;
        private readonly ReplayRecoveryManifest recoveryManifest;
        private readonly int compressionMode;
        private readonly int encodingMode;
        private readonly object syncRoot = new object();
        private readonly Queue<PendingChunkJob> pendingJobs = new Queue<PendingChunkJob>();
        private readonly Stack<ChunkPayloadBuffer> sparePayloadBuffers = new Stack<ChunkPayloadBuffer>();
        private readonly List<ReplayChunkRecord> chunks = new List<ReplayChunkRecord>();
        private readonly List<ReplayKeyframeDto> keyframes = new List<ReplayKeyframeDto>();
        private readonly List<ReplayEventDto> timelineSourceEvents = new List<ReplayEventDto>();
        private readonly Thread workerThread;
        private readonly long headerRegionStart;
        private readonly int headerRegionLength;
        private readonly bool usesFinalLayoutStreaming;
        private bool disposed;
        private bool workerJoined;
        private bool stopRequested;
        private bool workerBusy;
        private bool queueDepthWarningLogged;
        private Exception workerFailure;
        private ChunkPayloadBuffer activePayloadBuffer;
        private int currentChunkFirstTick;
        private int currentChunkLastTick;
        private int currentChunkEventCount;
        private int chunksSinceHardFlush;
        private long lastHardFlushUtcTicks;
        private long lastRecoveryManifestUtcTicks;
        private bool recoveryManifestDirty;
        private GameStatePayload lastTrackedTimelineGameState;

        public ReplayChunkedRecordingWriter(string tempPath, ReplayHeaderDto header)
            : this(tempPath, header, ReplayBinarySerializer.ChunkCompressionNone)
        {
        }

        public ReplayChunkedRecordingWriter(string tempPath, ReplayHeaderDto header, int compressionMode)
            : this(tempPath, header, compressionMode, ReplayBinarySerializer.ChunkEncodingRawEvents)
        {
        }

        public ReplayChunkedRecordingWriter(string tempPath, ReplayHeaderDto header, int compressionMode, int encodingMode)
        {
            if (string.IsNullOrEmpty(tempPath))
            {
                throw new ArgumentException("Temp path is empty.", "tempPath");
            }

            this.tempPath = tempPath;
            this.compressionMode = compressionMode == ReplayBinarySerializer.ChunkCompressionDeflate
                ? ReplayBinarySerializer.ChunkCompressionDeflate
                : ReplayBinarySerializer.ChunkCompressionNone;
            this.encodingMode = encodingMode == ReplayBinarySerializer.ChunkEncodingDeltaTransformFramesV1
                ? ReplayBinarySerializer.ChunkEncodingDeltaTransformFramesV1
                : ReplayBinarySerializer.ChunkEncodingRawEvents;
            this.recoveryPath = tempPath + ".recovery.json";
            this.recoveryManifest = new ReplayRecoveryManifest
            {
                TempFileName = Path.GetFileName(tempPath),
                CreatedUtcTicks = DateTime.UtcNow.Ticks,
                Header = CloneHeaderForRecording(header),
                ContainerVersion = ReplayModConstants.ReplayBinaryFormatVersion,
                FinalLayoutStreaming = true,
                // Incremental counters; a fresh writer is the only "new session" reset path.
                CompletedChunkCount = 0,
                CompletedEventCount = 0,
                LastTick = 0,
                LastCompletedChunkUtcTicks = 0L
            };
            Directory.CreateDirectory(Path.GetDirectoryName(tempPath));
            this.tempStream = File.Create(tempPath);
            this.tempWriter = new BinaryWriter(this.tempStream, Encoding.UTF8);
            this.activePayloadBuffer = new ChunkPayloadBuffer();
            this.currentChunkFirstTick = -1;
            this.currentChunkLastTick = -1;
            this.lastHardFlushUtcTicks = DateTime.UtcNow.Ticks;

            // Write final container shape during play so GameOver is append+rename, not a 34 MB rewrite.
            ReplayBinarySerializer.WritePrelude(this.tempWriter, ReplayModConstants.ReplayBinaryFormatVersion);
            this.headerRegionStart = this.tempStream.Position;
            ReplayBinarySerializer.WriteHeaderTo(this.tempWriter, this.recoveryManifest.Header);
            this.headerRegionLength = (int)(this.tempStream.Position - this.headerRegionStart);
            this.usesFinalLayoutStreaming = true;
            this.WriteRecoveryManifest();

            // Stream ownership moves to the worker from here until it is joined.
            this.workerThread = new Thread(this.WorkerLoop);
            this.workerThread.IsBackground = true;
            this.workerThread.Name = "ReplayChunkWriter";
            this.workerThread.Start();
        }

        public string TempPath
        {
            get { return this.tempPath; }
        }

        public int ChunkCount
        {
            get
            {
                int partial = this.currentChunkEventCount > 0 ? 1 : 0;
                lock (this.syncRoot)
                {
                    // A chunk is in exactly one place: written, queued, or being written right now.
                    int inFlight = this.workerBusy ? 1 : 0;
                    return this.chunks.Count + this.pendingJobs.Count + inFlight + partial;
                }
            }
        }

        public void AppendEvent(ReplayEventDto replayEvent)
        {
            this.ThrowIfDisposed();
            this.ThrowIfWorkerFailed();
            replayEvent = replayEvent ?? new ReplayEventDto();
            if (this.currentChunkEventCount == 0)
            {
                this.currentChunkFirstTick = replayEvent.Tick;
            }

            this.currentChunkLastTick = replayEvent.Tick;
            ReplayBinarySerializer.WriteEventTo(this.activePayloadBuffer.Writer, replayEvent);
            this.currentChunkEventCount++;
            this.TrackTimelineSourceEvent(replayEvent);
            if (this.currentChunkEventCount >= MaxEventsPerChunk || this.activePayloadBuffer.Stream.Length >= MaxChunkPayloadBytes)
            {
                this.EnqueueCurrentChunk();
            }
        }

        public void AddKeyframe(int tick, InitialSnapshotPayload snapshot)
        {
            this.ThrowIfDisposed();
            if (snapshot == null)
            {
                return;
            }

            this.keyframes.Add(new ReplayKeyframeDto
            {
                Tick = tick,
                Snapshot = snapshot
            });
        }

        /// <summary>
        /// Snapshot of sparse timeline events captured during recording (Goal/Marker/GameState).
        /// Safe to call before <see cref="Complete"/>.
        /// </summary>
        public List<ReplayEventDto> GetTimelineSourceEvents()
        {
            this.ThrowIfDisposed();
            return new List<ReplayEventDto>(this.timelineSourceEvents);
        }

        /// <summary>
        /// Summarizes every chunk the worker has written so far. Chunks still queued for the
        /// background worker are waited for first so the summary matches what Complete will
        /// index; the current partial chunk is excluded as before. Callers run off the game thread.
        /// </summary>
        public ReplayStorageProfileSummary GetStorageProfile()
        {
            this.ThrowIfDisposed();
            this.WaitForPendingChunks(CompleteDrainTimeout);
            this.ThrowIfWorkerFailed();
            List<ReplayChunkRecord> completedChunks = this.SnapshotChunks();
            ReplayStorageProfileSummary profile = new ReplayStorageProfileSummary
            {
                CompressionProfile = "Unknown",
                ChunkCount = completedChunks.Count
            };

            for (int i = 0; i < completedChunks.Count; i++)
            {
                ReplayChunkRecord chunk = completedChunks[i];
                if (chunk.CompressionMode == ReplayBinarySerializer.ChunkCompressionDeflate)
                {
                    profile.CompressedChunkCount++;
                }

                if (chunk.EncodingMode == ReplayBinarySerializer.ChunkEncodingDeltaTransformFramesV1)
                {
                    profile.DeltaEncodedChunkCount++;
                }

                profile.StoredPayloadBytes += chunk.StoredLength;
                profile.UncompressedPayloadBytes += chunk.UncompressedLength;
            }

            bool allCompressed = profile.CompressedChunkCount > 0 && profile.CompressedChunkCount == profile.ChunkCount;
            bool noneCompressed = profile.CompressedChunkCount == 0;
            if (allCompressed)
            {
                profile.CompressionProfile = "Compressed";
            }
            else if (noneCompressed)
            {
                profile.CompressionProfile = "Uncompressed";
            }
            else if (profile.ChunkCount > 0)
            {
                profile.CompressionProfile = "Mixed";
            }

            return profile;
        }

        public void Complete(string finalPath, ReplayHeaderDto header)
        {
            this.ThrowIfDisposed();
            if (string.IsNullOrEmpty(finalPath))
            {
                throw new ArgumentException("Final path is empty.", "finalPath");
            }

            this.ThrowIfWorkerFailed();
            // The partial chunk becomes the last job; the worker then drains in FIFO order and
            // exits, after which this thread owns tempStream/tempWriter for finalize.
            this.EnqueueCurrentChunk();
            if (!this.ShutdownWorker(false, CompleteDrainTimeout))
            {
                throw new TimeoutException(
                    "Replay chunk worker did not finish writing pending chunks within " +
                    CompleteDrainTimeout.TotalSeconds.ToString("0") + "s.");
            }

            this.ThrowIfWorkerFailed();
            this.tempWriter.Flush();
            this.tempStream.Flush();
            // Force the manifest current before finalize so a crash during the trailing index
            // or rename still leaves a recoverable description of every flushed chunk.
            this.WriteRecoveryManifestIfDue(true);

            Directory.CreateDirectory(Path.GetDirectoryName(finalPath));
            long bytesBefore = this.tempStream != null ? this.tempStream.Length : 0L;
            if (this.usesFinalLayoutStreaming && this.TryCompleteInPlace(finalPath, header))
            {
                long finalBytes = 0L;
                try
                {
                    if (File.Exists(finalPath))
                    {
                        finalBytes = new FileInfo(finalPath).Length;
                    }
                }
                catch
                {
                }

                ReplayModLog.Info(
                    "Replay finalize in-place (" + Path.GetFileName(finalPath) + ", pre=" +
                    bytesBefore + "B, final=" + finalBytes + "B, appended~" +
                    Math.Max(0L, finalBytes - bytesBefore) + "B).");
                return;
            }

            ReplayModLog.Warning(
                "Replay finalize using full copy path (" + Path.GetFileName(finalPath) + ", temp=" +
                bytesBefore + "B).");
            this.CompleteByCopy(finalPath, header);
        }

        /// <summary>
        /// Discards the recording. Pending chunk jobs are dropped without being written because
        /// the temp file is deleted immediately afterwards; the worker only finishes the chunk it
        /// is currently writing.
        /// </summary>
        public void Abort()
        {
            this.DisposeCore(true);
            TryDelete(this.tempPath);
            TryDelete(this.recoveryPath);
        }

        /// <summary>
        /// Releases the writer without finalizing. Pending chunk jobs are drained (bounded wait)
        /// so the temp file and manifest stay recoverable; the current partial chunk is not
        /// flushed, matching the previous behaviour.
        /// </summary>
        public void Dispose()
        {
            this.DisposeCore(false);
        }

        private void DisposeCore(bool discardPendingJobs)
        {
            if (this.disposed)
            {
                return;
            }

            this.disposed = true;
            if (!this.ShutdownWorker(discardPendingJobs, DisposeDrainTimeout))
            {
                ReplayModLog.Error(
                    "Replay chunk worker did not stop within " + DisposeDrainTimeout.TotalSeconds.ToString("0") +
                    "s; closing the temp stream underneath it.");
            }

            lock (this.syncRoot)
            {
                while (this.pendingJobs.Count > 0)
                {
                    PendingChunkJob job = this.pendingJobs.Dequeue();
                    job.Buffer.Dispose();
                }

                while (this.sparePayloadBuffers.Count > 0)
                {
                    this.sparePayloadBuffers.Pop().Dispose();
                }
            }

            if (this.activePayloadBuffer != null)
            {
                this.activePayloadBuffer.Dispose();
                this.activePayloadBuffer = null;
            }

            this.tempWriter.Dispose();
            this.tempStream.Dispose();
        }

        private bool TryCompleteInPlace(string finalPath, ReplayHeaderDto header)
        {
            try
            {
                List<ReplayChunkRecord> completedChunks = this.SnapshotChunks();
                List<ReplayChunkRecord> finalIndex = new List<ReplayChunkRecord>(completedChunks.Count);
                for (int i = 0; i < completedChunks.Count; i++)
                {
                    ReplayChunkRecord chunk = completedChunks[i];
                    // Chunks were appended after prelude+header, so temp offsets are final offsets.
                    chunk.FinalOffset = chunk.TempOffset;
                    finalIndex.Add(chunk);
                }

                long indexOffset = this.tempStream.Position;
                this.WriteTrailingIndex(this.tempWriter, finalIndex, indexOffset);
                this.tempWriter.Flush();

                if (!this.TryRewriteHeaderInPlace(this.BuildStableFinalizeHeader(header)))
                {
                    return false;
                }

                this.tempStream.Flush();
                this.Dispose();
                if (File.Exists(finalPath))
                {
                    File.Delete(finalPath);
                }

                File.Move(this.tempPath, finalPath);
                TryDelete(this.recoveryPath);
                return true;
            }
            catch (Exception exception)
            {
                ReplayModLog.Warning("In-place replay finalize failed; falling back to copy: " + exception.Message);
                return false;
            }
        }

        private void CompleteByCopy(string finalPath, ReplayHeaderDto header)
        {
            List<ReplayChunkRecord> completedChunks = this.SnapshotChunks();
            List<ReplayChunkRecord> finalIndex = new List<ReplayChunkRecord>(completedChunks.Count);
            using (FileStream finalStream = File.Create(finalPath))
            using (BinaryWriter finalWriter = new BinaryWriter(finalStream, Encoding.UTF8))
            {
                ReplayBinarySerializer.WritePrelude(finalWriter, ReplayModConstants.ReplayBinaryFormatVersion);
                ReplayBinarySerializer.WriteHeaderTo(finalWriter, header);

                byte[] buffer = new byte[128 * 1024];
                long copiedSinceYield = 0L;
                for (int i = 0; i < completedChunks.Count; i++)
                {
                    ReplayChunkRecord chunk = completedChunks[i];
                    long finalOffset = finalStream.Position;
                    this.tempStream.Seek(chunk.TempOffset, SeekOrigin.Begin);
                    CopyBytes(this.tempStream, finalStream, chunk.Length, buffer);
                    chunk.FinalOffset = finalOffset;
                    finalIndex.Add(chunk);
                    copiedSinceYield += chunk.Length;
                    if (copiedSinceYield >= 2L * 1024L * 1024L)
                    {
                        // Budget the fallback mux so a rare copy path cannot peg a core for ~2s.
                        copiedSinceYield = 0L;
                        Thread.Sleep(1);
                    }
                }

                long indexOffset = finalStream.Position;
                this.WriteTrailingIndex(finalWriter, finalIndex, indexOffset);
            }

            this.Dispose();
            TryDelete(this.tempPath);
            TryDelete(this.recoveryPath);
        }

        private void WriteTrailingIndex(BinaryWriter writer, List<ReplayChunkRecord> finalIndex, long indexOffset)
        {
            if (this.keyframes.Count > 0)
            {
                ReplayBinarySerializer.WriteFourCharacterCode(writer, ReplayBinarySerializer.KeyframeMagic);
                writer.Write(this.keyframes.Count);
                for (int i = 0; i < this.keyframes.Count; i++)
                {
                    ReplayKeyframeDto keyframe = this.keyframes[i];
                    writer.Write(keyframe.Tick);
                    writer.Write(keyframe.Snapshot != null);
                    if (keyframe.Snapshot != null)
                    {
                        ReplayBinarySerializer.WriteInitialSnapshotTo(writer, keyframe.Snapshot);
                    }
                }
            }

            ReplayBinarySerializer.WriteFourCharacterCode(writer, ReplayBinarySerializer.IndexMagic);
            writer.Write(finalIndex.Count);
            for (int i = 0; i < finalIndex.Count; i++)
            {
                ReplayChunkRecord chunk = finalIndex[i];
                writer.Write(chunk.FirstTick);
                writer.Write(chunk.LastTick);
                writer.Write(chunk.EventCount);
                writer.Write(chunk.FinalOffset);
                writer.Write(chunk.Length);
                writer.Write(chunk.CompressionMode);
                writer.Write(chunk.EncodingMode);
                writer.Write(chunk.StoredLength);
                writer.Write(chunk.UncompressedLength);
                writer.Write(chunk.Checksum);
            }

            ReplayBinarySerializer.WriteFourCharacterCode(writer, ReplayBinarySerializer.FooterMagic);
            writer.Write(indexOffset);
            writer.Write(finalIndex.Count);
        }

        private ReplayHeaderDto BuildStableFinalizeHeader(ReplayHeaderDto finalHeader)
        {
            ReplayHeaderDto written = this.recoveryManifest.Header ?? new ReplayHeaderDto();
            finalHeader = finalHeader ?? written;
            // Keep variable-length string fields identical to the bytes written at open so the
            // header region can be patched in place without shifting chunk offsets.
            return new ReplayHeaderDto
            {
                Magic = written.Magic,
                FormatVersion = written.FormatVersion,
                ModVersion = written.ModVersion,
                GameVersion = written.GameVersion,
                ServerName = written.ServerName,
                RecordedBy = written.RecordedBy,
                StartedUtcTicks = written.StartedUtcTicks,
                EndedUtcTicks = finalHeader.EndedUtcTicks,
                TickRate = written.TickRate > 0 ? written.TickRate : finalHeader.TickRate,
                TotalTicks = finalHeader.TotalTicks,
                EventCount = finalHeader.EventCount,
                HasScoreboard = finalHeader.HasScoreboard,
                HasChat = finalHeader.HasChat,
                HasMarkers = finalHeader.HasMarkers
            };
        }

        private bool TryRewriteHeaderInPlace(ReplayHeaderDto header)
        {
            byte[] headerBytes;
            using (MemoryStream headerStream = new MemoryStream(this.headerRegionLength + 64))
            using (BinaryWriter headerWriter = new BinaryWriter(headerStream, Encoding.UTF8))
            {
                ReplayBinarySerializer.WriteHeaderTo(headerWriter, header);
                headerWriter.Flush();
                headerBytes = headerStream.ToArray();
            }

            if (headerBytes.Length != this.headerRegionLength)
            {
                ReplayModLog.Warning(
                    "Replay header size changed during finalize (" +
                    this.headerRegionLength + " -> " + headerBytes.Length + "); using copy path.");
                return false;
            }

            this.tempStream.Seek(this.headerRegionStart, SeekOrigin.Begin);
            this.tempStream.Write(headerBytes, 0, headerBytes.Length);
            this.tempStream.Seek(0L, SeekOrigin.End);
            return true;
        }

        /// <summary>
        /// Game thread: hands the filled payload buffer to the worker and starts a fresh chunk.
        /// No compression, copying, or disk I/O happens here.
        /// </summary>
        private void EnqueueCurrentChunk()
        {
            if (this.currentChunkEventCount <= 0)
            {
                return;
            }

            this.activePayloadBuffer.Writer.Flush();
            PendingChunkJob job = new PendingChunkJob
            {
                Buffer = this.activePayloadBuffer,
                FirstTick = this.currentChunkFirstTick,
                LastTick = this.currentChunkLastTick,
                EventCount = this.currentChunkEventCount
            };

            int pendingCount;
            bool warnQueueDepth = false;
            lock (this.syncRoot)
            {
                if (this.stopRequested)
                {
                    throw new InvalidOperationException("Replay chunk writer is shutting down; cannot append more chunks.");
                }

                // Swap in a recycled buffer so the next events never wait on the worker.
                this.activePayloadBuffer = this.sparePayloadBuffers.Count > 0
                    ? this.sparePayloadBuffers.Pop()
                    : new ChunkPayloadBuffer();
                this.pendingJobs.Enqueue(job);
                pendingCount = this.pendingJobs.Count;
                if (pendingCount > PendingChunkWarningThreshold && !this.queueDepthWarningLogged)
                {
                    this.queueDepthWarningLogged = true;
                    warnQueueDepth = true;
                }

                Monitor.PulseAll(this.syncRoot);
            }

            this.currentChunkFirstTick = -1;
            this.currentChunkLastTick = -1;
            this.currentChunkEventCount = 0;

            if (warnQueueDepth)
            {
                ReplayModLog.Warning(
                    "Replay chunk writer has " + pendingCount + " chunks waiting for the background worker; " +
                    "disk or CPU may be falling behind. Chunks are kept, not dropped.");
            }
        }

        /// <summary>
        /// Background worker: dequeues chunk jobs strictly in FIFO order and writes each one.
        /// The first failure is stored for the game thread to rethrow; remaining jobs are dropped
        /// because the temp stream state is no longer trustworthy.
        /// </summary>
        private void WorkerLoop()
        {
            while (true)
            {
                PendingChunkJob job;
                lock (this.syncRoot)
                {
                    while (this.pendingJobs.Count == 0 && !this.stopRequested)
                    {
                        Monitor.Wait(this.syncRoot);
                    }

                    if (this.pendingJobs.Count == 0)
                    {
                        return;
                    }

                    job = this.pendingJobs.Dequeue();
                    this.workerBusy = true;
                }

                Exception failure = null;
                try
                {
                    this.ProcessChunkJob(job);
                }
                catch (Exception exception)
                {
                    failure = exception;
                }

                lock (this.syncRoot)
                {
                    this.workerBusy = false;
                    if (failure != null)
                    {
                        if (this.workerFailure == null)
                        {
                            this.workerFailure = failure;
                        }

                        this.pendingJobs.Clear();
                    }

                    Monitor.PulseAll(this.syncRoot);
                }

                if (failure != null)
                {
                    ReplayModLog.Error("Replay chunk background writer failed: " + failure);
                    return;
                }
            }
        }

        private void ProcessChunkJob(PendingChunkJob job)
        {
            byte[] payload = job.Buffer.Stream.ToArray();
            this.ReturnPayloadBuffer(job.Buffer);
            ReplayBinarySerializer.ChunkPayloadStorage storedPayload = ReplayBinarySerializer.CreateChunkPayloadStorage(payload, this.compressionMode, this.encodingMode);
            long tempOffset = this.tempStream.Position;
            ReplayBinarySerializer.WriteFourCharacterCode(this.tempWriter, ReplayBinarySerializer.ChunkMagic);
            this.tempWriter.Write(job.FirstTick);
            this.tempWriter.Write(job.LastTick);
            this.tempWriter.Write(job.EventCount);
            this.tempWriter.Write(storedPayload.CompressionMode);
            this.tempWriter.Write(storedPayload.EncodingMode);
            this.tempWriter.Write(storedPayload.StoredLength);
            this.tempWriter.Write(storedPayload.UncompressedLength);
            this.tempWriter.Write(storedPayload.Checksum);
            this.tempWriter.Write(storedPayload.StoredPayload);
            this.tempWriter.Flush();
            bool hardFlushed = this.FlushTempStream();

            ReplayChunkRecord chunk = new ReplayChunkRecord
            {
                FirstTick = job.FirstTick,
                LastTick = job.LastTick,
                EventCount = job.EventCount,
                TempOffset = tempOffset,
                Length = (int)(this.tempStream.Position - tempOffset),
                CompressionMode = storedPayload.CompressionMode,
                EncodingMode = storedPayload.EncodingMode,
                StoredLength = storedPayload.StoredLength,
                UncompressedLength = storedPayload.UncompressedLength,
                Checksum = storedPayload.Checksum
            };

            int completedChunkCount;
            lock (this.syncRoot)
            {
                this.chunks.Add(chunk);
                completedChunkCount = this.chunks.Count;
            }

            // Incremental bookkeeping: O(1) per chunk instead of rescanning every chunk record.
            this.recoveryManifest.LastCompletedChunkUtcTicks = DateTime.UtcNow.Ticks;
            this.recoveryManifest.CompletedChunkCount = completedChunkCount;
            this.recoveryManifest.CompletedEventCount += chunk.EventCount;
            this.recoveryManifest.LastTick = Math.Max(this.recoveryManifest.LastTick, chunk.LastTick);
            this.recoveryManifestDirty = true;

            // Disk write is throttled; force it for the first chunk and whenever the chunk data
            // was just fsync'd so the manifest is never staler than the durable payload.
            bool firstChunkOfSession = completedChunkCount == 1;
            this.WriteRecoveryManifestIfDue(firstChunkOfSession || hardFlushed);
        }

        private void ReturnPayloadBuffer(ChunkPayloadBuffer buffer)
        {
            if (buffer == null)
            {
                return;
            }

            buffer.Stream.SetLength(0L);
            lock (this.syncRoot)
            {
                if (this.sparePayloadBuffers.Count < MaxSparePayloadBuffers)
                {
                    this.sparePayloadBuffers.Push(buffer);
                    return;
                }
            }

            buffer.Dispose();
        }

        /// <summary>
        /// Blocks until the worker has consumed every queued job (or failed, or the timeout
        /// elapses). Does not stop the worker.
        /// </summary>
        private void WaitForPendingChunks(TimeSpan timeout)
        {
            DateTime deadline = DateTime.UtcNow + timeout;
            lock (this.syncRoot)
            {
                while ((this.pendingJobs.Count > 0 || this.workerBusy) && this.workerFailure == null && this.workerThread.IsAlive)
                {
                    TimeSpan remaining = deadline - DateTime.UtcNow;
                    if (remaining <= TimeSpan.Zero || !Monitor.Wait(this.syncRoot, remaining))
                    {
                        throw new TimeoutException("Replay chunk worker did not drain pending chunks in time.");
                    }
                }
            }
        }

        /// <summary>
        /// Asks the worker to exit (after draining, or immediately when discarding) and joins it.
        /// Returns false when the join timed out. Idempotent; safe to call from any thread.
        /// </summary>
        private bool ShutdownWorker(bool discardPendingJobs, TimeSpan timeout)
        {
            if (this.workerJoined)
            {
                return true;
            }

            lock (this.syncRoot)
            {
                this.stopRequested = true;
                if (discardPendingJobs)
                {
                    while (this.pendingJobs.Count > 0)
                    {
                        this.pendingJobs.Dequeue().Buffer.Dispose();
                    }
                }

                Monitor.PulseAll(this.syncRoot);
            }

            if (this.workerThread == null || this.workerThread == Thread.CurrentThread)
            {
                this.workerJoined = true;
                return true;
            }

            if (!this.workerThread.Join(timeout))
            {
                return false;
            }

            this.workerJoined = true;
            return true;
        }

        private List<ReplayChunkRecord> SnapshotChunks()
        {
            lock (this.syncRoot)
            {
                return new List<ReplayChunkRecord>(this.chunks);
            }
        }

        private void ThrowIfWorkerFailed()
        {
            Exception failure;
            lock (this.syncRoot)
            {
                failure = this.workerFailure;
            }

            if (failure != null)
            {
                throw new IOException("Replay chunk background writer failed: " + failure.Message, failure);
            }
        }

        /// <summary>
        /// Worker only. Flushes the temp stream and returns true when a hard (fsync) flush was performed.
        /// </summary>
        private bool FlushTempStream()
        {
            this.tempStream.Flush();
            this.chunksSinceHardFlush++;
            long nowTicks = DateTime.UtcNow.Ticks;
            bool dueByCount = this.chunksSinceHardFlush >= HardFlushEveryChunks;
            bool dueByTime = nowTicks - this.lastHardFlushUtcTicks >= HardFlushIntervalTicks;
            if (!dueByCount && !dueByTime)
            {
                return false;
            }

            try
            {
                this.tempStream.Flush(true);
            }
            catch
            {
            }

            this.chunksSinceHardFlush = 0;
            this.lastHardFlushUtcTicks = nowTicks;
            return true;
        }

        private void TrackTimelineSourceEvent(ReplayEventDto replayEvent)
        {
            if (replayEvent == null || string.IsNullOrEmpty(replayEvent.Type))
            {
                return;
            }

            if (replayEvent.Type == "GoalScored" || replayEvent.Type == "Marker")
            {
                this.timelineSourceEvents.Add(replayEvent);
                return;
            }

            if (replayEvent.Type != "GameState")
            {
                return;
            }

            // RecordSample emits GameState every tick. Keep only timeline-relevant transitions so
            // GameOver summary work stays O(periods/goals), not O(ticks).
            GameStatePayload gameState = replayEvent.Payload as GameStatePayload;
            if (!ShouldRetainTimelineGameState(this.lastTrackedTimelineGameState, gameState))
            {
                return;
            }

            this.lastTrackedTimelineGameState = gameState;
            this.timelineSourceEvents.Add(replayEvent);
        }

        private static bool ShouldRetainTimelineGameState(GameStatePayload previous, GameStatePayload current)
        {
            if (current == null)
            {
                return false;
            }

            if (previous == null)
            {
                return true;
            }

            return !string.Equals(previous.Phase, current.Phase, StringComparison.Ordinal) ||
                previous.Period != current.Period ||
                previous.BlueScore != current.BlueScore ||
                previous.RedScore != current.RedScore ||
                previous.IsOvertime != current.IsOvertime;
        }

        /// <summary>
        /// Worker only (or the finalizing thread after the worker is joined). Writes the recovery
        /// manifest when it has unpersisted changes and either <paramref name="force"/> is set or
        /// the throttle interval has elapsed.
        /// </summary>
        private void WriteRecoveryManifestIfDue(bool force)
        {
            if (!this.recoveryManifestDirty)
            {
                return;
            }

            if (!force && DateTime.UtcNow.Ticks - this.lastRecoveryManifestUtcTicks < RecoveryManifestIntervalTicks)
            {
                return;
            }

            this.WriteRecoveryManifest();
        }

        private void WriteRecoveryManifest()
        {
            // Stamp before writing so a failing disk is retried at most once per interval.
            this.lastRecoveryManifestUtcTicks = DateTime.UtcNow.Ticks;
            try
            {
                File.WriteAllText(this.recoveryPath, JsonConvert.SerializeObject(this.recoveryManifest, Formatting.None));
                this.recoveryManifestDirty = false;
            }
            catch (Exception exception)
            {
                ReplayModLog.Warning("Failed to write replay recovery manifest: " + exception.Message);
            }
        }

        private void ThrowIfDisposed()
        {
            if (this.disposed)
            {
                throw new ObjectDisposedException("ReplayChunkedRecordingWriter");
            }
        }

        private static ReplayHeaderDto CloneHeaderForRecording(ReplayHeaderDto header)
        {
            header = header ?? new ReplayHeaderDto();
            return new ReplayHeaderDto
            {
                Magic = header.Magic,
                FormatVersion = header.FormatVersion,
                ModVersion = header.ModVersion,
                GameVersion = header.GameVersion,
                ServerName = header.ServerName,
                RecordedBy = header.RecordedBy,
                StartedUtcTicks = header.StartedUtcTicks,
                EndedUtcTicks = 0L,
                TickRate = header.TickRate,
                TotalTicks = 0,
                EventCount = 0,
                HasScoreboard = header.HasScoreboard,
                HasChat = header.HasChat,
                HasMarkers = header.HasMarkers
            };
        }

        private static void CopyBytes(Stream source, Stream destination, int byteCount, byte[] buffer)
        {
            int remaining = byteCount;
            while (remaining > 0)
            {
                int read = source.Read(buffer, 0, Math.Min(buffer.Length, remaining));
                if (read <= 0)
                {
                    throw new EndOfStreamException("Unexpected end of replay chunk temp file.");
                }

                destination.Write(buffer, 0, read);
                remaining -= read;
            }
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
            }
        }

        /// <summary>
        /// A reusable in-memory chunk payload. Owned by the game thread while active, by the
        /// worker while its job is being processed, and by the spare pool in between.
        /// </summary>
        private sealed class ChunkPayloadBuffer : IDisposable
        {
            public readonly MemoryStream Stream;
            public readonly BinaryWriter Writer;

            public ChunkPayloadBuffer()
            {
                this.Stream = new MemoryStream(256 * 1024);
                this.Writer = new BinaryWriter(this.Stream, Encoding.UTF8);
            }

            public void Dispose()
            {
                this.Writer.Dispose();
                this.Stream.Dispose();
            }
        }

        private sealed class PendingChunkJob
        {
            public ChunkPayloadBuffer Buffer;
            public int FirstTick;
            public int LastTick;
            public int EventCount;
        }

        private struct ReplayChunkRecord
        {
            public int FirstTick;
            public int LastTick;
            public int EventCount;
            public long TempOffset;
            public long FinalOffset;
            public int Length;
            public int CompressionMode;
            public int EncodingMode;
            public int StoredLength;
            public int UncompressedLength;
            public uint Checksum;
        }
    }
}
