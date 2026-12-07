using System;
using UnityEngine;

namespace PuckReplayMod
{
    /// <summary>
    /// While active (Photo mode), force replay sticks back to the base-game skins/tapes
    /// from each player's recorded customization — ignoring TRL personal/team stick reskins.
    /// </summary>
    internal sealed class ReplayVanillaStickOverride
    {
        private const float RefreshIntervalSeconds = 0.5f;

        private bool active;
        private float nextRefreshRealtime;

        public bool IsActive
        {
            get { return this.active; }
        }

        public void SetActive(bool shouldUseVanilla)
        {
            if (this.active == shouldUseVanilla)
            {
                if (shouldUseVanilla)
                {
                    this.ApplyVanillaToReplaySticks();
                }

                return;
            }

            this.active = shouldUseVanilla;
            this.nextRefreshRealtime = 0f;
            if (shouldUseVanilla)
            {
                this.ApplyVanillaToReplaySticks();
            }
            else
            {
                this.RestoreTrlStickReskins();
            }
        }

        public void Tick(bool shouldUseVanilla)
        {
            if (shouldUseVanilla != this.active)
            {
                this.SetActive(shouldUseVanilla);
                return;
            }

            if (!this.active)
            {
                return;
            }

            float now = Time.realtimeSinceStartup;
            if (now < this.nextRefreshRealtime)
            {
                return;
            }

            this.nextRefreshRealtime = now + RefreshIntervalSeconds;
            this.ApplyVanillaToReplaySticks();
        }

        public void Restore()
        {
            this.SetActive(false);
        }

        private void ApplyVanillaToReplaySticks()
        {
            PlayerManager playerManager = PuckRefs.Find<PlayerManager>();
            if (playerManager == null)
            {
                return;
            }

            foreach (Player player in PlayerRegistry.GetReplayPlayers())
            {
                ApplyVanillaStick(player);
            }
        }

        private void RestoreTrlStickReskins()
        {
            PlayerManager playerManager = PuckRefs.Find<PlayerManager>();
            if (playerManager == null)
            {
                return;
            }

            foreach (Player player in PlayerRegistry.GetReplayPlayers())
            {
                if (player == null || player.Stick == null)
                {
                    continue;
                }

                try
                {
                    // Stick.ApplyCustomizations is Harmony-postfixed by TRL to re-apply reskins.
                    player.Stick.ApplyCustomizations();
                }
                catch (Exception exception)
                {
                    ReplayModLog.Warning("Failed to restore TRL stick reskin: " + exception.Message);
                }
            }
        }

        private static void ApplyVanillaStick(Player player)
        {
            if (player == null || player.Stick == null)
            {
                return;
            }

            if (player.Team == PlayerTeam.None || player.Team == PlayerTeam.Spectator ||
                player.Role == PlayerRole.None)
            {
                return;
            }

            try
            {
                // Call Set* directly — do not use ApplyCustomizations, or TRL's postfix
                // will immediately paint custom stick textures back on.
                player.Stick.SetSkinID(player.Loadout.StickSkinID, player.Team);
                player.Stick.SetShaftTapeID(player.Loadout.StickShaftTapeID);
                player.Stick.SetBladeTapeID(player.Loadout.StickBladeTapeID);
            }
            catch (Exception exception)
            {
                ReplayModLog.Warning("Failed to apply vanilla stick skin: " + exception.Message);
            }
        }
    }
}
