using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace PuckReplayMod
{
    public class ClientReplayRecorder
    {
        private const int KeyframeIntervalSeconds = 30;
        private const int InstantReplayKeyframeIntervalSeconds = 5;
        private readonly ReplayModSettings settings;
        private readonly ReplayStorageService storage;
        private readonly List<Player> activeBodyPlayers = new List<Player>(16);
        private readonly List<Puck> activePucks = new List<Puck>(16);
        private readonly List<PuckContactPayload> pendingContacts = new List<PuckContactPayload>(8);
        private readonly List<PuckCarrierPayload> pendingCarriers = new List<PuckCarrierPayload>(4);
        private readonly List<Task<ReplaySaveResult>> pendingSaveTasks = new List<Task<ReplaySaveResult>>();

        private ReplaySessionData currentSession;
        private ReplayChunkedRecordingWriter currentWriter;
        private float tickAccumulator;
        private float lastRealtime;
        private int currentTick;
        private int currentEventCount;
        private int nextKeyframeTick;
        private bool initialized;
        private bool isRecordingSuppressed;
        private bool autoRecordingPausedByManualStop;
        private bool startRequested;
        private bool startRequestedInstantReplay;
        private bool scoreboardSnapshotRequested;
        private bool firstTickLogged;
        private bool stalledTickWarningLogged;
        private bool transformCaptureFailureLogged;
        private bool scoreboardCaptureFailureLogged;
        private bool markerInputFailureLogged;
        private bool streamingWriteFailureLogged;
        private bool currentRecordingIsManual;
        private bool currentRecordingIsInstantReplay;
        private bool currentRecordingHasSeenGame;
        private bool currentRecordingSaveConfirmed;
        private bool waitingForAutomaticGameRestart;
        private int nextInstantReplayPruneTick;
        private float recordingStartedRealtime;
        private float nextCaptureProfileRealtime;
        private float captureProfileEndRealtime;
        private long captureProfileTotalTicks;
        private long captureProfileMaxTicks;
        private int captureProfileFrames;
        private string startReason;
        private GameStatePayload lastObservedGameState;

        public ClientReplayRecorder(ReplayModSettings settings, ReplayStorageService storage)
        {
            this.settings = settings;
            this.storage = storage;
        }

        public event Action RecordingStateChanged;

        public event Action TickAdvanced;

        public bool IsRecording
        {
            get { return this.currentSession != null; }
        }

        public bool IsInstantReplayBuffering
        {
            get { return this.currentSession != null && this.currentRecordingIsInstantReplay; }
        }

        public bool IsFullRecording
        {
            get { return this.currentSession != null && !this.currentRecordingIsInstantReplay; }
        }

        public int CurrentTick
        {
            get { return this.currentTick; }
        }

        public int CurrentTickRate
        {
            get
            {
                if (this.currentSession != null && this.currentSession.Header != null && this.currentSession.Header.TickRate > 0)
                {
                    return this.currentSession.Header.TickRate;
                }

                return this.settings != null ? Mathf.Max(1, this.settings.CaptureTickRate) : 1;
            }
        }

        public float CurrentElapsedSeconds
        {
            get { return this.currentTick / (float)Math.Max(1, this.CurrentTickRate); }
        }

        public float InstantReplayBufferedSeconds
        {
            get
            {
                if (!this.IsInstantReplayBuffering)
                {
                    return 0f;
                }

                int maxBufferSeconds = this.settings != null ? Mathf.Clamp(this.settings.InstantReplayLengthSeconds, 30, 300) : 0;
                if (maxBufferSeconds <= 0)
                {
                    return this.CurrentElapsedSeconds;
                }

                return Mathf.Min(this.CurrentElapsedSeconds, maxBufferSeconds);
            }
        }

        public bool IsRecordingSuppressed
        {
            get { return this.isRecordingSuppressed; }
        }

        public bool IsCurrentRecordingSaveConfirmed
        {
            get { return this.currentRecordingSaveConfirmed; }
        }

        public void Initialize()
        {
            if (this.initialized)
            {
                return;
            }

            this.initialized = true;
            this.Subscribe();
        }

        public void Dispose()
        {
            this.Unsubscribe();
            this.StopRecording(true, "mod disabled");
            this.initialized = false;
        }

        public void Tick(float deltaTime)
        {
            this.PollPendingSaves();
            if (this.IsInstantReplayBuffering && !IsInstantReplayEnabled(this.settings))
            {
                this.StopRecording(false, "instant replay disabled");
            }

            this.PollAutomaticRecordingThreshold();
            this.PollInstantReplayStart();

            if (this.startRequested)
            {
                bool isInstantReplayStart = this.startRequestedInstantReplay;
                string reason = string.IsNullOrEmpty(this.startReason) ? "gameplay observed" : this.startReason;
                this.startRequested = false;
                this.startRequestedInstantReplay = false;
                this.startReason = null;
                if (!isInstantReplayStart && this.IsInstantReplayBuffering)
                {
                    this.StopRecording(false, "normal recording started");
                }

                if (!this.IsRecording)
                {
                    this.StartRecording(reason, false, isInstantReplayStart);
                }
            }

            if (this.IsHotkeyPressed(this.settings.ManualRecordingHotkey))
            {
                this.ToggleManualRecording();
            }

            if (this.settings.EnableInstantReplay && this.IsHotkeyPressed(this.settings.InstantReplayHotkey))
            {
                this.SaveInstantReplay();
            }

            if (this.IsRecording && this.IsHotkeyPressed(this.settings.MarkerHotkey))
            {
                this.AddMarker();
            }

            if (!this.IsRecording)
            {
                this.lastRealtime = Time.realtimeSinceStartup;
                return;
            }

            float realtime = Time.realtimeSinceStartup;
            if (this.lastRealtime <= 0f)
            {
                this.lastRealtime = realtime;
            }

            deltaTime = Mathf.Max(0f, realtime - this.lastRealtime);
            this.lastRealtime = realtime;
            float tickInterval = 1f / Mathf.Max(1, this.settings.CaptureTickRate);
            this.tickAccumulator += deltaTime;
            while (this.tickAccumulator >= tickInterval)
            {
                this.tickAccumulator -= tickInterval;
                try
                {
                    long captureStartTicks = this.settings.EnableDebugProfiling ? Stopwatch.GetTimestamp() : 0L;
                    this.RecordTransformFrame();
                    this.RecordKeyframeIfDue();
                    this.PruneInstantReplayBufferIfDue();
                    if (this.settings.EnableDebugProfiling)
                    {
                        this.TrackCaptureProfile(Stopwatch.GetTimestamp() - captureStartTicks, realtime);
                    }
                }
                catch (Exception exception)
                {
                    if (!this.transformCaptureFailureLogged)
                    {
                        this.transformCaptureFailureLogged = true;
                        ReplayModLog.Warning("Transform frame capture failed: " + exception);
                    }
                }

                if (this.scoreboardSnapshotRequested)
                {
                    try
                    {
                        this.RecordScoreboardSnapshot();
                    }
                    catch (Exception exception)
                    {
                        if (!this.scoreboardCaptureFailureLogged)
                        {
                            this.scoreboardCaptureFailureLogged = true;
                            ReplayModLog.Warning("Scoreboard snapshot capture failed: " + exception);
                        }
                    }

                    this.scoreboardSnapshotRequested = false;
                }

                this.currentTick++;
                if (!this.firstTickLogged)
                {
                    this.firstTickLogged = true;
                    ReplayModLog.Info("Recording tick stream started.");
                }

                Action tickAdvanced = this.TickAdvanced;
                if (tickAdvanced != null)
                {
                    tickAdvanced();
                }
            }

            if (this.currentTick == 0 && !this.stalledTickWarningLogged && realtime - this.recordingStartedRealtime > 2f)
            {
                this.stalledTickWarningLogged = true;
                ReplayModLog.Warning("Recording is active, but no replay ticks have advanced after two seconds.");
            }
        }

        public void StartRecording(string reason)
        {
            this.StartRecording(reason, false);
        }

        public void StartManualRecording()
        {
            if (!this.IsInGame())
            {
                ReplayModLog.Info("Manual recording was ignored because no game session is active.");
                return;
            }

            if (this.IsInstantReplayBuffering)
            {
                this.StopRecording(false, "manual recording started");
            }

            this.autoRecordingPausedByManualStop = false;
            this.waitingForAutomaticGameRestart = false;
            this.startRequested = false;
            this.startRequestedInstantReplay = false;
            this.startReason = null;
            this.StartRecording("manual hotkey", true);
        }

        public void StopManualRecording()
        {
            if (!this.IsRecording)
            {
                return;
            }

            this.autoRecordingPausedByManualStop = true;
            this.waitingForAutomaticGameRestart = false;
            this.startRequested = false;
            this.startRequestedInstantReplay = false;
            this.startReason = null;
            this.currentRecordingSaveConfirmed = true;
            this.StopRecording(true, "manual hotkey");
        }

        private void StartRecording(string reason, bool ignoreAutoRecord)
        {
            this.StartRecording(reason, ignoreAutoRecord, false);
        }

        private void StartRecording(string reason, bool ignoreAutoRecord, bool isInstantReplay)
        {
            if (!isInstantReplay && this.IsInstantReplayBuffering)
            {
                this.StopRecording(false, "normal recording started");
            }

            if (this.IsRecording ||
                this.isRecordingSuppressed ||
                (isInstantReplay && !IsInstantReplayEnabled(this.settings)) ||
                (!isInstantReplay && !ignoreAutoRecord && !IsAutomaticRecordingEnabled(this.settings)))
            {
                return;
            }

            if (!isInstantReplay && !ignoreAutoRecord && !this.HasEnoughPlayersToAutoRecord())
            {
                return;
            }

            this.currentTick = 0;
            this.tickAccumulator = 0f;
            this.lastRealtime = Time.realtimeSinceStartup;
            this.recordingStartedRealtime = this.lastRealtime;
            this.firstTickLogged = false;
            this.stalledTickWarningLogged = false;
            this.transformCaptureFailureLogged = false;
            this.scoreboardCaptureFailureLogged = false;
            this.streamingWriteFailureLogged = false;
            this.currentRecordingIsManual = ignoreAutoRecord && !isInstantReplay;
            this.currentRecordingIsInstantReplay = isInstantReplay;
            this.currentRecordingHasSeenGame = false;
            this.currentRecordingSaveConfirmed = !isInstantReplay && this.settings.SaveOnDisconnect;
            if (!isInstantReplay)
            {
                this.waitingForAutomaticGameRestart = false;
            }

            this.nextInstantReplayPruneTick = 0;
            if (this.settings.EnableDebugProfiling)
            {
                this.ResetCaptureProfile(this.recordingStartedRealtime);
            }
            this.currentEventCount = 0;
            this.nextKeyframeTick = 0;
            this.currentSession = new ReplaySessionData();
            this.currentSession.Header.StartedUtcTicks = DateTime.UtcNow.Ticks;
            this.currentSession.Header.TickRate = Mathf.Max(1, this.settings.CaptureTickRate);
            this.currentSession.Header.ServerName = this.GetServerName();
            this.currentSession.Header.RecordedBy = this.GetRecorderName();
            try
            {
                if (isInstantReplay)
                {
                    this.currentWriter = null;
                }
                else
                {
                    int compressionMode = this.settings.CompressNewRecordings
                        ? ReplayBinarySerializer.ChunkCompressionDeflate
                        : ReplayBinarySerializer.ChunkCompressionNone;
                    int encodingMode = this.settings.UseDeltaTransformEncoding
                        ? ReplayBinarySerializer.ChunkEncodingDeltaTransformFramesV1
                        : ReplayBinarySerializer.ChunkEncodingRawEvents;
                    this.currentWriter = this.storage.CreateChunkedRecordingWriter(this.currentSession.Header, compressionMode, encodingMode);
                }
            }
            catch (Exception exception)
            {
                this.currentSession = null;
                this.currentRecordingIsInstantReplay = false;
                ReplayModLog.Warning("Failed to start chunked replay writer: " + exception.Message);
                return;
            }

            this.RebuildActiveObjects();

            InitialSnapshotPayload initialSnapshot = this.BuildInitialSnapshot();
            this.TrackGameSeen(initialSnapshot.GameState);
            this.RecordEvent("InitialSnapshot", initialSnapshot);
            this.RecordKeyframe(initialSnapshot);
            ReplayContactCapture.BeginSession();
            this.nextKeyframeTick = Math.Max(1, this.currentSession.Header.TickRate * this.GetKeyframeIntervalSeconds());
            ReplayModLog.Info((isInstantReplay ? "Instant Replay buffering started" : "Recording started") + " (" + reason + ").");
            Action recordingStateChanged = this.RecordingStateChanged;
            if (recordingStateChanged != null)
            {
                recordingStateChanged();
            }
        }

        public void StopRecording(bool save, string reason)
        {
            if (!this.IsRecording)
            {
                this.startRequested = false;
                this.startReason = null;
                return;
            }

            ReplayContactCapture.EndSession();
            ReplaySessionData session = this.currentSession;
            ReplayChunkedRecordingWriter writer = this.currentWriter;
            bool saveConfirmed = this.currentRecordingSaveConfirmed;
            bool wasInstantReplay = this.currentRecordingIsInstantReplay;
            bool wasManualRecording = this.currentRecordingIsManual;
            bool hadSeenGame = this.currentRecordingHasSeenGame;
            int eventCount = this.currentEventCount;
            this.currentSession = null;
            this.currentWriter = null;
            this.currentEventCount = 0;
            this.nextKeyframeTick = 0;
            this.nextInstantReplayPruneTick = 0;
            this.currentRecordingIsManual = false;
            this.currentRecordingIsInstantReplay = false;
            this.currentRecordingHasSeenGame = false;
            this.currentRecordingSaveConfirmed = false;
            this.tickAccumulator = 0f;
            this.lastRealtime = 0f;
            session.Header.EndedUtcTicks = DateTime.UtcNow.Ticks;
            session.Header.TotalTicks = this.currentTick;
            session.Header.EventCount = eventCount;

            if (wasInstantReplay)
            {
                save = false;
            }

            if (save &&
                !wasInstantReplay &&
                !wasManualRecording &&
                this.settings.SplitRecordingsByGameEnd &&
                !hadSeenGame)
            {
                save = false;
                ReplayModLog.Info("Discarded automatic split recording because it ended before gameplay started.");
            }

            if (save && eventCount > 0)
            {
                float durationSeconds = session.Header.TickRate > 0 ? session.Header.TotalTicks / (float)session.Header.TickRate : 0f;
                if (!this.settings.SaveOnDisconnect && !saveConfirmed)
                {
                    ReplayModLog.Info("Discarded replay because Save on disconnect is off and the recording was not marked to save (" + durationSeconds.ToString("0.0") + "s).");
                }
                else if (this.settings.MinimumReplayLengthSeconds > 0 && durationSeconds < this.settings.MinimumReplayLengthSeconds)
                {
                    ReplayModLog.Info("Discarded short replay (" + durationSeconds.ToString("0.0") + "s, minimum " + this.settings.MinimumReplayLengthSeconds + "s).");
                }
                else
                {
                    if (writer != null)
                    {
                        this.pendingSaveTasks.Add(this.storage.FinalizeChunkedReplayAsync(writer, session.Header, this.settings.MinimumReplayLengthSeconds, this.settings.StorageLimitMb));
                        writer = null;
                    }
                    else
                    {
                        this.pendingSaveTasks.Add(this.storage.SaveReplayAsync(session, this.settings.MinimumReplayLengthSeconds, this.settings.StorageLimitMb));
                    }

                    ReplayModLog.Info(
                        "Queued chunked replay finalization in background (" +
                        durationSeconds.ToString("0.0") + "s, " +
                        eventCount + " events).");
                }
            }

            if (writer != null)
            {
                writer.Abort();
            }

            this.ClearActiveObjects();
            ReplayModLog.Info((wasInstantReplay ? "Instant Replay buffering stopped" : "Recording stopped") + " (" + reason + ").");
            Action recordingStateChanged = this.RecordingStateChanged;
            if (recordingStateChanged != null)
            {
                recordingStateChanged();
            }
        }

        public void AddMarker()
        {
            if (!this.IsRecording)
            {
                return;
            }

            this.RecordEvent("Marker", new MarkerPayload
            {
                CreatedUtcTicks = DateTime.UtcNow.Ticks
            });
            this.currentSession.Header.HasMarkers = true;
            ReplayModLog.Info("Marker added at tick " + this.currentTick + ".");
        }

        public void SetRecordingSuppressed(bool isSuppressed, string reason)
        {
            if (this.isRecordingSuppressed == isSuppressed)
            {
                return;
            }

            this.isRecordingSuppressed = isSuppressed;
            this.startRequested = false;
            this.startRequestedInstantReplay = false;
            this.startReason = null;
            this.waitingForAutomaticGameRestart = false;
            if (isSuppressed && this.IsRecording)
            {
                this.StopRecording(false, reason);
            }

            ReplayModLog.Info("Recording " + (isSuppressed ? "suppressed" : "unsuppressed") + " (" + reason + ").");
            Action recordingStateChanged = this.RecordingStateChanged;
            if (recordingStateChanged != null)
            {
                recordingStateChanged();
            }
        }

        private void PollPendingSaves()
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
                    ReplayModLog.Warning("Background replay save failed: " + task.Exception.GetBaseException().Message);
                    continue;
                }

                ReplaySaveResult result = task.Result;
                if (result == null || !result.Success)
                {
                    ReplayModLog.Warning("Background replay save failed: " + (result != null ? result.ErrorMessage : "unknown error"));
                    continue;
                }

                ReplayModLog.Info(
                    "Saved replay in background: " + result.FilePath +
                    " (" + result.SizeBytes + " bytes, " +
                    result.ElapsedMilliseconds + "ms).");
            }
        }

        private void Subscribe()
        {
            EventManager.AddEventListener("Event_OnClientStopped", this.Event_OnClientStopped);
            EventManager.AddEventListener("Event_Everyone_OnGameStateChanged", this.Event_Everyone_OnGameStateChanged);
            EventManager.AddEventListener("Event_Everyone_OnPlayerSpawned", this.Event_Everyone_OnPlayerSpawned);
            EventManager.AddEventListener("Event_Everyone_OnPlayerDespawned", this.Event_Everyone_OnPlayerDespawned);
            EventManager.AddEventListener("Event_Everyone_OnPlayerGameStateChanged", this.Event_Everyone_OnPlayerStateChanged);
            EventManager.AddEventListener("Event_Everyone_OnPlayerCustomizationStateChanged", this.Event_Everyone_OnPlayerStateChanged);
            EventManager.AddEventListener("Event_Everyone_OnPlayerHandednessChanged", this.Event_Everyone_OnPlayerStateChanged);
            EventManager.AddEventListener("Event_Everyone_OnPlayerUsernameChanged", this.Event_Everyone_OnPlayerStateChanged);
            EventManager.AddEventListener("Event_Everyone_OnPlayerNumberChanged", this.Event_Everyone_OnPlayerStateChanged);
            EventManager.AddEventListener("Event_Everyone_OnPlayerGoalsChanged", this.Event_Everyone_OnPlayerStateChanged);
            EventManager.AddEventListener("Event_Everyone_OnPlayerAssistsChanged", this.Event_Everyone_OnPlayerStateChanged);
            EventManager.AddEventListener("Event_Everyone_OnGoalScored", this.Event_Everyone_OnGoalScored);
            EventManager.AddEventListener("Event_Everyone_OnPlayerPositionChanged", this.Event_Everyone_OnPlayerStateChanged);
            EventManager.AddEventListener("Event_Everyone_OnPlayerPatreonLevelChanged", this.Event_Everyone_OnPlayerStateChanged);
            EventManager.AddEventListener("Event_Everyone_OnPlayerAdminLevelChanged", this.Event_Everyone_OnPlayerStateChanged);
            EventManager.AddEventListener("Event_Everyone_OnPlayerSteamIdChanged", this.Event_Everyone_OnPlayerStateChanged);
            EventManager.AddEventListener("Event_Everyone_OnPlayerIsMutedChanged", this.Event_Everyone_OnPlayerStateChanged);
            EventManager.AddEventListener("Event_Everyone_OnPlayerBodySpawned", this.Event_Everyone_OnPlayerBodySpawned);
            EventManager.AddEventListener("Event_Everyone_OnPlayerBodyDespawned", this.Event_Everyone_OnPlayerBodyDespawned);
            EventManager.AddEventListener("Event_Everyone_OnStickSpawned", this.Event_Everyone_OnStickSpawned);
            EventManager.AddEventListener("Event_Everyone_OnStickDespawned", this.Event_Everyone_OnStickDespawned);
            EventManager.AddEventListener("Event_Everyone_OnPuckSpawned", this.Event_Everyone_OnPuckSpawned);
            EventManager.AddEventListener("Event_Everyone_OnPuckDespawned", this.Event_Everyone_OnPuckDespawned);
            EventManager.AddEventListener("Event_OnChatMessageAdded", this.Event_OnChatMessageAdded);
        }

        private void Unsubscribe()
        {
            EventManager.RemoveEventListener("Event_OnClientStopped", this.Event_OnClientStopped);
            EventManager.RemoveEventListener("Event_Everyone_OnGameStateChanged", this.Event_Everyone_OnGameStateChanged);
            EventManager.RemoveEventListener("Event_Everyone_OnPlayerSpawned", this.Event_Everyone_OnPlayerSpawned);
            EventManager.RemoveEventListener("Event_Everyone_OnPlayerDespawned", this.Event_Everyone_OnPlayerDespawned);
            EventManager.RemoveEventListener("Event_Everyone_OnPlayerGameStateChanged", this.Event_Everyone_OnPlayerStateChanged);
            EventManager.RemoveEventListener("Event_Everyone_OnPlayerCustomizationStateChanged", this.Event_Everyone_OnPlayerStateChanged);
            EventManager.RemoveEventListener("Event_Everyone_OnPlayerHandednessChanged", this.Event_Everyone_OnPlayerStateChanged);
            EventManager.RemoveEventListener("Event_Everyone_OnPlayerUsernameChanged", this.Event_Everyone_OnPlayerStateChanged);
            EventManager.RemoveEventListener("Event_Everyone_OnPlayerNumberChanged", this.Event_Everyone_OnPlayerStateChanged);
            EventManager.RemoveEventListener("Event_Everyone_OnPlayerGoalsChanged", this.Event_Everyone_OnPlayerStateChanged);
            EventManager.RemoveEventListener("Event_Everyone_OnPlayerAssistsChanged", this.Event_Everyone_OnPlayerStateChanged);
            EventManager.RemoveEventListener("Event_Everyone_OnGoalScored", this.Event_Everyone_OnGoalScored);
            EventManager.RemoveEventListener("Event_Everyone_OnPlayerPositionChanged", this.Event_Everyone_OnPlayerStateChanged);
            EventManager.RemoveEventListener("Event_Everyone_OnPlayerPatreonLevelChanged", this.Event_Everyone_OnPlayerStateChanged);
            EventManager.RemoveEventListener("Event_Everyone_OnPlayerAdminLevelChanged", this.Event_Everyone_OnPlayerStateChanged);
            EventManager.RemoveEventListener("Event_Everyone_OnPlayerSteamIdChanged", this.Event_Everyone_OnPlayerStateChanged);
            EventManager.RemoveEventListener("Event_Everyone_OnPlayerIsMutedChanged", this.Event_Everyone_OnPlayerStateChanged);
            EventManager.RemoveEventListener("Event_Everyone_OnPlayerBodySpawned", this.Event_Everyone_OnPlayerBodySpawned);
            EventManager.RemoveEventListener("Event_Everyone_OnPlayerBodyDespawned", this.Event_Everyone_OnPlayerBodyDespawned);
            EventManager.RemoveEventListener("Event_Everyone_OnStickSpawned", this.Event_Everyone_OnStickSpawned);
            EventManager.RemoveEventListener("Event_Everyone_OnStickDespawned", this.Event_Everyone_OnStickDespawned);
            EventManager.RemoveEventListener("Event_Everyone_OnPuckSpawned", this.Event_Everyone_OnPuckSpawned);
            EventManager.RemoveEventListener("Event_Everyone_OnPuckDespawned", this.Event_Everyone_OnPuckDespawned);
            EventManager.RemoveEventListener("Event_OnChatMessageAdded", this.Event_OnChatMessageAdded);
        }

        private void Event_OnClientStopped(Dictionary<string, object> message)
        {
            this.autoRecordingPausedByManualStop = false;
            this.waitingForAutomaticGameRestart = false;
            this.lastObservedGameState = null;
            this.StopRecording(true, "client stopped");
            this.ClearActiveObjects();
        }

        private void Event_Everyone_OnGameStateChanged(Dictionary<string, object> message)
        {
            GameStatePayload gameState = this.BuildGameState();
            this.lastObservedGameState = gameState;
            this.QueueAutomaticRecordingAfterGameEnd(gameState);
            if (!this.EnsureRecording("game state observed"))
            {
                return;
            }

            this.RecordEvent("GameState", gameState);
            this.HandleSplitRecordingGameState(gameState);
        }

        private void Event_Everyone_OnPlayerSpawned(Dictionary<string, object> message)
        {
            Player player = message["player"] as Player;
            if (!this.EnsureRecording("player observed"))
            {
                return;
            }

            if (this.ShouldSkipPlayer(player))
            {
                return;
            }

            this.RecordEvent("PlayerSpawned", new PlayerLifecyclePayload
            {
                Player = this.BuildPlayerSnapshot(player)
            });
            this.RequestScoreboardSnapshot();
        }

        private void Event_Everyone_OnPlayerDespawned(Dictionary<string, object> message)
        {
            Player player = message["player"] as Player;
            this.RemoveActivePlayer(player);
            if (this.ShouldSkipPlayer(player))
            {
                return;
            }

            this.RecordEvent("PlayerDespawned", new PlayerLifecyclePayload
            {
                Player = this.BuildPlayerSnapshot(player)
            });
            this.RequestScoreboardSnapshot();
        }

        private void Event_Everyone_OnPlayerStateChanged(Dictionary<string, object> message)
        {
            Player player = message["player"] as Player;
            if (this.ShouldSkipPlayer(player))
            {
                return;
            }

            if (!this.EnsureRecording("player state observed"))
            {
                return;
            }

            this.RecordEvent("PlayerState", this.BuildPlayerSnapshot(player));
            this.RequestScoreboardSnapshot();
        }

        private void Event_Everyone_OnGoalScored(Dictionary<string, object> message)
        {
            if (!this.EnsureRecording("goal observed"))
            {
                return;
            }

            this.RecordEvent("GoalScored", this.BuildGoalScoredPayload(message));
            this.RequestScoreboardSnapshot();
        }

        private void Event_Everyone_OnPlayerBodySpawned(Dictionary<string, object> message)
        {
            PlayerBody playerBody = message["playerBody"] as PlayerBody;
            if (!this.ShouldSkipPlayerBody(playerBody))
            {
                this.AddActivePlayer(playerBody.Player);
            }

            if (!this.EnsureRecording("player body observed"))
            {
                return;
            }

            if (this.ShouldSkipPlayerBody(playerBody))
            {
                return;
            }

            this.RecordEvent("PlayerBodySpawned", this.BuildBodyLifecycle(playerBody));
        }

        private void Event_Everyone_OnPlayerBodyDespawned(Dictionary<string, object> message)
        {
            PlayerBody playerBody = message["playerBody"] as PlayerBody;
            if (playerBody != null)
            {
                this.RemoveActivePlayer(playerBody.Player);
            }

            if (this.ShouldSkipPlayerBody(playerBody))
            {
                return;
            }

            this.RecordEvent("PlayerBodyDespawned", this.BuildBodyLifecycle(playerBody));
        }

        private void Event_Everyone_OnStickSpawned(Dictionary<string, object> message)
        {
            Stick stick = message["stick"] as Stick;
            if (stick == null || this.ShouldSkipPlayer(stick.Player))
            {
                return;
            }

            if (!this.EnsureRecording("stick observed"))
            {
                return;
            }

            if (stick.Player == null || this.ShouldSkipPlayer(stick.Player))
            {
                return;
            }

            this.RecordEvent("StickSpawned", BuildStickSnapshot(stick));
        }

        private void Event_Everyone_OnStickDespawned(Dictionary<string, object> message)
        {
            Stick stick = message["stick"] as Stick;
            if (stick == null || this.ShouldSkipPlayer(stick.Player))
            {
                return;
            }

            this.RecordEvent("StickDespawned", BuildStickSnapshot(stick));
        }

        private void Event_Everyone_OnPuckSpawned(Dictionary<string, object> message)
        {
            Puck puck = message["puck"] as Puck;
            if (!this.ShouldSkipPuck(puck))
            {
                this.AddActivePuck(puck);
            }

            if (!this.EnsureRecording("puck observed"))
            {
                return;
            }

            if (this.ShouldSkipPuck(puck))
            {
                return;
            }

            this.RecordEvent("PuckSpawned", BuildPuckLifecycle(puck));
        }

        private void Event_Everyone_OnPuckDespawned(Dictionary<string, object> message)
        {
            Puck puck = message["puck"] as Puck;
            this.RemoveActivePuck(puck);
            if (this.ShouldSkipPuck(puck))
            {
                return;
            }

            this.RecordEvent("PuckDespawned", BuildPuckLifecycle(puck));
        }

        private void Event_OnChatMessageAdded(Dictionary<string, object> message)
        {
            if (!this.EnsureRecording("chat observed"))
            {
                return;
            }

            ChatMessage chatMessage = message["chatMessage"] as ChatMessage;
            if (chatMessage == null)
            {
                return;
            }

            this.RecordEvent("ChatMessage", new ChatMessagePayload
            {
                SteamId = chatMessage.SteamID.HasValue ? chatMessage.SteamID.Value.ToString() : string.Empty,
                Username = chatMessage.Username.HasValue ? chatMessage.Username.Value.ToString() : string.Empty,
                Team = chatMessage.Team.HasValue ? chatMessage.Team.Value.ToString() : string.Empty,
                Message = chatMessage.Content.ToString(),
                IsQuickChat = chatMessage.IsQuickChat,
                IsTeamChat = chatMessage.IsTeamChat,
                IsSystem = chatMessage.IsSystem
            });
            this.currentSession.Header.HasChat = true;
        }

        private bool EnsureRecording(string reason)
        {
            if (this.isRecordingSuppressed)
            {
                return false;
            }

            if (this.IsRecording)
            {
                return true;
            }

            if (this.waitingForAutomaticGameRestart)
            {
                return false;
            }

            if (IsAutomaticRecordingEnabled(this.settings) && !this.autoRecordingPausedByManualStop && this.HasEnoughPlayersToAutoRecord())
            {
                this.startRequested = true;
                this.startRequestedInstantReplay = false;
                if (string.IsNullOrEmpty(this.startReason))
                {
                    this.startReason = reason;
                }

                return false;
            }

            if (IsInstantReplayEnabled(this.settings) && this.IsInGame())
            {
                this.startRequested = true;
                this.startRequestedInstantReplay = true;
                if (string.IsNullOrEmpty(this.startReason))
                {
                    this.startReason = "instant replay";
                }

                return false;
            }

            return false;
        }

        private void HandleSplitRecordingGameState(GameStatePayload gameState)
        {
            if (this.settings == null || !this.settings.SplitRecordingsByGameEnd || !this.IsFullRecording)
            {
                return;
            }

            this.TrackGameSeen(gameState);
            if (!this.currentRecordingHasSeenGame || !IsGameEndState(gameState))
            {
                return;
            }

            bool wasManualRecording = this.currentRecordingIsManual;
            this.currentRecordingSaveConfirmed = true;
            this.StopRecording(true, "game ended split");
            if (wasManualRecording)
            {
                this.autoRecordingPausedByManualStop = true;
                this.waitingForAutomaticGameRestart = false;
                ReplayModLog.Info("Manual recording stopped at game end.");
                return;
            }

            if (IsAutomaticRecordingEnabled(this.settings) && !this.isRecordingSuppressed && !this.autoRecordingPausedByManualStop)
            {
                this.waitingForAutomaticGameRestart = true;
                this.startRequested = false;
                this.startRequestedInstantReplay = false;
                this.startReason = null;
                ReplayModLog.Info("Automatic recording is waiting for the next game to start after game-end split.");
            }
        }

        private void TrackGameSeen(GameStatePayload gameState)
        {
            if (IsInGameState(gameState))
            {
                this.currentRecordingHasSeenGame = true;
            }
        }

        private static bool IsInGameState(GameStatePayload gameState)
        {
            if (gameState == null || gameState.Period <= 0 || string.IsNullOrEmpty(gameState.Phase))
            {
                return false;
            }

            return gameState.Phase != "None" &&
                gameState.Phase != "Warmup" &&
                gameState.Phase != "PreGame" &&
                gameState.Phase != "GameOver" &&
                gameState.Phase != "PostGame";
        }

        private static bool IsGameEndState(GameStatePayload gameState)
        {
            return gameState != null &&
                (gameState.Phase == "GameOver" ||
                    gameState.Phase == "PostGame" ||
                    gameState.Phase == "Warmup");
        }

        private static bool IsAutomaticRestartState(GameStatePayload gameState)
        {
            if (gameState == null || gameState.Period <= 0 || string.IsNullOrEmpty(gameState.Phase))
            {
                return false;
            }

            return gameState.Phase == "PreGame" || IsInGameState(gameState);
        }

        private void QueueAutomaticRecordingAfterGameEnd(GameStatePayload gameState)
        {
            if (!this.waitingForAutomaticGameRestart)
            {
                return;
            }

            if (!IsAutomaticRestartState(gameState))
            {
                return;
            }

            if (!IsAutomaticRecordingEnabled(this.settings) ||
                this.isRecordingSuppressed ||
                this.autoRecordingPausedByManualStop ||
                !this.HasEnoughPlayersToAutoRecord())
            {
                return;
            }

            this.waitingForAutomaticGameRestart = false;
            this.startRequested = true;
            this.startRequestedInstantReplay = false;
            this.startReason = "next game started after split";
            ReplayModLog.Info("Queued automatic recording for next game after game-end split.");
        }

        private void PollAutomaticRecordingThreshold()
        {
            if (this.startRequested || this.isRecordingSuppressed || this.autoRecordingPausedByManualStop)
            {
                return;
            }

            if (this.waitingForAutomaticGameRestart && !IsAutomaticRestartState(this.lastObservedGameState))
            {
                return;
            }

            if (this.settings == null || !IsAutomaticRecordingEnabled(this.settings) || !this.IsInGame() || !this.HasEnoughPlayersToAutoRecord())
            {
                return;
            }

            if (this.IsFullRecording)
            {
                return;
            }

            if (this.IsInstantReplayBuffering)
            {
                this.StopRecording(false, "automatic recording started");
            }

            this.startRequested = true;
            this.startRequestedInstantReplay = false;
            this.startReason = this.waitingForAutomaticGameRestart ? "next game started after split" : "minimum player threshold reached";
            this.waitingForAutomaticGameRestart = false;
        }

        private void PollInstantReplayStart()
        {
            if (this.IsRecording || this.startRequested || this.isRecordingSuppressed || this.waitingForAutomaticGameRestart)
            {
                return;
            }

            if (!IsInstantReplayEnabled(this.settings) || !this.IsInGame())
            {
                return;
            }

            if (IsAutomaticRecordingEnabled(this.settings) && !this.autoRecordingPausedByManualStop && this.HasEnoughPlayersToAutoRecord())
            {
                return;
            }

            this.startRequested = true;
            this.startRequestedInstantReplay = true;
            this.startReason = "instant replay";
        }

        private void RecordTransformFrame()
        {
            this.RecordPendingPhysicsEvents();
            TransformFramePayload frame = new TransformFramePayload(this.activeBodyPlayers.Count, this.activeBodyPlayers.Count, this.activePucks.Count);
            for (int i = this.activeBodyPlayers.Count - 1; i >= 0; i--)
            {
                Player player = this.activeBodyPlayers[i];
                if (this.ShouldSkipPlayer(player))
                {
                    this.activeBodyPlayers.RemoveAt(i);
                    continue;
                }

                if (!player.PlayerBody)
                {
                    continue;
                }

                PlayerBody playerBody = player.PlayerBody;
                frame.PlayerBodies.Add(BuildBodyTransform(playerBody));

                if (player.Stick)
                {
                    frame.Sticks.Add(BuildStickTransform(player.Stick));
                }

                if (player.PlayerInput)
                {
                    frame.PlayerInputs.Add(this.BuildPlayerInputSnapshot(player));
                }
            }

            for (int i = this.activePucks.Count - 1; i >= 0; i--)
            {
                Puck puck = this.activePucks[i];
                if (this.ShouldSkipPuck(puck))
                {
                    this.activePucks.RemoveAt(i);
                    continue;
                }

                frame.Pucks.Add(BuildPuckTransform(puck));
            }

            if (frame.PlayerBodies.Count > 0 || frame.Sticks.Count > 0 || frame.Pucks.Count > 0)
            {
                this.RecordEvent("TransformFrame", frame);
            }
        }

        private InitialSnapshotPayload BuildInitialSnapshot()
        {
            InitialSnapshotPayload snapshot = new InitialSnapshotPayload(this.activeBodyPlayers.Count, this.activePucks.Count, this.activeBodyPlayers.Count)
            {
                GameState = this.BuildGameState()
            };

            PlayerManager playerManager = MonoBehaviourSingleton<PlayerManager>.Instance;
            if (playerManager != null)
            {
                foreach (Player player in playerManager.GetPlayers(false))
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
            }

            for (int i = 0; i < this.activePucks.Count; i++)
            {
                Puck puck = this.activePucks[i];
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

        private PlayerInputPayload BuildPlayerInputSnapshot(Player player)
        {
            PlayerInput input = player != null ? player.PlayerInput : null;
            if (input == null)
            {
                return new PlayerInputPayload();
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

        private GameStatePayload BuildGameState()
        {
            GameManager gameManager = NetworkBehaviourSingleton<GameManager>.Instance;
            if (gameManager == null || gameManager.GameState == null)
            {
                return new GameStatePayload();
            }

            return new GameStatePayload
            {
                Phase = gameManager.Phase.ToString(),
                Tick = gameManager.Tick,
                Period = gameManager.Period,
                BlueScore = gameManager.BlueScore,
                RedScore = gameManager.RedScore,
                IsOvertime = gameManager.IsOvertime
            };
        }

        private void RequestScoreboardSnapshot()
        {
            this.scoreboardSnapshotRequested = true;
        }

        private void RecordScoreboardSnapshot()
        {
            if (!this.IsRecording)
            {
                return;
            }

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

            this.RecordEvent("ScoreboardSnapshot", snapshot);
            this.currentSession.Header.HasScoreboard = true;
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
                if (this.currentWriter != null)
                {
                    this.currentWriter.AppendEvent(replayEvent);
                }
                else
                {
                    this.currentSession.Events.Add(replayEvent);
                }

                this.currentEventCount++;
            }
            catch (Exception exception)
            {
                if (!this.streamingWriteFailureLogged)
                {
                    this.streamingWriteFailureLogged = true;
                    ReplayModLog.Warning("Replay chunk write failed; stopping recording without saving: " + exception.Message);
                }

                this.StopRecording(false, "chunk writer failed");
            }
        }

        private void RecordKeyframeIfDue()
        {
            if (!this.IsRecording || this.currentWriter == null || this.nextKeyframeTick <= 0 || this.currentTick < this.nextKeyframeTick)
            {
                if (!this.IsInstantReplayBuffering || this.nextKeyframeTick <= 0 || this.currentTick < this.nextKeyframeTick)
                {
                    return;
                }
            }

            this.RecordKeyframe(this.BuildInitialSnapshot());
            int intervalTicks = Math.Max(1, this.currentSession.Header.TickRate * this.GetKeyframeIntervalSeconds());
            while (this.nextKeyframeTick <= this.currentTick)
            {
                this.nextKeyframeTick += intervalTicks;
            }
        }

        private void RecordKeyframe(InitialSnapshotPayload snapshot)
        {
            if (this.currentSession != null && this.currentRecordingIsInstantReplay && snapshot != null)
            {
                this.currentSession.Keyframes.Add(new ReplayKeyframeDto
                {
                    Tick = this.currentTick,
                    Snapshot = snapshot
                });
            }

            if (this.currentWriter == null || snapshot == null)
            {
                return;
            }

            this.currentWriter.AddKeyframe(this.currentTick, snapshot);
        }

        private int GetKeyframeIntervalSeconds()
        {
            return this.currentRecordingIsInstantReplay ? InstantReplayKeyframeIntervalSeconds : KeyframeIntervalSeconds;
        }

        private void RebuildActiveObjects()
        {
            this.ClearActiveObjects();

            PlayerManager playerManager = MonoBehaviourSingleton<PlayerManager>.Instance;
            if (playerManager != null)
            {
                foreach (Player player in playerManager.GetSpawnedPlayers(false))
                {
                    this.AddActivePlayer(player);
                }
            }

            PuckManager puckManager = MonoBehaviourSingleton<PuckManager>.Instance;
            if (puckManager != null)
            {
                foreach (Puck puck in puckManager.GetPucks(false))
                {
                    this.AddActivePuck(puck);
                }
            }
        }

        private void ClearActiveObjects()
        {
            this.activeBodyPlayers.Clear();
            this.activePucks.Clear();
        }

        private void AddActivePlayer(Player player)
        {
            if (this.ShouldSkipPlayer(player))
            {
                return;
            }

            if (!this.activeBodyPlayers.Contains(player))
            {
                this.activeBodyPlayers.Add(player);
            }
        }

        private void RemoveActivePlayer(Player player)
        {
            if (player == null)
            {
                return;
            }

            this.activeBodyPlayers.Remove(player);
        }

        private void AddActivePuck(Puck puck)
        {
            if (this.ShouldSkipPuck(puck))
            {
                return;
            }

            if (!this.activePucks.Contains(puck))
            {
                this.activePucks.Add(puck);
            }
        }

        private void RemoveActivePuck(Puck puck)
        {
            if (puck == null)
            {
                return;
            }

            this.activePucks.Remove(puck);
        }

        private void ResetCaptureProfile(float realtime)
        {
            this.nextCaptureProfileRealtime = realtime + 2f;
            this.captureProfileEndRealtime = realtime + 12f;
            this.captureProfileTotalTicks = 0L;
            this.captureProfileMaxTicks = 0L;
            this.captureProfileFrames = 0;
        }

        private void TrackCaptureProfile(long elapsedTicks, float realtime)
        {
            if (realtime > this.captureProfileEndRealtime)
            {
                return;
            }

            this.captureProfileTotalTicks += elapsedTicks;
            if (elapsedTicks > this.captureProfileMaxTicks)
            {
                this.captureProfileMaxTicks = elapsedTicks;
            }

            this.captureProfileFrames++;
            if (realtime < this.nextCaptureProfileRealtime || this.captureProfileFrames <= 0)
            {
                return;
            }

            double tickToMilliseconds = 1000.0 / Stopwatch.Frequency;
            double averageMilliseconds = this.captureProfileTotalTicks * tickToMilliseconds / this.captureProfileFrames;
            double maxMilliseconds = this.captureProfileMaxTicks * tickToMilliseconds;
            ReplayModLog.Info(
                "Capture profile: avg " + averageMilliseconds.ToString("0.000") +
                "ms, max " + maxMilliseconds.ToString("0.000") +
                "ms over " + this.captureProfileFrames +
                " frames; active players " + this.activeBodyPlayers.Count +
                ", pucks " + this.activePucks.Count + ".");

            this.captureProfileTotalTicks = 0L;
            this.captureProfileMaxTicks = 0L;
            this.captureProfileFrames = 0;
            this.nextCaptureProfileRealtime += 2f;
        }

        private void SaveInstantReplay()
        {
            if (!this.IsInstantReplayBuffering)
            {
                ReplayModLog.Info("Instant Replay save ignored because the buffer is not active.");
                return;
            }

            ReplaySessionData clip = this.BuildInstantReplayClipSession();
            if (clip == null || clip.Header == null || clip.Events == null || clip.Events.Count <= 0)
            {
                ReplayModLog.Info("Instant Replay save ignored because there is not enough buffered gameplay yet.");
                return;
            }

            int compressionMode = this.settings.CompressNewRecordings
                ? ReplayBinarySerializer.ChunkCompressionDeflate
                : ReplayBinarySerializer.ChunkCompressionNone;
            int encodingMode = this.settings.UseDeltaTransformEncoding
                ? ReplayBinarySerializer.ChunkEncodingDeltaTransformFramesV1
                : ReplayBinarySerializer.ChunkEncodingRawEvents;
            this.pendingSaveTasks.Add(this.storage.SaveChunkedReplayAsync(clip, compressionMode, encodingMode, 0, this.settings.StorageLimitMb, ReplayModConstants.RecordingSourceInstantReplay));
            ReplayModLog.Info(
                "Queued Instant Replay save (" +
                (clip.Header.TotalTicks / (float)Math.Max(1, clip.Header.TickRate)).ToString("0.0") +
                "s, " + clip.Header.EventCount + " events).");
            this.RestartInstantReplayBufferAfterSave();
        }

        private ReplaySessionData BuildInstantReplayClipSession()
        {
            if (this.currentSession == null || this.currentSession.Events == null || this.currentSession.Events.Count <= 0)
            {
                return null;
            }

            int tickRate = Math.Max(1, this.currentSession.Header.TickRate);
            int bufferTicks = Math.Max(1, Mathf.Clamp(this.settings.InstantReplayLengthSeconds, 30, 300) * tickRate);
            int desiredStartTick = Math.Max(0, this.currentTick - bufferTicks);
            ReplayKeyframeDto baseKeyframe = this.GetInstantReplayBaseKeyframe(desiredStartTick);
            int baseTick = baseKeyframe != null ? Math.Max(0, baseKeyframe.Tick) : 0;
            int clipStartTick = desiredStartTick >= baseTick ? desiredStartTick : baseTick;
            InitialSnapshotPayload baseSnapshot = baseKeyframe != null ? this.BuildInstantReplayStartSnapshot(baseKeyframe, clipStartTick) : null;
            if (baseSnapshot == null)
            {
                baseSnapshot = this.BuildInitialSnapshot();
                clipStartTick = this.currentTick;
            }

            List<ReplayEventDto> events = new List<ReplayEventDto>();
            events.Add(new ReplayEventDto
            {
                Tick = 0,
                Type = "InitialSnapshot",
                Payload = baseSnapshot
            });

            for (int i = 0; i < this.currentSession.Events.Count; i++)
            {
                ReplayEventDto replayEvent = this.currentSession.Events[i];
                if (replayEvent == null || replayEvent.Tick <= clipStartTick || replayEvent.Tick > this.currentTick)
                {
                    continue;
                }

                events.Add(new ReplayEventDto
                {
                    Tick = Math.Max(0, replayEvent.Tick - clipStartTick),
                    Type = replayEvent.Type,
                    Payload = replayEvent.Payload
                });
            }

            List<ReplayKeyframeDto> keyframes = new List<ReplayKeyframeDto>
            {
                new ReplayKeyframeDto
                {
                    Tick = 0,
                    Snapshot = baseSnapshot
                }
            };
            if (this.currentSession.Keyframes != null)
            {
                for (int i = 0; i < this.currentSession.Keyframes.Count; i++)
                {
                    ReplayKeyframeDto keyframe = this.currentSession.Keyframes[i];
                    if (keyframe == null || keyframe.Snapshot == null || keyframe.Tick <= clipStartTick || keyframe.Tick > this.currentTick)
                    {
                        continue;
                    }

                    keyframes.Add(new ReplayKeyframeDto
                    {
                        Tick = Math.Max(0, keyframe.Tick - clipStartTick),
                        Snapshot = keyframe.Snapshot
                    });
                }
            }

            ReplayHeaderDto header = CloneHeader(this.currentSession.Header);
            int totalTicks = Math.Max(0, this.currentTick - clipStartTick);
            double durationSeconds = totalTicks / (double)tickRate;
            DateTime endedUtc = DateTime.UtcNow;
            header.StartedUtcTicks = endedUtc.AddSeconds(-durationSeconds).Ticks;
            header.EndedUtcTicks = endedUtc.Ticks;
            header.TotalTicks = totalTicks;
            header.EventCount = events.Count;
            header.HasMarkers = ContainsEventType(events, "Marker");
            header.HasChat = ContainsEventType(events, "ChatMessage");
            header.HasScoreboard = ContainsEventType(events, "ScoreboardSnapshot");

            return new ReplaySessionData
            {
                Header = header,
                Events = events,
                Keyframes = keyframes
            };
        }

        private void RestartInstantReplayBufferAfterSave()
        {
            if (!this.IsInstantReplayBuffering)
            {
                return;
            }

            this.StopRecording(false, "instant replay saved");
            if (IsInstantReplayEnabled(this.settings) && this.IsInGame())
            {
                this.StartRecording("instant replay saved", false, true);
            }
        }

        private ReplayKeyframeDto GetInstantReplayBaseKeyframe(int desiredStartTick)
        {
            ReplayKeyframeDto best = null;
            if (this.currentSession == null || this.currentSession.Keyframes == null)
            {
                return null;
            }

            for (int i = 0; i < this.currentSession.Keyframes.Count; i++)
            {
                ReplayKeyframeDto keyframe = this.currentSession.Keyframes[i];
                if (keyframe == null || keyframe.Snapshot == null || keyframe.Tick > desiredStartTick)
                {
                    continue;
                }

                if (best == null || keyframe.Tick > best.Tick)
                {
                    best = keyframe;
                }
            }

            if (best == null && this.currentSession.Keyframes.Count > 0)
            {
                best = this.currentSession.Keyframes[0];
            }

            return best;
        }

        private InitialSnapshotPayload BuildInstantReplayStartSnapshot(ReplayKeyframeDto baseKeyframe, int targetTick)
        {
            if (baseKeyframe == null || baseKeyframe.Snapshot == null)
            {
                return null;
            }

            int baseTick = Math.Max(0, baseKeyframe.Tick);
            InitialSnapshotPayload snapshot = ClonePayload(baseKeyframe.Snapshot);
            if (snapshot == null)
            {
                return null;
            }

            EnsureSnapshotLists(snapshot);
            if (this.currentSession == null || this.currentSession.Events == null || targetTick <= baseTick)
            {
                return snapshot;
            }

            for (int i = 0; i < this.currentSession.Events.Count; i++)
            {
                ReplayEventDto replayEvent = this.currentSession.Events[i];
                if (replayEvent == null || replayEvent.Tick <= baseTick || replayEvent.Tick > targetTick)
                {
                    continue;
                }

                ApplyInstantReplayStartEvent(snapshot, replayEvent);
            }

            return snapshot;
        }

        private static void ApplyInstantReplayStartEvent(InitialSnapshotPayload snapshot, ReplayEventDto replayEvent)
        {
            if (snapshot == null || replayEvent == null || string.IsNullOrEmpty(replayEvent.Type))
            {
                return;
            }

            if (replayEvent.Type == "InitialSnapshot")
            {
                InitialSnapshotPayload payload = ClonePayload(replayEvent.Payload as InitialSnapshotPayload);
                if (payload != null)
                {
                    snapshot.GameState = payload.GameState;
                    snapshot.Players = payload.Players ?? new List<PlayerSnapshotPayload>();
                    snapshot.PlayerBodies = payload.PlayerBodies ?? new List<BodyLifecyclePayload>();
                    snapshot.Pucks = payload.Pucks ?? new List<PuckSnapshotPayload>();
                    snapshot.Sticks = payload.Sticks ?? new List<StickSnapshotPayload>();
                    snapshot.PlayerInputs = payload.PlayerInputs ?? new List<PlayerInputPayload>();
                }

                return;
            }

            if (replayEvent.Type == "GameState")
            {
                GameStatePayload gameState = ClonePayload(replayEvent.Payload as GameStatePayload);
                if (gameState != null)
                {
                    snapshot.GameState = gameState;
                }

                return;
            }

            if (replayEvent.Type == "PlayerSpawned")
            {
                PlayerLifecyclePayload lifecycle = replayEvent.Payload as PlayerLifecyclePayload;
                UpsertPlayer(snapshot, lifecycle != null ? ClonePayload(lifecycle.Player) : null);
                return;
            }

            if (replayEvent.Type == "PlayerDespawned")
            {
                PlayerLifecyclePayload lifecycle = replayEvent.Payload as PlayerLifecyclePayload;
                if (lifecycle != null && lifecycle.Player != null)
                {
                    RemovePlayer(snapshot, lifecycle.Player.OwnerClientId);
                }

                return;
            }

            if (replayEvent.Type == "PlayerState")
            {
                UpsertPlayer(snapshot, ClonePayload(replayEvent.Payload as PlayerSnapshotPayload));
                return;
            }

            if (replayEvent.Type == "PlayerBodySpawned")
            {
                BodyLifecyclePayload body = ClonePayload(replayEvent.Payload as BodyLifecyclePayload);
                if (body != null)
                {
                    UpsertPlayer(snapshot, ClonePayload(body.Player));
                    UpsertBody(snapshot, body);
                }

                return;
            }

            if (replayEvent.Type == "PlayerBodyDespawned")
            {
                BodyLifecyclePayload body = replayEvent.Payload as BodyLifecyclePayload;
                if (body != null)
                {
                    RemoveBody(snapshot, body.OwnerClientId);
                }

                return;
            }

            if (replayEvent.Type == "StickSpawned")
            {
                UpsertStick(snapshot, ClonePayload(replayEvent.Payload as StickSnapshotPayload));
                return;
            }

            if (replayEvent.Type == "StickDespawned")
            {
                StickSnapshotPayload stick = replayEvent.Payload as StickSnapshotPayload;
                if (stick != null)
                {
                    RemoveStick(snapshot, stick.OwnerClientId);
                }

                return;
            }

            if (replayEvent.Type == "PuckSpawned")
            {
                PuckLifecyclePayload puck = replayEvent.Payload as PuckLifecyclePayload;
                if (puck != null)
                {
                    UpsertPuck(snapshot, new PuckSnapshotPayload
                    {
                        NetworkObjectId = puck.NetworkObjectId,
                        Position = CloneVector3(puck.Position),
                        Rotation = CloneQuaternion(puck.Rotation),
                        LinearVelocity = CloneVector3(puck.LinearVelocity),
                        AngularVelocity = CloneVector3(puck.AngularVelocity)
                    });
                }

                return;
            }

            if (replayEvent.Type == "PuckDespawned")
            {
                PuckLifecyclePayload puck = replayEvent.Payload as PuckLifecyclePayload;
                if (puck != null)
                {
                    RemovePuck(snapshot, puck.NetworkObjectId);
                }

                return;
            }

            if (replayEvent.Type == "TransformFrame")
            {
                ApplyTransformFrameToSnapshot(snapshot, replayEvent.Payload as TransformFramePayload);
                return;
            }

            if (replayEvent.Type == "ScoreboardSnapshot")
            {
                ScoreboardSnapshotPayload scoreboard = replayEvent.Payload as ScoreboardSnapshotPayload;
                if (scoreboard != null && scoreboard.Players != null)
                {
                    for (int i = 0; i < scoreboard.Players.Count; i++)
                    {
                        UpsertPlayer(snapshot, ClonePayload(scoreboard.Players[i]));
                    }
                }
            }
        }

        private static void ApplyTransformFrameToSnapshot(InitialSnapshotPayload snapshot, TransformFramePayload frame)
        {
            if (snapshot == null || frame == null)
            {
                return;
            }

            if (frame.PlayerBodies != null)
            {
                for (int i = 0; i < frame.PlayerBodies.Count; i++)
                {
                    PlayerBodyTransformPayload transform = frame.PlayerBodies[i];
                    if (transform == null)
                    {
                        continue;
                    }

                    BodyLifecyclePayload body = FindBody(snapshot, transform.OwnerClientId);
                    if (body == null)
                    {
                        body = new BodyLifecyclePayload
                        {
                            OwnerClientId = transform.OwnerClientId,
                            Player = ClonePayload(FindPlayer(snapshot, transform.OwnerClientId))
                        };
                        snapshot.PlayerBodies.Add(body);
                    }

                    body.Position = CloneVector3(transform.Position);
                    body.Rotation = CloneQuaternion(transform.Rotation);
                    body.LinearVelocity = CloneVector3(transform.LinearVelocity);
                    body.AngularVelocity = CloneVector3(transform.AngularVelocity);
                    body.HasFallen = transform.HasFallen;
                }
            }

            if (frame.Sticks != null)
            {
                for (int i = 0; i < frame.Sticks.Count; i++)
                {
                    StickTransformPayload transform = frame.Sticks[i];
                    if (transform == null)
                    {
                        continue;
                    }

                    UpsertStick(snapshot, new StickSnapshotPayload
                    {
                        OwnerClientId = transform.OwnerClientId,
                        Position = CloneVector3(transform.Position),
                        Rotation = CloneQuaternion(transform.Rotation),
                        LinearVelocity = CloneVector3(transform.LinearVelocity),
                        AngularVelocity = CloneVector3(transform.AngularVelocity)
                    });
                }
            }

            if (frame.Pucks != null)
            {
                for (int i = 0; i < frame.Pucks.Count; i++)
                {
                    PuckTransformPayload transform = frame.Pucks[i];
                    if (transform == null)
                    {
                        continue;
                    }

                    UpsertPuck(snapshot, new PuckSnapshotPayload
                    {
                        NetworkObjectId = transform.NetworkObjectId,
                        Position = CloneVector3(transform.Position),
                        Rotation = CloneQuaternion(transform.Rotation),
                        LinearVelocity = CloneVector3(transform.LinearVelocity),
                        AngularVelocity = CloneVector3(transform.AngularVelocity)
                    });
                }
            }

            if (frame.PlayerInputs != null)
            {
                for (int i = 0; i < frame.PlayerInputs.Count; i++)
                {
                    UpsertPlayerInput(snapshot, ClonePayload(frame.PlayerInputs[i]));
                }
            }
        }

        private static void EnsureSnapshotLists(InitialSnapshotPayload snapshot)
        {
            if (snapshot == null)
            {
                return;
            }

            snapshot.Players = snapshot.Players ?? new List<PlayerSnapshotPayload>();
            snapshot.PlayerBodies = snapshot.PlayerBodies ?? new List<BodyLifecyclePayload>();
            snapshot.Pucks = snapshot.Pucks ?? new List<PuckSnapshotPayload>();
            snapshot.Sticks = snapshot.Sticks ?? new List<StickSnapshotPayload>();
            snapshot.PlayerInputs = snapshot.PlayerInputs ?? new List<PlayerInputPayload>();
        }

        private static void UpsertPlayer(InitialSnapshotPayload snapshot, PlayerSnapshotPayload player)
        {
            if (snapshot == null || player == null)
            {
                return;
            }

            EnsureSnapshotLists(snapshot);
            for (int i = 0; i < snapshot.Players.Count; i++)
            {
                if (snapshot.Players[i] != null && snapshot.Players[i].OwnerClientId == player.OwnerClientId)
                {
                    snapshot.Players[i] = player;
                    UpdateBodyPlayer(snapshot, player);
                    return;
                }
            }

            snapshot.Players.Add(player);
            UpdateBodyPlayer(snapshot, player);
        }

        private static void RemovePlayer(InitialSnapshotPayload snapshot, ulong ownerClientId)
        {
            if (snapshot == null)
            {
                return;
            }

            EnsureSnapshotLists(snapshot);
            snapshot.Players.RemoveAll(player => player == null || player.OwnerClientId == ownerClientId);
            snapshot.PlayerBodies.RemoveAll(body => body == null || body.OwnerClientId == ownerClientId);
            snapshot.Sticks.RemoveAll(stick => stick == null || stick.OwnerClientId == ownerClientId);
            snapshot.PlayerInputs.RemoveAll(input => input == null || input.OwnerClientId == ownerClientId);
        }

        private static void UpsertBody(InitialSnapshotPayload snapshot, BodyLifecyclePayload body)
        {
            if (snapshot == null || body == null)
            {
                return;
            }

            EnsureSnapshotLists(snapshot);
            for (int i = 0; i < snapshot.PlayerBodies.Count; i++)
            {
                if (snapshot.PlayerBodies[i] != null && snapshot.PlayerBodies[i].OwnerClientId == body.OwnerClientId)
                {
                    snapshot.PlayerBodies[i] = body;
                    return;
                }
            }

            snapshot.PlayerBodies.Add(body);
        }

        private static void RemoveBody(InitialSnapshotPayload snapshot, ulong ownerClientId)
        {
            if (snapshot == null)
            {
                return;
            }

            EnsureSnapshotLists(snapshot);
            snapshot.PlayerBodies.RemoveAll(body => body == null || body.OwnerClientId == ownerClientId);
        }

        private static BodyLifecyclePayload FindBody(InitialSnapshotPayload snapshot, ulong ownerClientId)
        {
            if (snapshot == null || snapshot.PlayerBodies == null)
            {
                return null;
            }

            for (int i = 0; i < snapshot.PlayerBodies.Count; i++)
            {
                BodyLifecyclePayload body = snapshot.PlayerBodies[i];
                if (body != null && body.OwnerClientId == ownerClientId)
                {
                    return body;
                }
            }

            return null;
        }

        private static PlayerSnapshotPayload FindPlayer(InitialSnapshotPayload snapshot, ulong ownerClientId)
        {
            if (snapshot == null || snapshot.Players == null)
            {
                return null;
            }

            for (int i = 0; i < snapshot.Players.Count; i++)
            {
                PlayerSnapshotPayload player = snapshot.Players[i];
                if (player != null && player.OwnerClientId == ownerClientId)
                {
                    return player;
                }
            }

            return null;
        }

        private static void UpdateBodyPlayer(InitialSnapshotPayload snapshot, PlayerSnapshotPayload player)
        {
            if (snapshot == null || player == null || snapshot.PlayerBodies == null)
            {
                return;
            }

            for (int i = 0; i < snapshot.PlayerBodies.Count; i++)
            {
                BodyLifecyclePayload body = snapshot.PlayerBodies[i];
                if (body != null && body.OwnerClientId == player.OwnerClientId)
                {
                    body.Player = ClonePayload(player);
                }
            }
        }

        private static void UpsertStick(InitialSnapshotPayload snapshot, StickSnapshotPayload stick)
        {
            if (snapshot == null || stick == null)
            {
                return;
            }

            EnsureSnapshotLists(snapshot);
            for (int i = 0; i < snapshot.Sticks.Count; i++)
            {
                if (snapshot.Sticks[i] != null && snapshot.Sticks[i].OwnerClientId == stick.OwnerClientId)
                {
                    snapshot.Sticks[i] = stick;
                    return;
                }
            }

            snapshot.Sticks.Add(stick);
        }

        private static void RemoveStick(InitialSnapshotPayload snapshot, ulong ownerClientId)
        {
            if (snapshot == null)
            {
                return;
            }

            EnsureSnapshotLists(snapshot);
            snapshot.Sticks.RemoveAll(stick => stick == null || stick.OwnerClientId == ownerClientId);
        }

        private static void UpsertPuck(InitialSnapshotPayload snapshot, PuckSnapshotPayload puck)
        {
            if (snapshot == null || puck == null)
            {
                return;
            }

            EnsureSnapshotLists(snapshot);
            for (int i = 0; i < snapshot.Pucks.Count; i++)
            {
                if (snapshot.Pucks[i] != null && snapshot.Pucks[i].NetworkObjectId == puck.NetworkObjectId)
                {
                    snapshot.Pucks[i] = puck;
                    return;
                }
            }

            snapshot.Pucks.Add(puck);
        }

        private static void RemovePuck(InitialSnapshotPayload snapshot, ulong networkObjectId)
        {
            if (snapshot == null)
            {
                return;
            }

            EnsureSnapshotLists(snapshot);
            snapshot.Pucks.RemoveAll(puck => puck == null || puck.NetworkObjectId == networkObjectId);
        }

        private static void UpsertPlayerInput(InitialSnapshotPayload snapshot, PlayerInputPayload input)
        {
            if (snapshot == null || input == null)
            {
                return;
            }

            EnsureSnapshotLists(snapshot);
            for (int i = 0; i < snapshot.PlayerInputs.Count; i++)
            {
                if (snapshot.PlayerInputs[i] != null && snapshot.PlayerInputs[i].OwnerClientId == input.OwnerClientId)
                {
                    snapshot.PlayerInputs[i] = input;
                    return;
                }
            }

            snapshot.PlayerInputs.Add(input);
        }

        private static Vector3Dto CloneVector3(Vector3Dto source)
        {
            if (source == null)
            {
                return null;
            }

            return new Vector3Dto
            {
                X = source.X,
                Y = source.Y,
                Z = source.Z
            };
        }

        private static QuaternionDto CloneQuaternion(QuaternionDto source)
        {
            if (source == null)
            {
                return null;
            }

            return new QuaternionDto
            {
                X = source.X,
                Y = source.Y,
                Z = source.Z,
                W = source.W
            };
        }

        private static T ClonePayload<T>(T source) where T : class
        {
            if (source == null)
            {
                return null;
            }

            return JsonConvert.DeserializeObject<T>(JsonConvert.SerializeObject(source));
        }

        private void PruneInstantReplayBufferIfDue()
        {
            if (!this.IsInstantReplayBuffering || this.currentSession == null || this.currentSession.Events == null)
            {
                return;
            }

            int tickRate = Math.Max(1, this.currentSession.Header.TickRate);
            if (this.currentTick < this.nextInstantReplayPruneTick)
            {
                return;
            }

            this.nextInstantReplayPruneTick = this.currentTick + tickRate;
            int bufferTicks = Math.Max(1, Mathf.Clamp(this.settings.InstantReplayLengthSeconds, 30, 300) * tickRate);
            int desiredStartTick = Math.Max(0, this.currentTick - bufferTicks);
            ReplayKeyframeDto baseKeyframe = this.GetInstantReplayBaseKeyframe(desiredStartTick);
            int baseTick = baseKeyframe != null ? Math.Max(0, baseKeyframe.Tick) : desiredStartTick;
            if (baseTick <= 0)
            {
                return;
            }

            this.currentSession.Events.RemoveAll(replayEvent => replayEvent == null || replayEvent.Tick < baseTick);
            if (this.currentSession.Keyframes != null)
            {
                this.currentSession.Keyframes.RemoveAll(keyframe => keyframe == null || keyframe.Tick < baseTick);
                if (baseKeyframe != null && !this.currentSession.Keyframes.Contains(baseKeyframe))
                {
                    this.currentSession.Keyframes.Insert(0, baseKeyframe);
                }
            }

            this.currentEventCount = this.currentSession.Events.Count;
        }

        private static bool ContainsEventType(List<ReplayEventDto> events, string type)
        {
            if (events == null || string.IsNullOrEmpty(type))
            {
                return false;
            }

            for (int i = 0; i < events.Count; i++)
            {
                if (events[i] != null && events[i].Type == type)
                {
                    return true;
                }
            }

            return false;
        }

        private static ReplayHeaderDto CloneHeader(ReplayHeaderDto source)
        {
            source = source ?? new ReplayHeaderDto();
            return new ReplayHeaderDto
            {
                Magic = source.Magic,
                FormatVersion = source.FormatVersion,
                ModVersion = source.ModVersion,
                GameVersion = source.GameVersion,
                ServerName = source.ServerName,
                RecordedBy = source.RecordedBy,
                StartedUtcTicks = source.StartedUtcTicks,
                EndedUtcTicks = source.EndedUtcTicks,
                TickRate = source.TickRate,
                TotalTicks = source.TotalTicks,
                EventCount = source.EventCount,
                HasScoreboard = source.HasScoreboard,
                HasChat = source.HasChat,
                HasMarkers = source.HasMarkers
            };
        }

        private void ToggleManualRecording()
        {
            if (this.IsInstantReplayBuffering)
            {
                this.StopRecording(false, "manual recording started");
                this.StartManualRecording();
                return;
            }

            if (this.IsRecording)
            {
                if (!this.settings.SaveOnDisconnect && !this.currentRecordingIsManual && !this.currentRecordingSaveConfirmed)
                {
                    this.ConfirmCurrentRecordingSave("manual hotkey");
                    return;
                }

                this.StopManualRecording();
                return;
            }

            this.StartManualRecording();
        }

        private void ConfirmCurrentRecordingSave(string reason)
        {
            if (!this.IsRecording)
            {
                return;
            }

            if (this.currentRecordingSaveConfirmed)
            {
                ReplayModLog.Info("Recording save was already confirmed (" + reason + ").");
                return;
            }

            this.currentRecordingSaveConfirmed = true;
            ReplayModLog.Info("Recording save confirmed (" + reason + ").");
            Action recordingStateChanged = this.RecordingStateChanged;
            if (recordingStateChanged != null)
            {
                recordingStateChanged();
            }
        }

        private bool IsHotkeyPressed(ReplayHotkey hotkey)
        {
            try
            {
                return ReplayHotkeyInput.WasPressedThisFrame(hotkey);
            }
            catch (Exception exception)
            {
                if (!this.markerInputFailureLogged)
                {
                    this.markerInputFailureLogged = true;
                    ReplayModLog.Warning("Replay hotkey polling failed: " + exception.Message);
                }

                return false;
            }
        }

        private bool IsInGame()
        {
            NetworkManager networkManager = NetworkManager.Singleton;
            return networkManager != null && (networkManager.IsClient || networkManager.IsServer || networkManager.IsListening);
        }

        private bool HasEnoughPlayersToAutoRecord()
        {
            int minimumPlayers = this.settings != null ? Mathf.Clamp(this.settings.MinimumPlayersToAutoRecord, 1, 64) : 1;
            PlayerManager playerManager = MonoBehaviourSingleton<PlayerManager>.Instance;
            if (playerManager == null)
            {
                return false;
            }

            int humanPlayers = 0;
            List<Player> players = playerManager.GetPlayers(false);
            for (int i = 0; i < players.Count; i++)
            {
                Player player = players[i];
                if (player != null && !player.IsReplay.Value && player.OwnerClientId < BotManager.BotClientIdBase)
                {
                    humanPlayers++;
                }
            }

            return humanPlayers >= minimumPlayers;
        }

        private static bool IsAutomaticRecordingEnabled(ReplayModSettings settings)
        {
            return settings != null && settings.RecordingMode == ReplayRecordingMode.AutomaticSave;
        }

        private static bool IsInstantReplayEnabled(ReplayModSettings settings)
        {
            return settings != null && settings.EnableInstantReplay;
        }

        private bool ShouldSkipPlayer(Player player)
        {
            return player == null || player.IsReplay.Value;
        }

        private bool ShouldSkipPlayerBody(PlayerBody playerBody)
        {
            return playerBody == null || playerBody.Player == null || playerBody.Player.IsReplay.Value;
        }

        private bool ShouldSkipPuck(Puck puck)
        {
            return puck == null || puck.IsReplay.Value;
        }

        private string GetServerName()
        {
            try
            {
                ServerManager serverManager = NetworkBehaviourSingleton<ServerManager>.Instance;
                if (serverManager != null && serverManager.Server != null)
                {
                    string value = serverManager.Server.Value.Name.Value.ToString();
                    if (!string.IsNullOrEmpty(value))
                    {
                        return value;
                    }
                }
            }
            catch
            {
            }

            return "Unknown Server";
        }

        private string GetRecorderName()
        {
            try
            {
                PlayerManager playerManager = MonoBehaviourSingleton<PlayerManager>.Instance;
                Player localPlayer = playerManager != null ? playerManager.GetLocalPlayer() : null;
                if (localPlayer != null)
                {
                    return localPlayer.Username.Value.ToString();
                }
            }
            catch
            {
            }

            return "Unknown Player";
        }
    }
}
