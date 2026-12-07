using System;
using Unity.Netcode;
using UnityEngine;

namespace PuckReplayMod
{
    internal static class ReplayPlaybackRuntime
    {
        private const int MaxTicksPerFrame = 16;
        private static Puck1235ReplayAdapter adapter;
        private static float tickAccumulator;
        private static int tickRate = 30;
        private static bool interpolateSlowPlayback = true;

        public static ReplayPlayback ControlledPlayer { get; private set; }

        public static bool IsPaused { get; private set; }

        public static float PlaybackSpeed { get; private set; } = 1f;

        public static int LastAppliedTick { get; private set; }

        public static void Attach(ReplayPlayback replayPlayer, Puck1235ReplayAdapter replayAdapter, int recordingTickRate, bool enableSlowPlaybackInterpolation)
        {
            ControlledPlayer = replayPlayer;
            adapter = replayAdapter;
            tickRate = Math.Max(1, recordingTickRate);
            interpolateSlowPlayback = enableSlowPlaybackInterpolation;
            IsPaused = false;
            PlaybackSpeed = 1f;
            LastAppliedTick = replayAdapter != null ? replayAdapter.GetTick(replayPlayer) : 0;
            tickAccumulator = 0f;

            PhysicsManager physicsManager = PuckRefs.Find<PhysicsManager>();
            int physicsTickRate = physicsManager != null ? physicsManager.TickRate : 0;
            ReplayModLog.Info(
                "Replay pose cadence bridge active: recording=" + tickRate +
                " Hz, physics=" + (physicsTickRate > 0 ? physicsTickRate.ToString() : "unknown") +
                " Hz, slowInterpolation=" + interpolateSlowPlayback + ".");
        }

        public static void Detach(ReplayPlayback replayPlayer)
        {
            if (ControlledPlayer != replayPlayer)
            {
                return;
            }

            ControlledPlayer = null;
            adapter = null;
            IsPaused = false;
            PlaybackSpeed = 1f;
            LastAppliedTick = 0;
            tickAccumulator = 0f;
            tickRate = 30;
            interpolateSlowPlayback = true;
        }

        public static void SetPaused(bool paused)
        {
            IsPaused = paused;
            if (paused)
            {
                tickAccumulator = 0f;
            }
        }

        public static void SetPlaybackSpeed(float speed)
        {
            PlaybackSpeed = Mathf.Clamp(speed, 0.1f, 5f);
        }

        public static bool TryUpdateControlledReplay(ReplayPlayback replayPlayer, float deltaTime)
        {
            if (ControlledPlayer != replayPlayer)
            {
                return false;
            }

            if (NetworkManager.Singleton == null || !NetworkManager.Singleton.IsServer || replayPlayer == null || !replayPlayer.IsReplaying || adapter == null)
            {
                return true;
            }

            if (IsPaused)
            {
                return true;
            }

            int maxTick = adapter.LastTick;
            if (LastAppliedTick >= maxTick)
            {
                PauseAtEnd(replayPlayer, maxTick);
                return true;
            }

            tickAccumulator += Mathf.Max(0f, deltaTime) * tickRate * PlaybackSpeed;
            int ticksToRun = Mathf.Min(Mathf.FloorToInt(tickAccumulator), MaxTicksPerFrame);
            if (ticksToRun <= 0)
            {
                DriveCurrentPhysicsPose(replayPlayer);
                return true;
            }

            tickAccumulator -= ticksToRun;
            for (int i = 0; i < ticksToRun; i++)
            {
                int nextTick = LastAppliedTick + 1;
                if (nextTick > maxTick)
                {
                    PauseAtEnd(replayPlayer, maxTick);
                    break;
                }

                if (!adapter.ApplyTick(replayPlayer, nextTick))
                {
                    break;
                }

                LastAppliedTick = nextTick;
                if (LastAppliedTick >= maxTick)
                {
                    PauseAtEnd(replayPlayer, maxTick);
                    break;
                }
            }

            if (!IsPaused)
            {
                DriveCurrentPhysicsPose(replayPlayer);
            }

            return true;
        }

        public static void SetVisibleTick(ReplayPlayback replayPlayer, int tick)
        {
            if (ControlledPlayer != replayPlayer || replayPlayer == null || adapter == null)
            {
                return;
            }

            LastAppliedTick = Mathf.Clamp(tick, 0, adapter.LastTick);
            adapter.SetTick(replayPlayer, LastAppliedTick);
            tickAccumulator = 0f;
        }

        public static void RunImmediateThrough(ReplayPlayback replayPlayer, int targetTick)
        {
            RunImmediateThrough(replayPlayer, targetTick, MaxTicksPerFrame);
        }

        public static void RunImmediateThrough(ReplayPlayback replayPlayer, int targetTick, int maxTicks)
        {
            if (NetworkManager.Singleton == null || !NetworkManager.Singleton.IsServer || replayPlayer == null || !replayPlayer.IsReplaying || adapter == null)
            {
                return;
            }

            int maxTick = adapter.LastTick;
            targetTick = Mathf.Clamp(targetTick, 0, maxTick);
            int guard = 0;
            int guardLimit = Math.Max(1, maxTicks);
            while (LastAppliedTick < targetTick && guard < guardLimit)
            {
                guard++;
                int nextTick = LastAppliedTick + 1;
                if (!adapter.ApplyTick(replayPlayer, nextTick))
                {
                    break;
                }

                LastAppliedTick = nextTick;
            }

            if (LastAppliedTick >= maxTick)
            {
                PauseAtEnd(replayPlayer, maxTick);
                return;
            }

            tickAccumulator = 0f;
        }

        public static int GetVisibleTick(ReplayPlayback replayPlayer)
        {
            if (ControlledPlayer == replayPlayer)
            {
                return LastAppliedTick;
            }

            return replayPlayer != null && adapter != null ? adapter.GetTick(replayPlayer) : 0;
        }

        public static float GetInterpolationFraction(ReplayPlayback replayPlayer)
        {
            if (ControlledPlayer != replayPlayer || replayPlayer == null || IsPaused)
            {
                return 0f;
            }

            return Mathf.Clamp01(tickAccumulator);
        }

        private static void PauseAtEnd(ReplayPlayback replayPlayer, int maxTick)
        {
            LastAppliedTick = Math.Max(0, maxTick);
            if (adapter != null)
            {
                adapter.SetTick(replayPlayer, LastAppliedTick);
            }

            IsPaused = true;
            tickAccumulator = 0f;
        }

        private static void DriveCurrentPhysicsPose(ReplayPlayback replayPlayer)
        {
            if (adapter == null || replayPlayer == null)
            {
                return;
            }

            if (PlaybackSpeed < 0.999f && !interpolateSlowPlayback)
            {
                return;
            }

            adapter.DriveInterpolatedPoses(replayPlayer, LastAppliedTick, tickAccumulator);
        }
    }
}
