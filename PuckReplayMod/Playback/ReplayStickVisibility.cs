using System.Collections.Generic;
using UnityEngine;

namespace PuckReplayMod
{
    /// <summary>
    /// Hides all replay player stick renderers while active (bodies stay visible).
    /// </summary>
    internal sealed class ReplayStickVisibility
    {
        private readonly List<HiddenRenderer> hiddenRenderers = new List<HiddenRenderer>(128);
        private readonly HashSet<int> hiddenRendererIds = new HashSet<int>();

        private bool applied;
        private int lastReplayPlayerCount = -1;

        public bool IsApplied
        {
            get { return this.applied; }
        }

        public void Tick(bool shouldHideSticks)
        {
            if (!shouldHideSticks)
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

            int playerCount = 0;
            foreach (Player player in PlayerRegistry.GetReplayPlayers())
            {
                if (player != null)
                {
                    playerCount++;
                }
            }

            if (!this.applied || playerCount != this.lastReplayPlayerCount)
            {
                this.Restore();
                this.HideAllStickRenderers(playerManager);
                this.applied = true;
                this.lastReplayPlayerCount = playerCount;
                return;
            }

            this.ReassertHidden();
            this.HideAllStickRenderers(playerManager);
        }

        public void Restore()
        {
            if (!this.applied && this.hiddenRenderers.Count == 0)
            {
                this.lastReplayPlayerCount = -1;
                return;
            }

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
            this.lastReplayPlayerCount = -1;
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

        private void HideAllStickRenderers(PlayerManager playerManager)
        {
            foreach (Player player in PlayerRegistry.GetReplayPlayers())
            {
                if (player == null || player.Stick == null || player.Stick.transform == null)
                {
                    continue;
                }

                this.HideRenderersUnder(player.Stick.transform);
            }
        }

        private void HideRenderersUnder(Transform root)
        {
            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer renderer = renderers[i];
                if (renderer == null || !renderer.enabled)
                {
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

        private struct HiddenRenderer
        {
            public Renderer Renderer;
            public int Id;
        }
    }
}
