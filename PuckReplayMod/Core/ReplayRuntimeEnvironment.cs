using Unity.Netcode;
using UnityEngine;

namespace PuckReplayMod
{
    public enum ReplayRuntimeMode
    {
        Client,
        DedicatedServer
    }

    public static class ReplayRuntimeEnvironment
    {
        public static ReplayRuntimeMode DetectMode()
        {
            return ApplicationManager.IsDedicatedGameServer
                ? ReplayRuntimeMode.DedicatedServer
                : ReplayRuntimeMode.Client;
        }

        public static bool IsAuthoritativeServerListening()
        {
            NetworkManager networkManager = NetworkManager.Singleton;
            return networkManager != null && networkManager.IsServer && networkManager.IsListening;
        }

        public static string Describe()
        {
            return "mode=" + DetectMode() +
                ", isDedicatedGameServer=" + ApplicationManager.IsDedicatedGameServer +
                ", isBatchMode=" + Application.isBatchMode +
                ", " + DescribeNetwork();
        }

        public static string DescribeNetwork()
        {
            NetworkManager networkManager = NetworkManager.Singleton;
            if (networkManager == null)
            {
                return "networkManager=null";
            }

            string connectedClientCount = "unknown";
            if (networkManager.ConnectedClientsList != null)
            {
                connectedClientCount = networkManager.ConnectedClientsList.Count.ToString();
            }

            return "isListening=" + networkManager.IsListening +
                ", isServer=" + networkManager.IsServer +
                ", isClient=" + networkManager.IsClient +
                ", isHost=" + networkManager.IsHost +
                ", connectedClients=" + connectedClientCount;
        }
    }
}
