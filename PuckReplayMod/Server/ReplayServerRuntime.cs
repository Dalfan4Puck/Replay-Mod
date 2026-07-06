using System;
using System.Collections.Generic;

namespace PuckReplayMod
{
    public sealed class ReplayServerRuntime : IDisposable
    {
        private readonly ReplayStorageService storage;
        private bool isInitialized;

        public ReplayServerSettings Settings { get; private set; }

        public ServerReplayRecorder Recorder { get; private set; }

        private ServerReplayCommandService commandService;

        public ReplayServerRuntime(ReplayStorageService storage)
        {
            this.storage = storage;
        }

        public void Initialize()
        {
            if (this.isInitialized)
            {
                return;
            }

            this.isInitialized = true;
            this.Settings = ReplayServerSettings.Load(this.storage.RootDirectory);
            this.Recorder = new ServerReplayRecorder(this.Settings, this.storage);
            this.Recorder.Initialize();
            this.commandService = new ServerReplayCommandService(this.Settings, this.Recorder);
            this.commandService.Initialize();
            ReplayModLog.Info("Server runtime initialized. Environment: " + ReplayRuntimeEnvironment.Describe());
            ReplayModLog.Info("Server replay storage root: " + this.storage.RootDirectory);
            ReplayModLog.Info("Server settings loaded from " + this.Settings.FilePath + ": " + this.Settings.Describe());
            EventManager.AddEventListener("Event_Server_OnServerStarted", this.Event_Server_OnServerStarted);
            EventManager.AddEventListener("Event_Server_OnServerStopped", this.Event_Server_OnServerStopped);
        }

        public void Tick(float deltaTime)
        {
            if (this.Recorder != null)
            {
                this.Recorder.Tick(deltaTime);
            }
        }

        public void Dispose()
        {
            if (!this.isInitialized)
            {
                return;
            }

            EventManager.RemoveEventListener("Event_Server_OnServerStarted", this.Event_Server_OnServerStarted);
            EventManager.RemoveEventListener("Event_Server_OnServerStopped", this.Event_Server_OnServerStopped);
            if (this.commandService != null)
            {
                this.commandService.Dispose();
                this.commandService = null;
            }

            if (this.Recorder != null)
            {
                this.Recorder.Dispose();
                this.Recorder = null;
            }
            this.Settings = null;
            this.isInitialized = false;
            ReplayModLog.Info("Server runtime disposed.");
        }

        private void Event_Server_OnServerStarted(Dictionary<string, object> message)
        {
            ServerConfig serverConfig = null;
            if (message != null && message.ContainsKey("serverConfig"))
            {
                serverConfig = message["serverConfig"] as ServerConfig;
            }

            string serverDetails = serverConfig == null
                ? "serverConfig unavailable"
                : "name=\"" + serverConfig.name + "\", port=" + serverConfig.port + ", maxPlayers=" + serverConfig.maxPlayers + ", tickRate=" + serverConfig.tickRate;

            ReplayModLog.Info("Server started. Replay Mod runtime: " + ReplayRuntimeEnvironment.Describe() + ", " + serverDetails);
            ReplayModLog.Info("Server replay settings active: " + this.Settings.Describe());
        }

        private void Event_Server_OnServerStopped(Dictionary<string, object> message)
        {
            ReplayModLog.Info("Server stopped. Replay Mod runtime: " + ReplayRuntimeEnvironment.Describe());
        }
    }
}
