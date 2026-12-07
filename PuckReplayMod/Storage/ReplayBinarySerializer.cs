using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;

namespace PuckReplayMod
{
    public static class ReplayBinarySerializer
    {
        private const byte EventInitialSnapshot = 1;
        private const byte EventTransformFrame = 2;
        private const byte EventPlayerSpawned = 3;
        private const byte EventPlayerDespawned = 4;
        private const byte EventPlayerBodySpawned = 5;
        private const byte EventPlayerBodyDespawned = 6;
        private const byte EventPuckSpawned = 7;
        private const byte EventPuckDespawned = 8;
        private const byte EventPlayerState = 9;
        private const byte EventGameState = 10;
        private const byte EventScoreboardSnapshot = 11;
        private const byte EventChatMessage = 12;
        private const byte EventMarker = 13;
        private const byte EventStickSpawned = 14;
        private const byte EventStickDespawned = 15;
        private const byte EventGoalScored = 16;
        private const byte EventStickPuckContact = 17;
        private const byte EventPuckCarrier = 18;
        internal const string ChunkMagic = "RCH1";
        internal const string KeyframeMagic = "RKF1";
        internal const string IndexMagic = "RIDX";
        internal const string FooterMagic = "RFT1";
        private const int ChunkedFormatVersion = 5;
        private const int ChunkEnvelopeFormatVersion = 6;
        internal const int ChunkCompressionNone = 0;
        internal const int ChunkCompressionDeflate = 1;
        internal const int ChunkEncodingRawEvents = 0;
        internal const int ChunkEncodingDeltaTransformFramesV1 = 1;
        private const int ChunkHeaderV5Size = 20;
        private const int ChunkHeaderV6Size = 36;
        private const int FooterSize = 16;
        private const ushort BodyDeltaPosition = 1 << 0;
        private const ushort BodyDeltaRotation = 1 << 1;
        private const ushort BodyDeltaStamina = 1 << 2;
        private const ushort BodyDeltaSpeed = 1 << 3;
        private const ushort BodyDeltaIsSprinting = 1 << 4;
        private const ushort BodyDeltaIsSliding = 1 << 5;
        private const ushort BodyDeltaIsStopping = 1 << 6;
        private const ushort BodyDeltaIsExtendedLeft = 1 << 7;
        private const ushort BodyDeltaIsExtendedRight = 1 << 8;
        private const ushort BodyDeltaLinearVelocity = 1 << 9;
        private const ushort BodyDeltaAngularVelocity = 1 << 10;
        private const ushort BodyDeltaHasFallen = 1 << 11;
        private const ushort BodyDeltaFullMaskV6 = BodyDeltaPosition | BodyDeltaRotation | BodyDeltaStamina | BodyDeltaSpeed | BodyDeltaIsSprinting | BodyDeltaIsSliding | BodyDeltaIsStopping | BodyDeltaIsExtendedLeft | BodyDeltaIsExtendedRight;
        private const ushort BodyDeltaFullMask = BodyDeltaFullMaskV6 | BodyDeltaLinearVelocity | BodyDeltaAngularVelocity | BodyDeltaHasFallen;
        private const byte PadDeltaLeftState = 1 << 0;
        private const byte PadDeltaRightState = 1 << 1;
        private const byte PadDeltaLeftPosition = 1 << 2;
        private const byte PadDeltaLeftRotation = 1 << 3;
        private const byte PadDeltaRightPosition = 1 << 4;
        private const byte PadDeltaRightRotation = 1 << 5;
        private const byte PadDeltaHybridLeft = 1 << 6;
        private const byte PadDeltaHybridRight = 1 << 7;
        private const byte PadDeltaFullMask = PadDeltaLeftState | PadDeltaRightState | PadDeltaLeftPosition | PadDeltaLeftRotation | PadDeltaRightPosition | PadDeltaRightRotation | PadDeltaHybridLeft | PadDeltaHybridRight;
        private const byte SimpleTransformDeltaPosition = 1 << 0;
        private const byte SimpleTransformDeltaRotation = 1 << 1;
        private const byte SimpleTransformDeltaLinearVelocity = 1 << 2;
        private const byte SimpleTransformDeltaAngularVelocity = 1 << 3;
        private const byte SimpleTransformDeltaFullMaskV6 = SimpleTransformDeltaPosition | SimpleTransformDeltaRotation;
        private const byte SimpleTransformDeltaFullMask = SimpleTransformDeltaFullMaskV6 | SimpleTransformDeltaLinearVelocity | SimpleTransformDeltaAngularVelocity;
        private const byte InputDeltaLookAngle = 1 << 0;
        private const byte InputDeltaBladeAngle = 1 << 1;
        private const byte InputDeltaTrackInput = 1 << 2;
        private const byte InputDeltaLookInput = 1 << 3;
        private const byte InputDeltaMoveInput = 1 << 4;
        private const byte InputDeltaFullMaskV7 = InputDeltaLookAngle | InputDeltaBladeAngle | InputDeltaTrackInput | InputDeltaLookInput;
        private const byte InputDeltaFullMask = InputDeltaFullMaskV7 | InputDeltaMoveInput;
        private static readonly uint[] Crc32Table = CreateCrc32Table();

        public static bool IsBinaryReplay(string filePath)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
            {
                return false;
            }

            using (FileStream stream = File.OpenRead(filePath))
            {
                return HasBinaryMagic(stream);
            }
        }

        public static void Save(string filePath, ReplaySessionData session)
        {
            if (session == null)
            {
                throw new ArgumentNullException("session");
            }

            ReplayChunkedRecordingWriter writer = null;
            try
            {
                writer = new ReplayChunkedRecordingWriter(
                    filePath + ".chunks.tmp",
                    session.Header,
                    ChunkCompressionNone,
                    ChunkEncodingRawEvents);

                List<ReplayKeyframeDto> keyframes = session.Keyframes ?? new List<ReplayKeyframeDto>();
                for (int i = 0; i < keyframes.Count; i++)
                {
                    ReplayKeyframeDto keyframe = keyframes[i];
                    if (keyframe != null && keyframe.Snapshot != null)
                    {
                        writer.AddKeyframe(keyframe.Tick, keyframe.Snapshot);
                    }
                }

                List<ReplayEventDto> events = session.Events ?? new List<ReplayEventDto>();
                for (int i = 0; i < events.Count; i++)
                {
                    writer.AppendEvent(events[i]);
                }

                writer.Complete(filePath, session.Header);
                writer = null;
            }
            finally
            {
                if (writer != null)
                {
                    writer.Abort();
                }
            }
        }

        public static ReplayHeaderDto ReadHeader(string filePath)
        {
            int containerVersion;
            return ReadHeader(filePath, out containerVersion);
        }

        public static ReplayHeaderDto ReadHeader(string filePath, out int containerVersion)
        {
            using (FileStream stream = File.OpenRead(filePath))
            using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8))
            {
                containerVersion = ReadAndValidatePrelude(reader);
                return ReadHeader(reader);
            }
        }

        public static ReplaySessionData Load(string filePath)
        {
            using (FileStream stream = File.OpenRead(filePath))
            using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8))
            {
                int containerVersion = ReadAndValidatePrelude(reader);
                ReplaySessionData session = new ReplaySessionData
                {
                    Header = ReadHeader(reader),
                    Events = new List<ReplayEventDto>(),
                    ContainerVersion = containerVersion
                };

                if (containerVersion >= ChunkedFormatVersion)
                {
                    ReadChunkedEventsAndKeyframes(reader, containerVersion, session);
                    return session;
                }

                int eventCount = reader.ReadInt32();
                if (eventCount < 0)
                {
                    throw new InvalidDataException("Replay event count is invalid.");
                }

                session.Events = new List<ReplayEventDto>(eventCount);
                for (int i = 0; i < eventCount; i++)
                {
                    session.Events.Add(ReadEvent(reader, containerVersion));
                }

                return session;
            }
        }

        public static bool TryReadChunkedIndex(string filePath, out ReplayChunkedFileIndex index)
        {
            index = null;
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
            {
                return false;
            }

            using (FileStream stream = File.OpenRead(filePath))
            using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8))
            {
                int containerVersion = ReadAndValidatePrelude(reader);
                ReplayHeaderDto header = ReadHeader(reader);
                if (containerVersion < ChunkedFormatVersion)
                {
                    return false;
                }

                index = ReadChunkedIndex(reader, containerVersion, header);
                return true;
            }
        }

        public static ReplaySessionData LoadChunkRange(string filePath, ReplayChunkedFileIndex index, int startTick, int endTick)
        {
            if (index == null)
            {
                throw new ArgumentNullException("index");
            }

            if (endTick < startTick)
            {
                endTick = startTick;
            }

            using (FileStream stream = File.OpenRead(filePath))
            using (BinaryReader reader = new BinaryReader(stream, Encoding.UTF8))
            {
                int containerVersion = ReadAndValidatePrelude(reader);
                ReplayHeaderDto header = ReadHeader(reader);
                if (containerVersion < ChunkedFormatVersion)
                {
                    throw new InvalidDataException("Replay is not chunked.");
                }

                ReplaySessionData session = new ReplaySessionData
                {
                    Header = header,
                    Events = new List<ReplayEventDto>(),
                    Keyframes = index.Keyframes ?? new List<ReplayKeyframeDto>(),
                    ContainerVersion = index.ContainerVersion > 0 ? index.ContainerVersion : containerVersion
                };

                for (int i = 0; i < index.Chunks.Count; i++)
                {
                    ReplayChunkIndexEntry chunk = index.Chunks[i];
                    if (chunk == null || chunk.LastTick < startTick || chunk.FirstTick > endTick)
                    {
                        continue;
                    }

                    ReadChunkEvents(reader, containerVersion, chunk, session.Events, startTick, endTick);
                }

                return session;
            }
        }

        public static ReplayOptimizationResult OptimizeChunkedFile(string sourcePath, string destinationPath, CompressionLevel compressionLevel, bool allowDeltaEncoding)
        {
            return OptimizeChunkedFile(sourcePath, destinationPath, compressionLevel, allowDeltaEncoding, CancellationToken.None);
        }

        public static ReplayOptimizationResult OptimizeChunkedFile(string sourcePath, string destinationPath, CompressionLevel compressionLevel, bool allowDeltaEncoding, CancellationToken cancellationToken)
        {
            if (string.IsNullOrEmpty(sourcePath))
            {
                throw new ArgumentException("Source path is empty.", "sourcePath");
            }

            if (string.IsNullOrEmpty(destinationPath))
            {
                throw new ArgumentException("Destination path is empty.", "destinationPath");
            }

            cancellationToken.ThrowIfCancellationRequested();
            using (FileStream sourceStream = File.Open(sourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (BinaryReader reader = new BinaryReader(sourceStream, Encoding.UTF8))
            using (FileStream destinationStream = File.Create(destinationPath))
            using (BinaryWriter writer = new BinaryWriter(destinationStream, Encoding.UTF8))
            {
                cancellationToken.ThrowIfCancellationRequested();
                int containerVersion = ReadAndValidatePrelude(reader);
                ReplayHeaderDto header = ReadHeader(reader);
                if (containerVersion < ChunkedFormatVersion)
                {
                    throw new InvalidDataException("Only chunked binary replays can be optimized.");
                }

                ReplayChunkedFileIndex index = ReadChunkedIndex(reader, containerVersion, header);
                List<ReplayChunkIndexEntry> optimizedChunks = new List<ReplayChunkIndexEntry>(index.Chunks.Count);
                ReplayOptimizationResult result = new ReplayOptimizationResult
                {
                    FoundCount = 1,
                    OriginalBytes = sourceStream.Length
                };

                WritePrelude(writer, ReplayModConstants.ReplayBinaryFormatVersion);
                WriteHeader(writer, header);

                int requestedEncodingMode = allowDeltaEncoding ? ChunkEncodingDeltaTransformFramesV1 : ChunkEncodingRawEvents;
                for (int i = 0; i < index.Chunks.Count; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    ReplayChunkIndexEntry chunk = index.Chunks[i];
                    byte[] storedPayload = ReadStoredChunkPayload(reader, containerVersion, chunk);
                    cancellationToken.ThrowIfCancellationRequested();
                    byte[] encodedPayload = DecodeChunkPayload(chunk, storedPayload, SupportsChunkEnvelope(containerVersion));
                    List<ReplayEventDto> events = ReadChunkPayloadEvents(encodedPayload, chunk.EventCount, containerVersion, chunk.EncodingMode);
                    byte[] rawPayload = SerializeEvents(events);
                    cancellationToken.ThrowIfCancellationRequested();
                    ChunkPayloadStorage optimizedPayload = CreateChunkPayloadStorage(rawPayload, ChunkCompressionDeflate, requestedEncodingMode, compressionLevel);
                    cancellationToken.ThrowIfCancellationRequested();

                    long chunkOffset = destinationStream.Position;
                    WriteFourCharacterCode(writer, ChunkMagic);
                    writer.Write(chunk.FirstTick);
                    writer.Write(chunk.LastTick);
                    writer.Write(chunk.EventCount);
                    writer.Write(optimizedPayload.CompressionMode);
                    writer.Write(optimizedPayload.EncodingMode);
                    writer.Write(optimizedPayload.StoredLength);
                    writer.Write(optimizedPayload.UncompressedLength);
                    writer.Write(optimizedPayload.Checksum);
                    writer.Write(optimizedPayload.StoredPayload);

                    optimizedChunks.Add(new ReplayChunkIndexEntry
                    {
                        FirstTick = chunk.FirstTick,
                        LastTick = chunk.LastTick,
                        EventCount = chunk.EventCount,
                        Offset = chunkOffset,
                        Length = (int)(destinationStream.Position - chunkOffset),
                        CompressionMode = optimizedPayload.CompressionMode,
                        EncodingMode = optimizedPayload.EncodingMode,
                        StoredLength = optimizedPayload.StoredLength,
                        UncompressedLength = optimizedPayload.UncompressedLength,
                        Checksum = optimizedPayload.Checksum
                    });
                }

                if (index.Keyframes != null && index.Keyframes.Count > 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    WriteFourCharacterCode(writer, KeyframeMagic);
                    writer.Write(index.Keyframes.Count);
                    for (int i = 0; i < index.Keyframes.Count; i++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        ReplayKeyframeDto keyframe = index.Keyframes[i] ?? new ReplayKeyframeDto();
                        writer.Write(keyframe.Tick);
                        writer.Write(keyframe.Snapshot != null);
                        if (keyframe.Snapshot != null)
                        {
                            WriteInitialSnapshot(writer, keyframe.Snapshot);
                        }
                    }
                }

                cancellationToken.ThrowIfCancellationRequested();
                long indexOffset = destinationStream.Position;
                WriteFourCharacterCode(writer, IndexMagic);
                writer.Write(optimizedChunks.Count);
                for (int i = 0; i < optimizedChunks.Count; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    ReplayChunkIndexEntry chunk = optimizedChunks[i];
                    writer.Write(chunk.FirstTick);
                    writer.Write(chunk.LastTick);
                    writer.Write(chunk.EventCount);
                    writer.Write(chunk.Offset);
                    writer.Write(chunk.Length);
                    writer.Write(chunk.CompressionMode);
                    writer.Write(chunk.EncodingMode);
                    writer.Write(chunk.StoredLength);
                    writer.Write(chunk.UncompressedLength);
                    writer.Write(chunk.Checksum);
                }

                WriteFourCharacterCode(writer, FooterMagic);
                writer.Write(indexOffset);
                writer.Write(optimizedChunks.Count);
                cancellationToken.ThrowIfCancellationRequested();
                writer.Flush();
                result.OptimizedBytes = destinationStream.Length;
                return result;
            }
        }

        internal static void WritePrelude(BinaryWriter writer, int containerVersion)
        {
            WriteMagic(writer);
            writer.Write(containerVersion);
        }

        private static void WriteMagic(BinaryWriter writer)
        {
            byte[] magic = Encoding.ASCII.GetBytes(ReplayModConstants.ReplayBinaryMagic);
            writer.Write(magic);
        }

        private static bool HasBinaryMagic(Stream stream)
        {
            if (stream == null || stream.Length < ReplayModConstants.ReplayBinaryMagic.Length)
            {
                return false;
            }

            long originalPosition = stream.Position;
            byte[] expected = Encoding.ASCII.GetBytes(ReplayModConstants.ReplayBinaryMagic);
            byte[] actual = new byte[expected.Length];
            int read = stream.Read(actual, 0, actual.Length);
            stream.Position = originalPosition;
            if (read != expected.Length)
            {
                return false;
            }

            for (int i = 0; i < expected.Length; i++)
            {
                if (actual[i] != expected[i])
                {
                    return false;
                }
            }

            return true;
        }

        private static int ReadAndValidatePrelude(BinaryReader reader)
        {
            byte[] expected = Encoding.ASCII.GetBytes(ReplayModConstants.ReplayBinaryMagic);
            byte[] actual = reader.ReadBytes(expected.Length);
            if (actual.Length != expected.Length)
            {
                throw new InvalidDataException("Replay file is too small.");
            }

            for (int i = 0; i < expected.Length; i++)
            {
                if (actual[i] != expected[i])
                {
                    throw new InvalidDataException("Replay binary magic does not match " + ReplayModConstants.ReplayBinaryMagic + ".");
                }
            }

            int version = reader.ReadInt32();
            if (version < 1 || version > ReplayModConstants.ReplayBinaryFormatVersion)
            {
                throw new InvalidDataException("Replay binary format version " + version + " is not supported.");
            }

            return version;
        }

        internal static void WriteHeaderTo(BinaryWriter writer, ReplayHeaderDto header)
        {
            WriteHeader(writer, header);
        }

        internal static ReplayHeaderDto ReadHeaderFrom(BinaryReader reader)
        {
            return ReadHeader(reader);
        }

        private static void WriteHeader(BinaryWriter writer, ReplayHeaderDto header)
        {
            header = header ?? new ReplayHeaderDto();
            WriteString(writer, header.Magic);
            writer.Write(header.FormatVersion);
            WriteString(writer, header.ModVersion);
            WriteString(writer, header.GameVersion);
            WriteString(writer, header.ServerName);
            WriteString(writer, header.RecordedBy);
            writer.Write(header.StartedUtcTicks);
            writer.Write(header.EndedUtcTicks);
            writer.Write(header.TickRate);
            writer.Write(header.TotalTicks);
            writer.Write(header.EventCount);
            writer.Write(header.HasScoreboard);
            writer.Write(header.HasChat);
            writer.Write(header.HasMarkers);
        }

        private static ReplayHeaderDto ReadHeader(BinaryReader reader)
        {
            ReplayHeaderDto header = new ReplayHeaderDto
            {
                Magic = ReadString(reader),
                FormatVersion = reader.ReadInt32(),
                ModVersion = ReadString(reader),
                GameVersion = ReadString(reader),
                ServerName = ReadString(reader),
                RecordedBy = ReadString(reader),
                StartedUtcTicks = reader.ReadInt64(),
                EndedUtcTicks = reader.ReadInt64(),
                TickRate = reader.ReadInt32(),
                TotalTicks = reader.ReadInt32(),
                EventCount = reader.ReadInt32(),
                HasScoreboard = reader.ReadBoolean(),
                HasChat = reader.ReadBoolean(),
                HasMarkers = reader.ReadBoolean()
            };

            ValidateHeader(header);
            return header;
        }

        private static void ValidateHeader(ReplayHeaderDto header)
        {
            if (header == null)
            {
                throw new InvalidDataException("Replay header could not be read.");
            }

            if (header.Magic != ReplayModConstants.ReplayMagic)
            {
                throw new InvalidDataException("Replay magic does not match " + ReplayModConstants.ReplayMagic + ".");
            }

            if (header.FormatVersion > ReplayModConstants.ReplayDtoFormatVersion)
            {
                throw new InvalidDataException("Replay DTO format version " + header.FormatVersion + " is newer than this mod supports.");
            }

            if (header.TickRate <= 0)
            {
                throw new InvalidDataException("Replay tick rate is invalid.");
            }
        }

        internal static void WriteEventTo(BinaryWriter writer, ReplayEventDto replayEvent)
        {
            WriteEvent(writer, replayEvent);
        }

        private static void WriteEvent(BinaryWriter writer, ReplayEventDto replayEvent)
        {
            replayEvent = replayEvent ?? new ReplayEventDto();
            byte eventKind = ToEventKind(replayEvent.Type);
            writer.Write(replayEvent.Tick);
            writer.Write(eventKind);
            writer.Write(replayEvent.Payload != null);
            if (replayEvent.Payload == null)
            {
                return;
            }

            switch (eventKind)
            {
                case EventInitialSnapshot:
                    WriteInitialSnapshot(writer, replayEvent.Payload as InitialSnapshotPayload);
                    return;
                case EventTransformFrame:
                    WriteTransformFrame(writer, replayEvent.Payload as TransformFramePayload);
                    return;
                case EventPlayerSpawned:
                case EventPlayerDespawned:
                    WritePlayerLifecycle(writer, replayEvent.Payload as PlayerLifecyclePayload);
                    return;
                case EventPlayerBodySpawned:
                case EventPlayerBodyDespawned:
                    WriteBodyLifecycle(writer, replayEvent.Payload as BodyLifecyclePayload);
                    return;
                case EventStickSpawned:
                case EventStickDespawned:
                    WriteStickSnapshot(writer, replayEvent.Payload as StickSnapshotPayload);
                    return;
                case EventPuckSpawned:
                case EventPuckDespawned:
                    WritePuckLifecycle(writer, replayEvent.Payload as PuckLifecyclePayload);
                    return;
                case EventPlayerState:
                    WritePlayerSnapshot(writer, replayEvent.Payload as PlayerSnapshotPayload);
                    return;
                case EventGameState:
                    WriteGameState(writer, replayEvent.Payload as GameStatePayload);
                    return;
                case EventScoreboardSnapshot:
                    WriteScoreboardSnapshot(writer, replayEvent.Payload as ScoreboardSnapshotPayload);
                    return;
                case EventChatMessage:
                    WriteChatMessage(writer, replayEvent.Payload as ChatMessagePayload);
                    return;
                case EventMarker:
                    WriteMarker(writer, replayEvent.Payload as MarkerPayload);
                    return;
                case EventGoalScored:
                    WriteGoalScored(writer, replayEvent.Payload as GoalScoredPayload);
                    return;
                case EventStickPuckContact:
                    WritePuckContact(writer, replayEvent.Payload as PuckContactPayload);
                    return;
                case EventPuckCarrier:
                    WritePuckCarrier(writer, replayEvent.Payload as PuckCarrierPayload);
                    return;
                default:
                    throw new InvalidDataException("Unknown binary event kind: " + eventKind + ".");
            }
        }

        internal static ReplayEventDto ReadEventFrom(BinaryReader reader, int containerVersion)
        {
            return ReadEvent(reader, containerVersion);
        }

        private static ReplayEventDto ReadEvent(BinaryReader reader, int containerVersion)
        {
            int tick = reader.ReadInt32();
            byte eventKind = reader.ReadByte();
            bool hasPayload = reader.ReadBoolean();
            return new ReplayEventDto
            {
                Tick = tick,
                Type = ToEventName(eventKind),
                Payload = hasPayload ? ReadPayload(reader, eventKind, containerVersion) : null
            };
        }

        private static void ReadChunkedEventsAndKeyframes(BinaryReader reader, int containerVersion, ReplaySessionData session)
        {
            ReplayChunkedFileIndex index = ReadChunkedIndex(reader, containerVersion, session.Header);
            int totalEvents = 0;
            for (int i = 0; i < index.Chunks.Count; i++)
            {
                totalEvents += index.Chunks[i].EventCount;
            }

            session.Keyframes = index.Keyframes ?? new List<ReplayKeyframeDto>();
            session.Events = new List<ReplayEventDto>(totalEvents);
            for (int i = 0; i < index.Chunks.Count; i++)
            {
                ReadChunkEvents(reader, containerVersion, index.Chunks[i], session.Events, int.MinValue, int.MaxValue);
            }
        }

        private static ReplayChunkedFileIndex ReadChunkedIndex(BinaryReader reader, int containerVersion, ReplayHeaderDto header)
        {
            Stream stream = reader.BaseStream;
            if (stream.Length < FooterSize)
            {
                throw new InvalidDataException("Chunked replay is missing its footer.");
            }

            stream.Seek(-FooterSize, SeekOrigin.End);
            string footerMagic = ReadFourCharacterCode(reader);
            if (footerMagic != FooterMagic)
            {
                throw new InvalidDataException("Chunked replay footer is missing.");
            }

            long indexOffset = reader.ReadInt64();
            int footerChunkCount = reader.ReadInt32();
            if (indexOffset < 0L || indexOffset >= stream.Length || footerChunkCount < 0)
            {
                throw new InvalidDataException("Chunked replay footer is invalid.");
            }

            ReplayChunkedFileIndex index = new ReplayChunkedFileIndex
            {
                ContainerVersion = containerVersion,
                Header = header,
                Keyframes = new List<ReplayKeyframeDto>(),
                Chunks = new List<ReplayChunkIndexEntry>(footerChunkCount)
            };

            stream.Seek(indexOffset, SeekOrigin.Begin);
            if (PeekFourCharacterCode(reader) == KeyframeMagic)
            {
                ReadFourCharacterCode(reader);
                int keyframeCount = reader.ReadInt32();
                if (keyframeCount < 0)
                {
                    throw new InvalidDataException("Replay keyframe count is invalid.");
                }

                index.Keyframes = new List<ReplayKeyframeDto>(keyframeCount);
                for (int i = 0; i < keyframeCount; i++)
                {
                    int tick = reader.ReadInt32();
                    bool hasSnapshot = reader.ReadBoolean();
                    index.Keyframes.Add(new ReplayKeyframeDto
                    {
                        Tick = tick,
                        Snapshot = hasSnapshot ? ReadInitialSnapshot(reader, containerVersion) : null
                    });
                }
            }

            string indexMagic = ReadFourCharacterCode(reader);
            if (indexMagic != IndexMagic)
            {
                throw new InvalidDataException("Chunked replay index is missing.");
            }

            int chunkCount = reader.ReadInt32();
            if (chunkCount < 0 || chunkCount != footerChunkCount)
            {
                throw new InvalidDataException("Chunked replay index count is invalid.");
            }

            for (int i = 0; i < chunkCount; i++)
            {
                ReplayChunkIndexEntry entry = new ReplayChunkIndexEntry
                {
                    FirstTick = reader.ReadInt32(),
                    LastTick = reader.ReadInt32(),
                    EventCount = reader.ReadInt32(),
                    Offset = reader.ReadInt64(),
                    Length = reader.ReadInt32()
                };
                if (containerVersion >= ChunkEnvelopeFormatVersion)
                {
                    entry.CompressionMode = reader.ReadInt32();
                    entry.EncodingMode = reader.ReadInt32();
                    entry.StoredLength = reader.ReadInt32();
                    entry.UncompressedLength = reader.ReadInt32();
                    entry.Checksum = reader.ReadUInt32();
                }
                else
                {
                    entry.CompressionMode = ChunkCompressionNone;
                    entry.EncodingMode = ChunkEncodingRawEvents;
                    entry.StoredLength = Math.Max(0, entry.Length - ChunkHeaderV5Size);
                    entry.UncompressedLength = entry.StoredLength;
                    entry.Checksum = 0;
                }

                int minimumChunkLength = containerVersion >= ChunkEnvelopeFormatVersion ? ChunkHeaderV6Size : ChunkHeaderV5Size;
                if (entry.EventCount < 0 ||
                    entry.Offset < 0L ||
                    entry.Length < minimumChunkLength ||
                    entry.StoredLength < 0 ||
                    entry.UncompressedLength < 0 ||
                    entry.Length < minimumChunkLength + entry.StoredLength)
                {
                    throw new InvalidDataException("Chunked replay index entry is invalid.");
                }

                index.Chunks.Add(entry);
            }

            return index;
        }

        private static void ReadChunkEvents(BinaryReader reader, int containerVersion, ReplayChunkIndexEntry chunk, List<ReplayEventDto> events, int startTick, int endTick)
        {
            Stream stream = reader.BaseStream;
            byte[] payload = ReadStoredChunkPayload(reader, containerVersion, chunk);

            byte[] rawPayload = DecodeChunkPayload(chunk, payload, containerVersion >= ChunkEnvelopeFormatVersion);
            List<ReplayEventDto> chunkEvents = ReadChunkPayloadEvents(rawPayload, chunk.EventCount, containerVersion, chunk.EncodingMode);
            for (int i = 0; i < chunkEvents.Count; i++)
            {
                ReplayEventDto replayEvent = chunkEvents[i];
                if (replayEvent.Tick >= startTick && replayEvent.Tick <= endTick)
                {
                    events.Add(replayEvent);
                }
            }

            stream.Seek(chunk.Offset + chunk.Length, SeekOrigin.Begin);
        }

        private static byte[] ReadStoredChunkPayload(BinaryReader reader, int containerVersion, ReplayChunkIndexEntry chunk)
        {
            Stream stream = reader.BaseStream;
            stream.Seek(chunk.Offset, SeekOrigin.Begin);
            string chunkMagic = ReadFourCharacterCode(reader);
            if (chunkMagic != ChunkMagic)
            {
                throw new InvalidDataException("Replay chunk magic is invalid.");
            }

            int firstTick = reader.ReadInt32();
            int lastTick = reader.ReadInt32();
            int eventCount = reader.ReadInt32();
            int compressionMode = ChunkCompressionNone;
            int encodingMode = ChunkEncodingRawEvents;
            int storedLength;
            int uncompressedLength;
            uint checksum = 0;
            if (containerVersion >= ChunkEnvelopeFormatVersion)
            {
                compressionMode = reader.ReadInt32();
                encodingMode = reader.ReadInt32();
                storedLength = reader.ReadInt32();
                uncompressedLength = reader.ReadInt32();
                checksum = reader.ReadUInt32();
            }
            else
            {
                storedLength = reader.ReadInt32();
                uncompressedLength = storedLength;
            }

            if (eventCount != chunk.EventCount ||
                firstTick != chunk.FirstTick ||
                lastTick != chunk.LastTick ||
                compressionMode != chunk.CompressionMode ||
                encodingMode != chunk.EncodingMode ||
                storedLength != chunk.StoredLength ||
                uncompressedLength != chunk.UncompressedLength ||
                checksum != chunk.Checksum ||
                storedLength < 0 ||
                uncompressedLength < 0)
            {
                throw new InvalidDataException("Replay chunk header does not match its index.");
            }

            if (!IsSupportedChunkEncoding(encodingMode))
            {
                throw new InvalidDataException("Replay chunk encoding is not supported by this version.");
            }

            if (compressionMode == ChunkCompressionNone && storedLength != uncompressedLength)
            {
                throw new InvalidDataException("Replay chunk raw payload length is invalid.");
            }
            else if (compressionMode != ChunkCompressionNone && compressionMode != ChunkCompressionDeflate)
            {
                throw new InvalidDataException("Replay chunk compression is not supported by this version.");
            }

            long payloadEnd = stream.Position + storedLength;
            if (payloadEnd > stream.Length)
            {
                throw new EndOfStreamException("Replay chunk payload is incomplete.");
            }

            byte[] payload = reader.ReadBytes(storedLength);
            if (payload.Length != storedLength)
            {
                throw new EndOfStreamException("Replay chunk payload is incomplete.");
            }

            return payload;
        }

        internal static ChunkPayloadStorage CreateChunkPayloadStorage(byte[] rawPayload, int requestedCompressionMode)
        {
            return CreateChunkPayloadStorage(rawPayload, requestedCompressionMode, ChunkEncodingRawEvents);
        }

        internal static ChunkPayloadStorage CreateChunkPayloadStorage(byte[] rawPayload, int requestedCompressionMode, int requestedEncodingMode)
        {
            return CreateChunkPayloadStorage(rawPayload, requestedCompressionMode, requestedEncodingMode, CompressionLevel.Fastest);
        }

        internal static ChunkPayloadStorage CreateChunkPayloadStorage(byte[] rawPayload, int requestedCompressionMode, int requestedEncodingMode, CompressionLevel compressionLevel)
        {
            rawPayload = rawPayload ?? new byte[0];
            if (requestedCompressionMode != ChunkCompressionNone && requestedCompressionMode != ChunkCompressionDeflate)
            {
                throw new InvalidDataException("Replay chunk compression is not supported by this version.");
            }

            if (!IsSupportedChunkEncoding(requestedEncodingMode))
            {
                throw new InvalidDataException("Replay chunk encoding is not supported by this version.");
            }

            // Single compression pass: pick the encoding by comparing uncompressed sizes, then
            // Deflate and checksum only the chosen candidate. Delta-encoded transform frames are
            // smaller and more compressible than raw ones, so compressing both was a wasted pass.
            byte[] encodedPayload = rawPayload;
            int encodingMode = ChunkEncodingRawEvents;
            if (requestedEncodingMode == ChunkEncodingDeltaTransformFramesV1 && rawPayload.Length > 0)
            {
                byte[] deltaPayload = EncodeDeltaTransformFrames(rawPayload);
                if (deltaPayload.Length <= rawPayload.Length)
                {
                    encodedPayload = deltaPayload;
                    encodingMode = ChunkEncodingDeltaTransformFramesV1;
                }
            }

            return BuildChunkPayloadStorage(encodedPayload, encodingMode, requestedCompressionMode, compressionLevel);
        }

        private static ChunkPayloadStorage BuildChunkPayloadStorage(byte[] encodedPayload, int encodingMode, int requestedCompressionMode)
        {
            return BuildChunkPayloadStorage(encodedPayload, encodingMode, requestedCompressionMode, CompressionLevel.Fastest);
        }

        private static ChunkPayloadStorage BuildChunkPayloadStorage(byte[] encodedPayload, int encodingMode, int requestedCompressionMode, CompressionLevel compressionLevel)
        {
            encodedPayload = encodedPayload ?? new byte[0];
            byte[] storedPayload = encodedPayload;
            int compressionMode = ChunkCompressionNone;
            if (requestedCompressionMode == ChunkCompressionDeflate && encodedPayload.Length > 0)
            {
                byte[] compressedPayload = CompressDeflate(encodedPayload, compressionLevel);
                if (compressedPayload.Length < encodedPayload.Length)
                {
                    storedPayload = compressedPayload;
                    compressionMode = ChunkCompressionDeflate;
                }
            }

            return new ChunkPayloadStorage
            {
                CompressionMode = compressionMode,
                EncodingMode = encodingMode,
                StoredLength = storedPayload.Length,
                UncompressedLength = encodedPayload.Length,
                Checksum = ComputeChunkChecksum(encodedPayload),
                StoredPayload = storedPayload
            };
        }

        private static byte[] SerializeEvents(List<ReplayEventDto> events)
        {
            events = events ?? new List<ReplayEventDto>();
            using (MemoryStream output = new MemoryStream())
            using (BinaryWriter writer = new BinaryWriter(output, Encoding.UTF8))
            {
                for (int i = 0; i < events.Count; i++)
                {
                    WriteEvent(writer, events[i]);
                }

                return output.ToArray();
            }
        }

        internal static byte[] DecodeChunkPayload(ReplayChunkIndexEntry chunk, byte[] storedPayload, bool verifyChecksum)
        {
            if (chunk == null)
            {
                throw new ArgumentNullException("chunk");
            }

            storedPayload = storedPayload ?? new byte[0];
            if (storedPayload.Length != chunk.StoredLength)
            {
                throw new InvalidDataException("Replay chunk stored payload length is invalid.");
            }

            if (!IsSupportedChunkEncoding(chunk.EncodingMode))
            {
                throw new InvalidDataException("Replay chunk encoding is not supported by this version.");
            }

            byte[] rawPayload;
            if (chunk.CompressionMode == ChunkCompressionNone)
            {
                if (chunk.StoredLength != chunk.UncompressedLength)
                {
                    throw new InvalidDataException("Replay chunk raw payload length is invalid.");
                }

                rawPayload = storedPayload;
            }
            else if (chunk.CompressionMode == ChunkCompressionDeflate)
            {
                rawPayload = DecompressDeflate(storedPayload, chunk.UncompressedLength);
            }
            else
            {
                throw new InvalidDataException("Replay chunk compression is not supported by this version.");
            }

            if (rawPayload.Length != chunk.UncompressedLength)
            {
                throw new InvalidDataException("Replay chunk uncompressed payload length is invalid.");
            }

            if (verifyChecksum && ComputeChunkChecksum(rawPayload) != chunk.Checksum)
            {
                throw new InvalidDataException("Replay chunk checksum failed.");
            }

            return rawPayload;
        }

        internal static List<ReplayEventDto> ReadChunkPayloadEvents(byte[] payload, int eventCount, int containerVersion, int encodingMode)
        {
            if (eventCount < 0)
            {
                throw new InvalidDataException("Replay chunk event count is invalid.");
            }

            if (!IsSupportedChunkEncoding(encodingMode))
            {
                throw new InvalidDataException("Replay chunk encoding is not supported by this version.");
            }

            payload = payload ?? new byte[0];
            List<ReplayEventDto> events = new List<ReplayEventDto>(eventCount);
            using (MemoryStream payloadStream = new MemoryStream(payload, false))
            using (BinaryReader payloadReader = new BinaryReader(payloadStream, Encoding.UTF8))
            {
                DeltaTransformChunkState state = encodingMode == ChunkEncodingDeltaTransformFramesV1 ? new DeltaTransformChunkState() : null;
                for (int eventIndex = 0; eventIndex < eventCount; eventIndex++)
                {
                    ReplayEventDto replayEvent = encodingMode == ChunkEncodingDeltaTransformFramesV1
                        ? ReadDeltaEncodedEvent(payloadReader, containerVersion, state)
                        : ReadEvent(payloadReader, containerVersion);
                    events.Add(replayEvent);
                }

                if (payloadStream.Position != payloadStream.Length)
                {
                    throw new InvalidDataException("Replay chunk payload has trailing bytes.");
                }
            }

            return events;
        }

        private static byte[] EncodeDeltaTransformFrames(byte[] rawPayload)
        {
            rawPayload = rawPayload ?? new byte[0];
            if (rawPayload.Length == 0)
            {
                return rawPayload;
            }

            using (MemoryStream input = new MemoryStream(rawPayload, false))
            using (BinaryReader reader = new BinaryReader(input, Encoding.UTF8))
            using (MemoryStream output = new MemoryStream(rawPayload.Length))
            using (BinaryWriter writer = new BinaryWriter(output, Encoding.UTF8))
            {
                DeltaTransformChunkState state = new DeltaTransformChunkState();
                while (input.Position < input.Length)
                {
                    ReplayEventDto replayEvent = ReadEvent(reader, ReplayModConstants.ReplayBinaryFormatVersion);
                    byte eventKind = ToEventKind(replayEvent.Type);
                    if (eventKind == EventTransformFrame && replayEvent.Payload != null)
                    {
                        writer.Write(replayEvent.Tick);
                        writer.Write(eventKind);
                        writer.Write(true);
                        WriteDeltaTransformFrame(writer, replayEvent.Payload as TransformFramePayload, state);
                    }
                    else
                    {
                        WriteEvent(writer, replayEvent);
                        ApplyDeltaLifecycleReset(state, replayEvent, eventKind);
                    }
                }

                return output.ToArray();
            }
        }

        private static ReplayEventDto ReadDeltaEncodedEvent(BinaryReader reader, int containerVersion, DeltaTransformChunkState state)
        {
            int tick = reader.ReadInt32();
            byte eventKind = reader.ReadByte();
            bool hasPayload = reader.ReadBoolean();
            ReplayEventDto replayEvent = new ReplayEventDto
            {
                Tick = tick,
                Type = ToEventName(eventKind),
                Payload = hasPayload
                    ? (eventKind == EventTransformFrame ? (object)ReadDeltaTransformFrame(reader, state, containerVersion) : ReadPayload(reader, eventKind, containerVersion))
                    : null
            };

            if (eventKind != EventTransformFrame)
            {
                ApplyDeltaLifecycleReset(state, replayEvent, eventKind);
            }

            return replayEvent;
        }

        private static void WriteDeltaTransformFrame(BinaryWriter writer, TransformFramePayload payload, DeltaTransformChunkState state)
        {
            payload = payload ?? new TransformFramePayload();
            WriteDeltaPlayerBodyTransforms(writer, payload.PlayerBodies, state);
            WriteDeltaStickTransforms(writer, payload.Sticks, state);
            WriteDeltaPuckTransforms(writer, payload.Pucks, state);
            WriteDeltaPlayerInputs(writer, payload.PlayerInputs, state);
        }

        private static TransformFramePayload ReadDeltaTransformFrame(BinaryReader reader, DeltaTransformChunkState state, int containerVersion)
        {
            return new TransformFramePayload
            {
                PlayerBodies = ReadDeltaPlayerBodyTransforms(reader, state, containerVersion),
                Sticks = ReadDeltaStickTransforms(reader, state, containerVersion),
                Pucks = ReadDeltaPuckTransforms(reader, state, containerVersion),
                PlayerInputs = ReadDeltaPlayerInputs(reader, state, containerVersion)
            };
        }

        private static void WriteDeltaPlayerBodyTransforms(BinaryWriter writer, List<PlayerBodyTransformPayload> items, DeltaTransformChunkState state)
        {
            writer.Write(items != null ? items.Count : 0);
            if (items == null)
            {
                return;
            }

            for (int i = 0; i < items.Count; i++)
            {
                PlayerBodyTransformPayload current = CloneBodyTransform(items[i]);
                PlayerBodyTransformPayload previous;
                state.PlayerBodies.TryGetValue(current.OwnerClientId, out previous);
                ushort mask = GetBodyDeltaMask(previous, current);
                writer.Write(current.OwnerClientId);
                writer.Write(mask);
                if ((mask & BodyDeltaPosition) != 0)
                {
                    WriteVector3(writer, current.Position);
                }

                if ((mask & BodyDeltaRotation) != 0)
                {
                    WriteQuaternion(writer, current.Rotation);
                }

                if ((mask & BodyDeltaLinearVelocity) != 0)
                {
                    WriteVector3(writer, current.LinearVelocity);
                }

                if ((mask & BodyDeltaAngularVelocity) != 0)
                {
                    WriteVector3(writer, current.AngularVelocity);
                }

                if ((mask & BodyDeltaStamina) != 0)
                {
                    writer.Write(current.Stamina);
                }

                if ((mask & BodyDeltaSpeed) != 0)
                {
                    writer.Write(current.Speed);
                }

                if ((mask & BodyDeltaIsSprinting) != 0)
                {
                    writer.Write(current.IsSprinting);
                }

                if ((mask & BodyDeltaIsSliding) != 0)
                {
                    writer.Write(current.IsSliding);
                }

                if ((mask & BodyDeltaIsStopping) != 0)
                {
                    writer.Write(current.IsStopping);
                }

                if ((mask & BodyDeltaIsExtendedLeft) != 0)
                {
                    writer.Write(current.IsExtendedLeft);
                }

                if ((mask & BodyDeltaIsExtendedRight) != 0)
                {
                    writer.Write(current.IsExtendedRight);
                }

                if ((mask & BodyDeltaHasFallen) != 0)
                {
                    writer.Write(current.HasFallen);
                }

                WriteDeltaBodyPads(writer, previous, current);
                state.PlayerBodies[current.OwnerClientId] = current;
            }
        }

        private static List<PlayerBodyTransformPayload> ReadDeltaPlayerBodyTransforms(BinaryReader reader, DeltaTransformChunkState state, int containerVersion)
        {
            int count = ReadCount(reader);
            List<PlayerBodyTransformPayload> items = new List<PlayerBodyTransformPayload>(count);
            for (int i = 0; i < count; i++)
            {
                ulong ownerClientId = reader.ReadUInt64();
                ushort mask = reader.ReadUInt16();
                PlayerBodyTransformPayload previous;
                state.PlayerBodies.TryGetValue(ownerClientId, out previous);
                ushort fullMask = containerVersion >= 7 ? BodyDeltaFullMask : BodyDeltaFullMaskV6;
                ValidateDeltaBaseline(previous, mask, fullMask, "player body");
                PlayerBodyTransformPayload current = previous != null ? CloneBodyTransform(previous) : new PlayerBodyTransformPayload();
                current.OwnerClientId = ownerClientId;
                if ((mask & BodyDeltaPosition) != 0)
                {
                    current.Position = ReadVector3(reader);
                }

                if ((mask & BodyDeltaRotation) != 0)
                {
                    current.Rotation = ReadQuaternion(reader);
                }

                if (containerVersion >= 7 && (mask & BodyDeltaLinearVelocity) != 0)
                {
                    current.LinearVelocity = ReadVector3(reader);
                }

                if (containerVersion >= 7 && (mask & BodyDeltaAngularVelocity) != 0)
                {
                    current.AngularVelocity = ReadVector3(reader);
                }

                if ((mask & BodyDeltaStamina) != 0)
                {
                    current.Stamina = reader.ReadSingle();
                }

                if ((mask & BodyDeltaSpeed) != 0)
                {
                    current.Speed = reader.ReadSingle();
                }

                if ((mask & BodyDeltaIsSprinting) != 0)
                {
                    current.IsSprinting = reader.ReadBoolean();
                }

                if ((mask & BodyDeltaIsSliding) != 0)
                {
                    current.IsSliding = reader.ReadBoolean();
                }

                if ((mask & BodyDeltaIsStopping) != 0)
                {
                    current.IsStopping = reader.ReadBoolean();
                }

                if ((mask & BodyDeltaIsExtendedLeft) != 0)
                {
                    current.IsExtendedLeft = reader.ReadBoolean();
                }

                if ((mask & BodyDeltaIsExtendedRight) != 0)
                {
                    current.IsExtendedRight = reader.ReadBoolean();
                }

                if (containerVersion >= 7 && (mask & BodyDeltaHasFallen) != 0)
                {
                    current.HasFallen = reader.ReadBoolean();
                }

                if (containerVersion >= 8)
                {
                    ReadDeltaBodyPads(reader, previous, current);
                }

                state.PlayerBodies[ownerClientId] = CloneBodyTransform(current);
                items.Add(current);
            }

            return items;
        }

        private static void WriteDeltaStickTransforms(BinaryWriter writer, List<StickTransformPayload> items, DeltaTransformChunkState state)
        {
            writer.Write(items != null ? items.Count : 0);
            if (items == null)
            {
                return;
            }

            for (int i = 0; i < items.Count; i++)
            {
                StickTransformPayload current = CloneStickTransform(items[i]);
                StickTransformPayload previous;
                state.Sticks.TryGetValue(current.OwnerClientId, out previous);
                byte mask = GetStickDeltaMask(previous, current);
                writer.Write(current.OwnerClientId);
                writer.Write(mask);
                if ((mask & SimpleTransformDeltaPosition) != 0)
                {
                    WriteVector3(writer, current.Position);
                }

                if ((mask & SimpleTransformDeltaRotation) != 0)
                {
                    WriteQuaternion(writer, current.Rotation);
                }

                if ((mask & SimpleTransformDeltaLinearVelocity) != 0)
                {
                    WriteVector3(writer, current.LinearVelocity);
                }

                if ((mask & SimpleTransformDeltaAngularVelocity) != 0)
                {
                    WriteVector3(writer, current.AngularVelocity);
                }

                state.Sticks[current.OwnerClientId] = current;
            }
        }

        private static List<StickTransformPayload> ReadDeltaStickTransforms(BinaryReader reader, DeltaTransformChunkState state, int containerVersion)
        {
            int count = ReadCount(reader);
            List<StickTransformPayload> items = new List<StickTransformPayload>(count);
            for (int i = 0; i < count; i++)
            {
                ulong ownerClientId = reader.ReadUInt64();
                byte mask = reader.ReadByte();
                StickTransformPayload previous;
                state.Sticks.TryGetValue(ownerClientId, out previous);
                byte fullMask = containerVersion >= 7 ? SimpleTransformDeltaFullMask : SimpleTransformDeltaFullMaskV6;
                ValidateDeltaBaseline(previous, mask, fullMask, "stick");
                StickTransformPayload current = previous != null ? CloneStickTransform(previous) : new StickTransformPayload();
                current.OwnerClientId = ownerClientId;
                if ((mask & SimpleTransformDeltaPosition) != 0)
                {
                    current.Position = ReadVector3(reader);
                }

                if ((mask & SimpleTransformDeltaRotation) != 0)
                {
                    current.Rotation = ReadQuaternion(reader);
                }

                if (containerVersion >= 7 && (mask & SimpleTransformDeltaLinearVelocity) != 0)
                {
                    current.LinearVelocity = ReadVector3(reader);
                }

                if (containerVersion >= 7 && (mask & SimpleTransformDeltaAngularVelocity) != 0)
                {
                    current.AngularVelocity = ReadVector3(reader);
                }

                state.Sticks[ownerClientId] = CloneStickTransform(current);
                items.Add(current);
            }

            return items;
        }

        private static void WriteDeltaPuckTransforms(BinaryWriter writer, List<PuckTransformPayload> items, DeltaTransformChunkState state)
        {
            writer.Write(items != null ? items.Count : 0);
            if (items == null)
            {
                return;
            }

            for (int i = 0; i < items.Count; i++)
            {
                PuckTransformPayload current = ClonePuckTransform(items[i]);
                PuckTransformPayload previous;
                state.Pucks.TryGetValue(current.NetworkObjectId, out previous);
                byte mask = GetPuckDeltaMask(previous, current);
                writer.Write(current.NetworkObjectId);
                writer.Write(mask);
                if ((mask & SimpleTransformDeltaPosition) != 0)
                {
                    WriteVector3(writer, current.Position);
                }

                if ((mask & SimpleTransformDeltaRotation) != 0)
                {
                    WriteQuaternion(writer, current.Rotation);
                }

                if ((mask & SimpleTransformDeltaLinearVelocity) != 0)
                {
                    WriteVector3(writer, current.LinearVelocity);
                }

                if ((mask & SimpleTransformDeltaAngularVelocity) != 0)
                {
                    WriteVector3(writer, current.AngularVelocity);
                }

                state.Pucks[current.NetworkObjectId] = current;
            }
        }

        private static List<PuckTransformPayload> ReadDeltaPuckTransforms(BinaryReader reader, DeltaTransformChunkState state, int containerVersion)
        {
            int count = ReadCount(reader);
            List<PuckTransformPayload> items = new List<PuckTransformPayload>(count);
            for (int i = 0; i < count; i++)
            {
                ulong networkObjectId = reader.ReadUInt64();
                byte mask = reader.ReadByte();
                PuckTransformPayload previous;
                state.Pucks.TryGetValue(networkObjectId, out previous);
                byte fullMask = containerVersion >= 7 ? SimpleTransformDeltaFullMask : SimpleTransformDeltaFullMaskV6;
                ValidateDeltaBaseline(previous, mask, fullMask, "puck");
                PuckTransformPayload current = previous != null ? ClonePuckTransform(previous) : new PuckTransformPayload();
                current.NetworkObjectId = networkObjectId;
                if ((mask & SimpleTransformDeltaPosition) != 0)
                {
                    current.Position = ReadVector3(reader);
                }

                if ((mask & SimpleTransformDeltaRotation) != 0)
                {
                    current.Rotation = ReadQuaternion(reader);
                }

                if (containerVersion >= 7 && (mask & SimpleTransformDeltaLinearVelocity) != 0)
                {
                    current.LinearVelocity = ReadVector3(reader);
                }

                if (containerVersion >= 7 && (mask & SimpleTransformDeltaAngularVelocity) != 0)
                {
                    current.AngularVelocity = ReadVector3(reader);
                }

                state.Pucks[networkObjectId] = ClonePuckTransform(current);
                items.Add(current);
            }

            return items;
        }

        private static void WriteDeltaPlayerInputs(BinaryWriter writer, List<PlayerInputPayload> items, DeltaTransformChunkState state)
        {
            writer.Write(items != null ? items.Count : 0);
            if (items == null)
            {
                return;
            }

            for (int i = 0; i < items.Count; i++)
            {
                PlayerInputPayload current = ClonePlayerInput(items[i]);
                PlayerInputPayload previous;
                state.PlayerInputs.TryGetValue(current.OwnerClientId, out previous);
                byte mask = GetPlayerInputDeltaMask(previous, current);
                writer.Write(current.OwnerClientId);
                writer.Write(mask);
                if ((mask & InputDeltaLookAngle) != 0)
                {
                    WriteVector2(writer, current.LookAngleInput);
                }

                if ((mask & InputDeltaBladeAngle) != 0)
                {
                    writer.Write(current.BladeAngleInput);
                }

                if ((mask & InputDeltaTrackInput) != 0)
                {
                    writer.Write(current.TrackInput);
                }

                if ((mask & InputDeltaLookInput) != 0)
                {
                    writer.Write(current.LookInput);
                }

                if ((mask & InputDeltaMoveInput) != 0)
                {
                    WriteVector2(writer, current.MoveInput);
                }

                state.PlayerInputs[current.OwnerClientId] = current;
            }
        }

        private static List<PlayerInputPayload> ReadDeltaPlayerInputs(BinaryReader reader, DeltaTransformChunkState state, int containerVersion)
        {
            int count = ReadCount(reader);
            List<PlayerInputPayload> items = new List<PlayerInputPayload>(count);
            byte fullMask = containerVersion >= 8 ? InputDeltaFullMask : InputDeltaFullMaskV7;
            for (int i = 0; i < count; i++)
            {
                ulong ownerClientId = reader.ReadUInt64();
                byte mask = reader.ReadByte();
                PlayerInputPayload previous;
                state.PlayerInputs.TryGetValue(ownerClientId, out previous);
                ValidateDeltaBaseline(previous, mask, fullMask, "player input");
                PlayerInputPayload current = previous != null ? ClonePlayerInput(previous) : new PlayerInputPayload();
                current.OwnerClientId = ownerClientId;
                if ((mask & InputDeltaLookAngle) != 0)
                {
                    current.LookAngleInput = ReadVector2(reader);
                }

                if ((mask & InputDeltaBladeAngle) != 0)
                {
                    current.BladeAngleInput = reader.ReadSByte();
                }

                if ((mask & InputDeltaTrackInput) != 0)
                {
                    current.TrackInput = reader.ReadBoolean();
                }

                if ((mask & InputDeltaLookInput) != 0)
                {
                    current.LookInput = reader.ReadBoolean();
                }

                if (containerVersion >= 8 && (mask & InputDeltaMoveInput) != 0)
                {
                    current.MoveInput = ReadVector2(reader);
                }

                state.PlayerInputs[ownerClientId] = ClonePlayerInput(current);
                items.Add(current);
            }

            return items;
        }

        private static ushort GetBodyDeltaMask(PlayerBodyTransformPayload previous, PlayerBodyTransformPayload current)
        {
            if (previous == null)
            {
                return BodyDeltaFullMask;
            }

            ushort mask = 0;
            if (!Vector3Equals(previous.Position, current.Position))
            {
                mask |= BodyDeltaPosition;
            }

            if (!QuaternionEquals(previous.Rotation, current.Rotation))
            {
                mask |= BodyDeltaRotation;
            }

            if (!Vector3Equals(previous.LinearVelocity, current.LinearVelocity))
            {
                mask |= BodyDeltaLinearVelocity;
            }

            if (!Vector3Equals(previous.AngularVelocity, current.AngularVelocity))
            {
                mask |= BodyDeltaAngularVelocity;
            }

            if (!FloatEquals(previous.Stamina, current.Stamina))
            {
                mask |= BodyDeltaStamina;
            }

            if (!FloatEquals(previous.Speed, current.Speed))
            {
                mask |= BodyDeltaSpeed;
            }

            if (previous.IsSprinting != current.IsSprinting)
            {
                mask |= BodyDeltaIsSprinting;
            }

            if (previous.IsSliding != current.IsSliding)
            {
                mask |= BodyDeltaIsSliding;
            }

            if (previous.IsStopping != current.IsStopping)
            {
                mask |= BodyDeltaIsStopping;
            }

            if (previous.IsExtendedLeft != current.IsExtendedLeft)
            {
                mask |= BodyDeltaIsExtendedLeft;
            }

            if (previous.IsExtendedRight != current.IsExtendedRight)
            {
                mask |= BodyDeltaIsExtendedRight;
            }

            if (previous.HasFallen != current.HasFallen)
            {
                mask |= BodyDeltaHasFallen;
            }

            return mask;
        }

        private static void WriteBodyPads(BinaryWriter writer, PlayerBodyTransformPayload payload)
        {
            payload = payload ?? new PlayerBodyTransformPayload();
            writer.Write(payload.HasLegPads);
            if (!payload.HasLegPads)
            {
                return;
            }

            writer.Write(payload.LeftPadState);
            writer.Write(payload.RightPadState);
            WriteVector3(writer, payload.LeftPadLocalPosition);
            WriteQuaternion(writer, payload.LeftPadLocalRotation);
            WriteVector3(writer, payload.RightPadLocalPosition);
            WriteQuaternion(writer, payload.RightPadLocalRotation);
            writer.Write(payload.IsHybridLeft);
            writer.Write(payload.IsHybridRight);
        }

        private static void ReadBodyPads(BinaryReader reader, PlayerBodyTransformPayload payload)
        {
            payload.HasLegPads = reader.ReadBoolean();
            if (!payload.HasLegPads)
            {
                return;
            }

            payload.LeftPadState = reader.ReadByte();
            payload.RightPadState = reader.ReadByte();
            payload.LeftPadLocalPosition = ReadVector3(reader);
            payload.LeftPadLocalRotation = ReadQuaternion(reader);
            payload.RightPadLocalPosition = ReadVector3(reader);
            payload.RightPadLocalRotation = ReadQuaternion(reader);
            payload.IsHybridLeft = reader.ReadBoolean();
            payload.IsHybridRight = reader.ReadBoolean();
        }

        private static void WriteDeltaBodyPads(BinaryWriter writer, PlayerBodyTransformPayload previous, PlayerBodyTransformPayload current)
        {
            current = current ?? new PlayerBodyTransformPayload();
            writer.Write(current.HasLegPads);
            if (!current.HasLegPads)
            {
                return;
            }

            byte mask = GetPadDeltaMask(previous, current);
            writer.Write(mask);
            if ((mask & PadDeltaLeftState) != 0)
            {
                writer.Write(current.LeftPadState);
            }

            if ((mask & PadDeltaRightState) != 0)
            {
                writer.Write(current.RightPadState);
            }

            if ((mask & PadDeltaLeftPosition) != 0)
            {
                WriteVector3(writer, current.LeftPadLocalPosition);
            }

            if ((mask & PadDeltaLeftRotation) != 0)
            {
                WriteQuaternion(writer, current.LeftPadLocalRotation);
            }

            if ((mask & PadDeltaRightPosition) != 0)
            {
                WriteVector3(writer, current.RightPadLocalPosition);
            }

            if ((mask & PadDeltaRightRotation) != 0)
            {
                WriteQuaternion(writer, current.RightPadLocalRotation);
            }

            if ((mask & PadDeltaHybridLeft) != 0)
            {
                writer.Write(current.IsHybridLeft);
            }

            if ((mask & PadDeltaHybridRight) != 0)
            {
                writer.Write(current.IsHybridRight);
            }
        }

        private static void ReadDeltaBodyPads(BinaryReader reader, PlayerBodyTransformPayload previous, PlayerBodyTransformPayload current)
        {
            current.HasLegPads = reader.ReadBoolean();
            if (!current.HasLegPads)
            {
                current.LeftPadState = 0;
                current.RightPadState = 0;
                current.IsHybridLeft = false;
                current.IsHybridRight = false;
                return;
            }

            byte mask = reader.ReadByte();
            if ((previous == null || !previous.HasLegPads) && (mask & PadDeltaFullMask) != PadDeltaFullMask)
            {
                throw new InvalidDataException("Replay delta chunk is missing a goalie pad baseline.");
            }

            if ((mask & PadDeltaLeftState) != 0)
            {
                current.LeftPadState = reader.ReadByte();
            }

            if ((mask & PadDeltaRightState) != 0)
            {
                current.RightPadState = reader.ReadByte();
            }

            if ((mask & PadDeltaLeftPosition) != 0)
            {
                current.LeftPadLocalPosition = ReadVector3(reader);
            }

            if ((mask & PadDeltaLeftRotation) != 0)
            {
                current.LeftPadLocalRotation = ReadQuaternion(reader);
            }

            if ((mask & PadDeltaRightPosition) != 0)
            {
                current.RightPadLocalPosition = ReadVector3(reader);
            }

            if ((mask & PadDeltaRightRotation) != 0)
            {
                current.RightPadLocalRotation = ReadQuaternion(reader);
            }

            if ((mask & PadDeltaHybridLeft) != 0)
            {
                current.IsHybridLeft = reader.ReadBoolean();
            }

            if ((mask & PadDeltaHybridRight) != 0)
            {
                current.IsHybridRight = reader.ReadBoolean();
            }
        }

        private static byte GetPadDeltaMask(PlayerBodyTransformPayload previous, PlayerBodyTransformPayload current)
        {
            if (previous == null || !previous.HasLegPads)
            {
                return PadDeltaFullMask;
            }

            byte mask = 0;
            if (previous.LeftPadState != current.LeftPadState)
            {
                mask |= PadDeltaLeftState;
            }

            if (previous.RightPadState != current.RightPadState)
            {
                mask |= PadDeltaRightState;
            }

            if (!Vector3Equals(previous.LeftPadLocalPosition, current.LeftPadLocalPosition))
            {
                mask |= PadDeltaLeftPosition;
            }

            if (!QuaternionEquals(previous.LeftPadLocalRotation, current.LeftPadLocalRotation))
            {
                mask |= PadDeltaLeftRotation;
            }

            if (!Vector3Equals(previous.RightPadLocalPosition, current.RightPadLocalPosition))
            {
                mask |= PadDeltaRightPosition;
            }

            if (!QuaternionEquals(previous.RightPadLocalRotation, current.RightPadLocalRotation))
            {
                mask |= PadDeltaRightRotation;
            }

            if (previous.IsHybridLeft != current.IsHybridLeft)
            {
                mask |= PadDeltaHybridLeft;
            }

            if (previous.IsHybridRight != current.IsHybridRight)
            {
                mask |= PadDeltaHybridRight;
            }

            return mask;
        }

        private static byte GetStickDeltaMask(StickTransformPayload previous, StickTransformPayload current)
        {
            if (previous == null)
            {
                return SimpleTransformDeltaFullMask;
            }

            byte mask = 0;
            if (!Vector3Equals(previous.Position, current.Position))
            {
                mask |= SimpleTransformDeltaPosition;
            }

            if (!QuaternionEquals(previous.Rotation, current.Rotation))
            {
                mask |= SimpleTransformDeltaRotation;
            }

            if (!Vector3Equals(previous.LinearVelocity, current.LinearVelocity))
            {
                mask |= SimpleTransformDeltaLinearVelocity;
            }

            if (!Vector3Equals(previous.AngularVelocity, current.AngularVelocity))
            {
                mask |= SimpleTransformDeltaAngularVelocity;
            }

            return mask;
        }

        private static byte GetPuckDeltaMask(PuckTransformPayload previous, PuckTransformPayload current)
        {
            if (previous == null)
            {
                return SimpleTransformDeltaFullMask;
            }

            byte mask = 0;
            if (!Vector3Equals(previous.Position, current.Position))
            {
                mask |= SimpleTransformDeltaPosition;
            }

            if (!QuaternionEquals(previous.Rotation, current.Rotation))
            {
                mask |= SimpleTransformDeltaRotation;
            }

            if (!Vector3Equals(previous.LinearVelocity, current.LinearVelocity))
            {
                mask |= SimpleTransformDeltaLinearVelocity;
            }

            if (!Vector3Equals(previous.AngularVelocity, current.AngularVelocity))
            {
                mask |= SimpleTransformDeltaAngularVelocity;
            }

            return mask;
        }

        private static byte GetPlayerInputDeltaMask(PlayerInputPayload previous, PlayerInputPayload current)
        {
            if (previous == null)
            {
                return InputDeltaFullMask;
            }

            byte mask = 0;
            if (!Vector2Equals(previous.LookAngleInput, current.LookAngleInput))
            {
                mask |= InputDeltaLookAngle;
            }

            if (previous.BladeAngleInput != current.BladeAngleInput)
            {
                mask |= InputDeltaBladeAngle;
            }

            if (previous.TrackInput != current.TrackInput)
            {
                mask |= InputDeltaTrackInput;
            }

            if (previous.LookInput != current.LookInput)
            {
                mask |= InputDeltaLookInput;
            }

            if (!Vector2Equals(previous.MoveInput, current.MoveInput))
            {
                mask |= InputDeltaMoveInput;
            }

            return mask;
        }

        private static void ApplyDeltaLifecycleReset(DeltaTransformChunkState state, ReplayEventDto replayEvent, byte eventKind)
        {
            if (state == null || replayEvent == null)
            {
                return;
            }

            switch (eventKind)
            {
                case EventPlayerSpawned:
                case EventPlayerDespawned:
                {
                    PlayerLifecyclePayload payload = replayEvent.Payload as PlayerLifecyclePayload;
                    if (payload != null && payload.Player != null)
                    {
                        ClearPlayerDeltaState(state, payload.Player.OwnerClientId);
                    }

                    return;
                }
                case EventPlayerBodySpawned:
                case EventPlayerBodyDespawned:
                {
                    BodyLifecyclePayload payload = replayEvent.Payload as BodyLifecyclePayload;
                    if (payload != null)
                    {
                        state.PlayerBodies.Remove(payload.OwnerClientId);
                    }

                    return;
                }
                case EventStickSpawned:
                case EventStickDespawned:
                {
                    StickSnapshotPayload payload = replayEvent.Payload as StickSnapshotPayload;
                    if (payload != null)
                    {
                        state.Sticks.Remove(payload.OwnerClientId);
                    }

                    return;
                }
                case EventPuckSpawned:
                case EventPuckDespawned:
                {
                    PuckLifecyclePayload payload = replayEvent.Payload as PuckLifecyclePayload;
                    if (payload != null)
                    {
                        state.Pucks.Remove(payload.NetworkObjectId);
                    }

                    return;
                }
            }
        }

        private static void ClearPlayerDeltaState(DeltaTransformChunkState state, ulong ownerClientId)
        {
            state.PlayerBodies.Remove(ownerClientId);
            state.Sticks.Remove(ownerClientId);
            state.PlayerInputs.Remove(ownerClientId);
        }

        private static void ValidateDeltaBaseline<T>(T previous, int mask, int fullMask, string recordName) where T : class
        {
            if (previous == null && (mask & fullMask) != fullMask)
            {
                throw new InvalidDataException("Replay delta chunk is missing a " + recordName + " baseline.");
            }
        }

        private static bool IsSupportedChunkEncoding(int encodingMode)
        {
            return encodingMode == ChunkEncodingRawEvents || encodingMode == ChunkEncodingDeltaTransformFramesV1;
        }

        private static PlayerBodyTransformPayload CloneBodyTransform(PlayerBodyTransformPayload payload)
        {
            payload = payload ?? new PlayerBodyTransformPayload();
            return new PlayerBodyTransformPayload
            {
                OwnerClientId = payload.OwnerClientId,
                Position = CloneVector3(payload.Position),
                Rotation = CloneQuaternion(payload.Rotation),
                LinearVelocity = CloneVector3(payload.LinearVelocity),
                AngularVelocity = CloneVector3(payload.AngularVelocity),
                Stamina = payload.Stamina,
                Speed = payload.Speed,
                IsSprinting = payload.IsSprinting,
                IsSliding = payload.IsSliding,
                IsStopping = payload.IsStopping,
                IsExtendedLeft = payload.IsExtendedLeft,
                IsExtendedRight = payload.IsExtendedRight,
                HasFallen = payload.HasFallen,
                HasLegPads = payload.HasLegPads,
                LeftPadState = payload.LeftPadState,
                RightPadState = payload.RightPadState,
                LeftPadLocalPosition = CloneVector3(payload.LeftPadLocalPosition),
                LeftPadLocalRotation = CloneQuaternion(payload.LeftPadLocalRotation),
                RightPadLocalPosition = CloneVector3(payload.RightPadLocalPosition),
                RightPadLocalRotation = CloneQuaternion(payload.RightPadLocalRotation),
                IsHybridLeft = payload.IsHybridLeft,
                IsHybridRight = payload.IsHybridRight
            };
        }

        private static StickTransformPayload CloneStickTransform(StickTransformPayload payload)
        {
            payload = payload ?? new StickTransformPayload();
            return new StickTransformPayload
            {
                OwnerClientId = payload.OwnerClientId,
                Position = CloneVector3(payload.Position),
                Rotation = CloneQuaternion(payload.Rotation),
                LinearVelocity = CloneVector3(payload.LinearVelocity),
                AngularVelocity = CloneVector3(payload.AngularVelocity)
            };
        }

        private static PuckTransformPayload ClonePuckTransform(PuckTransformPayload payload)
        {
            payload = payload ?? new PuckTransformPayload();
            return new PuckTransformPayload
            {
                NetworkObjectId = payload.NetworkObjectId,
                Position = CloneVector3(payload.Position),
                Rotation = CloneQuaternion(payload.Rotation),
                LinearVelocity = CloneVector3(payload.LinearVelocity),
                AngularVelocity = CloneVector3(payload.AngularVelocity)
            };
        }

        private static PlayerInputPayload ClonePlayerInput(PlayerInputPayload payload)
        {
            payload = payload ?? new PlayerInputPayload();
            return new PlayerInputPayload
            {
                OwnerClientId = payload.OwnerClientId,
                LookAngleInput = CloneVector2(payload.LookAngleInput),
                BladeAngleInput = payload.BladeAngleInput,
                TrackInput = payload.TrackInput,
                LookInput = payload.LookInput,
                MoveInput = CloneVector2(payload.MoveInput)
            };
        }

        private static Vector3Dto CloneVector3(Vector3Dto value)
        {
            return new Vector3Dto
            {
                X = value != null ? value.X : 0f,
                Y = value != null ? value.Y : 0f,
                Z = value != null ? value.Z : 0f
            };
        }

        private static Vector2Dto CloneVector2(Vector2Dto value)
        {
            return new Vector2Dto
            {
                X = value != null ? value.X : 0f,
                Y = value != null ? value.Y : 0f
            };
        }

        private static QuaternionDto CloneQuaternion(QuaternionDto value)
        {
            return new QuaternionDto
            {
                X = value != null ? value.X : 0f,
                Y = value != null ? value.Y : 0f,
                Z = value != null ? value.Z : 0f,
                W = value != null ? value.W : 1f
            };
        }

        private static bool Vector3Equals(Vector3Dto left, Vector3Dto right)
        {
            return FloatEquals(left != null ? left.X : 0f, right != null ? right.X : 0f) &&
                FloatEquals(left != null ? left.Y : 0f, right != null ? right.Y : 0f) &&
                FloatEquals(left != null ? left.Z : 0f, right != null ? right.Z : 0f);
        }

        private static bool Vector2Equals(Vector2Dto left, Vector2Dto right)
        {
            return FloatEquals(left != null ? left.X : 0f, right != null ? right.X : 0f) &&
                FloatEquals(left != null ? left.Y : 0f, right != null ? right.Y : 0f);
        }

        private static bool QuaternionEquals(QuaternionDto left, QuaternionDto right)
        {
            return FloatEquals(left != null ? left.X : 0f, right != null ? right.X : 0f) &&
                FloatEquals(left != null ? left.Y : 0f, right != null ? right.Y : 0f) &&
                FloatEquals(left != null ? left.Z : 0f, right != null ? right.Z : 0f) &&
                FloatEquals(left != null ? left.W : 1f, right != null ? right.W : 1f);
        }

        private static bool FloatEquals(float left, float right)
        {
            return left.Equals(right);
        }

        internal static uint ComputeChunkChecksum(byte[] rawPayload)
        {
            rawPayload = rawPayload ?? new byte[0];
            uint crc = 0xFFFFFFFFu;
            for (int i = 0; i < rawPayload.Length; i++)
            {
                crc = Crc32Table[(crc ^ rawPayload[i]) & 0xFF] ^ (crc >> 8);
            }

            return ~crc;
        }

        internal static bool TryReadChunkEnvelope(BinaryReader reader, int containerVersion, out ReplayChunkIndexEntry chunk)
        {
            chunk = null;
            if (reader == null)
            {
                return false;
            }

            try
            {
                string chunkMagic = ReadFourCharacterCode(reader);
                if (chunkMagic != ChunkMagic)
                {
                    return false;
                }

                ReplayChunkIndexEntry entry = new ReplayChunkIndexEntry
                {
                    FirstTick = reader.ReadInt32(),
                    LastTick = reader.ReadInt32(),
                    EventCount = reader.ReadInt32(),
                    CompressionMode = ChunkCompressionNone,
                    EncodingMode = ChunkEncodingRawEvents
                };

                if (containerVersion >= ChunkEnvelopeFormatVersion)
                {
                    entry.CompressionMode = reader.ReadInt32();
                    entry.EncodingMode = reader.ReadInt32();
                    entry.StoredLength = reader.ReadInt32();
                    entry.UncompressedLength = reader.ReadInt32();
                    entry.Checksum = reader.ReadUInt32();
                }
                else
                {
                    entry.StoredLength = reader.ReadInt32();
                    entry.UncompressedLength = entry.StoredLength;
                    entry.Checksum = 0;
                }

                if (entry.EventCount < 0 || entry.StoredLength < 0 || entry.UncompressedLength < 0)
                {
                    return false;
                }

                chunk = entry;
                return true;
            }
            catch (EndOfStreamException)
            {
                return false;
            }
        }

        internal static bool SupportsChunkEnvelope(int containerVersion)
        {
            return containerVersion >= ChunkEnvelopeFormatVersion;
        }

        private static byte[] CompressDeflate(byte[] rawPayload)
        {
            return CompressDeflate(rawPayload, CompressionLevel.Fastest);
        }

        private static byte[] CompressDeflate(byte[] rawPayload, CompressionLevel compressionLevel)
        {
            using (MemoryStream output = new MemoryStream())
            {
                using (DeflateStream deflate = new DeflateStream(output, compressionLevel, true))
                {
                    deflate.Write(rawPayload, 0, rawPayload.Length);
                }

                return output.ToArray();
            }
        }

        private static byte[] DecompressDeflate(byte[] storedPayload, int uncompressedLength)
        {
            using (MemoryStream input = new MemoryStream(storedPayload, false))
            using (DeflateStream deflate = new DeflateStream(input, CompressionMode.Decompress))
            using (MemoryStream output = uncompressedLength > 0 ? new MemoryStream(uncompressedLength) : new MemoryStream())
            {
                byte[] buffer = new byte[64 * 1024];
                while (true)
                {
                    int read = deflate.Read(buffer, 0, buffer.Length);
                    if (read <= 0)
                    {
                        break;
                    }

                    output.Write(buffer, 0, read);
                }

                return output.ToArray();
            }
        }

        private static uint[] CreateCrc32Table()
        {
            uint[] table = new uint[256];
            for (uint i = 0; i < table.Length; i++)
            {
                uint crc = i;
                for (int bit = 0; bit < 8; bit++)
                {
                    crc = (crc & 1u) != 0u ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
                }

                table[i] = crc;
            }

            return table;
        }

        internal struct ChunkPayloadStorage
        {
            public int CompressionMode;
            public int EncodingMode;
            public int StoredLength;
            public int UncompressedLength;
            public uint Checksum;
            public byte[] StoredPayload;
        }

        private sealed class DeltaTransformChunkState
        {
            public readonly Dictionary<ulong, PlayerBodyTransformPayload> PlayerBodies = new Dictionary<ulong, PlayerBodyTransformPayload>();
            public readonly Dictionary<ulong, StickTransformPayload> Sticks = new Dictionary<ulong, StickTransformPayload>();
            public readonly Dictionary<ulong, PuckTransformPayload> Pucks = new Dictionary<ulong, PuckTransformPayload>();
            public readonly Dictionary<ulong, PlayerInputPayload> PlayerInputs = new Dictionary<ulong, PlayerInputPayload>();
        }

        internal static void WriteFourCharacterCode(BinaryWriter writer, string value)
        {
            byte[] bytes = Encoding.ASCII.GetBytes(value ?? string.Empty);
            if (bytes.Length != 4)
            {
                throw new InvalidDataException("Four-character code must be exactly four bytes.");
            }

            writer.Write(bytes);
        }

        private static string ReadFourCharacterCode(BinaryReader reader)
        {
            byte[] bytes = reader.ReadBytes(4);
            if (bytes.Length != 4)
            {
                throw new InvalidDataException("Unexpected end of replay file.");
            }

            return Encoding.ASCII.GetString(bytes);
        }

        private static string PeekFourCharacterCode(BinaryReader reader)
        {
            long position = reader.BaseStream.Position;
            string value = ReadFourCharacterCode(reader);
            reader.BaseStream.Position = position;
            return value;
        }

        private static object ReadPayload(BinaryReader reader, byte eventKind, int containerVersion)
        {
            switch (eventKind)
            {
                case EventInitialSnapshot:
                    return ReadInitialSnapshot(reader, containerVersion);
                case EventTransformFrame:
                    return ReadTransformFrame(reader, containerVersion);
                case EventPlayerSpawned:
                case EventPlayerDespawned:
                    return ReadPlayerLifecycle(reader);
                case EventPlayerBodySpawned:
                case EventPlayerBodyDespawned:
                    return ReadBodyLifecycle(reader, containerVersion);
                case EventStickSpawned:
                case EventStickDespawned:
                    return ReadStickSnapshot(reader, containerVersion);
                case EventPuckSpawned:
                case EventPuckDespawned:
                    return ReadPuckLifecycle(reader, containerVersion);
                case EventPlayerState:
                    return ReadPlayerSnapshot(reader);
                case EventGameState:
                    return ReadGameState(reader);
                case EventScoreboardSnapshot:
                    return ReadScoreboardSnapshot(reader);
                case EventChatMessage:
                    return ReadChatMessage(reader);
                case EventMarker:
                    return ReadMarker(reader);
                case EventGoalScored:
                    return ReadGoalScored(reader);
                case EventStickPuckContact:
                    return ReadPuckContact(reader);
                case EventPuckCarrier:
                    return ReadPuckCarrier(reader);
                default:
                    throw new InvalidDataException("Unknown binary event kind: " + eventKind + ".");
            }
        }

        private static byte ToEventKind(string type)
        {
            switch (type)
            {
                case "InitialSnapshot":
                    return EventInitialSnapshot;
                case "TransformFrame":
                    return EventTransformFrame;
                case "PlayerSpawned":
                    return EventPlayerSpawned;
                case "PlayerDespawned":
                    return EventPlayerDespawned;
                case "PlayerBodySpawned":
                    return EventPlayerBodySpawned;
                case "PlayerBodyDespawned":
                    return EventPlayerBodyDespawned;
                case "StickSpawned":
                    return EventStickSpawned;
                case "StickDespawned":
                    return EventStickDespawned;
                case "PuckSpawned":
                    return EventPuckSpawned;
                case "PuckDespawned":
                    return EventPuckDespawned;
                case "PlayerState":
                    return EventPlayerState;
                case "GameState":
                    return EventGameState;
                case "ScoreboardSnapshot":
                    return EventScoreboardSnapshot;
                case "ChatMessage":
                    return EventChatMessage;
                case "Marker":
                    return EventMarker;
                case "GoalScored":
                    return EventGoalScored;
                case "StickPuckContact":
                    return EventStickPuckContact;
                case "PuckCarrier":
                    return EventPuckCarrier;
                default:
                    throw new InvalidDataException("Replay event type is not supported by the binary format: " + (type ?? "<null>") + ".");
            }
        }

        private static string ToEventName(byte eventKind)
        {
            switch (eventKind)
            {
                case EventInitialSnapshot:
                    return "InitialSnapshot";
                case EventTransformFrame:
                    return "TransformFrame";
                case EventPlayerSpawned:
                    return "PlayerSpawned";
                case EventPlayerDespawned:
                    return "PlayerDespawned";
                case EventPlayerBodySpawned:
                    return "PlayerBodySpawned";
                case EventPlayerBodyDespawned:
                    return "PlayerBodyDespawned";
                case EventStickSpawned:
                    return "StickSpawned";
                case EventStickDespawned:
                    return "StickDespawned";
                case EventPuckSpawned:
                    return "PuckSpawned";
                case EventPuckDespawned:
                    return "PuckDespawned";
                case EventPlayerState:
                    return "PlayerState";
                case EventGameState:
                    return "GameState";
                case EventScoreboardSnapshot:
                    return "ScoreboardSnapshot";
                case EventChatMessage:
                    return "ChatMessage";
                case EventMarker:
                    return "Marker";
                case EventGoalScored:
                    return "GoalScored";
                case EventStickPuckContact:
                    return "StickPuckContact";
                case EventPuckCarrier:
                    return "PuckCarrier";
                default:
                    throw new InvalidDataException("Unknown binary event kind: " + eventKind + ".");
            }
        }

        private static void WriteInitialSnapshot(BinaryWriter writer, InitialSnapshotPayload payload)
        {
            payload = payload ?? new InitialSnapshotPayload();
            writer.Write(payload.GameState != null);
            if (payload.GameState != null)
            {
                WriteGameState(writer, payload.GameState);
            }

            WritePlayerSnapshotList(writer, payload.Players);
            WriteBodyLifecycleList(writer, payload.PlayerBodies);
            WritePuckSnapshotList(writer, payload.Pucks);
            WriteStickSnapshotList(writer, payload.Sticks);
            WritePlayerInputList(writer, payload.PlayerInputs);
        }

        internal static void WriteInitialSnapshotTo(BinaryWriter writer, InitialSnapshotPayload payload)
        {
            WriteInitialSnapshot(writer, payload);
        }

        private static InitialSnapshotPayload ReadInitialSnapshot(BinaryReader reader, int containerVersion)
        {
            InitialSnapshotPayload payload = new InitialSnapshotPayload();
            if (reader.ReadBoolean())
            {
                payload.GameState = ReadGameState(reader);
            }

            payload.Players = ReadPlayerSnapshotList(reader);
            payload.PlayerBodies = ReadBodyLifecycleList(reader, containerVersion);
            payload.Pucks = ReadPuckSnapshotList(reader, containerVersion);
            payload.Sticks = ReadStickSnapshotList(reader, containerVersion);
            payload.PlayerInputs = containerVersion >= 2 ? ReadPlayerInputList(reader, containerVersion) : new List<PlayerInputPayload>();
            return payload;
        }

        private static void WriteTransformFrame(BinaryWriter writer, TransformFramePayload payload)
        {
            payload = payload ?? new TransformFramePayload();
            WritePlayerBodyTransformList(writer, payload.PlayerBodies);
            WriteStickTransformList(writer, payload.Sticks);
            WritePuckTransformList(writer, payload.Pucks);
            WritePlayerInputList(writer, payload.PlayerInputs);
        }

        private static TransformFramePayload ReadTransformFrame(BinaryReader reader, int containerVersion)
        {
            return new TransformFramePayload
            {
                PlayerBodies = ReadPlayerBodyTransformList(reader, containerVersion),
                Sticks = ReadStickTransformList(reader, containerVersion),
                Pucks = ReadPuckTransformList(reader, containerVersion),
                PlayerInputs = containerVersion >= 2 ? ReadPlayerInputList(reader, containerVersion) : new List<PlayerInputPayload>()
            };
        }

        private static void WritePlayerLifecycle(BinaryWriter writer, PlayerLifecyclePayload payload)
        {
            writer.Write(payload != null && payload.Player != null);
            if (payload != null && payload.Player != null)
            {
                WritePlayerSnapshot(writer, payload.Player);
            }
        }

        private static PlayerLifecyclePayload ReadPlayerLifecycle(BinaryReader reader)
        {
            return new PlayerLifecyclePayload
            {
                Player = reader.ReadBoolean() ? ReadPlayerSnapshot(reader) : null
            };
        }

        private static void WriteBodyLifecycle(BinaryWriter writer, BodyLifecyclePayload payload)
        {
            payload = payload ?? new BodyLifecyclePayload();
            writer.Write(payload.OwnerClientId);
            WriteVector3(writer, payload.Position);
            WriteQuaternion(writer, payload.Rotation);
            WriteVector3(writer, payload.LinearVelocity);
            WriteVector3(writer, payload.AngularVelocity);
            writer.Write(payload.HasFallen);
            writer.Write(payload.Player != null);
            if (payload.Player != null)
            {
                WritePlayerSnapshot(writer, payload.Player);
            }
        }

        private static BodyLifecyclePayload ReadBodyLifecycle(BinaryReader reader, int containerVersion)
        {
            BodyLifecyclePayload payload = new BodyLifecyclePayload
            {
                OwnerClientId = reader.ReadUInt64(),
                Position = ReadVector3(reader),
                Rotation = ReadQuaternion(reader)
            };

            if (containerVersion >= 7)
            {
                payload.LinearVelocity = ReadVector3(reader);
                payload.AngularVelocity = ReadVector3(reader);
                payload.HasFallen = reader.ReadBoolean();
            }

            if (containerVersion >= 3 && reader.ReadBoolean())
            {
                payload.Player = ReadPlayerSnapshot(reader);
            }

            return payload;
        }

        private static void WritePuckLifecycle(BinaryWriter writer, PuckLifecyclePayload payload)
        {
            payload = payload ?? new PuckLifecyclePayload();
            writer.Write(payload.NetworkObjectId);
            WriteVector3(writer, payload.Position);
            WriteQuaternion(writer, payload.Rotation);
            WriteVector3(writer, payload.LinearVelocity);
            WriteVector3(writer, payload.AngularVelocity);
        }

        private static PuckLifecyclePayload ReadPuckLifecycle(BinaryReader reader, int containerVersion)
        {
            PuckLifecyclePayload payload = new PuckLifecyclePayload
            {
                NetworkObjectId = reader.ReadUInt64(),
                Position = ReadVector3(reader),
                Rotation = ReadQuaternion(reader)
            };

            if (containerVersion >= 7)
            {
                payload.LinearVelocity = ReadVector3(reader);
                payload.AngularVelocity = ReadVector3(reader);
            }

            return payload;
        }

        private static void WritePlayerSnapshot(BinaryWriter writer, PlayerSnapshotPayload payload)
        {
            payload = payload ?? new PlayerSnapshotPayload();
            writer.Write(payload.OwnerClientId);
            WriteString(writer, payload.SteamId);
            WriteString(writer, payload.Username);
            writer.Write(payload.Number);
            writer.Write(payload.Goals);
            writer.Write(payload.Assists);
            writer.Write(payload.PatreonLevel);
            writer.Write(payload.AdminLevel);
            WriteString(writer, payload.Phase);
            WriteString(writer, payload.Team);
            WriteString(writer, payload.Role);
            WriteString(writer, payload.Handedness);
            WriteString(writer, payload.PositionName);
            writer.Write(payload.IsMuted);
            writer.Write(payload.Customization != null);
            if (payload.Customization != null)
            {
                WriteCustomization(writer, payload.Customization);
            }
        }

        private static PlayerSnapshotPayload ReadPlayerSnapshot(BinaryReader reader)
        {
            PlayerSnapshotPayload payload = new PlayerSnapshotPayload
            {
                OwnerClientId = reader.ReadUInt64(),
                SteamId = ReadString(reader),
                Username = ReadString(reader),
                Number = reader.ReadInt32(),
                Goals = reader.ReadInt32(),
                Assists = reader.ReadInt32(),
                PatreonLevel = reader.ReadInt32(),
                AdminLevel = reader.ReadInt32(),
                Phase = ReadString(reader),
                Team = ReadString(reader),
                Role = ReadString(reader),
                Handedness = ReadString(reader),
                PositionName = ReadString(reader),
                IsMuted = reader.ReadBoolean()
            };

            if (reader.ReadBoolean())
            {
                payload.Customization = ReadCustomization(reader);
            }

            return payload;
        }

        private static void WriteCustomization(BinaryWriter writer, PlayerCustomizationPayload payload)
        {
            writer.Write(payload.FlagID);
            writer.Write(payload.HeadgearIDBlueAttacker);
            writer.Write(payload.HeadgearIDRedAttacker);
            writer.Write(payload.HeadgearIDBlueGoalie);
            writer.Write(payload.HeadgearIDRedGoalie);
            writer.Write(payload.MustacheID);
            writer.Write(payload.BeardID);
            writer.Write(payload.JerseyIDBlueAttacker);
            writer.Write(payload.JerseyIDRedAttacker);
            writer.Write(payload.JerseyIDBlueGoalie);
            writer.Write(payload.JerseyIDRedGoalie);
            writer.Write(payload.StickSkinIDBlueAttacker);
            writer.Write(payload.StickSkinIDRedAttacker);
            writer.Write(payload.StickSkinIDBlueGoalie);
            writer.Write(payload.StickSkinIDRedGoalie);
            writer.Write(payload.StickShaftTapeIDBlueAttacker);
            writer.Write(payload.StickShaftTapeIDRedAttacker);
            writer.Write(payload.StickShaftTapeIDBlueGoalie);
            writer.Write(payload.StickShaftTapeIDRedGoalie);
            writer.Write(payload.StickBladeTapeIDBlueAttacker);
            writer.Write(payload.StickBladeTapeIDRedAttacker);
            writer.Write(payload.StickBladeTapeIDBlueGoalie);
            writer.Write(payload.StickBladeTapeIDRedGoalie);
        }

        private static PlayerCustomizationPayload ReadCustomization(BinaryReader reader)
        {
            return new PlayerCustomizationPayload
            {
                FlagID = reader.ReadInt32(),
                HeadgearIDBlueAttacker = reader.ReadInt32(),
                HeadgearIDRedAttacker = reader.ReadInt32(),
                HeadgearIDBlueGoalie = reader.ReadInt32(),
                HeadgearIDRedGoalie = reader.ReadInt32(),
                MustacheID = reader.ReadInt32(),
                BeardID = reader.ReadInt32(),
                JerseyIDBlueAttacker = reader.ReadInt32(),
                JerseyIDRedAttacker = reader.ReadInt32(),
                JerseyIDBlueGoalie = reader.ReadInt32(),
                JerseyIDRedGoalie = reader.ReadInt32(),
                StickSkinIDBlueAttacker = reader.ReadInt32(),
                StickSkinIDRedAttacker = reader.ReadInt32(),
                StickSkinIDBlueGoalie = reader.ReadInt32(),
                StickSkinIDRedGoalie = reader.ReadInt32(),
                StickShaftTapeIDBlueAttacker = reader.ReadInt32(),
                StickShaftTapeIDRedAttacker = reader.ReadInt32(),
                StickShaftTapeIDBlueGoalie = reader.ReadInt32(),
                StickShaftTapeIDRedGoalie = reader.ReadInt32(),
                StickBladeTapeIDBlueAttacker = reader.ReadInt32(),
                StickBladeTapeIDRedAttacker = reader.ReadInt32(),
                StickBladeTapeIDBlueGoalie = reader.ReadInt32(),
                StickBladeTapeIDRedGoalie = reader.ReadInt32()
            };
        }

        private static void WriteGameState(BinaryWriter writer, GameStatePayload payload)
        {
            payload = payload ?? new GameStatePayload();
            WriteString(writer, payload.Phase);
            writer.Write(payload.Tick);
            writer.Write(payload.Period);
            writer.Write(payload.BlueScore);
            writer.Write(payload.RedScore);
            writer.Write(payload.IsOvertime);
        }

        private static GameStatePayload ReadGameState(BinaryReader reader)
        {
            return new GameStatePayload
            {
                Phase = ReadString(reader),
                Tick = reader.ReadInt32(),
                Period = reader.ReadInt32(),
                BlueScore = reader.ReadInt32(),
                RedScore = reader.ReadInt32(),
                IsOvertime = reader.ReadBoolean()
            };
        }

        private static void WriteScoreboardSnapshot(BinaryWriter writer, ScoreboardSnapshotPayload payload)
        {
            payload = payload ?? new ScoreboardSnapshotPayload();
            WritePlayerSnapshotList(writer, payload.Players);
        }

        private static ScoreboardSnapshotPayload ReadScoreboardSnapshot(BinaryReader reader)
        {
            return new ScoreboardSnapshotPayload
            {
                Players = ReadPlayerSnapshotList(reader)
            };
        }

        private static void WriteChatMessage(BinaryWriter writer, ChatMessagePayload payload)
        {
            payload = payload ?? new ChatMessagePayload();
            WriteString(writer, payload.SteamId);
            WriteString(writer, payload.Username);
            WriteString(writer, payload.Team);
            WriteString(writer, payload.Message);
            writer.Write(payload.IsQuickChat);
            writer.Write(payload.IsTeamChat);
            writer.Write(payload.IsSystem);
        }

        private static ChatMessagePayload ReadChatMessage(BinaryReader reader)
        {
            return new ChatMessagePayload
            {
                SteamId = ReadString(reader),
                Username = ReadString(reader),
                Team = ReadString(reader),
                Message = ReadString(reader),
                IsQuickChat = reader.ReadBoolean(),
                IsTeamChat = reader.ReadBoolean(),
                IsSystem = reader.ReadBoolean()
            };
        }

        private static void WriteMarker(BinaryWriter writer, MarkerPayload payload)
        {
            payload = payload ?? new MarkerPayload();
            writer.Write(payload.CreatedUtcTicks);
        }

        private static MarkerPayload ReadMarker(BinaryReader reader)
        {
            return new MarkerPayload
            {
                CreatedUtcTicks = reader.ReadInt64()
            };
        }

        private static void WriteGoalScored(BinaryWriter writer, GoalScoredPayload payload)
        {
            payload = payload ?? new GoalScoredPayload();
            WriteString(writer, payload.Team);
            writer.Write(payload.BlueScore);
            writer.Write(payload.RedScore);
            WriteNullablePlayerSnapshot(writer, payload.Scorer);
            WriteNullablePlayerSnapshot(writer, payload.Assist);
            WriteNullablePlayerSnapshot(writer, payload.SecondAssist);
            writer.Write(payload.PuckNetworkObjectId);
            writer.Write(payload.PuckSpeed);
            writer.Write(payload.PuckShotSpeed);
        }

        private static GoalScoredPayload ReadGoalScored(BinaryReader reader)
        {
            return new GoalScoredPayload
            {
                Team = ReadString(reader),
                BlueScore = reader.ReadInt32(),
                RedScore = reader.ReadInt32(),
                Scorer = ReadNullablePlayerSnapshot(reader),
                Assist = ReadNullablePlayerSnapshot(reader),
                SecondAssist = ReadNullablePlayerSnapshot(reader),
                PuckNetworkObjectId = reader.ReadUInt64(),
                PuckSpeed = reader.ReadSingle(),
                PuckShotSpeed = reader.ReadSingle()
            };
        }

        private static void WritePuckContact(BinaryWriter writer, PuckContactPayload payload)
        {
            payload = payload ?? new PuckContactPayload();
            writer.Write(payload.PuckNetworkObjectId);
            writer.Write(payload.OwnerClientId);
            writer.Write(payload.IsStick);
            writer.Write(payload.IsEnter);
            WriteVector3(writer, payload.ContactPoint);
            WriteVector3(writer, payload.Impulse);
            WriteVector3(writer, payload.RelativeVelocity);
        }

        private static PuckContactPayload ReadPuckContact(BinaryReader reader)
        {
            return new PuckContactPayload
            {
                PuckNetworkObjectId = reader.ReadUInt64(),
                OwnerClientId = reader.ReadUInt64(),
                IsStick = reader.ReadBoolean(),
                IsEnter = reader.ReadBoolean(),
                ContactPoint = ReadVector3(reader),
                Impulse = ReadVector3(reader),
                RelativeVelocity = ReadVector3(reader)
            };
        }

        private static void WritePuckCarrier(BinaryWriter writer, PuckCarrierPayload payload)
        {
            payload = payload ?? new PuckCarrierPayload();
            writer.Write(payload.PuckNetworkObjectId);
            writer.Write(payload.OwnerClientId);
        }

        private static PuckCarrierPayload ReadPuckCarrier(BinaryReader reader)
        {
            return new PuckCarrierPayload
            {
                PuckNetworkObjectId = reader.ReadUInt64(),
                OwnerClientId = reader.ReadUInt64()
            };
        }

        private static void WriteNullablePlayerSnapshot(BinaryWriter writer, PlayerSnapshotPayload payload)
        {
            writer.Write(payload != null);
            if (payload != null)
            {
                WritePlayerSnapshot(writer, payload);
            }
        }

        private static PlayerSnapshotPayload ReadNullablePlayerSnapshot(BinaryReader reader)
        {
            return reader.ReadBoolean() ? ReadPlayerSnapshot(reader) : null;
        }

        private static void WritePlayerBodyTransformList(BinaryWriter writer, List<PlayerBodyTransformPayload> items)
        {
            writer.Write(items != null ? items.Count : 0);
            if (items == null)
            {
                return;
            }

            for (int i = 0; i < items.Count; i++)
            {
                PlayerBodyTransformPayload payload = items[i] ?? new PlayerBodyTransformPayload();
                writer.Write(payload.OwnerClientId);
                WriteVector3(writer, payload.Position);
                WriteQuaternion(writer, payload.Rotation);
                WriteVector3(writer, payload.LinearVelocity);
                WriteVector3(writer, payload.AngularVelocity);
                writer.Write(payload.Stamina);
                writer.Write(payload.Speed);
                writer.Write(payload.IsSprinting);
                writer.Write(payload.IsSliding);
                writer.Write(payload.IsStopping);
                writer.Write(payload.IsExtendedLeft);
                writer.Write(payload.IsExtendedRight);
                writer.Write(payload.HasFallen);
                WriteBodyPads(writer, payload);
            }
        }

        private static List<PlayerBodyTransformPayload> ReadPlayerBodyTransformList(BinaryReader reader, int containerVersion)
        {
            int count = ReadCount(reader);
            List<PlayerBodyTransformPayload> items = new List<PlayerBodyTransformPayload>(count);
            for (int i = 0; i < count; i++)
            {
                PlayerBodyTransformPayload payload = new PlayerBodyTransformPayload
                {
                    OwnerClientId = reader.ReadUInt64(),
                    Position = ReadVector3(reader),
                    Rotation = ReadQuaternion(reader)
                };

                if (containerVersion >= 7)
                {
                    payload.LinearVelocity = ReadVector3(reader);
                    payload.AngularVelocity = ReadVector3(reader);
                }

                payload.Stamina = reader.ReadSingle();
                payload.Speed = reader.ReadSingle();
                payload.IsSprinting = reader.ReadBoolean();
                payload.IsSliding = reader.ReadBoolean();
                payload.IsStopping = reader.ReadBoolean();
                payload.IsExtendedLeft = reader.ReadBoolean();
                payload.IsExtendedRight = reader.ReadBoolean();
                if (containerVersion >= 7)
                {
                    payload.HasFallen = reader.ReadBoolean();
                }

                if (containerVersion >= 8)
                {
                    ReadBodyPads(reader, payload);
                }

                items.Add(payload);
            }

            return items;
        }

        private static void WriteStickTransformList(BinaryWriter writer, List<StickTransformPayload> items)
        {
            writer.Write(items != null ? items.Count : 0);
            if (items == null)
            {
                return;
            }

            for (int i = 0; i < items.Count; i++)
            {
                StickTransformPayload payload = items[i] ?? new StickTransformPayload();
                writer.Write(payload.OwnerClientId);
                WriteVector3(writer, payload.Position);
                WriteQuaternion(writer, payload.Rotation);
                WriteVector3(writer, payload.LinearVelocity);
                WriteVector3(writer, payload.AngularVelocity);
            }
        }

        private static List<StickTransformPayload> ReadStickTransformList(BinaryReader reader, int containerVersion)
        {
            int count = ReadCount(reader);
            List<StickTransformPayload> items = new List<StickTransformPayload>(count);
            for (int i = 0; i < count; i++)
            {
                StickTransformPayload payload = new StickTransformPayload
                {
                    OwnerClientId = reader.ReadUInt64(),
                    Position = ReadVector3(reader),
                    Rotation = ReadQuaternion(reader)
                };
                if (containerVersion >= 7)
                {
                    payload.LinearVelocity = ReadVector3(reader);
                    payload.AngularVelocity = ReadVector3(reader);
                }

                items.Add(payload);
            }

            return items;
        }

        private static void WritePuckTransformList(BinaryWriter writer, List<PuckTransformPayload> items)
        {
            writer.Write(items != null ? items.Count : 0);
            if (items == null)
            {
                return;
            }

            for (int i = 0; i < items.Count; i++)
            {
                PuckTransformPayload payload = items[i] ?? new PuckTransformPayload();
                writer.Write(payload.NetworkObjectId);
                WriteVector3(writer, payload.Position);
                WriteQuaternion(writer, payload.Rotation);
                WriteVector3(writer, payload.LinearVelocity);
                WriteVector3(writer, payload.AngularVelocity);
            }
        }

        private static List<PuckTransformPayload> ReadPuckTransformList(BinaryReader reader, int containerVersion)
        {
            int count = ReadCount(reader);
            List<PuckTransformPayload> items = new List<PuckTransformPayload>(count);
            for (int i = 0; i < count; i++)
            {
                PuckTransformPayload payload = new PuckTransformPayload
                {
                    NetworkObjectId = reader.ReadUInt64(),
                    Position = ReadVector3(reader),
                    Rotation = ReadQuaternion(reader)
                };
                if (containerVersion >= 7)
                {
                    payload.LinearVelocity = ReadVector3(reader);
                    payload.AngularVelocity = ReadVector3(reader);
                }

                items.Add(payload);
            }

            return items;
        }

        private static void WritePlayerInputList(BinaryWriter writer, List<PlayerInputPayload> items)
        {
            writer.Write(items != null ? items.Count : 0);
            if (items == null)
            {
                return;
            }

            for (int i = 0; i < items.Count; i++)
            {
                PlayerInputPayload payload = items[i] ?? new PlayerInputPayload();
                writer.Write(payload.OwnerClientId);
                WriteVector2(writer, payload.LookAngleInput);
                writer.Write(payload.BladeAngleInput);
                writer.Write(payload.TrackInput);
                writer.Write(payload.LookInput);
                WriteVector2(writer, payload.MoveInput);
            }
        }

        private static List<PlayerInputPayload> ReadPlayerInputList(BinaryReader reader, int containerVersion)
        {
            int count = ReadCount(reader);
            List<PlayerInputPayload> items = new List<PlayerInputPayload>(count);
            for (int i = 0; i < count; i++)
            {
                PlayerInputPayload payload = new PlayerInputPayload
                {
                    OwnerClientId = reader.ReadUInt64(),
                    LookAngleInput = ReadVector2(reader),
                    BladeAngleInput = reader.ReadSByte(),
                    TrackInput = reader.ReadBoolean(),
                    LookInput = reader.ReadBoolean()
                };
                if (containerVersion >= 8)
                {
                    payload.MoveInput = ReadVector2(reader);
                }

                items.Add(payload);
            }

            return items;
        }

        private static void WritePlayerSnapshotList(BinaryWriter writer, List<PlayerSnapshotPayload> items)
        {
            writer.Write(items != null ? items.Count : 0);
            if (items == null)
            {
                return;
            }

            for (int i = 0; i < items.Count; i++)
            {
                WritePlayerSnapshot(writer, items[i]);
            }
        }

        private static List<PlayerSnapshotPayload> ReadPlayerSnapshotList(BinaryReader reader)
        {
            int count = ReadCount(reader);
            List<PlayerSnapshotPayload> items = new List<PlayerSnapshotPayload>(count);
            for (int i = 0; i < count; i++)
            {
                items.Add(ReadPlayerSnapshot(reader));
            }

            return items;
        }

        private static void WriteBodyLifecycleList(BinaryWriter writer, List<BodyLifecyclePayload> items)
        {
            writer.Write(items != null ? items.Count : 0);
            if (items == null)
            {
                return;
            }

            for (int i = 0; i < items.Count; i++)
            {
                WriteBodyLifecycle(writer, items[i]);
            }
        }

        private static List<BodyLifecyclePayload> ReadBodyLifecycleList(BinaryReader reader, int containerVersion)
        {
            int count = ReadCount(reader);
            List<BodyLifecyclePayload> items = new List<BodyLifecyclePayload>(count);
            for (int i = 0; i < count; i++)
            {
                items.Add(ReadBodyLifecycle(reader, containerVersion));
            }

            return items;
        }

        private static void WritePuckSnapshotList(BinaryWriter writer, List<PuckSnapshotPayload> items)
        {
            writer.Write(items != null ? items.Count : 0);
            if (items == null)
            {
                return;
            }

            for (int i = 0; i < items.Count; i++)
            {
                PuckSnapshotPayload payload = items[i] ?? new PuckSnapshotPayload();
                writer.Write(payload.NetworkObjectId);
                WriteVector3(writer, payload.Position);
                WriteQuaternion(writer, payload.Rotation);
                WriteVector3(writer, payload.LinearVelocity);
                WriteVector3(writer, payload.AngularVelocity);
            }
        }

        private static List<PuckSnapshotPayload> ReadPuckSnapshotList(BinaryReader reader, int containerVersion)
        {
            int count = ReadCount(reader);
            List<PuckSnapshotPayload> items = new List<PuckSnapshotPayload>(count);
            for (int i = 0; i < count; i++)
            {
                PuckSnapshotPayload payload = new PuckSnapshotPayload
                {
                    NetworkObjectId = reader.ReadUInt64(),
                    Position = ReadVector3(reader),
                    Rotation = ReadQuaternion(reader)
                };
                if (containerVersion >= 7)
                {
                    payload.LinearVelocity = ReadVector3(reader);
                    payload.AngularVelocity = ReadVector3(reader);
                }

                items.Add(payload);
            }

            return items;
        }

        private static void WriteStickSnapshotList(BinaryWriter writer, List<StickSnapshotPayload> items)
        {
            writer.Write(items != null ? items.Count : 0);
            if (items == null)
            {
                return;
            }

            for (int i = 0; i < items.Count; i++)
            {
                StickSnapshotPayload payload = items[i] ?? new StickSnapshotPayload();
                writer.Write(payload.OwnerClientId);
                WriteVector3(writer, payload.Position);
                WriteQuaternion(writer, payload.Rotation);
                WriteVector3(writer, payload.LinearVelocity);
                WriteVector3(writer, payload.AngularVelocity);
            }
        }

        private static void WriteStickSnapshot(BinaryWriter writer, StickSnapshotPayload payload)
        {
            payload = payload ?? new StickSnapshotPayload();
            writer.Write(payload.OwnerClientId);
            WriteVector3(writer, payload.Position);
            WriteQuaternion(writer, payload.Rotation);
            WriteVector3(writer, payload.LinearVelocity);
            WriteVector3(writer, payload.AngularVelocity);
        }

        private static List<StickSnapshotPayload> ReadStickSnapshotList(BinaryReader reader, int containerVersion)
        {
            int count = ReadCount(reader);
            List<StickSnapshotPayload> items = new List<StickSnapshotPayload>(count);
            for (int i = 0; i < count; i++)
            {
                StickSnapshotPayload payload = new StickSnapshotPayload
                {
                    OwnerClientId = reader.ReadUInt64(),
                    Position = ReadVector3(reader),
                    Rotation = ReadQuaternion(reader)
                };
                if (containerVersion >= 7)
                {
                    payload.LinearVelocity = ReadVector3(reader);
                    payload.AngularVelocity = ReadVector3(reader);
                }

                items.Add(payload);
            }

            return items;
        }

        private static StickSnapshotPayload ReadStickSnapshot(BinaryReader reader, int containerVersion)
        {
            StickSnapshotPayload payload = new StickSnapshotPayload
            {
                OwnerClientId = reader.ReadUInt64(),
                Position = ReadVector3(reader),
                Rotation = ReadQuaternion(reader)
            };

            if (containerVersion >= 7)
            {
                payload.LinearVelocity = ReadVector3(reader);
                payload.AngularVelocity = ReadVector3(reader);
            }

            return payload;
        }

        private static void WriteVector3(BinaryWriter writer, Vector3Dto value)
        {
            writer.Write(value != null ? value.X : 0f);
            writer.Write(value != null ? value.Y : 0f);
            writer.Write(value != null ? value.Z : 0f);
        }

        private static void WriteVector2(BinaryWriter writer, Vector2Dto value)
        {
            writer.Write(value != null ? value.X : 0f);
            writer.Write(value != null ? value.Y : 0f);
        }

        private static Vector2Dto ReadVector2(BinaryReader reader)
        {
            return new Vector2Dto
            {
                X = reader.ReadSingle(),
                Y = reader.ReadSingle()
            };
        }

        private static Vector3Dto ReadVector3(BinaryReader reader)
        {
            return new Vector3Dto
            {
                X = reader.ReadSingle(),
                Y = reader.ReadSingle(),
                Z = reader.ReadSingle()
            };
        }

        private static void WriteQuaternion(BinaryWriter writer, QuaternionDto value)
        {
            writer.Write(value != null ? value.X : 0f);
            writer.Write(value != null ? value.Y : 0f);
            writer.Write(value != null ? value.Z : 0f);
            writer.Write(value != null ? value.W : 1f);
        }

        private static QuaternionDto ReadQuaternion(BinaryReader reader)
        {
            return new QuaternionDto
            {
                X = reader.ReadSingle(),
                Y = reader.ReadSingle(),
                Z = reader.ReadSingle(),
                W = reader.ReadSingle()
            };
        }

        private static void WriteString(BinaryWriter writer, string value)
        {
            writer.Write(value ?? string.Empty);
        }

        private static string ReadString(BinaryReader reader)
        {
            return reader.ReadString();
        }

        private static int ReadCount(BinaryReader reader)
        {
            int count = reader.ReadInt32();
            if (count < 0)
            {
                throw new InvalidDataException("Replay collection count is invalid.");
            }

            return count;
        }
    }
}
