using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json;

namespace PuckReplayMod
{
    public sealed class ReplayChunkedRecordingWriter : IDisposable
    {
        private const int MaxEventsPerChunk = 300;
        private const int MaxChunkPayloadBytes = 1024 * 1024;
        private readonly string tempPath;
        private readonly FileStream tempStream;
        private readonly BinaryWriter tempWriter;
        private readonly string recoveryPath;
        private readonly ReplayRecoveryManifest recoveryManifest;
        private readonly MemoryStream chunkPayload;
        private readonly BinaryWriter chunkWriter;
        private readonly int compressionMode;
        private readonly int encodingMode;
        private readonly List<ReplayChunkRecord> chunks = new List<ReplayChunkRecord>();
        private readonly List<ReplayKeyframeDto> keyframes = new List<ReplayKeyframeDto>();
        private bool disposed;
        private int currentChunkFirstTick;
        private int currentChunkLastTick;
        private int currentChunkEventCount;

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
                Header = header ?? new ReplayHeaderDto(),
                ContainerVersion = ReplayModConstants.ReplayBinaryFormatVersion
            };
            Directory.CreateDirectory(Path.GetDirectoryName(tempPath));
            this.tempStream = File.Create(tempPath);
            this.tempWriter = new BinaryWriter(this.tempStream, Encoding.UTF8);
            this.chunkPayload = new MemoryStream(256 * 1024);
            this.chunkWriter = new BinaryWriter(this.chunkPayload, Encoding.UTF8);
            this.currentChunkFirstTick = -1;
            this.currentChunkLastTick = -1;
            this.WriteRecoveryManifest();
        }

        public string TempPath
        {
            get { return this.tempPath; }
        }

        public int ChunkCount
        {
            get { return this.chunks.Count + (this.currentChunkEventCount > 0 ? 1 : 0); }
        }

        public void AppendEvent(ReplayEventDto replayEvent)
        {
            this.ThrowIfDisposed();
            replayEvent = replayEvent ?? new ReplayEventDto();
            if (this.currentChunkEventCount == 0)
            {
                this.currentChunkFirstTick = replayEvent.Tick;
            }

            this.currentChunkLastTick = replayEvent.Tick;
            ReplayBinarySerializer.WriteEventTo(this.chunkWriter, replayEvent);
            this.currentChunkEventCount++;
            if (this.currentChunkEventCount >= MaxEventsPerChunk || this.chunkPayload.Length >= MaxChunkPayloadBytes)
            {
                this.FlushChunk();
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

        public void Complete(string finalPath, ReplayHeaderDto header)
        {
            this.ThrowIfDisposed();
            if (string.IsNullOrEmpty(finalPath))
            {
                throw new ArgumentException("Final path is empty.", "finalPath");
            }

            this.FlushChunk();
            this.tempWriter.Flush();
            this.tempStream.Flush();

            Directory.CreateDirectory(Path.GetDirectoryName(finalPath));
            List<ReplayChunkRecord> finalIndex = new List<ReplayChunkRecord>(this.chunks.Count);
            using (FileStream finalStream = File.Create(finalPath))
            using (BinaryWriter finalWriter = new BinaryWriter(finalStream, Encoding.UTF8))
            {
                ReplayBinarySerializer.WritePrelude(finalWriter, ReplayModConstants.ReplayBinaryFormatVersion);
                ReplayBinarySerializer.WriteHeaderTo(finalWriter, header);

                byte[] buffer = new byte[128 * 1024];
                for (int i = 0; i < this.chunks.Count; i++)
                {
                    ReplayChunkRecord chunk = this.chunks[i];
                    long finalOffset = finalStream.Position;
                    this.tempStream.Seek(chunk.TempOffset, SeekOrigin.Begin);
                    CopyBytes(this.tempStream, finalStream, chunk.Length, buffer);
                    chunk.FinalOffset = finalOffset;
                    finalIndex.Add(chunk);
                }

                long indexOffset = finalStream.Position;
                if (this.keyframes.Count > 0)
                {
                    ReplayBinarySerializer.WriteFourCharacterCode(finalWriter, ReplayBinarySerializer.KeyframeMagic);
                    finalWriter.Write(this.keyframes.Count);
                    for (int i = 0; i < this.keyframes.Count; i++)
                    {
                        ReplayKeyframeDto keyframe = this.keyframes[i];
                        finalWriter.Write(keyframe.Tick);
                        finalWriter.Write(keyframe.Snapshot != null);
                        if (keyframe.Snapshot != null)
                        {
                            ReplayBinarySerializer.WriteInitialSnapshotTo(finalWriter, keyframe.Snapshot);
                        }
                    }
                }

                ReplayBinarySerializer.WriteFourCharacterCode(finalWriter, ReplayBinarySerializer.IndexMagic);
                finalWriter.Write(finalIndex.Count);
                for (int i = 0; i < finalIndex.Count; i++)
                {
                    ReplayChunkRecord chunk = finalIndex[i];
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
                finalWriter.Write(finalIndex.Count);
            }

            this.Dispose();
            TryDelete(this.tempPath);
            TryDelete(this.recoveryPath);
        }

        public void Abort()
        {
            this.Dispose();
            TryDelete(this.tempPath);
            TryDelete(this.recoveryPath);
        }

        public void Dispose()
        {
            if (this.disposed)
            {
                return;
            }

            this.disposed = true;
            this.chunkWriter.Dispose();
            this.chunkPayload.Dispose();
            this.tempWriter.Dispose();
            this.tempStream.Dispose();
        }

        private void FlushChunk()
        {
            if (this.currentChunkEventCount <= 0)
            {
                return;
            }

            this.chunkWriter.Flush();
            byte[] payload = this.chunkPayload.ToArray();
            ReplayBinarySerializer.ChunkPayloadStorage storedPayload = ReplayBinarySerializer.CreateChunkPayloadStorage(payload, this.compressionMode, this.encodingMode);
            long tempOffset = this.tempStream.Position;
            ReplayBinarySerializer.WriteFourCharacterCode(this.tempWriter, ReplayBinarySerializer.ChunkMagic);
            this.tempWriter.Write(this.currentChunkFirstTick);
            this.tempWriter.Write(this.currentChunkLastTick);
            this.tempWriter.Write(this.currentChunkEventCount);
            this.tempWriter.Write(storedPayload.CompressionMode);
            this.tempWriter.Write(storedPayload.EncodingMode);
            this.tempWriter.Write(storedPayload.StoredLength);
            this.tempWriter.Write(storedPayload.UncompressedLength);
            this.tempWriter.Write(storedPayload.Checksum);
            this.tempWriter.Write(storedPayload.StoredPayload);
            this.tempWriter.Flush();
            try
            {
                this.tempStream.Flush(true);
            }
            catch
            {
                this.tempStream.Flush();
            }

            this.chunks.Add(new ReplayChunkRecord
            {
                FirstTick = this.currentChunkFirstTick,
                LastTick = this.currentChunkLastTick,
                EventCount = this.currentChunkEventCount,
                TempOffset = tempOffset,
                Length = (int)(this.tempStream.Position - tempOffset),
                CompressionMode = storedPayload.CompressionMode,
                EncodingMode = storedPayload.EncodingMode,
                StoredLength = storedPayload.StoredLength,
                UncompressedLength = storedPayload.UncompressedLength,
                Checksum = storedPayload.Checksum
            });

            this.chunkPayload.SetLength(0L);
            this.currentChunkFirstTick = -1;
            this.currentChunkLastTick = -1;
            this.currentChunkEventCount = 0;
            this.recoveryManifest.LastCompletedChunkUtcTicks = DateTime.UtcNow.Ticks;
            this.recoveryManifest.CompletedChunkCount = this.chunks.Count;
            this.recoveryManifest.CompletedEventCount = 0;
            this.recoveryManifest.LastTick = 0;
            for (int i = 0; i < this.chunks.Count; i++)
            {
                this.recoveryManifest.CompletedEventCount += this.chunks[i].EventCount;
                this.recoveryManifest.LastTick = Math.Max(this.recoveryManifest.LastTick, this.chunks[i].LastTick);
            }

            this.WriteRecoveryManifest();
        }

        private void WriteRecoveryManifest()
        {
            try
            {
                File.WriteAllText(this.recoveryPath, JsonConvert.SerializeObject(this.recoveryManifest, Formatting.None));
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
