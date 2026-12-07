using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PuckReplayMod
{
    public class ReplayPlaybackService
    {
        private const int InitialPlaybackLoadSeconds = 30;

        private readonly ReplayModSettings settings;
        private readonly ReplayFileReader reader;
        private readonly ClientReplayRecorder recorder;
        private readonly NativeReplayPlaybackService nativePlayback;

        private ReplaySessionData session;
        private ReplayPlaybackLoadResult pendingLoadResult;
        private Task<ReplayPlaybackLoadResult> pendingLoadTask;
        private Exception pendingLoadException;
        private string currentFilePath;
        private string ephemeralDeletePath;
        private bool isPreparingNativePlayback;
        private bool startedLocalSessionForPlayback;
        private bool localSessionHasStarted;
        private float nativePrepareStartRealtime;
        private float nextSpectatorEnforceRealtime;

        public ReplayPlaybackService(ReplayModSettings settings, ReplayFileReader reader, ClientReplayRecorder recorder)
        {
            this.settings = settings;
            this.reader = reader;
            this.recorder = recorder;
            this.nativePlayback = new NativeReplayPlaybackService(settings);
        }

        public bool IsPlaying { get; private set; }

        public bool IsPlaybackActive
        {
            get { return this.IsPlaying || this.isPreparingNativePlayback; }
        }

        public int CurrentTick
        {
            get { return this.nativePlayback.CurrentTick; }
        }

        public bool IsPaused
        {
            get { return this.nativePlayback.IsPaused; }
        }

        public float PlaybackSpeed
        {
            get { return this.nativePlayback.PlaybackSpeed; }
        }

        public string PlaybackMode
        {
            get
            {
                if (this.isPreparingNativePlayback)
                {
                    return "preparing-native";
                }

                return this.IsPlaying ? "native" : "idle";
            }
        }

        public int TotalTicks
        {
            get
            {
                return this.session != null && this.session.Header != null ? this.session.Header.TotalTicks : 0;
            }
        }

        public int TickRate
        {
            get
            {
                return this.session != null && this.session.Header != null ? Math.Max(1, this.session.Header.TickRate) : 30;
            }
        }

        public string CurrentFilePath
        {
            get { return this.currentFilePath; }
        }

        public ReplaySessionData CurrentSession
        {
            get { return this.session; }
        }

        public ReplayPlaybackCameraMode CameraMode
        {
            get { return this.nativePlayback.CameraMode; }
        }

        public ulong? CameraTargetClientId
        {
            get { return this.nativePlayback.CameraTargetClientId; }
        }

        public List<ReplayPlaybackPlayerTarget> CameraTargets
        {
            get { return this.nativePlayback.GetCameraTargets(); }
        }

        public void Play(string filePath)
        {
            this.Play(filePath, false);
        }

        public void Play(string filePath, bool deleteAfterPlayback)
        {
            this.Close();
            this.currentFilePath = filePath;
            this.ephemeralDeletePath = deleteAfterPlayback ? filePath : null;
            this.pendingLoadException = null;
            this.pendingLoadResult = null;
            this.pendingLoadTask = Task.Run(delegate
            {
                ReplaySessionData loaded = this.reader.LoadForPlaybackStart(filePath, InitialPlaybackLoadSeconds);
                NativeReplayEventConverter converter = new NativeReplayEventConverter();
                SortedList<int, List<ValueTuple<string, object>>> eventMap = converter.Convert(loaded);
                ReplayChunkedFileIndex index;
                this.reader.TryReadChunkedIndex(filePath, out index);
                return new ReplayPlaybackLoadResult
                {
                    Session = loaded,
                    EventMap = eventMap,
                    ChunkedIndex = index,
                    Converter = converter
                };
            });
            this.recorder.SetRecordingSuppressed(true, "replay playback");

            try
            {
                if (this.TryCompletePendingLoad() && this.IsNativePlaybackEnvironmentReady() && this.StartNativePlayback())
                {
                    return;
                }

                this.isPreparingNativePlayback = true;
                this.IsPlaying = true;
                this.nativePrepareStartRealtime = Time.realtimeSinceStartup;

                if (this.nativePlayback.TryStartLocalReplaySession())
                {
                    this.startedLocalSessionForPlayback = true;
                    ReplayModLog.Info("Preparing local native replay session while loading replay file: " + filePath);
                    return;
                }

                this.isPreparingNativePlayback = false;
                this.IsPlaying = false;
                throw new InvalidOperationException("Native replay playback is unavailable: " + this.nativePlayback.GetUnavailableReason());
            }
            catch
            {
                this.recorder.SetRecordingSuppressed(false, "replay playback failed");
                this.DeleteEphemeralReplayIfNeeded();
                throw;
            }
        }

        public void Tick(float deltaTime)
        {
            if (!this.IsPlaybackActive)
            {
                return;
            }

            if (!this.TryCompletePendingLoad())
            {
                if (this.pendingLoadException != null)
                {
                    ReplayModLog.Warning("Replay file failed to load: " + this.pendingLoadException.Message);
                    this.Close();
                }

                return;
            }

            this.TrackLocalPlaybackSessionState();

            if (this.startedLocalSessionForPlayback && this.localSessionHasStarted && this.IsLocalPlaybackSessionStopped())
            {
                ReplayModLog.Info("Local replay playback session stopped; closing Replay Mod playback.");
                this.Close();
                return;
            }

            this.EnforceSpectatorMode();

            if (this.isPreparingNativePlayback)
            {
                if (this.IsNativePlaybackEnvironmentReady() && this.StartNativePlayback())
                {
                    this.isPreparingNativePlayback = false;
                    ReplayModLog.Info("Local native replay session is ready; playback started.");
                    return;
                }

                if (Time.realtimeSinceStartup - this.nativePrepareStartRealtime > 30f)
                {
                    ReplayModLog.Warning("Local native replay session did not become ready in time: " + this.nativePlayback.GetUnavailableReason());
                    this.Close();
                }

                return;
            }

            this.nativePlayback.Tick();
            if (!this.nativePlayback.IsPlaying)
            {
                ReplayModLog.Info("Native replay playback reached the end.");
                this.Close();
            }
        }

        public void TogglePause()
        {
            if (!this.IsPlaying || this.isPreparingNativePlayback)
            {
                return;
            }

            this.nativePlayback.SetPaused(!this.nativePlayback.IsPaused);
        }

        public void SetPlaybackSpeed(float speed)
        {
            this.nativePlayback.SetPlaybackSpeed(speed);
        }

        public void SetCameraMode(ReplayPlaybackCameraMode mode)
        {
            this.nativePlayback.SetCameraMode(mode);
        }

        public void SetCameraTarget(ulong? ownerClientId)
        {
            this.nativePlayback.SetCameraTarget(ownerClientId);
        }

        public bool TryApplyPovCamera(SpectatorCamera spectatorCamera, float deltaTime)
        {
            return this.nativePlayback.TryApplyPovCamera(spectatorCamera, deltaTime);
        }

        public void SeekToTick(int tick)
        {
            if (!this.IsPlaying || this.isPreparingNativePlayback)
            {
                return;
            }

            this.nativePlayback.SeekToTick(Mathf.Clamp(tick, 0, this.TotalTicks));
        }

        public void SeekRelativeTicks(int deltaTicks)
        {
            if (deltaTicks == 1 || deltaTicks == -1)
            {
                this.nativePlayback.SetPaused(true);
                if (this.nativePlayback.TryStepRelativeTicks(deltaTicks))
                {
                    return;
                }
            }

            this.SeekToTick(this.CurrentTick + deltaTicks);
        }

        public void SeekRelativeSeconds(float deltaSeconds)
        {
            int deltaTicks = Mathf.RoundToInt(deltaSeconds * this.TickRate);
            this.SeekRelativeTicks(deltaTicks);
        }

        public void RequestReskinRefresh()
        {
            this.nativePlayback.RequestReskinRefresh();
        }

        public void Close()
        {
            this.IsPlaying = false;
            this.isPreparingNativePlayback = false;
            this.nativePlayback.Close();
            if (this.startedLocalSessionForPlayback)
            {
                this.StopLocalPlaybackSession();
            }

            this.recorder.SetRecordingSuppressed(false, "replay playback closed");
            this.startedLocalSessionForPlayback = false;
            this.localSessionHasStarted = false;
            this.nativePrepareStartRealtime = 0f;
            this.nextSpectatorEnforceRealtime = 0f;
            this.currentFilePath = null;
            this.session = null;
            this.pendingLoadResult = null;
            this.pendingLoadTask = null;
            this.pendingLoadException = null;
            this.DeleteEphemeralReplayIfNeeded();
        }

        private void DeleteEphemeralReplayIfNeeded()
        {
            string path = this.ephemeralDeletePath;
            this.ephemeralDeletePath = null;
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            try
            {
                ReplayModController instance = ReplayModController.Instance;
                if (instance != null && instance.Storage != null)
                {
                    instance.Storage.DeleteManagedReplayFile(path);
                    ReplayModLog.Info("Deleted ephemeral PHL replay: " + path);
                }
            }
            catch (Exception exception)
            {
                ReplayModLog.Warning("Failed to delete ephemeral PHL replay: " + exception.Message);
            }
        }

        private bool StartNativePlayback()
        {
            if (this.session == null)
            {
                return false;
            }

            if (!this.nativePlayback.TryPlay(
                this.session,
                this.currentFilePath,
                this.pendingLoadResult != null ? this.pendingLoadResult.EventMap : null,
                this.pendingLoadResult != null ? this.pendingLoadResult.ChunkedIndex : null,
                this.pendingLoadResult != null ? this.pendingLoadResult.Converter : null))
            {
                return false;
            }

            this.pendingLoadResult = null;
            this.IsPlaying = true;
            this.EnforceSpectatorMode();
            ReplayModLog.Info("Playing replay with native Puck replay actors: " + this.currentFilePath);
            return true;
        }

        private bool TryCompletePendingLoad()
        {
            if (this.session != null)
            {
                return true;
            }

            if (this.pendingLoadTask == null)
            {
                return false;
            }

            if (!this.pendingLoadTask.IsCompleted)
            {
                return false;
            }

            if (this.pendingLoadTask.IsFaulted)
            {
                this.pendingLoadException = this.pendingLoadTask.Exception != null
                    ? this.pendingLoadTask.Exception.GetBaseException()
                    : new InvalidOperationException("unknown replay load failure");
                this.pendingLoadTask = null;
                return false;
            }

            this.pendingLoadResult = this.pendingLoadTask.Result;
            this.session = this.pendingLoadResult != null ? this.pendingLoadResult.Session : null;
            this.pendingLoadTask = null;
            if (this.session == null)
            {
                this.pendingLoadException = new InvalidOperationException("Replay load returned an empty session.");
                return false;
            }

            ReplayModLog.Info("Replay file loaded: " + this.currentFilePath);
            return true;
        }

        private bool IsNativePlaybackEnvironmentReady()
        {
            if (!this.nativePlayback.CanPlay)
            {
                return false;
            }

            Scene activeScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if (activeScene.name != "level_default")
            {
                return false;
            }

            if (!activeScene.isLoaded)
            {
                return false;
            }

            return true;
        }

        private void EnforceSpectatorMode()
        {
            float realtime = Time.realtimeSinceStartup;
            if (realtime < this.nextSpectatorEnforceRealtime)
            {
                return;
            }

            this.nextSpectatorEnforceRealtime = realtime + 0.75f;
            this.nativePlayback.EnforceSpectatorMode();
        }

        private void StopLocalPlaybackSession()
        {
            try
            {
                if (Unity.Netcode.NetworkManager.Singleton != null && Unity.Netcode.NetworkManager.Singleton.IsClient)
                {
                    Unity.Netcode.NetworkManager.Singleton.Shutdown(true);
                }
            }
            catch (Exception exception)
            {
                ReplayModLog.Warning("Failed to stop local replay session: " + exception.Message);
            }
        }

        private void TrackLocalPlaybackSessionState()
        {
            if (!this.startedLocalSessionForPlayback || this.localSessionHasStarted)
            {
                return;
            }

            Unity.Netcode.NetworkManager networkManager = Unity.Netcode.NetworkManager.Singleton;
            if (networkManager != null && (networkManager.IsClient || networkManager.IsServer || networkManager.IsListening))
            {
                this.localSessionHasStarted = true;
                ReplayModLog.Info("Local replay playback session started.");
            }
        }

        private bool IsLocalPlaybackSessionStopped()
        {
            Unity.Netcode.NetworkManager networkManager = Unity.Netcode.NetworkManager.Singleton;
            if (networkManager == null)
            {
                return true;
            }

            return !networkManager.IsClient && !networkManager.IsServer && !networkManager.IsListening;
        }
    }
}
