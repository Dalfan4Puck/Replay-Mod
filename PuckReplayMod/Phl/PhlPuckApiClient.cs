using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using Newtonsoft.Json;

namespace PuckReplayMod
{
    internal sealed class PhlPuckApiClient
    {
        private readonly string baseUrl;
        private readonly CookieContainer cookies = new CookieContainer();

        static PhlPuckApiClient()
        {
            try
            {
                ServicePointManager.Expect100Continue = false;
                ServicePointManager.UseNagleAlgorithm = false;
                ServicePointManager.DefaultConnectionLimit = Math.Max(ServicePointManager.DefaultConnectionLimit, 16);
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            }
            catch
            {
            }
        }

        public PhlPuckApiClient(string baseUrl)
        {
            this.baseUrl = (baseUrl ?? ReplayModConstants.PhlApiBaseUrl).TrimEnd('/');
        }

        public void ClearCookies()
        {
            Uri baseUri = new Uri(this.baseUrl + "/");
            try
            {
                CookieCollection existing = this.cookies.GetCookies(baseUri);
                if (existing == null)
                {
                    return;
                }

                foreach (Cookie cookie in existing)
                {
                    cookie.Expired = true;
                }
            }
            catch
            {
            }
        }

        public PhlAuthResponse Authenticate(string ticket)
        {
            this.ClearCookies();
            string body = JsonConvert.SerializeObject(new { ticket = ticket });
            PhlAuthResponse auth = this.SendJson<PhlAuthResponse>("POST", "/api/puck/auth", body, null);
            try
            {
                CookieCollection jar = this.cookies.GetCookies(new Uri(this.baseUrl + "/"));
                int count = jar != null ? jar.Count : 0;
                ReplayModLog.Info("PHL auth cookies retained: " + count + ".");
            }
            catch
            {
            }

            return auth;
        }

        public PhlMeResponse GetMe(string bearerToken)
        {
            return this.SendJson<PhlMeResponse>("GET", "/api/puck/me", null, bearerToken);
        }

        public PhlResolveResponse ResolveReplay(string replayId, string bearerToken, string division = null)
        {
            string query = "replayId=" + Uri.EscapeDataString(replayId ?? string.Empty) + "&viewer=3d";
            if (!string.IsNullOrEmpty(division))
            {
                query += "&division=" + Uri.EscapeDataString(division);
            }

            // Primary: puck mod API. Fallback: PuckGuru resolve (same gate the website uses).
            PhlResolveResponse primary = this.SendJson<PhlResolveResponse>(
                "GET",
                "/api/puck/replay/resolve?" + query,
                null,
                bearerToken);
            if (primary != null && !string.IsNullOrEmpty(primary.Url))
            {
                return primary;
            }

            string primaryError = primary != null ? primary.Error : null;
            if (!string.IsNullOrEmpty(primaryError) &&
                !string.Equals(primaryError, "login_required", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(primaryError, "auth_required", StringComparison.OrdinalIgnoreCase))
            {
                return primary;
            }

            PhlResolveResponse fallback = this.TrySendJson<PhlResolveResponse>(
                "GET",
                "/puckguru/api/replay/resolve?" + query,
                null,
                bearerToken);
            if (fallback != null && !string.IsNullOrEmpty(fallback.Url))
            {
                return fallback;
            }

            return primary ?? fallback;
        }

        /// <summary>
        /// Fast library catalog. Prefers GET /api/puck/replays/catalog (schedule + logos only).
        /// Falls back to legacy /replays/{division}/manifest.json when the new route is absent.
        /// </summary>
        public PhlDivisionManifest GetDivisionCatalog(string division, string bearerToken, int limit, int offset)
        {
            return this.GetDivisionCatalog(division, bearerToken, limit, offset, 0);
        }

        public PhlDivisionManifest GetDivisionCatalog(string division, string bearerToken, int limit, int offset, int season)
        {
            string query = string.Empty;
            if (limit > 0)
            {
                query += "&limit=" + limit.ToString();
            }

            if (offset > 0)
            {
                query += "&offset=" + offset.ToString();
            }

            if (season > 0)
            {
                query += "&season=" + season.ToString();
            }

            string fastPath = "/api/puck/replays/catalog?division=" +
                Uri.EscapeDataString(division ?? string.Empty) + query;
            PhlDivisionManifest fast = this.TrySendJson<PhlDivisionManifest>("GET", fastPath, null, bearerToken, 30000);
            if (fast != null && fast.Files != null)
            {
                return fast;
            }

            string legacyPath = "/replays/" + Uri.EscapeDataString(division ?? string.Empty) + "/manifest.json";
            if (!string.IsNullOrEmpty(query))
            {
                legacyPath += "?" + query.TrimStart('&');
            }

            return this.SendJson<PhlDivisionManifest>("GET", legacyPath, null, bearerToken, 60000);
        }

        /// <summary>
        /// Legacy manifest includes per-file download paths that the fast catalog omits.
        /// </summary>
        public PhlDivisionManifest GetLegacyDivisionManifest(string division, string bearerToken)
        {
            string legacyPath = "/replays/" + Uri.EscapeDataString(division ?? string.Empty) + "/manifest.json";
            return this.TrySendJson<PhlDivisionManifest>("GET", legacyPath, null, bearerToken, 60000);
        }

        public PhlDivisionManifest GetDivisionManifest(string division, string bearerToken)
        {
            return this.GetDivisionCatalog(division, bearerToken, 0, 0);
        }

        public PhlDivisionManifest GetDivisionManifest(string division, string bearerToken, int limit, int offset)
        {
            return this.GetDivisionCatalog(division, bearerToken, limit, offset);
        }

        /// <summary>
        /// Replay-scoped jersey kits + downloadable assets.
        /// Same Bearer gate as resolve. PUG: free Steam sign-in. League (D1/D2/D3): Premium after login.
        /// </summary>
        public PhlReplayJerseysResponse GetReplayJerseys(string replayId, string bearerToken)
        {
            string path = "/api/puck/replay/jerseys?replayId=" + Uri.EscapeDataString(replayId ?? string.Empty);
            return this.TrySendJson<PhlReplayJerseysResponse>("GET", path, null, bearerToken);
        }

        /// <summary>Public team-kit catalog. Prefer ?division=D1&amp;season=5 for seated S5 teams + logos.</summary>
        public PhlTeamKitsResponse GetTeamKitsByDivision(string division)
        {
            return this.GetTeamKitsByDivision(division, 0);
        }

        public PhlTeamKitsResponse GetTeamKitsByDivision(string division, int season)
        {
            string path = "/api/team-kits?division=" + Uri.EscapeDataString(division ?? string.Empty);
            if (season > 0)
            {
                path += "&season=" + season.ToString();
            }

            return this.TrySendJson<PhlTeamKitsResponse>("GET", path, null, null);
        }

        public PhlTeamKitsResponse GetTeamKitsByLeague(string league, int season)
        {
            string path = "/api/team-kits?league=" + Uri.EscapeDataString(league ?? string.Empty) +
                "&season=" + season.ToString();
            return this.TrySendJson<PhlTeamKitsResponse>("GET", path, null, null);
        }

        public PhlReskinSyncManifest GetReskinSyncManifest()
        {
            return this.TrySendJson<PhlReskinSyncManifest>("GET", "/api/reskin-sync/manifest", null, null);
        }

        /// <summary>
        /// Uploads a PNG screenshot for https://phlstats.com/photos.
        /// Server contract (Bearer Steam session from POST /api/puck/auth):
        /// POST /api/puck/photos multipart/form-data
        ///   image (file, image/png)
        ///   players (JSON array of { steamId, username, team, teamAbbrev?, teamName?, number, distanceMeters? })
        ///   source ("replay_mod")
        ///   replayTick (optional int)
        ///   tagDistanceMeters (optional float — max distance used when tagging)
        ///   gameID (optional string — PHL gameID when the replay came from the cloud library)
        /// Response: { ok, photoId?, url?, error? }
        /// </summary>
        public PhlPhotoUploadResponse UploadPhoto(
            byte[] pngBytes,
            IList<PhlPhotoPlayerTag> players,
            int? replayTick,
            float? tagDistanceMeters,
            string gameId,
            string bearerToken)
        {
            if (pngBytes == null || pngBytes.Length == 0)
            {
                throw new InvalidOperationException("Screenshot is empty.");
            }

            if (string.IsNullOrEmpty(bearerToken))
            {
                throw new InvalidOperationException("auth_required");
            }

            string boundary = "----PuckReplayMod" + DateTime.UtcNow.Ticks.ToString("x");
            string playersJson = JsonConvert.SerializeObject(players ?? new List<PhlPhotoPlayerTag>());

            using (MemoryStream body = new MemoryStream())
            {
                WriteMultipartFile(body, boundary, "image", "screenshot.png", "image/png", pngBytes);
                WriteMultipartField(body, boundary, "players", playersJson);
                WriteMultipartField(body, boundary, "source", "replay_mod");
                if (replayTick.HasValue)
                {
                    WriteMultipartField(body, boundary, "replayTick", replayTick.Value.ToString());
                }

                if (tagDistanceMeters.HasValue)
                {
                    WriteMultipartField(
                        body,
                        boundary,
                        "tagDistanceMeters",
                        tagDistanceMeters.Value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
                }

                if (!string.IsNullOrEmpty(gameId))
                {
                    WriteMultipartField(body, boundary, "gameID", gameId);
                }

                byte[] footer = Encoding.UTF8.GetBytes("--" + boundary + "--\r\n");
                body.Write(footer, 0, footer.Length);

                byte[] payload = body.ToArray();
                HttpWebRequest request = (HttpWebRequest)WebRequest.Create(this.baseUrl + ReplayModConstants.PhlPhotosUploadPath);
                request.Method = "POST";
                request.Proxy = null;
                request.CookieContainer = this.cookies;
                request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                request.UserAgent = "PuckReplayMod/" + ReplayModConstants.ModVersion;
                request.Accept = "application/json";
                request.ContentType = "multipart/form-data; boundary=" + boundary;
                request.ContentLength = payload.Length;
                request.Timeout = 120000;
                request.ReadWriteTimeout = 120000;
                request.Headers[HttpRequestHeader.Authorization] = "Bearer " + bearerToken;

                using (Stream requestStream = request.GetRequestStream())
                {
                    requestStream.Write(payload, 0, payload.Length);
                }

                try
                {
                    using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
                    using (StreamReader reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
                    {
                        string text = reader.ReadToEnd();
                        PhlPhotoUploadResponse parsed = JsonConvert.DeserializeObject<PhlPhotoUploadResponse>(text);
                        return parsed ?? new PhlPhotoUploadResponse { Ok = false, Error = "empty_response" };
                    }
                }
                catch (WebException webException)
                {
                    HttpWebResponse errorResponse = webException.Response as HttpWebResponse;
                    if (errorResponse == null)
                    {
                        throw;
                    }

                    string text;
                    using (StreamReader reader = new StreamReader(errorResponse.GetResponseStream(), Encoding.UTF8))
                    {
                        text = reader.ReadToEnd();
                    }

                    PhlPhotoUploadResponse parsed = null;
                    try
                    {
                        parsed = JsonConvert.DeserializeObject<PhlPhotoUploadResponse>(text);
                    }
                    catch
                    {
                    }

                    if (parsed != null)
                    {
                        return parsed;
                    }

                    return new PhlPhotoUploadResponse
                    {
                        Ok = false,
                        Error = "HTTP " + (int)errorResponse.StatusCode + ": " + text
                    };
                }
            }
        }

        public void DownloadToFile(string absoluteOrRelativeUrl, string destinationPath, string bearerToken, Action<long, long> progress)
        {
            this.DownloadToFile(absoluteOrRelativeUrl, destinationPath, bearerToken, CancellationToken.None, progress);
        }

        public void DownloadToFile(
            string absoluteOrRelativeUrl,
            string destinationPath,
            string bearerToken,
            CancellationToken cancellationToken,
            Action<long, long> progress)
        {
            if (string.IsNullOrEmpty(absoluteOrRelativeUrl))
            {
                throw new InvalidOperationException("Download URL is empty.");
            }

            cancellationToken.ThrowIfCancellationRequested();

            Uri uri = absoluteOrRelativeUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                ? new Uri(absoluteOrRelativeUrl)
                : new Uri(this.baseUrl + (absoluteOrRelativeUrl.StartsWith("/") ? absoluteOrRelativeUrl : "/" + absoluteOrRelativeUrl));

            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(uri);
            request.Method = "GET";
            request.Proxy = null;
            request.CookieContainer = this.cookies;
            request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            request.UserAgent = "PuckReplayMod/" + ReplayModConstants.ModVersion;
            request.Accept = "*/*";
            request.Timeout = 45000;
            request.ReadWriteTimeout = 45000;
            if (!string.IsNullOrEmpty(bearerToken) && IsSameOrigin(uri))
            {
                request.Headers[HttpRequestHeader.Authorization] = "Bearer " + bearerToken;
            }

            using (cancellationToken.Register(delegate
            {
                try
                {
                    request.Abort();
                }
                catch
                {
                }
            }))
            using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
            using (Stream responseStream = response.GetResponseStream())
            {
                if (responseStream == null)
                {
                    throw new InvalidOperationException("Empty download response.");
                }

                long total = response.ContentLength;
                Directory.CreateDirectory(Path.GetDirectoryName(destinationPath) ?? ".");
                string tempPath = destinationPath + ".partial";
                try
                {
                    using (FileStream fileStream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        byte[] buffer = new byte[64 * 1024];
                        long written = 0L;
                        int read;
                        while ((read = responseStream.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            fileStream.Write(buffer, 0, read);
                            written += read;
                            if (progress != null)
                            {
                                progress(written, total);
                            }
                        }
                    }

                    cancellationToken.ThrowIfCancellationRequested();

                    if (File.Exists(destinationPath))
                    {
                        File.Delete(destinationPath);
                    }

                    File.Move(tempPath, destinationPath);
                }
                catch (Exception)
                {
                    try
                    {
                        if (File.Exists(tempPath))
                        {
                            File.Delete(tempPath);
                        }
                    }
                    catch
                    {
                    }

                    if (cancellationToken.IsCancellationRequested)
                    {
                        throw new OperationCanceledException();
                    }

                    throw;
                }
            }
        }

        private static void WriteMultipartField(Stream stream, string boundary, string name, string value)
        {
            string header =
                "--" + boundary + "\r\n" +
                "Content-Disposition: form-data; name=\"" + name + "\"\r\n\r\n" +
                (value ?? string.Empty) + "\r\n";
            byte[] bytes = Encoding.UTF8.GetBytes(header);
            stream.Write(bytes, 0, bytes.Length);
        }

        private static void WriteMultipartFile(Stream stream, string boundary, string name, string fileName, string contentType, byte[] data)
        {
            string header =
                "--" + boundary + "\r\n" +
                "Content-Disposition: form-data; name=\"" + name + "\"; filename=\"" + fileName + "\"\r\n" +
                "Content-Type: " + contentType + "\r\n\r\n";
            byte[] headerBytes = Encoding.UTF8.GetBytes(header);
            stream.Write(headerBytes, 0, headerBytes.Length);
            stream.Write(data, 0, data.Length);
            byte[] newline = Encoding.UTF8.GetBytes("\r\n");
            stream.Write(newline, 0, newline.Length);
        }

        private T TrySendJson<T>(string method, string relativePath, string jsonBody, string bearerToken) where T : class
        {
            return this.TrySendJson<T>(method, relativePath, jsonBody, bearerToken, 20000);
        }

        private T TrySendJson<T>(string method, string relativePath, string jsonBody, string bearerToken, int timeoutMilliseconds) where T : class
        {
            try
            {
                return this.SendJson<T>(method, relativePath, jsonBody, bearerToken, timeoutMilliseconds);
            }
            catch (Exception)
            {
                return null;
            }
        }

        private T SendJson<T>(string method, string relativePath, string jsonBody, string bearerToken)
        {
            return this.SendJson<T>(method, relativePath, jsonBody, bearerToken, 20000);
        }

        private T SendJson<T>(string method, string relativePath, string jsonBody, string bearerToken, int timeoutMilliseconds)
        {
            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(this.baseUrl + relativePath);
            request.Method = method;
            request.Proxy = null;
            request.CookieContainer = this.cookies;
            request.KeepAlive = true;
            request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            request.UserAgent = "PuckReplayMod/" + ReplayModConstants.ModVersion;
            request.Accept = "application/json";
            int timeout = Math.Max(5000, timeoutMilliseconds);
            request.Timeout = timeout;
            request.ReadWriteTimeout = timeout;
            if (!string.IsNullOrEmpty(bearerToken))
            {
                request.Headers[HttpRequestHeader.Authorization] = "Bearer " + bearerToken;
            }

            if (jsonBody != null)
            {
                byte[] bytes = Encoding.UTF8.GetBytes(jsonBody);
                request.ContentType = "application/json";
                request.ContentLength = bytes.Length;
                using (Stream stream = request.GetRequestStream())
                {
                    stream.Write(bytes, 0, bytes.Length);
                }
            }

            try
            {
                using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
                using (StreamReader reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
                {
                    string text = reader.ReadToEnd();
                    return JsonConvert.DeserializeObject<T>(text);
                }
            }
            catch (WebException webException)
            {
                HttpWebResponse errorResponse = webException.Response as HttpWebResponse;
                if (errorResponse == null)
                {
                    throw new InvalidOperationException(
                        "PHL API " + method + " " + relativePath + " failed: " + webException.Message,
                        webException);
                }

                string text;
                using (StreamReader reader = new StreamReader(errorResponse.GetResponseStream(), Encoding.UTF8))
                {
                    text = reader.ReadToEnd();
                }

                T parsed = default(T);
                try
                {
                    parsed = JsonConvert.DeserializeObject<T>(text);
                }
                catch
                {
                }

                if (parsed != null)
                {
                    return parsed;
                }

                throw new InvalidOperationException(
                    "PHL API " + method + " " + relativePath + " failed with HTTP " + (int)errorResponse.StatusCode + ": " + text);
            }
        }

        private bool IsSameOrigin(Uri uri)
        {
            Uri baseUri = new Uri(this.baseUrl + "/");
            return string.Equals(uri.Scheme, baseUri.Scheme, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(uri.Host, baseUri.Host, StringComparison.OrdinalIgnoreCase) &&
                uri.Port == baseUri.Port;
        }
    }
}
