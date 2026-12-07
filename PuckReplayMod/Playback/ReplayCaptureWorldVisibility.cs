using System.Collections.Generic;
using UnityEngine;

namespace PuckReplayMod
{
    /// <summary>
    /// While Capture Mode "bodies &amp; sticks only" is on, disables world/prop/puck
    /// renderers so only player bodies and sticks remain visible, and swaps the
    /// procedural skybox (TRL-style material override) for a flat white backdrop.
    /// </summary>
    internal sealed class ReplayCaptureWorldVisibility
    {
        private static readonly Color WhiteBackdrop = Color.white;

        private readonly List<RendererVisibilityState> hiddenRenderers = new List<RendererVisibilityState>(512);
        private readonly HashSet<int> hiddenRendererIds = new HashSet<int>();
        private readonly List<Transform> keepRoots = new List<Transform>(64);
        private readonly List<CameraClearState> cameraStates = new List<CameraClearState>(8);

        private bool applied;
        private int lastKeepRootCount = -1;

        private Material savedSkybox;
        private Material whiteSkyboxInstance;
        private bool skyboxOverrideApplied;

        public bool IsApplied
        {
            get { return this.applied; }
        }

        public void Tick(bool shouldHideWorld, bool keepPuckVisible)
        {
            if (!shouldHideWorld)
            {
                this.Restore();
                return;
            }

            int keepCount = this.CountKeepRoots(keepPuckVisible);
            if (this.applied && keepCount == this.lastKeepRootCount)
            {
                return;
            }

            this.Apply(keepPuckVisible);
            this.lastKeepRootCount = keepCount;
        }

        public void Restore()
        {
            if (!this.applied && this.hiddenRenderers.Count == 0 && !this.skyboxOverrideApplied)
            {
                return;
            }

            for (int i = 0; i < this.hiddenRenderers.Count; i++)
            {
                RendererVisibilityState state = this.hiddenRenderers[i];
                if (state.Renderer != null)
                {
                    state.Renderer.enabled = state.WasEnabled;
                }
            }

            this.hiddenRenderers.Clear();
            this.hiddenRendererIds.Clear();
            this.keepRoots.Clear();
            this.RestoreBackdrop();
            this.applied = false;
            this.lastKeepRootCount = -1;
        }

        private void Apply(bool keepPuckVisible)
        {
            this.Restore();
            this.BuildKeepRoots(keepPuckVisible);
            this.HideNewlyVisibleWorldRenderers(keepPuckVisible);
            this.ApplyWhiteBackdrop();
            this.applied = true;
        }

        private void ApplyWhiteBackdrop()
        {
            this.ApplyWhiteSkybox();
            this.ApplyWhiteCameraClear();
        }

        /// <summary>
        /// Mirrors TRL <c>SkyboxSwapper</c>: clone the live skybox material and tint
        /// ground/sky white so the gray horizon disappears.
        /// </summary>
        private void ApplyWhiteSkybox()
        {
            Material current = RenderSettings.skybox;
            if (current == null)
            {
                return;
            }

            // If TRL (or anything else) replaced our instance, re-clone from the new live material.
            bool lostOverride = this.whiteSkyboxInstance != null && current != this.whiteSkyboxInstance;
            if (this.skyboxOverrideApplied && !lostOverride)
            {
                EnsureWhiteSkyboxProperties(this.whiteSkyboxInstance);
                return;
            }

            if (this.savedSkybox == null || lostOverride)
            {
                // Prefer the pre-override material; if TRL swapped under us, treat current as source.
                if (this.savedSkybox == null)
                {
                    this.savedSkybox = current == this.whiteSkyboxInstance ? null : current;
                }

                if (lostOverride && current != null && current != this.whiteSkyboxInstance)
                {
                    this.savedSkybox = current;
                }
            }

            Material source = this.savedSkybox != null ? this.savedSkybox : current;
            if (source == null)
            {
                return;
            }

            if (this.whiteSkyboxInstance != null)
            {
                Object.Destroy(this.whiteSkyboxInstance);
                this.whiteSkyboxInstance = null;
            }

            this.whiteSkyboxInstance = new Material(source);
            EnsureWhiteSkyboxProperties(this.whiteSkyboxInstance);
            RenderSettings.skybox = this.whiteSkyboxInstance;
            this.skyboxOverrideApplied = true;
        }

        private static void EnsureWhiteSkyboxProperties(Material skybox)
        {
            if (skybox == null)
            {
                return;
            }

            // Procedural skybox properties used by TRL / Unity default sky.
            if (skybox.HasProperty("_GroundColor"))
            {
                skybox.SetColor("_GroundColor", WhiteBackdrop);
            }

            if (skybox.HasProperty("_SkyTint"))
            {
                skybox.SetColor("_SkyTint", WhiteBackdrop);
            }

            if (skybox.HasProperty("_AtmosphereThickness"))
            {
                skybox.SetFloat("_AtmosphereThickness", 0f);
            }

            if (skybox.HasProperty("_Exposure"))
            {
                skybox.SetFloat("_Exposure", 1.3f);
            }

            if (skybox.HasProperty("_SunDisk"))
            {
                skybox.SetFloat("_SunDisk", 0f);
            }

            if (skybox.HasProperty("_SunSize"))
            {
                skybox.SetFloat("_SunSize", 0f);
            }
        }

        private void ApplyWhiteCameraClear()
        {
            Camera[] cameras = Object.FindObjectsOfType<Camera>(true);
            for (int i = 0; i < cameras.Length; i++)
            {
                Camera camera = cameras[i];
                if (camera == null || !camera.enabled || !camera.gameObject.activeInHierarchy)
                {
                    continue;
                }

                // Skip UI / overlay cameras that shouldn't clear the world.
                if (camera.clearFlags == CameraClearFlags.Depth || camera.clearFlags == CameraClearFlags.Nothing)
                {
                    continue;
                }

                int id = PuckRefs.ObjectId(camera);
                bool alreadyTracked = false;
                for (int c = 0; c < this.cameraStates.Count; c++)
                {
                    if (this.cameraStates[c].InstanceId == id)
                    {
                        alreadyTracked = true;
                        break;
                    }
                }

                if (!alreadyTracked)
                {
                    this.cameraStates.Add(new CameraClearState(
                        id,
                        camera,
                        camera.clearFlags,
                        camera.backgroundColor));
                }

                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = WhiteBackdrop;
            }
        }

        private void RestoreBackdrop()
        {
            for (int i = 0; i < this.cameraStates.Count; i++)
            {
                CameraClearState state = this.cameraStates[i];
                if (state.Camera != null)
                {
                    state.Camera.clearFlags = state.ClearFlags;
                    state.Camera.backgroundColor = state.BackgroundColor;
                }
            }

            this.cameraStates.Clear();

            if (this.skyboxOverrideApplied)
            {
                if (this.savedSkybox != null)
                {
                    RenderSettings.skybox = this.savedSkybox;
                }

                if (this.whiteSkyboxInstance != null)
                {
                    Object.Destroy(this.whiteSkyboxInstance);
                    this.whiteSkyboxInstance = null;
                }

                this.savedSkybox = null;
                this.skyboxOverrideApplied = false;
            }
        }

        private void HideNewlyVisibleWorldRenderers(bool keepPuckVisible)
        {
            if (this.keepRoots.Count == 0)
            {
                this.BuildKeepRoots(keepPuckVisible);
            }

            Renderer[] renderers = Object.FindObjectsOfType<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer renderer = renderers[i];
                if (renderer == null || !renderer.enabled)
                {
                    continue;
                }

                if (this.ShouldKeepVisible(renderer))
                {
                    continue;
                }

                int id = PuckRefs.ObjectId(renderer);
                if (!this.hiddenRendererIds.Add(id))
                {
                    continue;
                }

                this.hiddenRenderers.Add(new RendererVisibilityState(renderer, true));
                renderer.enabled = false;
            }
        }

        private int CountKeepRoots(bool keepPuckVisible)
        {
            int count = 0;
            PlayerManager playerManager = PuckRefs.Find<PlayerManager>();
            if (playerManager != null)
            {
                List<Player> players = new List<Player>(PlayerRegistry.GetPlayers(true));
                if (players != null)
                {
                    for (int i = 0; i < players.Count; i++)
                    {
                        Player player = players[i];
                        if (player == null)
                        {
                            continue;
                        }

                        if (player.PlayerBody != null)
                        {
                            count++;
                        }

                        if (player.Stick != null)
                        {
                            count++;
                        }
                    }
                }
            }

            if (keepPuckVisible)
            {
                PuckManager puckManager = PuckRefs.Find<PuckManager>();
                if (puckManager != null)
                {
                    List<Puck> pucks = new List<Puck>(PuckRegistry.GetPucks(true));
                    if (pucks != null)
                    {
                        count += pucks.Count;
                    }
                }
            }

            return count;
        }

        private void BuildKeepRoots(bool keepPuckVisible)
        {
            this.keepRoots.Clear();
            PlayerManager playerManager = PuckRefs.Find<PlayerManager>();
            if (playerManager != null)
            {
                List<Player> players = new List<Player>(PlayerRegistry.GetPlayers(true));
                if (players != null)
                {
                    for (int i = 0; i < players.Count; i++)
                    {
                        Player player = players[i];
                        if (player == null)
                        {
                            continue;
                        }

                        if (player.PlayerBody != null)
                        {
                            this.keepRoots.Add(player.PlayerBody.transform);
                        }

                        if (player.Stick != null)
                        {
                            this.keepRoots.Add(player.Stick.transform);
                        }
                    }
                }
            }

            if (!keepPuckVisible)
            {
                return;
            }

            PuckManager puckManager = PuckRefs.Find<PuckManager>();
            if (puckManager == null)
            {
                return;
            }

            List<Puck> pucks = new List<Puck>(PuckRegistry.GetPucks(true));
            if (pucks == null)
            {
                return;
            }

            for (int i = 0; i < pucks.Count; i++)
            {
                Puck puck = pucks[i];
                if (puck != null)
                {
                    this.keepRoots.Add(puck.transform);
                }
            }
        }

        private bool ShouldKeepVisible(Renderer renderer)
        {
            Transform transform = renderer.transform;
            for (int i = 0; i < this.keepRoots.Count; i++)
            {
                Transform root = this.keepRoots[i];
                if (root != null && (transform == root || transform.IsChildOf(root)))
                {
                    return true;
                }
            }

            return false;
        }

        private struct RendererVisibilityState
        {
            public RendererVisibilityState(Renderer renderer, bool wasEnabled)
            {
                this.Renderer = renderer;
                this.WasEnabled = wasEnabled;
            }

            public Renderer Renderer;
            public bool WasEnabled;
        }

        private struct CameraClearState
        {
            public CameraClearState(int instanceId, Camera camera, CameraClearFlags clearFlags, Color backgroundColor)
            {
                this.InstanceId = instanceId;
                this.Camera = camera;
                this.ClearFlags = clearFlags;
                this.BackgroundColor = backgroundColor;
            }

            public int InstanceId;
            public Camera Camera;
            public CameraClearFlags ClearFlags;
            public Color BackgroundColor;
        }
    }
}
