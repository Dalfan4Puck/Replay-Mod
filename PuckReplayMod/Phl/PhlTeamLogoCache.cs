using System;
using System.Collections.Generic;
using System.Net;
using UnityEngine;
using UnityEngine.UIElements;

namespace PuckReplayMod
{
    /// <summary>
    /// Downloads team logo PNGs for library rows. Never pulls jersey kits.
    /// </summary>
    internal sealed class PhlTeamLogoCache
    {
        private readonly object gate = new object();
        private readonly Dictionary<string, Texture2D> textures = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, List<VisualElement>> waiters = new Dictionary<string, List<VisualElement>>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> inFlight = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> failed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Queue<Action> mainThreadActions = new Queue<Action>();
        private bool disposed;

        public void Dispose()
        {
            this.disposed = true;
            lock (this.gate)
            {
                this.mainThreadActions.Clear();
                this.inFlight.Clear();
                this.textures.Clear();
            }
        }

        public void Tick()
        {
            while (true)
            {
                Action action = null;
                lock (this.gate)
                {
                    if (this.mainThreadActions.Count == 0)
                    {
                        break;
                    }

                    action = this.mainThreadActions.Dequeue();
                }

                try
                {
                    action();
                }
                catch (Exception exception)
                {
                    ReplayModLog.Warning("PHL logo callback failed: " + exception.Message);
                }
            }
        }

        public void Bind(VisualElement target, string url)
        {
            if (target == null)
            {
                return;
            }

            url = NormalizeLogoUrl(url);
            if (string.IsNullOrEmpty(url))
            {
                target.style.display = DisplayStyle.None;
                return;
            }

            target.userData = new PhlLogoBindState(this, url);
            if (!target.ClassListContains("phl-logo-bound"))
            {
                target.AddToClassList("phl-logo-bound");
                target.RegisterCallback<AttachToPanelEvent>(OnLogoAttachedToPanel);
            }

            Texture2D existing;
            lock (this.gate)
            {
                if (this.failed.Contains(url))
                {
                    target.style.display = DisplayStyle.None;
                    return;
                }

                if (this.textures.TryGetValue(url, out existing) && existing != null)
                {
                    Apply(target, existing);
                    return;
                }
            }

            target.style.display = DisplayStyle.Flex;
            bool startDownload = false;
            lock (this.gate)
            {
                if (this.disposed || this.failed.Contains(url))
                {
                    target.style.display = DisplayStyle.None;
                    return;
                }

                List<VisualElement> pending;
                if (!this.waiters.TryGetValue(url, out pending))
                {
                    pending = new List<VisualElement>();
                    this.waiters[url] = pending;
                }

                pending.Add(target);
                if (!this.inFlight.Contains(url))
                {
                    this.inFlight.Add(url);
                    startDownload = true;
                }
            }

            if (startDownload)
            {
                this.BeginDownload(url);
            }
        }

        private void BeginDownload(string url)
        {

            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                byte[] bytes = null;
                try
                {
                    HttpWebRequest request = (HttpWebRequest)WebRequest.Create(url);
                    request.Method = "GET";
                    request.Proxy = null;
                    request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                    request.UserAgent = "PuckReplayMod/" + ReplayModConstants.ModVersion;
                    request.Timeout = 15000;
                    request.ReadWriteTimeout = 15000;
                    using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
                    using (System.IO.Stream stream = response.GetResponseStream())
                    using (System.IO.MemoryStream buffer = new System.IO.MemoryStream())
                    {
                        if (stream != null)
                        {
                            byte[] chunk = new byte[16 * 1024];
                            int read;
                            while ((read = stream.Read(chunk, 0, chunk.Length)) > 0)
                            {
                                buffer.Write(chunk, 0, read);
                            }
                        }

                        bytes = buffer.ToArray();
                    }
                }
                catch (Exception exception)
                {
                    bytes = null;
                    ReplayModLog.Warning("PHL logo download failed for " + url + ": " + exception.Message);
                }

                this.Post(delegate
                {
                    List<VisualElement> targets;
                    lock (this.gate)
                    {
                        this.inFlight.Remove(url);
                        if (this.waiters.TryGetValue(url, out targets))
                        {
                            this.waiters.Remove(url);
                        }
                    }

                    if (bytes == null || bytes.Length < 8)
                    {
                        lock (this.gate)
                        {
                            this.failed.Add(url);
                        }

                        HideAll(targets);
                        return;
                    }

                    Texture2D texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    if (!texture.LoadImage(bytes))
                    {
                        UnityEngine.Object.Destroy(texture);
                        lock (this.gate)
                        {
                            this.failed.Add(url);
                        }

                        ReplayModLog.Warning(
                            "PHL logo decode failed for " + url +
                            " (" + bytes.Length + " bytes, expected PNG/JPEG).");
                        HideAll(targets);
                        return;
                    }

                    texture.wrapMode = TextureWrapMode.Clamp;
                    texture.filterMode = FilterMode.Bilinear;
                    lock (this.gate)
                    {
                        this.textures[url] = texture;
                    }

                    if (targets == null)
                    {
                        return;
                    }

                    for (int i = 0; i < targets.Count; i++)
                    {
                        ApplyIfAttached(targets[i], texture);
                    }
                });
            });
        }

        public static string NormalizeLogoUrl(string raw)
        {
            if (string.IsNullOrEmpty(raw))
            {
                return null;
            }

            string url = raw.Trim();
            if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                string path = url.StartsWith("/") ? url : "/" + url;
                url = ReplayModConstants.PhlApiBaseUrl.TrimEnd('/') + path;
            }

            // Thumb endpoints serve WebP bytes with a .png name; Unity LoadImage needs real PNG.
            const string thumbMarker = "/teamlogo-thumb/";
            int thumbIndex = url.IndexOf(thumbMarker, StringComparison.OrdinalIgnoreCase);
            if (thumbIndex >= 0)
            {
                int pathStart = url.IndexOf('/', thumbIndex + thumbMarker.Length);
                if (pathStart > thumbIndex)
                {
                    url = url.Substring(0, thumbIndex) + "/teamlogo/" + url.Substring(pathStart + 1);
                }
            }

            return url;
        }

        private static void OnLogoAttachedToPanel(AttachToPanelEvent evt)
        {
            VisualElement target = evt.target as VisualElement;
            PhlLogoBindState state = target != null ? target.userData as PhlLogoBindState : null;
            if (state == null || state.Cache == null || string.IsNullOrEmpty(state.Url))
            {
                return;
            }

            Texture2D texture;
            lock (state.Cache.gate)
            {
                if (!state.Cache.textures.TryGetValue(state.Url, out texture) || texture == null)
                {
                    return;
                }
            }

            Apply(target, texture);
        }

        private static void ApplyIfAttached(VisualElement target, Texture2D texture)
        {
            if (target != null && target.panel != null)
            {
                Apply(target, texture);
            }
        }

        private void Post(Action action)
        {
            if (action == null || this.disposed)
            {
                return;
            }

            lock (this.gate)
            {
                if (this.disposed)
                {
                    return;
                }

                this.mainThreadActions.Enqueue(action);
            }
        }

        private static void HideAll(List<VisualElement> targets)
        {
            if (targets == null)
            {
                return;
            }

            for (int i = 0; i < targets.Count; i++)
            {
                if (targets[i] != null && targets[i].panel != null)
                {
                    targets[i].style.display = DisplayStyle.None;
                }
            }
        }

        private static void Apply(VisualElement target, Texture2D texture)
        {
            target.style.display = DisplayStyle.Flex;
            target.style.backgroundImage = new StyleBackground(texture);
            target.style.backgroundSize = new BackgroundSize(BackgroundSizeType.Contain);
        }

        private sealed class PhlLogoBindState
        {
            public readonly PhlTeamLogoCache Cache;
            public readonly string Url;

            public PhlLogoBindState(PhlTeamLogoCache cache, string url)
            {
                this.Cache = cache;
                this.Url = url;
            }
        }
    }
}
