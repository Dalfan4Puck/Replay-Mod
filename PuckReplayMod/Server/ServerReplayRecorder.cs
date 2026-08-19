using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Unity.Netcode;
using UnityEngine;

namespace PuckReplayMod
{
    public sealed class ServerReplayRecorder : IDisposable
    {
        private const int KeyframeIntervalSeconds = 30;

        private readonly ReplayServerSettings settings;
        private readonly ReplayStorageService storage;
        private readonly List<Task<ReplaySaveResult>> pendingSaveTasks = new List<Task<ReplaySaveResult>>();
        private readonly HashSet<ulong> knownPlayers = new HashSet<ulong>();
        private readonly HashSet<ulong> knownBodies = new HashSet<ulong>();
        private readonly HashSet<ulong> knownSticks = new HashSet<ulong>();
        private readonly HashSet<ulong> knownPucks = new HashSet<ulong>();
        private readonly List<PuckContactPayload> pendingContacts = new List<PuckContactPayload>(8);
        private readonly List<PuckCarrierPayload> pendingCarriers = new List<PuckCarrierPayload>(4);

        private ReplaySessionData currentSession;
        private ReplayChunkedRecordingWriter currentWriter;
        private float captureAccumulator;
        private int currentTick;
        private int currentEventCount;
        private int nextKeyframeTick;
        private bool initialized;
        private bool streamingWriteFailureLogged;

        public ServerReplayRecorder(ReplayServerSettings settings, ReplayStorageService storage)
        {
            this.settings = settings;
            this.storage = storage;
        }

        public bool IsRecording
        {
            get { return this.currentSession != null; }
        }

        public int CurrentTick
        {
            get { return this.currentTick; }
        }

        public float ElapsedSeconds
        {
            get { return this.currentTick / (float)Math.Max(1, this.settings.RecordingRate); }
        }

        public void Initialize()
        {
            if (this.initialized)
            {
                return;
            }

            EventManager.AddEventListener("Event_Everyone_OnGameStateChanged", this.Event_Everyone_OnGameStateChanged);
            EventManager.AddEventListener("Event_Everyone_OnGoalScored", this.Event_Everyone_OnGoalScored);
            this.initialized = true;
            ReplayModLog.Info("Server replay recorder initialized.");
        }

        public void Tick(float deltaTime)
        {
            this.CleanupCompletedSaveTasks();

            if (!this.IsRecording)
            {
                return;
            }

            if (!ReplayRuntimeEnvironment.IsAuthoritativeServerListening())
            {
                this.StopRecording("server stopped");
                return;
            }

            float interval = 1f / Math.Max(1, this.settings.RecordingRate);
            this.captureAccumulator += Math.Max(0f, deltaTime);

            int samplesThisFrame = 0;
            while (this.captureAccumulator >= interval && samplesThisFrame < 4)
            {
                this.captureAccumulator -= interval;
                this.RecordSample();
                samplesThisFrame++;
            }

            if (samplesThisFrame >= 4 && this.captureAccumulator >= interval)
            {
                this.captureAccumulator = 0f;
                ReplayModLog.Warning("Server recorder fell behind; dropped catch-up samples to protect server frame time.");
            }
        }

        public bool StartRecording(string reason)
        {
            if (this.IsRecording)
            {
                return false;
            }

            if (!ReplayRuntimeEnvironment.IsAuthoritativeServerListening())
            {
                ReplayModLog.Warning("Cannot start server replay recording because the server is not listening.");
                return false;
            }

            this.currentSession = new ReplaySessionData();
            this.currentSession.Header.StartedUtcTicks = DateTime.UtcNow.Ticks;
            this.currentSession.Header.TickRate = Math.Max(1, this.settings.RecordingRate);
            this.currentSession.Header.ServerName = this.GetServerName();
            this.currentSession.Header.RecordedBy = "Puck Dedicated Server";
            this.currentTick = 0;
            this.currentEventCount = 0;
            this.captureAccumulator = 0f;
            this.streamingWriteFailureLogged = false;
            this.knownPlayers.Clear();
            this.knownBodies.Clear();
            this.knownSticks.Clear();
            this.knownPucks.Clear();

            try
            {
                this.currentWriter = this.storage.CreateChunkedRecordingWriter(
                    this.currentSession.Header,
                    ReplayBinarySerializer.ChunkCompressionDeflate,
                    ReplayBinarySerializer.ChunkEncodingDeltaTransformFramesV1);
            }
            catch (Exception exception)
            {
                ReplayModLog.Error("Failed to create server replay chunk writer: " + exception);
                this.currentSession = null;
                this.currentWriter = null;
                return false;
            }

            InitialSnapshotPayload initialSnapshot = this.BuildInitialSnapshot();
            this.RecordEvent("InitialSnapshot", initialSnapshot);
            this.RecordScoreboardSnapshot();
            this.RecordKeyframe(initialSnapshot);
            this.ResetKnownState(initialSnapshot);
            this.nextKeyframeTick = Math.Max(1, this.currentSession.Header.TickRate * KeyframeIntervalSeconds);
            ReplayContactCapture.BeginSession();

            ReplayModLog.Info("Server replay recording started (" + reason + ") at " + this.currentSession.Header.TickRate + "hz.");
            this.AnnounceRecordingStarted(reason);
            return true;
        }

        public bool StopRecording(string reason)
        {
            return this.StopRecording(reason, 0, true);
        }

        private bool StopRecording(string reason, int minimumLengthSeconds)
        {
            return this.StopRecording(reason, minimumLengthSeconds, true);
        }

        public bool DiscardRecording(string reason)
        {
            return this.StopRecording(reason, 0, false);
        }

        private bool StopRecording(string reason, int minimumLengthSeconds, bool save)
        {
            if (!this.IsRecording)
            {
                return false;
            }

            ReplayContactCapture.EndSession();
            ReplaySessionData session = this.currentSession;
            ReplayChunkedRecordingWriter writer = this.currentWriter;
            session.Header.EndedUtcTicks = DateTime.UtcNow.Ticks;
            session.Header.TotalTicks = this.currentTick;
            session.Header.EventCount = this.currentEventCount;

            this.currentSession = null;
            this.currentWriter = null;
            this.captureAccumulator = 0f;
            this.currentTick = 0;
            this.currentEventCount = 0;
            this.nextKeyframeTick = 0;
            this.knownPlayers.Clear();
            this.knownBodies.Clear();
            this.knownSticks.Clear();
            this.knownPucks.Clear();

            if (writer == null)
            {
                ReplayModLog.Warning("Server replay recording stopped without a chunk writer (" + reason + ").");
                return true;
            }

            if (!save)
            {
                writer.Abort();
                ReplayModLog.Info("Discarded server replay recording (" + reason + ").");
                return true;
            }

            float durationSeconds = session.Header.TotalTicks / (float)Math.Max(1, session.Header.TickRate);
            if (minimumLengthSeconds > 0 && durationSeconds < minimumLengthSeconds)
            {
                writer.Abort();
                ReplayModLog.Info("Discarded short server replay recording (" + durationSeconds.ToString("0.0") + "s, minimum " + minimumLengthSeconds + "s, " + reason + ").");
                this.AnnounceRecordingDiscarded("Replay recording was shorter than " + minimumLengthSeconds + " seconds and was discarded.");
                return true;
            }

            this.pendingSaveTasks.Add(this.storage.FinalizeChunkedReplayAsync(writer, session.Header, 0, this.settings.StorageLimitMb, ReplayModConstants.RecordingSourceServerReplay));
            ReplayModLog.Info("Server replay recording stopped (" + reason + "); save queued.");
            return true;
        }

        public void Dispose()
        {
            if (this.initialized)
            {
                EventManager.RemoveEventListener("Event_Everyone_OnGameStateChanged", this.Event_Everyone_OnGameStateChanged);
                EventManager.RemoveEventListener("Event_Everyone_OnGoalScored", this.Event_Everyone_OnGoalScored);
                this.initialized = false;
            }

            if (this.IsRecording)
            {
                this.StopRecording("server runtime disposed");
            }

            this.CleanupCompletedSaveTasks();
        }

        private void Event_Everyone_OnGameStateChanged(Dictionary<string, object> message)
        {
            GameState oldGameState;
            GameState newGameState;
            if (!TryReadGameStateTransition(message, out oldGameState, out newGameState))
            {
                return;
            }

            if (oldGameState.Phase == newGameState.Phase)
            {
                return;
            }

            this.TryStopRecordingOnGameBoundary(oldGameState, newGameState);

            if (newGameState.Phase == GamePhase.PreGame)
            {
                this.TryStartRecordingOnGameStart();
            }
        }

        private void Event_Everyone_OnGoalScored(Dictionary<string, object> message)
        {
            if (!this.IsRecording)
            {
                return;
            }

            this.RecordEvent("GoalScored", this.BuildGoalScoredPayload(message));
            this.RecordScoreboardSnapshot();
        }

        private void TryStartRecordingOnGameStart()
        {
            if (this.IsRecording)
            {
                return;
            }

            if (this.settings == null ||
                this.settings.StartRecordingOnGameStart == null ||
                !this.settings.StartRecordingOnGameStart.Enabled)
            {
                this.AnnounceGameStartWithoutRecording("automatic game-start recording is disabled.");
                return;
            }

            if (!ReplayRuntimeEnvironment.IsAuthoritativeServerListening())
            {
                this.AnnounceGameStartWithoutRecording("the server recorder is not ready.");
                return;
            }

            int playerCount = this.CountConnectedPlayers();
            int requiredPlayers = Math.Max(1, this.settings.StartRecordingOnGameStart.MinimumPlayersRequired);
            if (playerCount < requiredPlayers)
            {
                ReplayModLog.Info("Skipped automatic server replay recording at game start because " + playerCount + "/" + requiredPlayers + " players were connected.");
                this.AnnounceGameStartWithoutRecording("automatic recording requires " + requiredPlayers + " connected player" + (requiredPlayers == 1 ? string.Empty : "s") + "; " + playerCount + " connected.");
                return;
            }

            if (!this.StartRecording("game start"))
            {
                this.AnnounceGameStartWithoutRecording("the recorder could not start.");
            }
        }

        private void TryStopRecordingOnGameBoundary(GameState oldGameState, GameState newGameState)
        {
            if (!this.IsRecording ||
                this.settings == null ||
                this.settings.EndRecordingOnGameEnd == null ||
                !this.settings.EndRecordingOnGameEnd.Enabled)
            {
                return;
            }

            if (newGameState.Phase == GamePhase.GameOver)
            {
                this.RecordEvent("GameState", BuildGameStatePayload(newGameState));
                this.RecordScoreboardSnapshot();
                if (this.StopRecording("game over"))
                {
                    this.AnnounceRecordingQueuedForSave("Replay recording stopped at game over and queued for saving.");
                }

                return;
            }

            if (!IsInterruptedGameBoundary(oldGameState.Phase, newGameState.Phase))
            {
                return;
            }

            int minimumLengthSeconds = Math.Max(0, this.settings.EndRecordingOnGameEnd.MinimumReplayTimeSeconds);
            bool willSave = minimumLengthSeconds <= 0 || this.ElapsedSeconds >= minimumLengthSeconds;
            this.RecordEvent("GameState", BuildGameStatePayload(newGameState));
            this.RecordScoreboardSnapshot();
            if (this.StopRecording("game restarted before game over", minimumLengthSeconds))
            {
                if (willSave)
                {
                    this.AnnounceRecordingQueuedForSave("Replay recording stopped because the game restarted before game over and was queued for saving.");
                }
            }
        }

        private void AnnounceRecordingStarted(string reason)
        {
            string message;
            if (string.Equals(reason, "vote", StringComparison.OrdinalIgnoreCase))
            {
                message = "Replay recording started by vote.";
            }
            else if (string.Equals(reason, "game start", StringComparison.OrdinalIgnoreCase))
            {
                message = "Replay recording started automatically for this game.";
            }
            else if (string.Equals(reason, "chat command", StringComparison.OrdinalIgnoreCase))
            {
                message = "Replay recording started by command.";
            }
            else
            {
                message = "Replay recording started.";
            }

            ServerReplayCommandService.TryBroadcast(message, "#2ecc71");
        }

        private void AnnounceGameStartWithoutRecording(string detail)
        {
            string message = "Replay Mod is not recording this game.";
            if (!string.IsNullOrEmpty(detail))
            {
                message += " " + detail;
            }

            ServerReplayCommandService.TryBroadcast(message, "#ffe97f");
        }

        private void AnnounceRecordingQueuedForSave(string message)
        {
            ServerReplayCommandService.TryBroadcast(message, "#2ecc71");
        }

        private void AnnounceRecordingDiscarded(string detail)
        {
            string message = "Replay recording stopped without saving.";
            if (!string.IsNullOrEmpty(detail))
            {
                message += " " + detail;
            }

            ServerReplayCommandService.TryBroadcast(message, "#ffe97f");
        }

        private static bool TryReadGameStateTransition(Dictionary<string, object> message, out GameState oldGameState, out GameState newGameState)
        {
            oldGameState = default(GameState);
            newGameState = default(GameState);
            if (message == null ||
                !message.ContainsKey("oldGameState") ||
                !message.ContainsKey("newGameState") ||
                !(message["oldGameState"] is GameState) ||
                !(message["newGameState"] is GameState))
            {
                return false;
            }

            oldGameState = (GameState)message["oldGameState"];
            newGameState = (GameState)message["newGameState"];
            return true;
        }

        private void RecordSample()
        {
            this.currentTick++;

            List<Player> players = this.GetPlayers();
            List<Puck> pucks = this.GetPucks();

            this.RecordLifecycleDiffs(players, pucks);
            this.RecordEvent("GameState", this.BuildGameState());
            this.RecordTransformFrame(players, pucks);

            if (this.nextKeyframeTick > 0 && this.currentTick >= this.nextKeyframeTick)
            {
                this.RecordKeyframe(this.BuildInitialSnapshot());
                this.nextKeyframeTick += Math.Max(1, this.currentSession.Header.TickRate * KeyframeIntervalSeconds);
            }
        }

        private void RecordLifecycleDiffs(List<Player> players, List<Puck> pucks)
        {
            HashSet<ulong> currentPlayers = new HashSet<ulong>();
            HashSet<ulong> currentBodies = new HashSet<ulong>();
            HashSet<ulong> currentSticks = new HashSet<ulong>();
            HashSet<ulong> currentPucks = new HashSet<ulong>();

            foreach (Player player in players)
            {
                if (this.ShouldSkipPlayer(player))
                {
                    continue;
                }

                currentPlayers.Add(player.OwnerClientId);
                if (!this.knownPlayers.Contains(player.OwnerClientId))
                {
                    this.RecordEvent("PlayerSpawned", new PlayerLifecyclePayload
                    {
                        Player = this.BuildPlayerSnapshot(player)
                    });
                }

                if (player.PlayerBody)
                {
                    currentBodies.Add(player.OwnerClientId);
                    if (!this.knownBodies.Contains(player.OwnerClientId))
                    {
                        this.RecordEvent("PlayerBodySpawned", this.BuildBodyLifecycle(player.PlayerBody));
                    }
                }

                if (player.Stick)
                {
                    currentSticks.Add(player.OwnerClientId);
                    if (!this.knownSticks.Contains(player.OwnerClientId))
                    {
                        this.RecordEvent("StickSpawned", BuildStickSnapshot(player.Stick));
                    }
                }
            }

            foreach (Puck puck in pucks)
            {
                if (this.ShouldSkipPuck(puck))
                {
                    continue;
                }

                currentPucks.Add(puck.NetworkObjectId);
                if (!this.knownPucks.Contains(puck.NetworkObjectId))
                {
                    this.RecordEvent("PuckSpawned", BuildPuckLifecycle(puck));
                }
            }

            this.RecordRemovedEntities(this.knownSticks, currentSticks, "StickDespawned");
            this.RecordRemovedEntities(this.knownBodies, currentBodies, "PlayerBodyDespawned");
            this.RecordRemovedEntities(this.knownPlayers, currentPlayers, "PlayerDespawned");
            this.RecordRemovedEntities(this.knownPucks, currentPucks, "PuckDespawned");

            this.ReplaceSet(this.knownPlayers, currentPlayers);
            this.ReplaceSet(this.knownBodies, currentBodies);
            this.ReplaceSet(this.knownSticks, currentSticks);
            this.ReplaceSet(this.knownPucks, currentPucks);
        }

        private void RecordRemovedEntities(HashSet<ulong> oldSet, HashSet<ulong> currentSet, string eventType)
        {
            foreach (ulong id in oldSet)
            {
                if (currentSet.Contains(id))
                {
                    continue;
                }

                if (eventType == "PuckDespawned")
                {
                    this.RecordEvent(eventType, new PuckLifecyclePayload
                    {
                        NetworkObjectId = id
                    });
                }
                else if (eventType == "PlayerDespawned")
                {
                    this.RecordEvent(eventType, new PlayerLifecyclePayload
                    {
                        Player = new PlayerSnapshotPayload
                        {
                            OwnerClientId = id
                        }
                    });
                }
                else if (eventType == "StickDespawned")
                {
                    this.RecordEvent(eventType, new StickSnapshotPayload
                    {
                        OwnerClientId = id
                    });
                }
                else
                {
                    this.RecordEvent(eventType, new BodyLifecyclePayload
                    {
                        OwnerClientId = id
                    });
                }
            }
        }

        private void RecordTransformFrame(List<Player> players, List<Puck> pucks)
        {
            this.RecordPendingPhysicsEvents();
            TransformFramePayload frame = new TransformFramePayload(players.Count, players.Count, pucks.Count);
            foreach (Player player in players)
            {
                if (this.ShouldSkipPlayer(player))
                {
                    continue;
                }

                if (player.PlayerBody)
                {
                    PlayerBody body = player.PlayerBody;
                    frame.PlayerBodies.Add(BuildBodyTransform(body));
                }

                if (player.Stick)
                {
                    frame.Sticks.Add(BuildStickTransform(player.Stick));
                }

                if (player.PlayerInput)
                {
                    frame.PlayerInputs.Add(this.BuildPlayerInputSnapshot(player));
                }
            }

            foreach (Puck puck in pucks)
            {
                if (this.ShouldSkipPuck(puck))
                {
                    continue;
                }

                frame.Pucks.Add(BuildPuckTransform(puck));
            }

            if (frame.PlayerBodies.Count > 0 || frame.Sticks.Count > 0 || frame.Pucks.Count > 0 || frame.PlayerInputs.Count > 0)
            {
                this.RecordEvent("TransformFrame", frame);
            }
        }

        private InitialSnapshotPayload BuildInitialSnapshot()
        {
            List<Player> players = this.GetPlayers();
            List<Puck> pucks = this.GetPucks();
            InitialSnapshotPayload snapshot = new InitialSnapshotPayload(players.Count, pucks.Count, players.Count)
            {
                GameState = this.BuildGameState()
            };

            foreach (Player player in players)
            {
                if (this.ShouldSkipPlayer(player))
                {
                    continue;
                }

                snapshot.Players.Add(this.BuildPlayerSnapshot(player));

                if (player.PlayerBody)
                {
                    snapshot.PlayerBodies.Add(this.BuildBodyLifecycle(player.PlayerBody));
                }

                if (player.Stick)
                {
                    snapshot.Sticks.Add(BuildStickSnapshot(player.Stick));
                }

                if (player.PlayerInput)
                {
                    snapshot.PlayerInputs.Add(this.BuildPlayerInputSnapshot(player));
                }
            }

            foreach (Puck puck in pucks)
            {
                if (this.ShouldSkipPuck(puck))
                {
                    continue;
                }

                snapshot.Pucks.Add(BuildPuckSnapshot(puck));
            }

            return snapshot;
        }

        private BodyLifecyclePayload BuildBodyLifecycle(PlayerBody playerBody)
        {
            ReplayCapturedPose pose = ReplayPoseCapture.Capture(playerBody.SynchronizedObject, playerBody.transform, playerBody.Rigidbody);
            return new BodyLifecyclePayload
            {
                OwnerClientId = playerBody.OwnerClientId,
                Position = Vector3Dto.From(pose.Position),
                Rotation = QuaternionDto.From(pose.Rotation),
                LinearVelocity = Vector3Dto.From(pose.LinearVelocity),
                AngularVelocity = Vector3Dto.From(pose.AngularVelocity),
                HasFallen = playerBody.HasFallen.Value,
                Player = this.BuildPlayerSnapshot(playerBody.Player)
            };
        }

        private static PlayerBodyTransformPayload BuildBodyTransform(PlayerBody playerBody)
        {
            ReplayCapturedPose pose = ReplayPoseCapture.Capture(playerBody.SynchronizedObject, playerBody.transform, playerBody.Rigidbody);
            PlayerBodyTransformPayload payload = new PlayerBodyTransformPayload
            {
                OwnerClientId = playerBody.OwnerClientId,
                Position = Vector3Dto.From(pose.Position),
                Rotation = QuaternionDto.From(pose.Rotation),
                LinearVelocity = Vector3Dto.From(pose.LinearVelocity),
                AngularVelocity = Vector3Dto.From(pose.AngularVelocity),
                Stamina = playerBody.Stamina.Value,
                Speed = playerBody.Speed.Value,
                IsSprinting = playerBody.IsSprinting.Value,
                IsSliding = playerBody.IsSliding.Value,
                IsStopping = playerBody.IsStopping.Value,
                IsExtendedLeft = playerBody.IsExtendedLeft.Value,
                IsExtendedRight = playerBody.IsExtendedRight.Value,
                HasFallen = playerBody.HasFallen.Value
            };
            ReplayGoaliePadCapture.CaptureInto(playerBody, payload);
            return payload;
        }

        private static StickTransformPayload BuildStickTransform(Stick stick)
        {
            ReplayCapturedPose pose = ReplayPoseCapture.Capture(stick.SynchronizedObject, stick.transform, stick.Rigidbody);
            return new StickTransformPayload
            {
                OwnerClientId = stick.OwnerClientId,
                Position = Vector3Dto.From(pose.Position),
                Rotation = QuaternionDto.From(pose.Rotation),
                LinearVelocity = Vector3Dto.From(pose.LinearVelocity),
                AngularVelocity = Vector3Dto.From(pose.AngularVelocity)
            };
        }

        private static StickSnapshotPayload BuildStickSnapshot(Stick stick)
        {
            ReplayCapturedPose pose = ReplayPoseCapture.Capture(stick.SynchronizedObject, stick.transform, stick.Rigidbody);
            return new StickSnapshotPayload
            {
                OwnerClientId = stick.OwnerClientId,
                Position = Vector3Dto.From(pose.Position),
                Rotation = QuaternionDto.From(pose.Rotation),
                LinearVelocity = Vector3Dto.From(pose.LinearVelocity),
                AngularVelocity = Vector3Dto.From(pose.AngularVelocity)
            };
        }

        private static PuckTransformPayload BuildPuckTransform(Puck puck)
        {
            ReplayCapturedPose pose = ReplayPoseCapture.Capture(puck.SynchronizedObject, puck.transform, puck.Rigidbody);
            return new PuckTransformPayload
            {
                NetworkObjectId = puck.NetworkObjectId,
                Position = Vector3Dto.From(pose.Position),
                Rotation = QuaternionDto.From(pose.Rotation),
                LinearVelocity = Vector3Dto.From(pose.LinearVelocity),
                AngularVelocity = Vector3Dto.From(pose.AngularVelocity)
            };
        }

        private static PuckLifecyclePayload BuildPuckLifecycle(Puck puck)
        {
            ReplayCapturedPose pose = ReplayPoseCapture.Capture(puck.SynchronizedObject, puck.transform, puck.Rigidbody);
            return new PuckLifecyclePayload
            {
                NetworkObjectId = puck.NetworkObjectId,
                Position = Vector3Dto.From(pose.Position),
                Rotation = QuaternionDto.From(pose.Rotation),
                LinearVelocity = Vector3Dto.From(pose.LinearVelocity),
                AngularVelocity = Vector3Dto.From(pose.AngularVelocity)
            };
        }

        private static PuckSnapshotPayload BuildPuckSnapshot(Puck puck)
        {
            ReplayCapturedPose pose = ReplayPoseCapture.Capture(puck.SynchronizedObject, puck.transform, puck.Rigidbody);
            return new PuckSnapshotPayload
            {
                NetworkObjectId = puck.NetworkObjectId,
                Position = Vector3Dto.From(pose.Position),
                Rotation = QuaternionDto.From(pose.Rotation),
                LinearVelocity = Vector3Dto.From(pose.LinearVelocity),
                AngularVelocity = Vector3Dto.From(pose.AngularVelocity)
            };
        }

        private PlayerSnapshotPayload BuildPlayerSnapshot(Player player)
        {
            string positionName = string.Empty;
            if (player.PlayerPosition)
            {
                positionName = player.PlayerPosition.Name.ToString();
            }

            return new PlayerSnapshotPayload
            {
                OwnerClientId = player.OwnerClientId,
                SteamId = player.SteamId.Value.ToString(),
                Username = player.Username.Value.ToString(),
                Number = player.Number.Value,
                Goals = player.Goals.Value,
                Assists = player.Assists.Value,
                PatreonLevel = player.PatreonLevel.Value,
                AdminLevel = player.AdminLevel.Value,
                Phase = player.Phase.ToString(),
                Team = player.Team.ToString(),
                Role = player.Role.ToString(),
                Handedness = player.Handedness.Value.ToString(),
                PositionName = positionName,
                IsMuted = player.IsMuted.Value,
                Customization = BuildCustomizationSnapshot(player.CustomizationState.Value)
            };
        }

        private static PlayerCustomizationPayload BuildCustomizationSnapshot(PlayerCustomizationState state)
        {
            return new PlayerCustomizationPayload
            {
                FlagID = state.FlagID,
                HeadgearIDBlueAttacker = state.HeadgearIDBlueAttacker,
                HeadgearIDRedAttacker = state.HeadgearIDRedAttacker,
                HeadgearIDBlueGoalie = state.HeadgearIDBlueGoalie,
                HeadgearIDRedGoalie = state.HeadgearIDRedGoalie,
                MustacheID = state.MustacheID,
                BeardID = state.BeardID,
                JerseyIDBlueAttacker = state.JerseyIDBlueAttacker,
                JerseyIDRedAttacker = state.JerseyIDRedAttacker,
                JerseyIDBlueGoalie = state.JerseyIDBlueGoalie,
                JerseyIDRedGoalie = state.JerseyIDRedGoalie,
                StickSkinIDBlueAttacker = state.StickSkinIDBlueAttacker,
                StickSkinIDRedAttacker = state.StickSkinIDRedAttacker,
                StickSkinIDBlueGoalie = state.StickSkinIDBlueGoalie,
                StickSkinIDRedGoalie = state.StickSkinIDRedGoalie,
                StickShaftTapeIDBlueAttacker = state.StickShaftTapeIDBlueAttacker,
                StickShaftTapeIDRedAttacker = state.StickShaftTapeIDRedAttacker,
                StickShaftTapeIDBlueGoalie = state.StickShaftTapeIDBlueGoalie,
                StickShaftTapeIDRedGoalie = state.StickShaftTapeIDRedGoalie,
                StickBladeTapeIDBlueAttacker = state.StickBladeTapeIDBlueAttacker,
                StickBladeTapeIDRedAttacker = state.StickBladeTapeIDRedAttacker,
                StickBladeTapeIDBlueGoalie = state.StickBladeTapeIDBlueGoalie,
                StickBladeTapeIDRedGoalie = state.StickBladeTapeIDRedGoalie
            };
        }

        private PlayerInputPayload BuildPlayerInputSnapshot(Player player)
        {
            PlayerInput input = player != null ? player.PlayerInput : null;
            if (input == null)
            {
                return new PlayerInputPayload
                {
                    OwnerClientId = player != null ? player.OwnerClientId : 0UL
                };
            }

            return new PlayerInputPayload
            {
                OwnerClientId = player.OwnerClientId,
                LookAngleInput = Vector2Dto.From(input.LookAngleInput.ServerValue),
                BladeAngleInput = input.BladeAngleInput.ServerValue,
                TrackInput = input.TrackInput.ServerValue,
                LookInput = input.LookInput.ServerValue,
                MoveInput = Vector2Dto.From(input.MoveInput.ServerValue)
            };
        }

        private void RecordPendingPhysicsEvents()
        {
            ReplayContactCapture.Drain(this.pendingContacts, this.pendingCarriers);
            for (int i = 0; i < this.pendingContacts.Count; i++)
            {
                this.RecordEvent("StickPuckContact", this.pendingContacts[i]);
            }

            for (int i = 0; i < this.pendingCarriers.Count; i++)
            {
                this.RecordEvent("PuckCarrier", this.pendingCarriers[i]);
            }
        }

        private GoalScoredPayload BuildGoalScoredPayload(Dictionary<string, object> message)
        {
            PlayerTeam byTeam = PlayerTeam.None;
            if (message != null && message.ContainsKey("byTeam") && message["byTeam"] is PlayerTeam)
            {
                byTeam = (PlayerTeam)message["byTeam"];
            }

            Player scorer = message != null && message.ContainsKey("goalPlayer") ? message["goalPlayer"] as Player : null;
            Player assist = message != null && message.ContainsKey("assistPlayer") ? message["assistPlayer"] as Player : null;
            Player secondAssist = message != null && message.ContainsKey("secondAssistPlayer") ? message["secondAssistPlayer"] as Player : null;
            Puck puck = message != null && message.ContainsKey("puck") ? message["puck"] as Puck : null;

            int blueScore;
            int redScore;
            this.GetProjectedScoreAfterGoal(byTeam, out blueScore, out redScore);

            return new GoalScoredPayload
            {
                Team = byTeam.ToString(),
                BlueScore = blueScore,
                RedScore = redScore,
                Scorer = this.BuildOptionalPlayerSnapshot(scorer),
                Assist = this.BuildOptionalPlayerSnapshot(assist),
                SecondAssist = this.BuildOptionalPlayerSnapshot(secondAssist),
                PuckNetworkObjectId = puck != null ? puck.NetworkObjectId : 0UL,
                PuckSpeed = puck != null ? puck.Speed : 0f,
                PuckShotSpeed = puck != null ? puck.ShotSpeed : 0f
            };
        }

        private void GetProjectedScoreAfterGoal(PlayerTeam byTeam, out int blueScore, out int redScore)
        {
            GameManager gameManager = NetworkBehaviourSingleton<GameManager>.Instance;
            if (gameManager == null || gameManager.GameState == null)
            {
                blueScore = 0;
                redScore = 0;
                return;
            }

            blueScore = gameManager.BlueScore;
            redScore = gameManager.RedScore;
            if (byTeam == PlayerTeam.Blue && gameManager.Phase != GamePhase.BlueScore)
            {
                blueScore++;
            }
            else if (byTeam == PlayerTeam.Red && gameManager.Phase != GamePhase.RedScore)
            {
                redScore++;
            }
        }

        private PlayerSnapshotPayload BuildOptionalPlayerSnapshot(Player player)
        {
            return this.ShouldSkipPlayer(player) ? null : this.BuildPlayerSnapshot(player);
        }

        private GameStatePayload BuildGameState()
        {
            GameManager gameManager = NetworkBehaviourSingleton<GameManager>.Instance;
            if (gameManager == null || gameManager.GameState == null)
            {
                return new GameStatePayload();
            }

            return BuildGameStatePayload(gameManager.GameState.Value);
        }

        private static GameStatePayload BuildGameStatePayload(GameState gameState)
        {
            return new GameStatePayload
            {
                Phase = gameState.Phase.ToString(),
                Tick = gameState.Tick,
                Period = gameState.Period,
                BlueScore = gameState.BlueScore,
                RedScore = gameState.RedScore,
                IsOvertime = gameState.IsOvertime
            };
        }

        private void RecordScoreboardSnapshot()
        {
            PlayerManager playerManager = MonoBehaviourSingleton<PlayerManager>.Instance;
            if (playerManager == null)
            {
                return;
            }

            List<Player> players = playerManager.GetPlayers(false);
            ScoreboardSnapshotPayload snapshot = new ScoreboardSnapshotPayload(players.Count);
            foreach (Player player in players)
            {
                if (!this.ShouldSkipPlayer(player))
                {
                    snapshot.Players.Add(this.BuildPlayerSnapshot(player));
                }
            }

            this.currentSession.Header.HasScoreboard = true;
            this.RecordEvent("ScoreboardSnapshot", snapshot);
        }

        private void RecordKeyframe(InitialSnapshotPayload snapshot)
        {
            if (this.currentWriter == null || snapshot == null)
            {
                return;
            }

            this.currentWriter.AddKeyframe(this.currentTick, snapshot);
        }

        private void RecordEvent(string type, object payload)
        {
            if (!this.IsRecording)
            {
                return;
            }

            ReplayEventDto replayEvent = new ReplayEventDto
            {
                Tick = this.currentTick,
                Type = type,
                Payload = payload
            };

            try
            {
                this.currentWriter.AppendEvent(replayEvent);
                this.currentEventCount++;
            }
            catch (Exception exception)
            {
                if (!this.streamingWriteFailureLogged)
                {
                    this.streamingWriteFailureLogged = true;
                    ReplayModLog.Error("Server replay chunk write failed: " + exception);
                }

                this.StopRecording("chunk writer failed");
            }
        }

        private List<Player> GetPlayers()
        {
            PlayerManager playerManager = MonoBehaviourSingleton<PlayerManager>.Instance;
            return playerManager != null ? playerManager.GetPlayers(false) : new List<Player>();
        }

        private int CountConnectedPlayers()
        {
            List<Player> players = this.GetPlayers();
            int count = 0;
            for (int i = 0; i < players.Count; i++)
            {
                if (!this.ShouldSkipPlayer(players[i]) && players[i].OwnerClientId < BotManager.BotClientIdBase)
                {
                    count++;
                }
            }

            return count;
        }

        private List<Puck> GetPucks()
        {
            PuckManager puckManager = MonoBehaviourSingleton<PuckManager>.Instance;
            return puckManager != null ? puckManager.GetPucks(false) : new List<Puck>();
        }

        private bool ShouldSkipPlayer(Player player)
        {
            return player == null ||
                player.NetworkObject == null ||
                !player.NetworkObject.IsSpawned ||
                (player.IsReplay != null && player.IsReplay.Value);
        }

        private bool ShouldSkipPuck(Puck puck)
        {
            return puck == null ||
                puck.NetworkObject == null ||
                !puck.NetworkObject.IsSpawned ||
                (puck.IsReplay != null && puck.IsReplay.Value);
        }

        private static bool IsInterruptedGameBoundary(GamePhase oldPhase, GamePhase newPhase)
        {
            return IsActiveGamePhase(oldPhase) &&
                (newPhase == GamePhase.Warmup || newPhase == GamePhase.PreGame);
        }

        private static bool IsActiveGamePhase(GamePhase phase)
        {
            return phase == GamePhase.FaceOff ||
                phase == GamePhase.Play ||
                phase == GamePhase.BlueScore ||
                phase == GamePhase.RedScore ||
                phase == GamePhase.Replay ||
                phase == GamePhase.Intermission;
        }

        private void ResetKnownState(InitialSnapshotPayload snapshot)
        {
            this.knownPlayers.Clear();
            this.knownBodies.Clear();
            this.knownSticks.Clear();
            this.knownPucks.Clear();

            if (snapshot == null)
            {
                return;
            }

            foreach (PlayerSnapshotPayload player in snapshot.Players)
            {
                this.knownPlayers.Add(player.OwnerClientId);
            }

            foreach (BodyLifecyclePayload body in snapshot.PlayerBodies)
            {
                this.knownBodies.Add(body.OwnerClientId);
            }

            foreach (StickSnapshotPayload stick in snapshot.Sticks)
            {
                this.knownSticks.Add(stick.OwnerClientId);
            }

            foreach (PuckSnapshotPayload puck in snapshot.Pucks)
            {
                this.knownPucks.Add(puck.NetworkObjectId);
            }
        }

        private void ReplaceSet(HashSet<ulong> target, HashSet<ulong> source)
        {
            target.Clear();
            foreach (ulong value in source)
            {
                target.Add(value);
            }
        }

        private string GetServerName()
        {
            ServerManager serverManager = NetworkBehaviourSingleton<ServerManager>.Instance;
            string serverName = GetServerName(serverManager);
            if (!string.IsNullOrEmpty(serverName))
            {
                return serverName;
            }

            ServerManager foundServerManager = UnityEngine.Object.FindFirstObjectByType<ServerManager>();
            serverName = GetServerName(foundServerManager);
            if (!string.IsNullOrEmpty(serverName))
            {
                return serverName;
            }

            serverName = TryReadConfiguredServerName();
            if (!string.IsNullOrEmpty(serverName))
            {
                return serverName;
            }

            return "Puck Dedicated Server";
        }

        private static string GetServerName(ServerManager serverManager)
        {
            if (serverManager != null && serverManager.ServerConfig != null && !string.IsNullOrEmpty(serverManager.ServerConfig.name))
            {
                return serverManager.ServerConfig.name;
            }

            return string.Empty;
        }

        private static string TryReadConfiguredServerName()
        {
            string serializedConfig = Environment.GetEnvironmentVariable("PUCK_SERVER_CONFIG");
            string name = TryReadServerNameFromJson(serializedConfig);
            if (!string.IsNullOrEmpty(name))
            {
                return name;
            }

            serializedConfig = global::Utils.GetCommandLineArgument("--serverConfig", null);
            name = TryReadServerNameFromJson(serializedConfig);
            if (!string.IsNullOrEmpty(name))
            {
                return name;
            }

            string configPath = global::Utils.GetCommandLineArgument("--serverConfigPath", null) ?? "./server_config.json";
            try
            {
                if (File.Exists(configPath))
                {
                    return TryReadServerNameFromJson(File.ReadAllText(configPath));
                }
            }
            catch (Exception exception)
            {
                ReplayModLog.Warning("Failed to read server name from " + configPath + ": " + exception.Message);
            }

            return string.Empty;
        }

        private static string TryReadServerNameFromJson(string json)
        {
            if (string.IsNullOrEmpty(json))
            {
                return string.Empty;
            }

            try
            {
                JObject root = JObject.Parse(json);
                return root.Value<string>("name") ?? string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }

        private void CleanupCompletedSaveTasks()
        {
            for (int i = this.pendingSaveTasks.Count - 1; i >= 0; i--)
            {
                Task<ReplaySaveResult> task = this.pendingSaveTasks[i];
                if (!task.IsCompleted)
                {
                    continue;
                }

                this.pendingSaveTasks.RemoveAt(i);
                if (task.IsFaulted)
                {
                    ReplayModLog.Error("Server replay save task failed: " + task.Exception);
                    continue;
                }

                ReplaySaveResult result = task.Result;
                if (result.Success)
                {
                    ReplayModLog.Info("Saved server replay: " + result.FilePath + " (" + result.SizeBytes + " bytes, " + result.ElapsedMilliseconds + " ms).");
                }
                else
                {
                    ReplayModLog.Error("Failed to save server replay: " + result.ErrorMessage);
                }
            }
        }
    }
}
