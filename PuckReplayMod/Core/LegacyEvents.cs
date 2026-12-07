using System;
using System.Collections.Generic;

namespace PuckReplayMod
{
    /// <summary>
    /// The B1235 string event bus is gone. Recorders and the replay UI still
    /// speak dictionary messages, so this subscribes to the typed B1572 events
    /// and rebuilds the keys those handlers already read.
    /// </summary>
    internal static class LegacyEvents
    {
        private sealed class Registration
        {
            public string Name;
            public Action<Dictionary<string, object>> Handler;
            public Action Unsubscribe;
        }

        private static readonly List<Registration> Registrations = new List<Registration>();

        public static void Add(string name, Action<Dictionary<string, object>> handler)
        {
            if (string.IsNullOrEmpty(name) || handler == null)
            {
                return;
            }

            Registration registration = new Registration
            {
                Name = name,
                Handler = handler
            };
            registration.Unsubscribe = Subscribe(name, handler);
            Registrations.Add(registration);
        }

        public static void Remove(string name, Action<Dictionary<string, object>> handler)
        {
            for (int i = Registrations.Count - 1; i >= 0; i--)
            {
                Registration registration = Registrations[i];
                if (registration.Name == name && registration.Handler == handler)
                {
                    if (registration.Unsubscribe != null)
                    {
                        registration.Unsubscribe();
                    }

                    Registrations.RemoveAt(i);
                }
            }
        }

        public static void Trigger(string name, Dictionary<string, object> message)
        {
            if (name == "Event_OnChatMessageAdded" && message != null && message.ContainsKey("chatMessage"))
            {
                ChatMessage chatMessage = message["chatMessage"] as ChatMessage;
                if (chatMessage != null)
                {
                    EventManager.Trigger(new ChatMessageAdded(chatMessage));
                }
            }
            else if (name == "Event_OnChatMessagesCleared")
            {
                EventManager.Trigger<ChatMessagesCleared>();
            }
            else if (name == "Event_OnPlayClickPractice")
            {
                EventManager.Trigger<PlayClickTraining>();
            }

            for (int i = 0; i < Registrations.Count; i++)
            {
                Registration registration = Registrations[i];
                if (registration.Name != name)
                {
                    continue;
                }

                try
                {
                    registration.Handler(message ?? new Dictionary<string, object>());
                }
                catch (Exception exception)
                {
                    ReplayModLog.Warning("Legacy event " + name + " failed: " + exception.Message);
                }
            }
        }

        private static Action Subscribe(string name, Action<Dictionary<string, object>> handler)
        {
            switch (name)
            {
                case "Event_Everyone_OnGameStateChanged":
                    return Listen<GameStateChanged>(message => handler(Bag(
                        "oldGameState", message.OldGameState,
                        "newGameState", message.NewGameState)));
                case "Event_Everyone_OnGoalScored":
                    return Listen<GoalScored>(message => handler(Bag(
                        "byTeam", message.ByTeam,
                        "goalPlayer", message.GoalPlayer,
                        "assistPlayer", message.AssistPlayer,
                        "secondAssistPlayer", message.SecondAssistPlayer,
                        "puck", message.Puck)));
                case "Event_Everyone_OnPlayerSpawned":
                    return Listen<PlayerSpawned>(message => handler(Bag("player", message.Player)));
                case "Event_Everyone_OnPlayerDespawned":
                    return Listen<PlayerDespawned>(message => handler(Bag("player", message.Player)));
                case "Event_Everyone_OnPlayerGameStateChanged":
                    return Listen<PlayerGameStateChanged>(message => handler(Bag("player", message.Player)));
                case "Event_Everyone_OnPlayerCustomizationStateChanged":
                    return Listen<PlayerCustomizationStateChanged>(message => handler(Bag("player", message.Player)));
                case "Event_Everyone_OnPlayerHandednessChanged":
                    return Listen<PlayerHandednessChanged>(message => handler(Bag("player", message.Player)));
                case "Event_Everyone_OnPlayerUsernameChanged":
                    return Listen<PlayerUsernameChanged>(message => handler(Bag("player", message.Player)));
                case "Event_Everyone_OnPlayerNumberChanged":
                    return Listen<PlayerNumberChanged>(message => handler(Bag("player", message.Player)));
                case "Event_Everyone_OnPlayerGoalsChanged":
                    return Listen<PlayerGoalsChanged>(message => handler(Bag("player", message.Player)));
                case "Event_Everyone_OnPlayerAssistsChanged":
                    return Listen<PlayerAssistsChanged>(message => handler(Bag("player", message.Player)));
                case "Event_Everyone_OnPlayerPositionChanged":
                    return Listen<PlayerPositionChanged>(message => handler(Bag("player", message.Player)));
                case "Event_Everyone_OnPlayerPatreonLevelChanged":
                    return Listen<PlayerSupporterLevelChanged>(message => handler(Bag("player", message.Player)));
                case "Event_Everyone_OnPlayerAdminLevelChanged":
                    return Listen<PlayerAdminLevelChanged>(message => handler(Bag("player", message.Player)));
                case "Event_Everyone_OnPlayerSteamIdChanged":
                    return Listen<PlayerSteamIdChanged>(message => handler(Bag("player", message.Player)));
                case "Event_Everyone_OnPlayerIsMutedChanged":
                    return Listen<PlayerIsMutedChanged>(message => handler(Bag("player", message.Player)));
                case "Event_Everyone_OnPlayerBodySpawned":
                    return Listen<PlayerBodySpawned>(message => handler(Bag("playerBody", message.PlayerBody)));
                case "Event_Everyone_OnPlayerBodyDespawned":
                    return Listen<PlayerBodyDespawned>(message => handler(Bag("playerBody", message.PlayerBody)));
                case "Event_Everyone_OnStickSpawned":
                    return Listen<StickSpawned>(message => handler(Bag("stick", message.Stick)));
                case "Event_Everyone_OnStickDespawned":
                    return Listen<StickDespawned>(message => handler(Bag("stick", message.Stick)));
                case "Event_Everyone_OnPuckSpawned":
                    return Listen<PuckSpawned>(message => handler(Bag("puck", message.Puck)));
                case "Event_Everyone_OnPuckDespawned":
                    return Listen<PuckDespawned>(message => handler(Bag("puck", message.Puck)));
                case "Event_OnChatMessageAdded":
                    return Listen<ChatMessageAdded>(message => handler(Bag("chatMessage", message.ChatMessage)));
                case "Event_OnClientStarted":
                    return Listen<ClientStarted>(_ => handler(Bag()));
                case "Event_OnClientStopped":
                    return Listen<ClientStopped>(_ => handler(Bag()));
                case "Event_OnMainMenuShow":
                    return Listen<MainMenuShown>(_ => handler(Bag()));
                case "Event_OnMainMenuHide":
                    return Listen<MainMenuHide>(_ => handler(Bag()));
                case "Event_OnMainMenuClickPlay":
                    return Listen<MainMenuClickPlay>(_ => handler(Bag()));
                case "Event_OnPauseMenuClickSelectTeam":
                    return Listen<TeamSelectRequested>(_ => handler(Bag()));
                case "Event_OnPauseMenuClickSelectPosition":
                    return Listen<PositionSelectRequested>(_ => handler(Bag()));
                case "Event_OnPauseMenuClickServerBrowser":
                    return Listen<PauseMenuClickServerBrowser>(_ => handler(Bag()));
                case "Event_OnPauseMenuClickDisconnect":
                    return Listen<DisconnectRequested>(_ => handler(Bag()));
                case "Event_Server_OnServerStarted":
                    return Listen<ServerStarted>(message => handler(Bag("serverConfig", message.ServerConfig)));
                case "Event_Server_OnServerStopped":
                    return Listen<ServerStopped>(_ => handler(Bag()));
                case "Event_Server_OnVoteRemoved":
                    return Listen<VoteEnded>(message => handler(Bag("voteState", message.Vote)));
                default:
                    return null;
            }
        }

        private static Action Listen<T>(Action<T> typed)
        {
            EventManager.Subscribe(typed);
            return () => EventManager.Unsubscribe(typed);
        }

        private static Dictionary<string, object> Bag(params object[] pairs)
        {
            Dictionary<string, object> message = new Dictionary<string, object>();
            for (int i = 0; i + 1 < pairs.Length; i += 2)
            {
                message[(string)pairs[i]] = pairs[i + 1];
            }

            return message;
        }
    }
}
