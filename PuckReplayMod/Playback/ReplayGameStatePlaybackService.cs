using System;
using System.Collections.Generic;
using System.Reflection;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UIElements;

namespace PuckReplayMod
{
    public class ReplayGameStatePlaybackService
    {
        private static readonly FieldInfo ScoreboardPlayerMapField = typeof(UIScoreboard).GetField("playerVisualElementMap", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo MinimapPlayerBodyMapField = typeof(UIMinimap).GetField("playerBodyVisualElementMap", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo MinimapStickMapField = typeof(UIMinimap).GetField("stickVisualElementMap", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo MinimapPuckMapField = typeof(UIMinimap).GetField("puckVisualElementMap", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly MethodInfo MinimapUpdateMethod = typeof(UIMinimap).GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo UsernamesPlayerBodyMapField = typeof(UIUsernames).GetField("playerBodyVisualElementMap", BindingFlags.Instance | BindingFlags.NonPublic);
        private readonly ReplayModSettings settings;
        private readonly List<ReplayEventDto> events = new List<ReplayEventDto>();
        private readonly Dictionary<ulong, PlayerSnapshotPayload> playerStates = new Dictionary<ulong, PlayerSnapshotPayload>();
        private readonly Dictionary<ulong, Player> scoreboardPlayers = new Dictionary<ulong, Player>();
        // Body instance we last ran ApplyCustomizations for, per recorded client id.
        // Vanilla re-applies on Team/Role change itself; we only need one pass per new body.
        private readonly Dictionary<ulong, int> customizedBodyInstanceIds = new Dictionary<ulong, int>();
        private readonly List<ChatMessage> replayChatMessages = new List<ChatMessage>();

        private int nextEventIndex;
        private int lastAppliedTick = -1;
        private GameStatePayload gameState;
        private GoalScoredPayload lastGoalScored;

        public static bool IsApplyingReplayGameState { get; private set; }

        public ReplayGameStatePlaybackService(ReplayModSettings settings)
        {
            this.settings = settings;
        }

        public void Start(ReplaySessionData session)
        {
            this.Close();
            if (this.settings == null || this.settings.ClearChatOnPlaybackStart)
            {
                this.ClearChatMessages();
            }
            if (session == null || session.Events == null)
            {
                return;
            }

            this.events.AddRange(session.Events);
            this.events.Sort((left, right) => left.Tick.CompareTo(right.Tick));
        }

        public void AddEvents(List<ReplayEventDto> replayEvents)
        {
            if (replayEvents == null || replayEvents.Count == 0)
            {
                return;
            }

            // Lazy chunk appends are already tick-ordered and always after the loaded window.
            bool canAppendSorted = this.events.Count == 0 || replayEvents[0] == null ||
                this.events[this.events.Count - 1] == null ||
                replayEvents[0].Tick >= this.events[this.events.Count - 1].Tick;
            if (canAppendSorted)
            {
                this.events.AddRange(replayEvents);
                return;
            }

            this.events.AddRange(replayEvents);
            this.events.Sort((left, right) => left.Tick.CompareTo(right.Tick));
        }

        /// <summary>
        /// Keyframe seek: the native map was rebuilt from a keyframe snapshot plus a chunk range
        /// that this service never saw. Swap our event list to that same range so clock, score,
        /// scoreboard, and player roles come from the seek target instead of the old window.
        /// </summary>
        public void ReplaceEvents(ReplaySessionData session)
        {
            this.Rewind();
            this.events.Clear();
            if (session == null || session.Events == null)
            {
                return;
            }

            this.events.AddRange(session.Events);
            this.events.Sort((left, right) => left.Tick.CompareTo(right.Tick));
        }

        public void ApplyThrough(int replayTick)
        {
            if (NetworkManager.Singleton == null || !NetworkManager.Singleton.IsServer)
            {
                return;
            }

            RemoveLocalNonReplayPlayerFromScoreboard();

            if (replayTick < this.lastAppliedTick)
            {
                this.Rewind();
            }

            while (this.nextEventIndex < this.events.Count && this.events[this.nextEventIndex].Tick <= replayTick)
            {
                this.ApplyEvent(this.events[this.nextEventIndex]);
                this.nextEventIndex++;
            }

            this.lastAppliedTick = replayTick;
            this.ApplyGameState();
            this.ApplyPlayerStates();
            RemoveLocalNonReplayPlayerFromScoreboard();
        }

        public void Close()
        {
            this.RemoveScoreboardPlayers();
            RemoveAllReplayPlayersFromScoreboard();
            RemoveAllReplayObjectsFromMinimap();
            RemoveAllReplayObjectsFromPlayerUsernames();
            this.ClearChatMessages();
            this.events.Clear();
            this.playerStates.Clear();
            this.scoreboardPlayers.Clear();
            this.customizedBodyInstanceIds.Clear();
            this.replayChatMessages.Clear();
            this.nextEventIndex = 0;
            this.lastAppliedTick = -1;
            this.gameState = null;
            this.lastGoalScored = null;
            HideScoreAnnouncement();
        }

        private void Rewind()
        {
            this.RemoveScoreboardPlayers();
            RemoveAllReplayObjectsFromMinimap();
            RemoveAllReplayObjectsFromPlayerUsernames();
            this.playerStates.Clear();
            this.scoreboardPlayers.Clear();
            this.customizedBodyInstanceIds.Clear();
            this.ClearChatMessages();
            this.replayChatMessages.Clear();
            this.nextEventIndex = 0;
            this.lastAppliedTick = -1;
            this.gameState = null;
            this.lastGoalScored = null;
            HideScoreAnnouncement();
        }

        private void ApplyEvent(ReplayEventDto replayEvent)
        {
            if (replayEvent == null)
            {
                return;
            }

            switch (replayEvent.Type)
            {
                case "InitialSnapshot":
                    this.ApplyInitialSnapshot(replayEvent.Payload as InitialSnapshotPayload);
                    break;
                case "GameState":
                    this.gameState = replayEvent.Payload as GameStatePayload;
                    break;
                case "GoalScored":
                    this.lastGoalScored = replayEvent.Payload as GoalScoredPayload;
                    break;
                case "ScoreboardSnapshot":
                    this.ApplyScoreboardSnapshot(replayEvent.Payload as ScoreboardSnapshotPayload);
                    break;
                case "PlayerState":
                    this.TrackPlayer(replayEvent.Payload as PlayerSnapshotPayload);
                    break;
                case "PlayerSpawned":
                    this.TrackPlayer((replayEvent.Payload as PlayerLifecyclePayload)?.Player);
                    break;
                case "PlayerBodySpawned":
                case "PlayerBodyDespawned":
                    // Server recordings emit no PlayerState events. Recordings that start in
                    // PositionSelect carry Role=None in the InitialSnapshot and the real role
                    // first shows up here (faceoff spawn), long before any ScoreboardSnapshot.
                    this.TrackPlayer((replayEvent.Payload as BodyLifecyclePayload)?.Player);
                    break;
                case "PlayerDespawned":
                    this.RemovePlayer((replayEvent.Payload as PlayerLifecyclePayload)?.Player);
                    break;
                case "ChatMessage":
                    this.ApplyChatMessage(replayEvent.Payload as ChatMessagePayload);
                    break;
            }
        }

        private void ApplyInitialSnapshot(InitialSnapshotPayload snapshot)
        {
            if (snapshot == null)
            {
                return;
            }

            if (snapshot.GameState != null)
            {
                this.gameState = snapshot.GameState;
            }

            foreach (PlayerSnapshotPayload player in snapshot.Players)
            {
                this.TrackPlayer(player);
            }
        }

        private void ApplyScoreboardSnapshot(ScoreboardSnapshotPayload snapshot)
        {
            if (snapshot == null)
            {
                return;
            }

            foreach (PlayerSnapshotPayload player in snapshot.Players)
            {
                this.TrackPlayer(player);
            }
        }

        private void TrackPlayer(PlayerSnapshotPayload player)
        {
            if (player != null)
            {
                this.playerStates[player.OwnerClientId] = player;
            }
        }

        private void RemovePlayer(PlayerSnapshotPayload player)
        {
            if (player == null)
            {
                return;
            }

            this.playerStates.Remove(player.OwnerClientId);
            this.RemoveScoreboardPlayer(player.OwnerClientId);
        }

        private void ApplyChatMessage(ChatMessagePayload payload)
        {
            if (this.settings != null && !this.settings.ShowReplayChat)
            {
                return;
            }

            if (payload == null)
            {
                return;
            }

            ChatMessage chatMessage = new ChatMessage
            {
                SteamID = string.IsNullOrEmpty(payload.SteamId) ? (FixedString32Bytes?)null : new FixedString32Bytes(payload.SteamId),
                Username = string.IsNullOrEmpty(payload.Username) ? (FixedString32Bytes?)null : new FixedString32Bytes(payload.Username),
                Team = ParseNullableEnum<PlayerTeam>(payload.Team),
                Content = new FixedString512Bytes(payload.Message ?? string.Empty),
                Timestamp = TimeUtils.GetTimestamp(),
                IsQuickChat = payload.IsQuickChat,
                IsTeamChat = payload.IsTeamChat,
                IsSystem = payload.IsSystem
            };

            ChatManager chatManager = PuckRefs.Find<ChatManager>();
            if (chatManager != null)
            {
                chatManager.AddChatMessage(chatMessage);
                this.replayChatMessages.Add(chatMessage);
                return;
            }

            LegacyEvents.Trigger("Event_OnChatMessageAdded", new Dictionary<string, object>
            {
                {
                    "chatMessage",
                    chatMessage
                }
            });
            this.replayChatMessages.Add(chatMessage);
        }

        private void ApplyGameState()
        {
            if (this.gameState == null)
            {
                HideScoreAnnouncement();
                return;
            }

            GameManager gameManager = PuckRefs.Find<GameManager>();
            if (gameManager == null)
            {
                return;
            }

            GamePhase phase = ParseEnum(this.gameState.Phase, GamePhase.None);
            try
            {
                IsApplyingReplayGameState = true;
                gameManager.Server_SetGameState(
                    phase,
                    Math.Max(0, this.gameState.Tick),
                    Math.Max(0, this.gameState.Period),
                    Math.Max(0, this.gameState.BlueScore),
                    Math.Max(0, this.gameState.RedScore),
                    this.gameState.IsOvertime);
                gameManager.Server_StopTicking();

                // Vanilla only hides "BLUE/RED SCORES!" when leaving BlueScore/RedScore.
                // Live goal detection during playback can show the banner without ever
                // entering those phases, so keep the announcement synced to recorded phase.
                this.SyncScoreAnnouncement(phase);
            }
            finally
            {
                IsApplyingReplayGameState = false;
            }
        }

        private void SyncScoreAnnouncement(GamePhase phase)
        {
            UIAnnouncements announcements = GetAnnouncements();
            if (announcements == null)
            {
                return;
            }

            if (phase != GamePhase.BlueScore && phase != GamePhase.RedScore)
            {
                PuckRefs.HideScore(announcements);
                return;
            }

            PlayerTeam team = phase == GamePhase.BlueScore ? PlayerTeam.Blue : PlayerTeam.Red;
            if (this.lastGoalScored != null)
            {
                PlayerTeam goalTeam = ParseEnum(this.lastGoalScored.Team, PlayerTeam.None);
                if (goalTeam == team || goalTeam == PlayerTeam.None)
                {
                    PuckRefs.ShowScore(
                        announcements,
                        team,
                        ResolveReplayPlayer(this.lastGoalScored.Scorer),
                        ResolveReplayPlayer(this.lastGoalScored.Assist),
                        ResolveReplayPlayer(this.lastGoalScored.SecondAssist));
                    return;
                }
            }

            PuckRefs.ShowScore(announcements, team, null, null, null);
        }

        private static void HideScoreAnnouncement()
        {
            UIAnnouncements announcements = GetAnnouncements();
            if (announcements != null)
            {
                PuckRefs.HideScore(announcements);
            }
        }

        private static UIAnnouncements GetAnnouncements()
        {
            UIManager uiManager = PuckRefs.Find<UIManager>();
            return uiManager != null ? uiManager.GetComponent<UIAnnouncements>() : null;
        }

        private static Player ResolveReplayPlayer(PlayerSnapshotPayload snapshot)
        {
            if (snapshot == null)
            {
                return null;
            }

            PlayerManager playerManager = PuckRefs.Find<PlayerManager>();
            return playerManager != null ? PlayerRegistry.GetReplayPlayerByClientId(snapshot.OwnerClientId) : null;
        }

        private void ApplyPlayerStates()
        {
            PlayerManager playerManager = PuckRefs.Find<PlayerManager>();
            if (playerManager == null)
            {
                return;
            }

            foreach (PlayerSnapshotPayload playerState in this.playerStates.Values)
            {
                Player replayPlayer = PlayerRegistry.GetReplayPlayerByClientId(playerState.OwnerClientId);
                if (replayPlayer == null)
                {
                    continue;
                }

                this.ApplyPlayerState(replayPlayer, playerState);
                this.EnsureScoreboardPlayer(playerState.OwnerClientId, replayPlayer);
            }
        }

        private void ApplyPlayerState(Player replayPlayer, PlayerSnapshotPayload playerState)
        {
            PlayerGameState current = replayPlayer.GameState;
            PlayerGameState desired = BuildPlayerGameState(playerState, current);
            PlayerCustomizationState customization = playerState.Customization != null
                ? BuildCustomizationState(playerState.Customization)
                : replayPlayer.CustomizationState;
            // Team/Role writes still go through the replicated game state so body and stick
            // customization re-runs for pads, jersey, and stick skin.
            replayPlayer.Server_ApplyReplayBodySpawn(
                desired,
                customization,
                playerState.Username ?? string.Empty,
                playerState.Number);
            replayPlayer.Server_SetHandedness(ParseEnum(playerState.Handedness, PlayerHandedness.Right));
            replayPlayer.Server_SetPoints(Math.Max(0, playerState.Goals), Math.Max(0, playerState.Assists));
            replayPlayer.Server_SetIsMuted(playerState.IsMuted);
            PuckRefs.SetNetwork(replayPlayer, "steamId", new FixedString32Bytes(playerState.SteamId ?? string.Empty));
            PuckRefs.SetNetwork(replayPlayer, "supporterLevel", playerState.PatreonLevel);
            PuckRefs.SetNetwork(replayPlayer, "adminLevel", playerState.AdminLevel);

            // One ApplyCustomizations pass per new body only. Running it every frame for every
            // replay player was the constant playback cost (texture/text rebinds plus TRL hooks).
            PlayerBody body = replayPlayer.PlayerBody;
            if (body == null || replayPlayer.Team == PlayerTeam.None || replayPlayer.Role == PlayerRole.None)
            {
                return;
            }

            int bodyInstanceId = PuckRefs.ObjectId(body);
            int appliedInstanceId;
            if (this.customizedBodyInstanceIds.TryGetValue(playerState.OwnerClientId, out appliedInstanceId) &&
                appliedInstanceId == bodyInstanceId)
            {
                return;
            }

            this.customizedBodyInstanceIds[playerState.OwnerClientId] = bodyInstanceId;
            body.ApplyCustomizations();
        }

        private void EnsureScoreboardPlayer(ulong originalOwnerClientId, Player replayPlayer)
        {
            UIManager uiManager = PuckRefs.Find<UIManager>();
            if (uiManager == null || uiManager.GetComponent<UIScoreboard>() == null || this.scoreboardPlayers.ContainsKey(originalOwnerClientId))
            {
                return;
            }

            PuckRefs.MarkViewDirty(uiManager.GetComponent<UIScoreboard>());
            this.scoreboardPlayers[originalOwnerClientId] = replayPlayer;
        }

        private void RemoveScoreboardPlayers()
        {
            List<ulong> ownerClientIds = new List<ulong>(this.scoreboardPlayers.Keys);
            foreach (ulong ownerClientId in ownerClientIds)
            {
                this.RemoveScoreboardPlayer(ownerClientId);
            }
        }

        private void RemoveScoreboardPlayer(ulong originalOwnerClientId)
        {
            UIManager uiManager = PuckRefs.Find<UIManager>();
            Player replayPlayer;
            this.scoreboardPlayers.TryGetValue(originalOwnerClientId, out replayPlayer);
            if (replayPlayer == null)
            {
                PlayerManager playerManager = PuckRefs.Find<PlayerManager>();
                replayPlayer = playerManager != null ? PlayerRegistry.GetReplayPlayerByClientId(originalOwnerClientId) : null;
            }

            if (uiManager != null && uiManager.GetComponent<UIScoreboard>() != null && replayPlayer != null)
            {
                PuckRefs.MarkViewDirty(uiManager.GetComponent<UIScoreboard>());
            }

            this.scoreboardPlayers.Remove(originalOwnerClientId);
        }

        public static void RemoveAllReplayPlayersFromScoreboard()
        {
            UIManager uiManager = PuckRefs.Find<UIManager>();
            if (uiManager == null || uiManager.GetComponent<UIScoreboard>() == null || ScoreboardPlayerMapField == null)
            {
                return;
            }

            Dictionary<Player, VisualElement> playerRows = ScoreboardPlayerMapField.GetValue(uiManager.GetComponent<UIScoreboard>()) as Dictionary<Player, VisualElement>;
            if (playerRows == null || playerRows.Count == 0)
            {
                return;
            }

            List<Player> playersToRemove = new List<Player>();
            foreach (KeyValuePair<Player, VisualElement> entry in playerRows)
            {
                if (IsReplayOrDestroyedPlayer(entry.Key))
                {
                    playersToRemove.Add(entry.Key);
                }
            }

            foreach (Player player in playersToRemove)
            {
                VisualElement row;
                if (playerRows.TryGetValue(player, out row) && row != null && row.parent != null)
                {
                    row.parent.Remove(row);
                }

                playerRows.Remove(player);
            }
        }

        public static void RemoveLocalNonReplayPlayerFromScoreboard()
        {
            UIManager uiManager = PuckRefs.Find<UIManager>();
            if (uiManager == null || uiManager.GetComponent<UIScoreboard>() == null || ScoreboardPlayerMapField == null)
            {
                return;
            }

            Dictionary<Player, VisualElement> playerRows = ScoreboardPlayerMapField.GetValue(uiManager.GetComponent<UIScoreboard>()) as Dictionary<Player, VisualElement>;
            if (playerRows == null || playerRows.Count == 0)
            {
                return;
            }

            List<Player> playersToRemove = new List<Player>();
            foreach (KeyValuePair<Player, VisualElement> entry in playerRows)
            {
                if (IsLocalNonReplayPlayer(entry.Key))
                {
                    playersToRemove.Add(entry.Key);
                }
            }

            foreach (Player player in playersToRemove)
            {
                VisualElement row;
                if (playerRows.TryGetValue(player, out row) && row != null && row.parent != null)
                {
                    row.parent.Remove(row);
                }

                playerRows.Remove(player);
            }
        }

        public static void RemoveAllReplayObjectsFromMinimap()
        {
            UIManager uiManager = PuckRefs.Find<UIManager>();
            if (uiManager == null || uiManager.GetComponent<UIMinimap>() == null)
            {
                return;
            }

            RemoveReplayMinimapPlayerBodies(uiManager.GetComponent<UIMinimap>());
            RemoveReplayMinimapSticks(uiManager.GetComponent<UIMinimap>());
            RemoveReplayMinimapPucks(uiManager.GetComponent<UIMinimap>());
        }

        public static void RemoveAllReplayObjectsFromPlayerUsernames()
        {
            UIManager uiManager = PuckRefs.Find<UIManager>();
            if (uiManager == null || uiManager.GetComponent<UIUsernames>() == null || UsernamesPlayerBodyMapField == null)
            {
                return;
            }

            Dictionary<PlayerBody, VisualElement> playerBodyRows = UsernamesPlayerBodyMapField.GetValue(uiManager.GetComponent<UIUsernames>()) as Dictionary<PlayerBody, VisualElement>;
            if (playerBodyRows == null || playerBodyRows.Count == 0)
            {
                return;
            }

            List<PlayerBody> bodiesToRemove = new List<PlayerBody>();
            foreach (KeyValuePair<PlayerBody, VisualElement> entry in playerBodyRows)
            {
                if (IsReplayOrDestroyedPlayerBody(entry.Key))
                {
                    bodiesToRemove.Add(entry.Key);
                }
            }

            foreach (PlayerBody body in bodiesToRemove)
            {
                VisualElement row;
                if (playerBodyRows.TryGetValue(body, out row) && row != null && row.parent != null)
                {
                    row.parent.Remove(row);
                }

                playerBodyRows.Remove(body);
            }
        }

        public static void EnsureReplayObjectsOnMinimap()
        {
            UIManager uiManager = PuckRefs.Find<UIManager>();
            if (uiManager == null || uiManager.GetComponent<UIMinimap>() == null)
            {
                return;
            }

            // Minimap, usernames, and pucks reconcile from PlayerRegistry and PuckRegistry,
            // including replay bodies. Marking dirty is enough to pull the new objects in.
            PuckRefs.MarkViewDirty(uiManager.GetComponent<UIMinimap>());
        }

        private static void ForceMinimapUpdate(UIMinimap minimap)
        {
            if (minimap == null || MinimapUpdateMethod == null)
            {
                return;
            }

            try
            {
                MinimapUpdateMethod.Invoke(minimap, null);
            }
            catch (Exception exception)
            {
                ReplayModLog.Warning("Failed to force replay minimap update: " + exception.Message);
            }
        }

        private static void RemoveReplayMinimapPlayerBodies(UIMinimap minimap)
        {
            if (MinimapPlayerBodyMapField == null)
            {
                return;
            }

            Dictionary<PlayerBody, ValueTuple<VisualElement, VisualElement>> playerBodyRows = MinimapPlayerBodyMapField.GetValue(minimap) as Dictionary<PlayerBody, ValueTuple<VisualElement, VisualElement>>;
            if (playerBodyRows == null || playerBodyRows.Count == 0)
            {
                return;
            }

            List<PlayerBody> bodiesToRemove = new List<PlayerBody>();
            foreach (KeyValuePair<PlayerBody, ValueTuple<VisualElement, VisualElement>> entry in playerBodyRows)
            {
                if (IsReplayOrDestroyedPlayerBody(entry.Key))
                {
                    bodiesToRemove.Add(entry.Key);
                }
            }

            foreach (PlayerBody body in bodiesToRemove)
            {
                ValueTuple<VisualElement, VisualElement> row;
                if (playerBodyRows.TryGetValue(body, out row) && row.Item1 != null && row.Item1.parent != null)
                {
                    row.Item1.parent.Remove(row.Item1);
                }

                playerBodyRows.Remove(body);
            }
        }

        private static void RemoveReplayMinimapSticks(UIMinimap minimap)
        {
            if (MinimapStickMapField == null)
            {
                return;
            }

            Dictionary<Stick, VisualElement> stickRows = MinimapStickMapField.GetValue(minimap) as Dictionary<Stick, VisualElement>;
            if (stickRows == null || stickRows.Count == 0)
            {
                return;
            }

            List<Stick> sticksToRemove = new List<Stick>();
            foreach (KeyValuePair<Stick, VisualElement> entry in stickRows)
            {
                if (entry.Key == null || entry.Key.Player == null || IsReplayOrDestroyedPlayer(entry.Key.Player))
                {
                    sticksToRemove.Add(entry.Key);
                }
            }

            foreach (Stick stick in sticksToRemove)
            {
                VisualElement row;
                if (stickRows.TryGetValue(stick, out row) && row != null && row.parent != null)
                {
                    row.parent.Remove(row);
                }

                stickRows.Remove(stick);
            }
        }

        private static void RemoveReplayMinimapPucks(UIMinimap minimap)
        {
            if (MinimapPuckMapField == null)
            {
                return;
            }

            Dictionary<Puck, VisualElement> puckRows = MinimapPuckMapField.GetValue(minimap) as Dictionary<Puck, VisualElement>;
            if (puckRows == null || puckRows.Count == 0)
            {
                return;
            }

            List<Puck> pucksToRemove = new List<Puck>();
            foreach (KeyValuePair<Puck, VisualElement> entry in puckRows)
            {
                if (IsReplayOrDestroyedPuck(entry.Key))
                {
                    pucksToRemove.Add(entry.Key);
                }
            }

            foreach (Puck puck in pucksToRemove)
            {
                VisualElement row;
                if (puckRows.TryGetValue(puck, out row) && row != null && row.parent != null)
                {
                    row.parent.Remove(row);
                }

                puckRows.Remove(puck);
            }
        }

        private static bool IsReplayOrDestroyedPlayer(Player player)
        {
            if (player == null)
            {
                return true;
            }

            try
            {
                return player.IsReplay;
            }
            catch
            {
                return true;
            }
        }

        private static bool IsLocalNonReplayPlayer(Player player)
        {
            if (player == null)
            {
                return false;
            }

            try
            {
                return player.IsLocalPlayer && (!player.IsReplay);
            }
            catch
            {
                return false;
            }
        }

        private static bool IsReplayOrDestroyedPlayerBody(PlayerBody body)
        {
            if (body == null || body.Player == null)
            {
                return true;
            }

            try
            {
                return body.Player != null && body.Player.IsReplay;
            }
            catch
            {
                return true;
            }
        }

        private static bool IsReplayOrDestroyedPuck(Puck puck)
        {
            if (puck == null)
            {
                return true;
            }

            try
            {
                return puck.IsReplay;
            }
            catch
            {
                return true;
            }
        }

        private void ClearChatMessages()
        {
            ChatManager chatManager = PuckRefs.Find<ChatManager>();
            if (chatManager != null)
            {
                chatManager.ClearChatMessages();
                return;
            }

            if (this.replayChatMessages.Count > 0)
            {
                LegacyEvents.Trigger("Event_OnChatMessagesCleared", null);
            }
        }

        private static PlayerGameState BuildPlayerGameState(PlayerSnapshotPayload player, PlayerGameState current)
        {
            PlayerPhase phase = ParseEnum(player != null ? player.Phase : null, PlayerPhase.Play);
            PlayerTeam team = ParseEnum(player != null ? player.Team : null, PlayerTeam.None);
            PlayerRole role = ParseEnum(player != null ? player.Role : null, PlayerRole.None);
            if (phase == PlayerPhase.None || phase == PlayerPhase.TeamSelect || phase == PlayerPhase.PositionSelect)
            {
                phase = PlayerPhase.Play;
            }

            // A snapshot with Role/Team=None (PositionSelect, pre-faceoff) carries no information.
            // Keep whatever the native ReplayPlayback spawn already set (it uses the body-spawn
            // GameState, which is correct) instead of forcing Attacker and stripping goalie pads.
            if (role == PlayerRole.None)
            {
                role = current.Role != PlayerRole.None ? current.Role : PlayerRole.Attacker;
            }

            if (team == PlayerTeam.None)
            {
                team = current.Team != PlayerTeam.None ? current.Team : PlayerTeam.Spectator;
            }

            return new PlayerGameState
            {
                Phase = phase,
                Team = team,
                Role = role
            };
        }

        private static PlayerCustomizationState BuildCustomizationState(PlayerCustomizationPayload customization)
        {
            return new PlayerCustomizationState
            {
                FlagID = customization.FlagID,
                HeadgearIDBlueAttacker = customization.HeadgearIDBlueAttacker,
                HeadgearIDRedAttacker = customization.HeadgearIDRedAttacker,
                HeadgearIDBlueGoalie = customization.HeadgearIDBlueGoalie,
                HeadgearIDRedGoalie = customization.HeadgearIDRedGoalie,
                MustacheID = customization.MustacheID,
                BeardID = customization.BeardID,
                JerseyIDBlueAttacker = customization.JerseyIDBlueAttacker,
                JerseyIDRedAttacker = customization.JerseyIDRedAttacker,
                JerseyIDBlueGoalie = customization.JerseyIDBlueGoalie,
                JerseyIDRedGoalie = customization.JerseyIDRedGoalie,
                StickSkinIDBlueAttacker = customization.StickSkinIDBlueAttacker,
                StickSkinIDRedAttacker = customization.StickSkinIDRedAttacker,
                StickSkinIDBlueGoalie = customization.StickSkinIDBlueGoalie,
                StickSkinIDRedGoalie = customization.StickSkinIDRedGoalie,
                StickShaftTapeIDBlueAttacker = customization.StickShaftTapeIDBlueAttacker,
                StickShaftTapeIDRedAttacker = customization.StickShaftTapeIDRedAttacker,
                StickShaftTapeIDBlueGoalie = customization.StickShaftTapeIDBlueGoalie,
                StickShaftTapeIDRedGoalie = customization.StickShaftTapeIDRedGoalie,
                StickBladeTapeIDBlueAttacker = customization.StickBladeTapeIDBlueAttacker,
                StickBladeTapeIDRedAttacker = customization.StickBladeTapeIDRedAttacker,
                StickBladeTapeIDBlueGoalie = customization.StickBladeTapeIDBlueGoalie,
                StickBladeTapeIDRedGoalie = customization.StickBladeTapeIDRedGoalie
            };
        }

        private static T ParseEnum<T>(string value, T fallback) where T : struct
        {
            T parsed;
            if (!string.IsNullOrEmpty(value) && Enum.TryParse(value, true, out parsed))
            {
                return parsed;
            }

            return fallback;
        }

        private static T? ParseNullableEnum<T>(string value) where T : struct
        {
            T parsed;
            if (!string.IsNullOrEmpty(value) && Enum.TryParse(value, true, out parsed))
            {
                return parsed;
            }

            return null;
        }

        private static FixedString32Bytes ToFixedString(string value)
        {
            return new FixedString32Bytes(value ?? string.Empty);
        }
    }
}
