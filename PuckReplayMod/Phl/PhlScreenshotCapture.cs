using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace PuckReplayMod
{
    internal static class PhlScreenshotCapture
    {
        private const float ViewportMargin = 0.08f;
        private const float MinForwardDot = 0.15f;

        /// <summary>Max camera distance (meters) for a player to be tagged on upload.</summary>
        public const float MaxTagDistanceMeters = 6f;

        /// <summary>Fixed FOV used for PHL photo captures / photo mode.</summary>
        public const float PhotoFieldOfView = ReplayPhotoMode.FieldOfView;

        public static Camera FindActiveReplayCamera()
        {
            Player localPlayer = PlayerRegistry.LocalPlayer;
            if (localPlayer != null &&
                localPlayer.IsSpectatorCameraSpawned &&
                localPlayer.SpectatorCamera != null &&
                localPlayer.SpectatorCamera.UnityCamera != null &&
                localPlayer.SpectatorCamera.UnityCamera.enabled)
            {
                return localPlayer.SpectatorCamera.UnityCamera;
            }

            Camera main = Camera.main;
            if (main != null && main.enabled)
            {
                return main;
            }

            Camera[] cameras = UnityEngine.Object.FindObjectsOfType<Camera>();
            for (int i = 0; i < cameras.Length; i++)
            {
                Camera camera = cameras[i];
                if (camera != null && camera.enabled && camera.gameObject.activeInHierarchy)
                {
                    return camera;
                }
            }

            return null;
        }

        /// <summary>
        /// Tags players visible to the camera. Primary subject (looked-at / POV target) is first.
        /// When <paramref name="closestOnly"/> is true, only the nearest replay player is tagged
        /// (matches the "show only closest player" playback toggle).
        /// </summary>
        public static List<PhlPhotoPlayerTag> CollectPlayersInFrame(
            Camera camera,
            ulong? preferredSubjectClientId,
            PhlPhotoTeamContext teamContext,
            bool closestOnly = false)
        {
            List<PhlPhotoPlayerTag> tags = new List<PhlPhotoPlayerTag>();
            if (camera == null)
            {
                return tags;
            }

            PlayerManager playerManager = PuckRefs.Find<PlayerManager>();
            if (playerManager == null)
            {
                return tags;
            }

            // Replay skaters are excluded unless includeReplay: true.
            List<Player> players = new List<Player>(PlayerRegistry.GetReplayPlayers());
            if (players.Count == 0)
            {
                players = new List<Player>(PlayerRegistry.GetPlayers(true));
            }

            if (closestOnly)
            {
                return CollectClosestPlayerOnly(camera, players, teamContext);
            }

            List<ScoredPlayer> scored = new List<ScoredPlayer>();
            HashSet<ulong> seenClientIds = new HashSet<ulong>();
            Vector3 camPos = camera.transform.position;
            Vector3 camForward = camera.transform.forward;

            for (int i = 0; i < players.Count; i++)
            {
                Player player = players[i];
                if (player == null)
                {
                    continue;
                }

                if (!player.IsReplay)
                {
                    continue;
                }

                if (player.Team == PlayerTeam.None || player.Team == PlayerTeam.Spectator)
                {
                    continue;
                }

                if (!seenClientIds.Add(player.OwnerClientId))
                {
                    continue;
                }

                Transform body = player.PlayerBody != null ? player.PlayerBody.transform : null;
                if (body == null)
                {
                    continue;
                }

                float distance = Vector3.Distance(camPos, body.position);
                if (distance > MaxTagDistanceMeters)
                {
                    continue;
                }

                Vector3 chest = body.position + Vector3.up * 0.95f;
                Vector3 head = body.position + Vector3.up * 1.55f;
                Vector3 hips = body.position + Vector3.up * 0.45f;

                float bestScore;
                if (!TryScorePlayerInView(camera, camPos, camForward, chest, head, hips, out bestScore))
                {
                    // Still allow an explicit POV / camera-target subject even if samples clip,
                    // but only when they are already inside the distance gate above.
                    if (!preferredSubjectClientId.HasValue ||
                        !IsSameReplayClient(preferredSubjectClientId.Value, player.OwnerClientId))
                    {
                        continue;
                    }

                    bestScore = 250f;
                }

                if (preferredSubjectClientId.HasValue &&
                    IsSameReplayClient(preferredSubjectClientId.Value, player.OwnerClientId))
                {
                    bestScore += 1000f;
                }

                // Prefer whoever is closest to frame center / largest on screen.
                Vector3 centerViewport = camera.WorldToViewportPoint(chest);
                if (centerViewport.z > 0f)
                {
                    float centerDist = Vector2.Distance(
                        new Vector2(centerViewport.x, centerViewport.y),
                        new Vector2(0.5f, 0.5f));
                    bestScore += Mathf.Clamp01(1f - centerDist * 2f) * 120f;
                    float depth = Mathf.Max(0.25f, centerViewport.z);
                    bestScore += Mathf.Clamp(8f / depth, 0f, 80f);
                }

                scored.Add(new ScoredPlayer
                {
                    Score = bestScore,
                    Tag = ToTag(player, distance, teamContext)
                });
            }

            scored.Sort(delegate(ScoredPlayer left, ScoredPlayer right)
            {
                return right.Score.CompareTo(left.Score);
            });

            for (int i = 0; i < scored.Count; i++)
            {
                tags.Add(scored[i].Tag);
            }

            return tags;
        }

        private static List<PhlPhotoPlayerTag> CollectClosestPlayerOnly(
            Camera camera,
            List<Player> players,
            PhlPhotoTeamContext teamContext)
        {
            List<PhlPhotoPlayerTag> tags = new List<PhlPhotoPlayerTag>();
            if (camera == null || players == null)
            {
                return tags;
            }

            Vector3 camPos = camera.transform.position;
            Player closest = null;
            float bestDistance = float.MaxValue;

            for (int i = 0; i < players.Count; i++)
            {
                Player player = players[i];
                if (player == null)
                {
                    continue;
                }

                if (!player.IsReplay)
                {
                    continue;
                }

                if (player.Team == PlayerTeam.None || player.Team == PlayerTeam.Spectator)
                {
                    continue;
                }

                Transform body = player.PlayerBody != null ? player.PlayerBody.transform : null;
                if (body == null)
                {
                    continue;
                }

                float distance = Vector3.Distance(camPos, body.position);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    closest = player;
                }
            }

            if (closest == null)
            {
                return tags;
            }

            tags.Add(ToTag(closest, bestDistance, teamContext));
            return tags;
        }

        public static byte[] CapturePngBytesFromCamera(Camera camera)
        {
            if (camera == null)
            {
                throw new InvalidOperationException("No active camera for screenshot.");
            }

            int width = Math.Max(16, Screen.width);
            int height = Math.Max(16, Screen.height);
            RenderTexture renderTexture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            RenderTexture previousTarget = camera.targetTexture;
            RenderTexture previousActive = RenderTexture.active;
            float previousFov = camera.fieldOfView;
            Texture2D texture = null;
            try
            {
                camera.fieldOfView = PhotoFieldOfView;
                camera.targetTexture = renderTexture;
                camera.Render();
                RenderTexture.active = renderTexture;
                texture = new Texture2D(width, height, TextureFormat.RGB24, false);
                texture.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                texture.Apply(false, false);
                byte[] png = ImageConversion.EncodeToPNG(texture);
                if (png == null || png.Length == 0)
                {
                    throw new InvalidOperationException("PNG encode failed.");
                }

                return png;
            }
            finally
            {
                camera.fieldOfView = previousFov;
                camera.targetTexture = previousTarget;
                RenderTexture.active = previousActive;
                if (texture != null)
                {
                    UnityEngine.Object.Destroy(texture);
                }

                renderTexture.Release();
                UnityEngine.Object.Destroy(renderTexture);
            }
        }

        public static string SaveLocalCopy(ReplayStorageService storage, byte[] pngBytes)
        {
            if (storage == null || string.IsNullOrEmpty(storage.RootDirectory) || pngBytes == null)
            {
                return null;
            }

            string directory = Path.Combine(storage.RootDirectory, "Photos");
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, "phl-photo-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + ".png");
            File.WriteAllBytes(path, pngBytes);
            return path;
        }

        private static bool TryScorePlayerInView(
            Camera camera,
            Vector3 camPos,
            Vector3 camForward,
            Vector3 chest,
            Vector3 head,
            Vector3 hips,
            out float score)
        {
            score = 0f;
            bool anyVisible = false;
            Vector3[] samples = new Vector3[] { chest, head, hips };
            for (int i = 0; i < samples.Length; i++)
            {
                Vector3 sample = samples[i];
                Vector3 toSample = sample - camPos;
                if (toSample.sqrMagnitude < 0.01f)
                {
                    continue;
                }

                if (Vector3.Dot(camForward, toSample.normalized) < MinForwardDot)
                {
                    continue;
                }

                Vector3 viewport = camera.WorldToViewportPoint(sample);
                if (viewport.z <= 0.02f)
                {
                    continue;
                }

                if (viewport.x < -ViewportMargin || viewport.x > 1f + ViewportMargin ||
                    viewport.y < -ViewportMargin || viewport.y > 1f + ViewportMargin)
                {
                    continue;
                }

                anyVisible = true;
                float centerDist = Vector2.Distance(new Vector2(viewport.x, viewport.y), new Vector2(0.5f, 0.5f));
                score = Math.Max(score, 40f + Mathf.Clamp01(1f - centerDist) * 60f);
            }

            return anyVisible;
        }

        private static bool IsSameReplayClient(ulong preferredOriginalOrReplayId, ulong playerOwnerClientId)
        {
            if (preferredOriginalOrReplayId == playerOwnerClientId)
            {
                return true;
            }

            const ulong offset = 1337UL;
            if (playerOwnerClientId >= offset && playerOwnerClientId - offset == preferredOriginalOrReplayId)
            {
                return true;
            }

            if (preferredOriginalOrReplayId >= offset && preferredOriginalOrReplayId - offset == playerOwnerClientId)
            {
                return true;
            }

            return false;
        }

        private static PhlPhotoPlayerTag ToTag(Player player, float distanceMeters, PhlPhotoTeamContext teamContext)
        {
            string steamId = string.Empty;
            try
            {
                if (player.SteamId != null)
                {
                    steamId = player.SteamId.ToString();
                }
            }
            catch
            {
            }

            string username = string.Empty;
            try
            {
                if (player.Username != null)
                {
                    username = player.Username.ToString();
                }
            }
            catch
            {
            }

            int number = 0;
            try
            {
                if (player.Number != null)
                {
                    number = player.Number;
                }
            }
            catch
            {
            }

            string side = player.Team.ToString();
            string teamAbbrev = null;
            string teamName = null;
            if (teamContext != null)
            {
                if (player.Team == PlayerTeam.Blue)
                {
                    teamAbbrev = teamContext.BlueAbbrev;
                    teamName = teamContext.BlueTeamName;
                }
                else if (player.Team == PlayerTeam.Red)
                {
                    teamAbbrev = teamContext.RedAbbrev;
                    teamName = teamContext.RedTeamName;
                }
            }

            return new PhlPhotoPlayerTag
            {
                SteamId = steamId,
                Username = username,
                Team = side,
                TeamAbbrev = teamAbbrev,
                TeamName = teamName,
                Number = number,
                DistanceMeters = distanceMeters
            };
        }

        private sealed class ScoredPlayer
        {
            public float Score;
            public PhlPhotoPlayerTag Tag;
        }
    }

    /// <summary>
    /// PHL Blue/Red identity for the replay currently being watched.
    /// </summary>
    internal sealed class PhlPhotoTeamContext
    {
        public string GameId;
        public string BlueAbbrev;
        public string RedAbbrev;
        public string BlueTeamName;
        public string RedTeamName;

        public bool HasAny
        {
            get
            {
                return !string.IsNullOrEmpty(this.GameId) ||
                    !string.IsNullOrEmpty(this.BlueAbbrev) ||
                    !string.IsNullOrEmpty(this.RedAbbrev) ||
                    !string.IsNullOrEmpty(this.BlueTeamName) ||
                    !string.IsNullOrEmpty(this.RedTeamName);
            }
        }

        public static PhlPhotoTeamContext FromLibraryEntry(PhlLibraryEntry entry)
        {
            if (entry == null)
            {
                return null;
            }

            PhlReplayTeamAssignment blue = entry.Blue;
            PhlReplayTeamAssignment red = entry.Red;
            if (blue == null && entry.Teams != null)
            {
                for (int i = 0; i < entry.Teams.Count; i++)
                {
                    PhlReplayTeamAssignment team = entry.Teams[i];
                    if (team != null &&
                        string.Equals(team.Side, "Blue", StringComparison.OrdinalIgnoreCase))
                    {
                        blue = team;
                        break;
                    }
                }
            }

            if (red == null && entry.Teams != null)
            {
                for (int i = 0; i < entry.Teams.Count; i++)
                {
                    PhlReplayTeamAssignment team = entry.Teams[i];
                    if (team != null &&
                        string.Equals(team.Side, "Red", StringComparison.OrdinalIgnoreCase))
                    {
                        red = team;
                        break;
                    }
                }
            }

            PhlPhotoTeamContext context = new PhlPhotoTeamContext
            {
                GameId = entry.GameId,
                BlueAbbrev = blue != null ? blue.Abbrev : entry.BlueAbbrev,
                RedAbbrev = red != null ? red.Abbrev : entry.RedAbbrev,
                BlueTeamName = blue != null ? blue.Name : null,
                RedTeamName = red != null ? red.Name : null
            };

            if (string.IsNullOrEmpty(context.BlueAbbrev) && entry.BlueKit != null)
            {
                context.BlueAbbrev = entry.BlueKit.TeamAbbrev;
            }

            if (string.IsNullOrEmpty(context.RedAbbrev) && entry.RedKit != null)
            {
                context.RedAbbrev = entry.RedKit.TeamAbbrev;
            }

            return context.HasAny ? context : null;
        }
    }
}
