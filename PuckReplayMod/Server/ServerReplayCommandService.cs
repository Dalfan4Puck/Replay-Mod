using System;
using System.Collections.Generic;

namespace PuckReplayMod
{
    public sealed class ServerReplayCommandService : IDisposable
    {
        private const string CommandPrefix = "/replay";
        private const string VoteCommandAlias = "/vr";
        private const string StopCommandAlias = "/sr";
        private const string RecordingVoteName = "replay-recording";
        private const float RecordingVoteTimeoutSeconds = 30f;
        private static readonly PlayerTeam[] AllPlayerTeams =
        {
            PlayerTeam.None,
            PlayerTeam.Blue,
            PlayerTeam.Red,
            PlayerTeam.Spectator
        };

        private readonly ReplayServerSettings settings;
        private readonly ServerReplayRecorder recorder;
        private ChatManager chatManager;
        private bool isInitialized;

        public static ServerReplayCommandService Active { get; private set; }

        public ServerReplayCommandService(ReplayServerSettings settings, ServerReplayRecorder recorder)
        {
            this.settings = settings;
            this.recorder = recorder;
        }

        public static bool IsReplayCommand(string command)
        {
            return string.Equals(command, CommandPrefix, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(command, VoteCommandAlias, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(command, StopCommandAlias, StringComparison.OrdinalIgnoreCase);
        }

        public void Initialize()
        {
            if (this.isInitialized)
            {
                return;
            }

            Active = this;
            LegacyEvents.Add("Event_Server_OnVoteRemoved", this.Event_Server_OnVoteRemoved);
            EventManager.Subscribe<ChatCommandReceived>(this.OnChatCommandReceived);
            this.isInitialized = true;
            ReplayModLog.Info("Server replay chat commands initialized.");
        }

        public void Dispose()
        {
            if (!this.isInitialized)
            {
                return;
            }

            EventManager.Unsubscribe<ChatCommandReceived>(this.OnChatCommandReceived);
            LegacyEvents.Remove("Event_Server_OnVoteRemoved", this.Event_Server_OnVoteRemoved);
            if (Active == this)
            {
                Active = null;
            }

            this.isInitialized = false;
            ReplayModLog.Info("Server replay chat commands disposed.");
        }

        public static bool TryHandlePatchedCommand(Player player, string command, string[] args, ChatManager chatManager)
        {
            if (!IsReplayCommand(command))
            {
                return false;
            }

            ServerReplayCommandService active = Active;
            if (active == null)
            {
                ReplayModLog.Warning("Received Replay Mod server command before server command service was active: " + command);
                return false;
            }

            active.HandleCommand(player, command, args, chatManager);
            return true;
        }

        public static bool TryBroadcast(string message, string color)
        {
            ServerReplayCommandService active = Active;
            if (active == null)
            {
                ReplayModLog.Warning("Could not broadcast server replay chat message because the command service was unavailable.");
                return false;
            }

            return active.Broadcast(message, color, null);
        }

        private void HandleCommand(Player player, string command, string[] args, ChatManager preferredChatManager)
        {
            if (!IsReplayCommand(command))
            {
                return;
            }

            if (player == null)
            {
                ReplayModLog.Warning("Received /replay command from an unknown player.");
                return;
            }

            if (preferredChatManager != null)
            {
                this.chatManager = preferredChatManager;
            }

            string subcommand = GetSubcommand(command, args);
            ReplayModLog.Info("Handling server replay command /" + subcommand + " from " + player.OwnerClientId + ".");
            switch (subcommand)
            {
                case "help":
                    this.SendHelp(player, preferredChatManager);
                    return;
                case "status":
                    this.SendStatus(player, preferredChatManager);
                    return;
                case "vote":
                    this.HandleVote(player, preferredChatManager);
                    return;
                case "start":
                    this.HandleStart(player, preferredChatManager);
                    return;
                case "stop":
                    this.HandleStop(player, preferredChatManager);
                    return;
                case "discard":
                    this.HandleDiscard(player, preferredChatManager);
                    return;
                default:
                    this.SendToPlayer(player, "Unknown Replay Mod command. Use /replay help.", "#e74c3c", preferredChatManager);
                    return;
            }
        }

        private static string GetSubcommand(string command, string[] args)
        {
            if (string.Equals(command, VoteCommandAlias, StringComparison.OrdinalIgnoreCase))
            {
                return "vote";
            }

            if (string.Equals(command, StopCommandAlias, StringComparison.OrdinalIgnoreCase))
            {
                return "stop";
            }

            return args != null && args.Length > 0 ? args[0].ToLowerInvariant() : "help";
        }

        private void OnChatCommandReceived(ChatCommandReceived message)
        {
            if (!IsReplayCommand(message.Command))
            {
                return;
            }

            Player player = PlayerRegistry.GetPlayerByClientId(message.ClientId);
            TryHandlePatchedCommand(player, message.Command, message.Args, null);
        }

        private void Event_Server_OnVoteRemoved(Dictionary<string, object> message)
        {
            if (message == null || !message.ContainsKey("voteState") || !(message["voteState"] is VoteState))
            {
                return;
            }

            VoteState vote = (VoteState)message["voteState"];
            if (vote.Name.ToString() != RecordingVoteName)
            {
                return;
            }

            if (vote.Outcome != VoteOutcome.Passed)
            {
                ReplayModLog.Info("Server replay recording vote failed.");
                return;
            }

            if (!this.recorder.StartRecording("vote"))
            {
                this.Broadcast("Replay recording is already running.", "#ffe97f", null);
            }
        }

        private void SendHelp(Player player, ChatManager preferredChatManager)
        {
            this.SendToPlayer(player, "Replay commands: /replay status, /replay vote, /vr, /replay stop, /sr", "#9bd3ff", preferredChatManager);
            if (this.IsAdmin(player))
            {
                this.SendToPlayer(player, "Replay admin commands: /replay start, /replay discard", "#9bd3ff", preferredChatManager);
            }
        }

        private void SendStatus(Player player, ChatManager preferredChatManager)
        {
            string status = this.recorder.IsRecording
                ? "recording (" + this.recorder.ElapsedSeconds.ToString("0.0") + "s)"
                : (this.IsAutomaticGameStartEnabled() ? "waiting for next game start" : "not recording");
            this.SendToPlayer(player, "Replay recording: " + status, "#9bd3ff", preferredChatManager);
            this.SendToPlayer(player, this.FormatAutomaticRecordingStatus(), "#9bd3ff", preferredChatManager);
        }

        private void HandleStart(Player player, ChatManager preferredChatManager)
        {
            if (!this.RequireAdmin(player, preferredChatManager))
            {
                return;
            }

            if (this.recorder.IsRecording)
            {
                this.SendToPlayer(player, "Replay recording is already running.", "#ffe97f", preferredChatManager);
                return;
            }

            if (this.recorder.StartRecording("chat command"))
            {
                this.SendCommandConfirmationIfAnnouncementsDisabled(player, "Replay recording started by command.", "#2ecc71", preferredChatManager);
                return;
            }

            this.SendToPlayer(player, "Replay recording could not start.", "#e74c3c", preferredChatManager);
        }

        private void HandleStop(Player player, ChatManager preferredChatManager)
        {
            if (this.recorder.StopRecording("chat command"))
            {
                if (!this.Broadcast("Replay recording stopped and queued for saving.", "#2ecc71", preferredChatManager))
                {
                    this.SendToPlayer(player, "Replay recording stopped and queued for saving.", "#2ecc71", preferredChatManager);
                }

                return;
            }

            this.SendToPlayer(player, "Replay recording is not currently running.", "#ffe97f", preferredChatManager);
        }

        private void HandleDiscard(Player player, ChatManager preferredChatManager)
        {
            if (!this.RequireAdmin(player, preferredChatManager))
            {
                return;
            }

            if (this.recorder.DiscardRecording("chat command"))
            {
                if (!this.Broadcast("Replay recording discarded without saving.", "#ffe97f", preferredChatManager))
                {
                    this.SendToPlayer(player, "Replay recording discarded without saving.", "#ffe97f", preferredChatManager);
                }

                return;
            }

            this.SendToPlayer(player, "Replay recording is not currently running.", "#ffe97f", preferredChatManager);
        }

        private void HandleVote(Player player, ChatManager preferredChatManager)
        {
            if (this.recorder.IsRecording)
            {
                this.SendToPlayer(player, "Replay recording is already running.", "#ffe97f", preferredChatManager);
                return;
            }

            VoteManager voteManager = PuckRefs.Find<VoteManager>();
            if (voteManager == null)
            {
                this.SendToPlayer(player, "Replay recording vote is not available yet.", "#e74c3c", preferredChatManager);
                return;
            }

            VoteState existingVote;
            if (VoteRegistry.TryGetTeamVoteByName(RecordingVoteName, player.Team, out existingVote))
            {
                voteManager.Server_CastVote(existingVote.Id, player, true);
                return;
            }

            voteManager.Server_StartVote(player, new VoteProposal(
                RecordingVoteName,
                "Replay Recording",
                "use /replay vote",
                "Start a replay recording?",
                AllPlayerTeams,
                () =>
                {
                    if (this.recorder != null && !this.recorder.IsRecording)
                    {
                        this.recorder.StartRecording("vote");
                    }
                }));
        }

        private void SendToPlayer(Player player, string message, string color, ChatManager preferredChatManager)
        {
            ChatManager manager = this.GetChatManager(preferredChatManager);
            if (player == null || manager == null)
            {
                ReplayModLog.Warning("Could not send server replay chat reply because player or ChatManager was unavailable.");
                return;
            }

            manager.Server_SendChatMessage(message, color, player.OwnerClientId);
        }

        private bool Broadcast(string message, string color, ChatManager preferredChatManager)
        {
            if (!this.AreAnnouncementsEnabled())
            {
                return false;
            }

            ChatManager manager = this.GetChatManager(preferredChatManager);
            if (manager == null)
            {
                ReplayModLog.Warning("Could not broadcast server replay chat message because ChatManager was unavailable.");
                return false;
            }

            manager.Server_BroadcastChatMessage(message, color);
            return true;
        }

        private void SendCommandConfirmationIfAnnouncementsDisabled(Player player, string message, string color, ChatManager preferredChatManager)
        {
            if (this.AreAnnouncementsEnabled())
            {
                return;
            }

            this.SendToPlayer(player, message, color, preferredChatManager);
        }

        private bool AreAnnouncementsEnabled()
        {
            return this.settings == null || this.settings.AnnounceRecordingStatus;
        }

        private bool IsAutomaticGameStartEnabled()
        {
            return this.settings != null &&
                this.settings.StartRecordingOnGameStart != null &&
                this.settings.StartRecordingOnGameStart.Enabled;
        }

        private string FormatAutomaticRecordingStatus()
        {
            int minimumPlayers = this.settings != null && this.settings.StartRecordingOnGameStart != null
                ? Math.Max(1, this.settings.StartRecordingOnGameStart.MinimumPlayersRequired)
                : 1;
            bool startEnabled = this.IsAutomaticGameStartEnabled();
            bool endEnabled = this.settings != null &&
                this.settings.EndRecordingOnGameEnd != null &&
                this.settings.EndRecordingOnGameEnd.Enabled;
            int interruptedMinimumSeconds = this.settings != null && this.settings.EndRecordingOnGameEnd != null
                ? Math.Max(0, this.settings.EndRecordingOnGameEnd.MinimumReplayTimeSeconds)
                : 0;

            string start = startEnabled
                ? "auto start on at PreGame, min " + minimumPlayers + " player" + (minimumPlayers == 1 ? string.Empty : "s")
                : "auto start off";
            string end = endEnabled
                ? "auto stop on at GameOver, interrupted saves after " + interruptedMinimumSeconds + "s"
                : "auto stop off";
            string announcements = this.AreAnnouncementsEnabled() ? "announcements on" : "announcements off";

            return "Replay settings: " + start + "; " + end + "; " + announcements + ".";
        }

        private bool RequireAdmin(Player player, ChatManager preferredChatManager)
        {
            if (this.IsAdmin(player))
            {
                return true;
            }

            this.SendToPlayer(player, "You do not have permissions to use this command.", "#e74c3c", preferredChatManager);
            return false;
        }

        private bool IsAdmin(Player player)
        {
            if (player == null)
            {
                return false;
            }

            if (player.AdminLevel > 0 || player.IsServerAdmin)
            {
                return true;
            }

            AdminManager adminManager = PuckRefs.Find<AdminManager>();
            return adminManager != null && adminManager.IsServerAdmin(player.OwnerClientId, player.SteamId);
        }

        private ChatManager GetChatManager(ChatManager preferredChatManager)
        {
            if (preferredChatManager != null)
            {
                this.chatManager = preferredChatManager;
                return preferredChatManager;
            }

            if (this.chatManager != null)
            {
                return this.chatManager;
            }

            ChatManager singleton = PuckRefs.Find<ChatManager>();
            if (singleton != null)
            {
                this.chatManager = singleton;
            }

            return singleton;
        }
    }
}
