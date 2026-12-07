using System.Collections.Generic;
using UnityEngine;

namespace PuckReplayMod
{
    /// <summary>
    /// While active during replay playback, hides every replay player except the one
    /// closest to the active spectator/replay camera (body + stick renderers).
    /// </summary>
    internal sealed class ReplayClosestPlayerVisibility
    {
        private readonly List<HiddenRenderer> hiddenRenderers = new List<HiddenRenderer>(256);
        private readonly HashSet<int> hiddenRendererIds = new HashSet<int>();

        private bool applied;
        private ulong? focusedClientId;
        private int lastReplayPlayerCount = -1;

        public bool IsApplied
        {
            get { return this.applied; }
        }

        public void Tick(bool shouldFocusClosest)
        {
            if (!shouldFocusClosest)
            {
                this.Restore();
                return;
            }

            Camera camera = PhlScreenshotCapture.FindActiveReplayCamera();
            if (camera == null)
            {
                this.Restore();
                return;
            }

            PlayerManager playerManager = PuckRefs.Find<PlayerManager>();
            if (playerManager == null)
            {
                this.Restore();
                return;
            }

            Player closest;
            int playerCount;
            if (!TryFindClosestReplayPlayer(playerManager, camera.transform.position, out closest, out playerCount) ||
                closest == null)
            {
                this.Restore();
                return;
            }

            ulong focusId = closest.OwnerClientId;
            bool rosterChanged = playerCount != this.lastReplayPlayerCount;
            bool focusChanged = !this.focusedClientId.HasValue || this.focusedClientId.Value != focusId;

            if (!this.applied || focusChanged || rosterChanged)
            {
                this.ApplyFull(playerManager, focusId);
                this.lastReplayPlayerCount = playerCount;
                return;
            }

            // Every frame while active:
            // - re-disable anything TRL/jersey refresh re-enabled
            // - hide newly spawned enabled meshes on non-focused players
            this.ReassertHidden();
            this.HideNonFocusedPlayers(playerManager, focusId);
        }

        /// <summary>
        /// Re-hide after jersey/TRL refresh without clearing the focus mode.
        /// </summary>
        public void RefreshIfApplied()
        {
            if (!this.applied || !this.focusedClientId.HasValue)
            {
                return;
            }

            PlayerManager playerManager = PuckRefs.Find<PlayerManager>();
            if (playerManager == null)
            {
                return;
            }

            this.ReassertHidden();
            this.HideNonFocusedPlayers(playerManager, this.focusedClientId.Value);
        }

        public void Restore()
        {
            if (!this.applied && this.hiddenRenderers.Count == 0)
            {
                this.focusedClientId = null;
                this.lastReplayPlayerCount = -1;
                return;
            }

            // We only ever hide renderers that were enabled, so always turn them back on.
            // Restoring a captured WasEnabled=false left heads/helmets permanently off after
            // jersey swaps that briefly disable those meshes mid-hide.
            for (int i = 0; i < this.hiddenRenderers.Count; i++)
            {
                Renderer renderer = this.hiddenRenderers[i].Renderer;
                if (renderer != null)
                {
                    renderer.enabled = true;
                }
            }

            this.hiddenRenderers.Clear();
            this.hiddenRendererIds.Clear();
            this.applied = false;
            this.focusedClientId = null;
            this.lastReplayPlayerCount = -1;
        }

        private void ApplyFull(PlayerManager playerManager, ulong focusClientId)
        {
            this.Restore();
            this.HideNonFocusedPlayers(playerManager, focusClientId);
            this.applied = true;
            this.focusedClientId = focusClientId;
        }

        private void ReassertHidden()
        {
            for (int i = this.hiddenRenderers.Count - 1; i >= 0; i--)
            {
                HiddenRenderer entry = this.hiddenRenderers[i];
                if (entry.Renderer == null)
                {
                    this.hiddenRendererIds.Remove(entry.Id);
                    this.hiddenRenderers.RemoveAt(i);
                    continue;
                }

                if (entry.Renderer.enabled)
                {
                    entry.Renderer.enabled = false;
                }
            }
        }

        private void HideNonFocusedPlayers(PlayerManager playerManager, ulong focusClientId)
        {
            foreach (Player player in PlayerRegistry.GetReplayPlayers())
            {
                if (player == null || player.OwnerClientId == focusClientId)
                {
                    continue;
                }

                this.HidePlayerRenderers(player);
            }
        }

        private void HidePlayerRenderers(Player player)
        {
            if (player.PlayerBody != null)
            {
                this.HideRenderersUnder(player.PlayerBody.transform);
            }

            if (player.Stick != null)
            {
                this.HideRenderersUnder(player.Stick.transform);
            }
        }

        private void HideRenderersUnder(Transform root)
        {
            if (root == null)
            {
                return;
            }

            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer renderer = renderers[i];
                if (renderer == null || !renderer.enabled)
                {
                    // Skip already-disabled meshes (TRL may briefly disable heads/helmets
                    // while swapping). Tracking those as "ours" permanently restores them off.
                    continue;
                }

                int id = PuckRefs.ObjectId(renderer);
                if (!this.hiddenRendererIds.Add(id))
                {
                    continue;
                }

                this.hiddenRenderers.Add(new HiddenRenderer
                {
                    Renderer = renderer,
                    Id = id
                });
                renderer.enabled = false;
            }
        }

        private static bool TryFindClosestReplayPlayer(
            PlayerManager playerManager,
            Vector3 cameraPosition,
            out Player closest,
            out int playerCount)
        {
            closest = null;
            playerCount = 0;
            float bestDistanceSqr = float.MaxValue;

            foreach (Player player in PlayerRegistry.GetReplayPlayers())
            {
                if (player == null)
                {
                    continue;
                }

                playerCount++;
                Vector3 position;
                if (!TryGetPlayerPosition(player, out position))
                {
                    continue;
                }

                float distanceSqr = (position - cameraPosition).sqrMagnitude;
                if (distanceSqr < bestDistanceSqr)
                {
                    bestDistanceSqr = distanceSqr;
                    closest = player;
                }
            }

            return closest != null;
        }

        private static bool TryGetPlayerPosition(Player player, out Vector3 position)
        {
            if (player.PlayerBody != null)
            {
                position = player.PlayerBody.transform.position;
                return true;
            }

            if (player.transform != null)
            {
                position = player.transform.position;
                return true;
            }

            position = Vector3.zero;
            return false;
        }

        private struct HiddenRenderer
        {
            public Renderer Renderer;
            public int Id;
        }
    }
}
