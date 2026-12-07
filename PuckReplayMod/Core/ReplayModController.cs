using System;
using UnityEngine;

namespace PuckReplayMod
{
    public class ReplayModController : MonoBehaviour
    {
        public static ReplayModController Instance { get; private set; }

        public ReplayModSettings Settings { get; private set; }

        public ReplayStorageService Storage { get; private set; }

        public ReplayFileReader Reader { get; private set; }

        public ClientReplayRecorder Recorder { get; private set; }

        public ReplayPlaybackService Playback { get; private set; }

        public ReplayModUiService Ui { get; private set; }

        public ReplayRuntimeMode RuntimeMode { get; private set; }

        public ReplayServerRuntime ServerRuntime { get; private set; }

        private bool clientEventsRegistered;
        private bool recorderUpdateErrorLogged;
        private bool uiUpdateErrorLogged;
        private bool wasRecording;
        private float frameProfileEndRealtime;
        private float nextFrameProfileRealtime;
        private float frameProfileTotalMilliseconds;
        private float frameProfileMaxMilliseconds;
        private int frameProfileSamples;
        private int frameProfileHitches;

        public static void Create()
        {
            if (Instance != null)
            {
                return;
            }

            GameObject gameObject = new GameObject("PuckReplayMod");
            Instance = gameObject.AddComponent<ReplayModController>();
            UnityEngine.Object.DontDestroyOnLoad(gameObject);
        }

        /// <summary>
        /// Synchronous client/server teardown used by plugin OnDisable before Harmony unpatch.
        /// Prefer this over deferred Destroy so injected UI and playback stop immediately.
        /// </summary>
        public static void ShutdownAndDestroy()
        {
            if (Instance != null)
            {
                Instance.Shutdown();
            }

            DestroyInstance();
        }

        public static void DestroyInstance()
        {
            if (Instance == null)
            {
                return;
            }

            ReplayModController controller = Instance;
            Instance = null;
            if (controller != null && controller.gameObject != null)
            {
                UnityEngine.Object.DestroyImmediate(controller.gameObject);
            }
        }

        /// <summary>
        /// Stop recording/playback, restore capture visibility, dispose UI/services.
        /// Safe to call more than once.
        /// </summary>
        public void Shutdown()
        {
            if (this.clientEventsRegistered)
            {
                LegacyEvents.Remove("Event_OnClientStarted", this.Event_OnClientStarted);
                LegacyEvents.Remove("Event_OnClientStopped", this.Event_OnClientStopped);
                this.clientEventsRegistered = false;
            }

            if (this.Playback != null)
            {
                try
                {
                    this.Playback.Close();
                }
                catch (Exception exception)
                {
                    ReplayModLog.Warning("Playback close failed during shutdown: " + exception.Message);
                }
            }

            try
            {
                ReplayGameStatePlaybackService.RemoveAllReplayPlayersFromScoreboard();
                ReplayGameStatePlaybackService.RemoveAllReplayObjectsFromMinimap();
                ReplayGameStatePlaybackService.RemoveAllReplayObjectsFromPlayerUsernames();
            }
            catch
            {
            }

            if (this.Ui != null)
            {
                try
                {
                    this.Ui.Dispose();
                }
                catch (Exception exception)
                {
                    ReplayModLog.Warning("UI dispose failed during shutdown: " + exception.Message);
                }

                this.Ui = null;
            }

            if (this.Recorder != null)
            {
                try
                {
                    this.Recorder.Dispose();
                }
                catch (Exception exception)
                {
                    ReplayModLog.Warning("Recorder dispose failed during shutdown: " + exception.Message);
                }

                this.Recorder = null;
            }

            this.Playback = null;

            if (this.ServerRuntime != null)
            {
                try
                {
                    this.ServerRuntime.Dispose();
                }
                catch (Exception exception)
                {
                    ReplayModLog.Warning("Server runtime dispose failed during shutdown: " + exception.Message);
                }

                this.ServerRuntime = null;
            }

            this.Reader = null;

            if (this.Settings != null)
            {
                try
                {
                    this.Settings.Save();
                }
                catch
                {
                }
            }
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                UnityEngine.Object.Destroy(base.gameObject);
                return;
            }

            Instance = this;
            this.RuntimeMode = ReplayRuntimeEnvironment.DetectMode();
            ReplayModLog.Info("Runtime detected: " + ReplayRuntimeEnvironment.Describe());

            this.Storage = new ReplayStorageService();
            this.Storage.Initialize(this.RuntimeMode);
            this.Reader = new ReplayFileReader();

            if (this.RuntimeMode == ReplayRuntimeMode.DedicatedServer)
            {
                this.InitializeServerRuntime();
                return;
            }

            this.InitializeClientRuntime();
        }

        private void InitializeClientRuntime()
        {
            this.Settings = ReplayModSettings.Load();
            this.Recorder = new ClientReplayRecorder(this.Settings, this.Storage);
            this.Recorder.Initialize();
            this.Playback = new ReplayPlaybackService(this.Settings, this.Reader, this.Recorder);
            this.Ui = new ReplayModUiService(this.Settings, this.Recorder, this.Storage, this.Reader, this.Playback);
            this.Ui.Initialize();
            LegacyEvents.Add("Event_OnClientStarted", this.Event_OnClientStarted);
            LegacyEvents.Add("Event_OnClientStopped", this.Event_OnClientStopped);
            this.clientEventsRegistered = true;
            ReplayModLog.Info("Client runtime initialized.");
        }

        private void InitializeServerRuntime()
        {
            this.ServerRuntime = new ReplayServerRuntime(this.Storage);
            this.ServerRuntime.Initialize();
        }

        private void Update()
        {
            if (this.ServerRuntime != null)
            {
                try
                {
                    this.ServerRuntime.Tick(Time.unscaledDeltaTime);
                }
                catch (Exception exception)
                {
                    ReplayModLog.Error("Server runtime update failed: " + exception);
                }
            }

            if (this.Recorder != null)
            {
                try
                {
                    this.Recorder.Tick(Time.unscaledDeltaTime);
                }
                catch (Exception exception)
                {
                    if (!this.recorderUpdateErrorLogged)
                    {
                        this.recorderUpdateErrorLogged = true;
                        ReplayModLog.Error("Recorder update failed: " + exception);
                    }
                }
            }

            if (this.Ui != null)
            {
                try
                {
                    this.Ui.TryAttachToExistingUi();
                    this.Ui.Tick();
                }
                catch (Exception exception)
                {
                    if (!this.uiUpdateErrorLogged)
                    {
                        this.uiUpdateErrorLogged = true;
                        ReplayModLog.Error("UI update failed: " + exception);
                    }
                }
            }

            if (this.Playback != null)
            {
                try
                {
                    this.Playback.Tick(Time.unscaledDeltaTime);
                }
                catch (Exception exception)
                {
                    ReplayModLog.Error("Playback update failed: " + exception);
                    this.Playback.Close();
                }
            }

            if (this.Settings != null && this.Settings.EnableDebugProfiling)
            {
                this.TrackJoinFrameProfile();
            }
        }

        private void TrackJoinFrameProfile()
        {
            bool isRecording = this.Recorder != null && this.Recorder.IsRecording;
            float realtime = Time.realtimeSinceStartup;
            if (isRecording && !this.wasRecording)
            {
                this.frameProfileEndRealtime = realtime + 14f;
                this.nextFrameProfileRealtime = realtime + 2f;
                this.frameProfileTotalMilliseconds = 0f;
                this.frameProfileMaxMilliseconds = 0f;
                this.frameProfileSamples = 0;
                this.frameProfileHitches = 0;
            }

            this.wasRecording = isRecording;
            if (!isRecording || realtime > this.frameProfileEndRealtime)
            {
                return;
            }

            float frameMilliseconds = Time.unscaledDeltaTime * 1000f;
            this.frameProfileTotalMilliseconds += frameMilliseconds;
            if (frameMilliseconds > this.frameProfileMaxMilliseconds)
            {
                this.frameProfileMaxMilliseconds = frameMilliseconds;
            }

            if (frameMilliseconds >= 50f)
            {
                this.frameProfileHitches++;
            }

            this.frameProfileSamples++;
            if (realtime < this.nextFrameProfileRealtime || this.frameProfileSamples <= 0)
            {
                return;
            }

            float averageMilliseconds = this.frameProfileTotalMilliseconds / this.frameProfileSamples;
            ReplayModLog.Info(
                "Frame profile: avg " + averageMilliseconds.ToString("0.00") +
                "ms, max " + this.frameProfileMaxMilliseconds.ToString("0.00") +
                "ms, hitches " + this.frameProfileHitches +
                " over " + this.frameProfileSamples + " frames.");

            this.frameProfileTotalMilliseconds = 0f;
            this.frameProfileMaxMilliseconds = 0f;
            this.frameProfileSamples = 0;
            this.frameProfileHitches = 0;
            this.nextFrameProfileRealtime += 2f;
        }

        private void OnDestroy()
        {
            // Shutdown may already have run from plugin OnDisable; keep this idempotent.
            this.Shutdown();

            if (Instance == this)
            {
                Instance = null;
            }
        }

        public void OnUiManagerAwake(UIManager uiManager)
        {
            if (this.Ui != null)
            {
                this.Ui.AttachRoot(uiManager);
            }
        }

        public void OnMainMenuInitialized(UIMainMenu mainMenu, UnityEngine.UIElements.VisualElement root)
        {
            if (this.Ui != null)
            {
                this.Ui.AttachMainMenuButton(root);
            }
        }

        public void OnPauseMenuInitialized(UIPauseMenu pauseMenu, UnityEngine.UIElements.VisualElement root)
        {
            if (this.Ui != null)
            {
                this.Ui.AttachPauseMenuButton(root);
            }
        }

        public Coroutine RunCoroutine(System.Collections.IEnumerator routine)
        {
            if (routine == null)
            {
                return null;
            }

            return this.StartCoroutine(routine);
        }

        private void Event_OnClientStopped(System.Collections.Generic.Dictionary<string, object> message)
        {
            if (this.Playback != null && this.Playback.IsPlaybackActive)
            {
                ReplayModLog.Info("Client stopped during replay playback; closing playback.");
                this.Playback.Close();
            }

            ReplayGameStatePlaybackService.RemoveAllReplayPlayersFromScoreboard();
            ReplayGameStatePlaybackService.RemoveAllReplayObjectsFromMinimap();
            ReplayGameStatePlaybackService.RemoveAllReplayObjectsFromPlayerUsernames();
        }

        private void Event_OnClientStarted(System.Collections.Generic.Dictionary<string, object> message)
        {
            ReplayGameStatePlaybackService.RemoveAllReplayPlayersFromScoreboard();
            ReplayGameStatePlaybackService.RemoveAllReplayObjectsFromMinimap();
            ReplayGameStatePlaybackService.RemoveAllReplayObjectsFromPlayerUsernames();
        }
    }
}
