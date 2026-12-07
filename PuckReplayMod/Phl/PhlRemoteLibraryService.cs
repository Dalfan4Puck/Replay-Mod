using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Threading;
using Steamworks;

namespace PuckReplayMod
{
    /// <summary>
    /// Client-only PHL remote library. Never constructed on dedicated/headless.
    /// </summary>
    internal sealed class PhlRemoteLibraryService
    {
        private const int DownloadStallSeconds = 45;
        private const int DownloadMaxSeconds = 180;
        private const int RecentCatalogPageSize = 20;
        private const double SignInCooldownSeconds = 2.5;
        private static readonly TimeSpan TokenRefreshSkew = TimeSpan.FromSeconds(30);

        private static readonly Dictionary<string, string> DivisionLabels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "D1", "Pro" },
            { "D2", "Contender" },
            { "D3", "Prospect" },
            { "PUG", "PUGs" }
        };

        private readonly ReplayStorageService storage;
        private readonly PhlPuckApiClient api;
        private readonly PhlTeamLogoCache logos = new PhlTeamLogoCache();
        private readonly Dictionary<string, PhlDivisionTeamDirectory> teamDirectories =
            new Dictionary<string, PhlDivisionTeamDirectory>(StringComparer.OrdinalIgnoreCase);
        private readonly object gate = new object();
        private readonly Queue<Action> mainThreadActions = new Queue<Action>();
        private readonly Queue<Action> nextTickActions = new Queue<Action>();

        private PhlAuthState authState = PhlAuthState.SignedOut;
        private string bearerToken;
        private DateTime tokenExpiresUtc = DateTime.MinValue;
        private string steamId;
        private string displayName;
        private bool isPremium;
        private string statusMessage = "Sign in with Steam to download PHL replays.";
        private bool statusIsError;
        private bool catalogLoading;
        private bool refreshCatalogWhenIdle;
        private string lastRequestedDivision = "D1";
        private readonly HashSet<string> inFlightDivisions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private DateTime catalogLoadStartedUtc = DateTime.MinValue;
        private bool catalogSlowNoticePosted;
        private bool downloadInProgress;
        private string downloadLabel = string.Empty;
        private float downloadProgress;
        private DateTime downloadStartedUtc = DateTime.MinValue;
        private DateTime lastDownloadProgressUtc = DateTime.MinValue;
        private long downloadBytesWritten;
        private CancellationTokenSource downloadCts;
        private List<PhlLibraryGroup> groups = new List<PhlLibraryGroup>();
        private int catalogRevision;
        private bool photoUploadInProgress;
        private DateTime lastSignInAttemptUtc = DateTime.MinValue;
        private int librarySeason = ReplayModConstants.PhlDefaultLibrarySeason;
        private readonly Dictionary<string, Dictionary<string, string>> legacyReplayPathsByDivision =
            new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        private volatile bool disposed;

        public PhlRemoteLibraryService(ReplayStorageService storage)
        {
            this.storage = storage;
            this.api = new PhlPuckApiClient(ReplayModConstants.PhlApiBaseUrl);
        }

        public void Dispose()
        {
            this.disposed = true;
            try
            {
                this.SignOut();
            }
            catch
            {
            }

            lock (this.gate)
            {
                this.mainThreadActions.Clear();
                this.nextTickActions.Clear();
                this.groups = new List<PhlLibraryGroup>();
            }

            this.downloadInProgress = false;
            this.downloadProgress = 0f;
            this.downloadBytesWritten = 0L;
            this.CancelDownloadToken();
            this.photoUploadInProgress = false;
            this.logos.Dispose();
            lock (this.gate)
            {
                this.inFlightDivisions.Clear();
                this.teamDirectories.Clear();
            }

            this.catalogLoading = false;
        }

        public PhlAuthState AuthState { get { return this.authState; } }
        public bool IsPremium { get { return this.isPremium; } }
        public string SteamId { get { return this.steamId; } }
        public string DisplayName { get { return this.displayName; } }
        public string StatusMessage { get { return this.statusMessage; } }
        public bool StatusIsError { get { return this.statusIsError; } }
        public bool CatalogLoading { get { return this.catalogLoading; } }
        public bool DownloadInProgress { get { return this.downloadInProgress; } }
        public bool PhotoUploadInProgress { get { return this.photoUploadInProgress; } }
        public string DownloadLabel { get { return this.downloadLabel; } }
        public float DownloadProgress { get { return this.downloadProgress; } }
        public int CatalogRevision { get { return this.catalogRevision; } }
        public PhlTeamLogoCache Logos { get { return this.logos; } }
        public int LibrarySeason { get { return this.librarySeason; } }

        /// <summary>Sets season without kicking a catalog reload (startup sync).</summary>
        public void ConfigureLibrarySeason(int season)
        {
            this.librarySeason = season == 4 ? 4 : 5;
        }

        public void SetLibrarySeason(int season)
        {
            int next = season == 4 ? 4 : 5;
            if (this.librarySeason == next)
            {
                return;
            }

            this.librarySeason = next;
            lock (this.gate)
            {
                this.teamDirectories.Clear();
                this.groups = new List<PhlLibraryGroup>();
                this.legacyReplayPathsByDivision.Clear();
                this.inFlightDivisions.Clear();
            }

            this.catalogLoading = false;
            this.catalogRevision++;
            this.RefreshCatalog(this.lastRequestedDivision);
        }

        public PhlDivisionTeamDirectory GetTeamDirectory(string division)
        {
            if (string.IsNullOrEmpty(division))
            {
                return null;
            }

            lock (this.gate)
            {
                PhlDivisionTeamDirectory directory;
                return this.teamDirectories.TryGetValue(division, out directory) ? directory : null;
            }
        }

        public bool TryGetBearerToken(out string token)
        {
            if (this.authState == PhlAuthState.SignedIn &&
                !string.IsNullOrEmpty(this.bearerToken) &&
                DateTime.UtcNow < this.tokenExpiresUtc.Subtract(TokenRefreshSkew))
            {
                token = this.bearerToken;
                return true;
            }

            token = null;
            return false;
        }

        public void UploadScreenshot(
            byte[] pngBytes,
            IList<PhlPhotoPlayerTag> players,
            int? replayTick,
            float? tagDistanceMeters,
            string gameId,
            Action<PhlPhotoUploadResponse> onComplete)
        {
            if (this.photoUploadInProgress)
            {
                if (onComplete != null)
                {
                    onComplete(new PhlPhotoUploadResponse { Ok = false, Error = "upload_in_progress" });
                }

                return;
            }

            string token;
            if (!this.TryGetBearerToken(out token))
            {
                if (onComplete != null)
                {
                    onComplete(new PhlPhotoUploadResponse { Ok = false, Error = "auth_required" });
                }

                return;
            }

            this.photoUploadInProgress = true;
            this.SetStatus("Uploading screenshot to PHL Photos…", false);
            this.catalogRevision++;

            byte[] payload = pngBytes;
            List<PhlPhotoPlayerTag> tagged = players != null
                ? new List<PhlPhotoPlayerTag>(players)
                : new List<PhlPhotoPlayerTag>();
            int? tick = replayTick;
            float? tagDistance = tagDistanceMeters;
            string uploadGameId = gameId;

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    PhlPhotoUploadResponse response = this.api.UploadPhoto(
                        payload,
                        tagged,
                        tick,
                        tagDistance,
                        uploadGameId,
                        token);
                    this.Post(delegate
                    {
                        this.photoUploadInProgress = false;
                        if (response != null && response.Ok)
                        {
                            this.SetStatus(
                                "Uploaded to PHL Photos" + (tagged.Count > 0 ? " (" + tagged.Count + " tagged)." : "."),
                                false);
                        }
                        else
                        {
                            string error = response != null && !string.IsNullOrEmpty(response.Error)
                                ? response.Error
                                : "upload_failed";
                            this.SetStatus("Photo upload failed: " + error, true);
                        }

                        this.catalogRevision++;
                        if (onComplete != null)
                        {
                            onComplete(response ?? new PhlPhotoUploadResponse { Ok = false, Error = "empty_response" });
                        }
                    });
                }
                catch (Exception exception)
                {
                    this.Post(delegate
                    {
                        this.photoUploadInProgress = false;
                        this.SetStatus("Photo upload failed: " + exception.Message, true);
                        this.catalogRevision++;
                        if (onComplete != null)
                        {
                            onComplete(new PhlPhotoUploadResponse { Ok = false, Error = exception.Message });
                        }
                    });
                }
            });
        }

        public List<PhlLibraryGroup> GetGroupsSnapshot()
        {
            lock (this.gate)
            {
                return new List<PhlLibraryGroup>(this.groups);
            }
        }

        public void Tick()
        {
            if (this.disposed)
            {
                return;
            }

            while (true)
            {
                Action action = null;
                lock (this.gate)
                {
                    if (this.disposed || this.mainThreadActions.Count == 0)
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
                    ReplayModLog.Warning("PHL library callback failed: " + exception.Message);
                }
            }

            lock (this.gate)
            {
                while (this.nextTickActions.Count > 0)
                {
                    this.mainThreadActions.Enqueue(this.nextTickActions.Dequeue());
                }
            }

            this.CheckDownloadWatchdog();
            this.CheckCatalogWatchdog();
            this.logos.Tick();
        }

        /// <summary>Abort a hung download and unlock the library UI.</summary>
        public void CancelDownload(string reason)
        {
            this.CancelDownloadToken();
            if (!this.downloadInProgress)
            {
                return;
            }

            this.downloadInProgress = false;
            this.downloadProgress = 0f;
            this.downloadBytesWritten = 0L;
            this.downloadLabel = string.Empty;
            this.SetStatus(
                string.IsNullOrEmpty(reason) ? "Download canceled." : reason,
                true);
        }

        public List<PhlLibraryEntry> GetEntriesForDivision(string division)
        {
            List<PhlLibraryEntry> entries = new List<PhlLibraryEntry>();
            List<PhlLibraryGroup> snapshot = this.GetGroupsSnapshot();
            for (int i = 0; i < snapshot.Count; i++)
            {
                CollectEntries(snapshot[i], division, entries);
            }

            return entries;
        }

        private int CountEntriesForDivision(string division)
        {
            return this.GetEntriesForDivision(division).Count;
        }

        private static void CollectEntries(PhlLibraryGroup group, string division, List<PhlLibraryEntry> entries)
        {
            if (group == null)
            {
                return;
            }

            if (string.IsNullOrEmpty(division) || string.Equals(group.Division, division, StringComparison.OrdinalIgnoreCase))
            {
                for (int i = 0; i < group.Entries.Count; i++)
                {
                    if (group.Entries[i] != null)
                    {
                        entries.Add(group.Entries[i]);
                    }
                }
            }

            for (int i = 0; i < group.Children.Count; i++)
            {
                CollectEntries(group.Children[i], division, entries);
            }
        }

        public void SignIn()
        {
            this.SignInInternal(false);
        }

        public void RefreshSession()
        {
            this.SignInInternal(true);
        }

        private void SignInInternal(bool bypassCooldown)
        {
            if (this.authState == PhlAuthState.Authenticating)
            {
                return;
            }

            DateTime now = DateTime.UtcNow;
            if (!bypassCooldown &&
                this.lastSignInAttemptUtc != DateTime.MinValue &&
                (now - this.lastSignInAttemptUtc).TotalSeconds < SignInCooldownSeconds)
            {
                this.SetStatus("Please wait a moment before signing in again.", true);
                return;
            }

            this.lastSignInAttemptUtc = now;
            this.SetStatus("Requesting Steam ticket…", false);
            this.authState = PhlAuthState.Authenticating;

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    string authError;
                    PhlAuthResponse auth = this.TryAuthenticateWithFreshTicket(out authError);
                    if (auth == null || !auth.Ok || string.IsNullOrEmpty(auth.Token))
                    {
                        string error = !string.IsNullOrEmpty(authError)
                            ? authError
                            : (auth != null && !string.IsNullOrEmpty(auth.Error) ? auth.Error : "auth_failed");
                        this.Post(delegate
                        {
                            this.authState = PhlAuthState.Failed;
                            this.SetStatus(FormatAuthError(error), true);
                        });
                        return;
                    }

                    string token = auth.Token;
                    DateTime expires = ComputeTokenExpiry(auth);
                    bool premium = auth.IsPremium;
                    string sid = auth.SteamId;
                    string name = null;

                    try
                    {
                        PhlMeResponse me = this.api.GetMe(token);
                        if (me != null && me.Ok)
                        {
                            premium = me.IsPremium;
                            if (!string.IsNullOrEmpty(me.SteamId))
                            {
                                sid = me.SteamId;
                            }

                            if (!string.IsNullOrEmpty(me.Username))
                            {
                                name = me.Username.Trim();
                            }
                        }
                    }
                    catch (Exception meException)
                    {
                        ReplayModLog.Warning("PHL /api/puck/me refresh failed: " + meException.Message);
                    }

                    this.Post(delegate
                    {
                        lock (this.gate)
                        {
                            this.legacyReplayPathsByDivision.Clear();
                        }

                        this.bearerToken = token;
                        this.tokenExpiresUtc = expires;
                        this.isPremium = premium;
                        this.steamId = sid;
                        this.displayName = !string.IsNullOrEmpty(name) ? name : ResolveLocalSteamPersonaName();
                        this.authState = PhlAuthState.SignedIn;
                        this.SetStatus(string.Empty, false);
                        this.catalogRevision++;
                        ReplayModLog.Info(
                            "PHL sign-in ok (premium=" + premium +
                            ", tokenExpires=" + expires.ToString("u") + ").");
                        this.RefreshCatalog(this.lastRequestedDivision);
                    });
                }
                catch (Exception exception)
                {
                    this.Post(delegate
                    {
                        this.authState = PhlAuthState.Failed;
                        this.SetStatus("Sign-in failed: " + exception.Message, true);
                    });
                }
            });
        }

        private PhlAuthResponse TryAuthenticateWithFreshTicket(out string error)
        {
            error = null;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                if (attempt > 0)
                {
                    Thread.Sleep(750);
                }

                HAuthTicket handle = HAuthTicket.Invalid;
                try
                {
                    string ticket;
                    string ticketError;
                    if (!PhlSteamTicketProvider.TryCreateSessionTicket(out ticket, out handle, out ticketError))
                    {
                        error = ticketError ?? "Steam ticket failed.";
                        return null;
                    }

                    PhlAuthResponse auth = this.api.Authenticate(ticket);
                    if (auth != null && auth.Ok && !string.IsNullOrEmpty(auth.Token))
                    {
                        return auth;
                    }

                    error = auth != null && !string.IsNullOrEmpty(auth.Error) ? auth.Error : "auth_failed";
                    if (!IsTicketAuthError(error) || attempt == 1)
                    {
                        return auth;
                    }
                }
                finally
                {
                    PhlSteamTicketProvider.CancelTicket(handle);
                }
            }

            return null;
        }

        public void SignOut()
        {
            if (this.downloadInProgress)
            {
                this.CancelDownload("Signed out — download canceled.");
            }

            this.bearerToken = null;
            this.tokenExpiresUtc = DateTime.MinValue;
            this.steamId = null;
            this.displayName = null;
            this.isPremium = false;
            this.authState = PhlAuthState.SignedOut;
            this.api.ClearCookies();
            lock (this.gate)
            {
                this.legacyReplayPathsByDivision.Clear();
            }
            this.SetStatus("Signed out.", false);
            this.catalogRevision++;
        }

        public bool HasDivision(string division)
        {
            if (string.IsNullOrEmpty(division))
            {
                return false;
            }

            List<PhlLibraryGroup> snapshot = this.GetGroupsSnapshot();
            for (int i = 0; i < snapshot.Count; i++)
            {
                if (snapshot[i] != null &&
                    string.Equals(snapshot[i].Division, division, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        public void EnsureDivisionLoaded(string division)
        {
            if (string.IsNullOrEmpty(division) || !IsKnownDivision(division))
            {
                return;
            }

            this.lastRequestedDivision = division;
            if (this.HasDivision(division))
            {
                return;
            }

            this.StartDivisionLoads(new string[] { division }, false);
        }

        public void RefreshCatalog()
        {
            this.RefreshCatalog(this.lastRequestedDivision);
        }

        /// <summary>Reload only the division the user is browsing.</summary>
        public void RefreshCatalog(string division)
        {
            if (this.catalogLoading)
            {
                this.refreshCatalogWhenIdle = true;
                if (!string.IsNullOrEmpty(division) && IsKnownDivision(division))
                {
                    this.lastRequestedDivision = division;
                }

                return;
            }

            if (!string.IsNullOrEmpty(division) && IsKnownDivision(division))
            {
                this.lastRequestedDivision = division;
            }

            this.refreshCatalogWhenIdle = false;
            this.StartDivisionLoads(new string[] { this.lastRequestedDivision }, true);
        }

        private void StartDivisionLoads(IList<string> divisions, bool replaceExisting)
        {
            if (divisions == null || divisions.Count == 0)
            {
                return;
            }

            List<string> queued = new List<string>();
            lock (this.gate)
            {
                for (int i = 0; i < divisions.Count; i++)
                {
                    string division = divisions[i];
                    if (string.IsNullOrEmpty(division) || this.inFlightDivisions.Contains(division))
                    {
                        continue;
                    }

                    this.inFlightDivisions.Add(division);
                    queued.Add(division);
                }
            }

            if (queued.Count == 0)
            {
                return;
            }

            if (replaceExisting)
            {
                lock (this.gate)
                {
                    this.legacyReplayPathsByDivision.Clear();
                }
            }

            this.catalogLoading = true;
            this.catalogLoadStartedUtc = DateTime.UtcNow;
            this.catalogSlowNoticePosted = false;
            this.SetStatus(queued.Count == 1
                ? ("Loading " + DivisionDisplayName(queued[0]) + "…")
                : "Loading PHL library…", false);
            this.catalogRevision++;
            ReplayModLog.Info(
                "PHL library refresh started (" + string.Join(", ", queued.ToArray()) + ").");

            string token = this.bearerToken;
            for (int i = 0; i < queued.Count; i++)
            {
                string division = queued[i];
                ThreadPool.QueueUserWorkItem(delegate
                {
                    this.LoadDivisionCatalog(division, token, replaceExisting);
                });
            }
        }

        private void LoadDivisionCatalog(string division, string token, bool replaceExisting)
        {
            try
            {
                System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
                PhlDivisionManifest manifest = this.api.GetDivisionCatalog(
                    division,
                    token,
                    RecentCatalogPageSize,
                    0,
                    this.librarySeason);
                watch.Stop();

                List<PhlLibraryEntry> entries = ExtractEntries(division, manifest);
                this.RefreshTeamDirectory(division);
                entries = FilterEntriesForLibrarySeason(entries, this.librarySeason);
                this.EnrichEntriesWithTeamDirectory(division, entries);
                this.EnrichEntriesWithLegacyPaths(division, entries, token);
                SortEntriesRecentFirst(entries);
                ReplayModLog.Info(
                    "PHL catalog " + division + " loaded in " + watch.ElapsedMilliseconds + " ms (" +
                    entries.Count + " files, mineAvailable=" +
                    (manifest != null && manifest.MineAvailable) + ").");

                bool serverPaged = manifest != null && manifest.HasMore == true;
                bool serverIgnoredPaging = manifest != null &&
                    manifest.Files != null &&
                    manifest.Files.Count > RecentCatalogPageSize;
                bool haveAll = !serverPaged || serverIgnoredPaging;

                int firstBatch = haveAll ? entries.Count : Math.Min(entries.Count, RecentCatalogPageSize);
                List<PhlLibraryEntry> recent = firstBatch > 0 ? entries.GetRange(0, firstBatch) : new List<PhlLibraryEntry>();
                this.Post(delegate
                {
                    this.MergeEntries(division, recent, replaceExisting, true);
                    this.SetStatus(
                        recent.Count > 0
                            ? ("Loaded " + recent.Count + " " + DivisionDisplayName(division) + " games" +
                               (haveAll ? "." : "…"))
                            : ("No Season " + this.librarySeason + " " + DivisionDisplayName(division) +
                               " games in the catalog yet."),
                        false);
                    this.catalogRevision++;
                });

                if (serverPaged && !serverIgnoredPaging)
                {
                    this.LoadDivisionCatalogRemainder(division, token, RecentCatalogPageSize);
                    return;
                }

                this.Post(delegate
                {
                    this.CompleteDivisionLoad(division, null);
                });
            }
            catch (Exception exception)
            {
                ReplayModLog.Warning("PHL catalog " + division + " failed: " + exception.Message);
                this.Post(delegate
                {
                    this.CompleteDivisionLoad(division, exception.Message);
                });
            }
        }

        private void LoadDivisionCatalogRemainder(string division, string token, int offset)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
                    PhlDivisionManifest manifest = this.api.GetDivisionCatalog(
                        division,
                        token,
                        RecentCatalogPageSize,
                        offset,
                        this.librarySeason);
                    watch.Stop();
                    List<PhlLibraryEntry> entries = ExtractEntries(division, manifest);
                    entries = FilterEntriesForLibrarySeason(entries, this.librarySeason);
                    this.EnrichEntriesWithTeamDirectory(division, entries);
                    this.EnrichEntriesWithLegacyPaths(division, entries, token);
                    SortEntriesRecentFirst(entries);
                    ReplayModLog.Info(
                        "PHL catalog " + division + " page @" + offset + " loaded in " + watch.ElapsedMilliseconds +
                        " ms (" + entries.Count + " files).");

                    bool more = manifest != null && manifest.HasMore == true;
                    this.PostNext(delegate
                    {
                        if (entries.Count > 0)
                        {
                            this.MergeEntries(division, entries, false, false);
                            this.catalogRevision++;
                        }

                        if (more)
                        {
                            this.LoadDivisionCatalogRemainder(division, token, offset + RecentCatalogPageSize);
                        }
                        else
                        {
                            this.CompleteDivisionLoad(division, null);
                        }
                    });
                }
                catch (Exception exception)
                {
                    ReplayModLog.Warning("PHL catalog " + division + " page @" + offset + " failed: " + exception.Message);
                    this.Post(delegate
                    {
                        this.CompleteDivisionLoad(division, exception.Message);
                    });
                }
            });
        }

        private void MergeEntries(string division, List<PhlLibraryEntry> incoming, bool replaceExisting, bool clearExisting)
        {
            incoming = incoming ?? new List<PhlLibraryEntry>();
            lock (this.gate)
            {
                PhlLibraryGroup group = null;
                for (int i = 0; i < this.groups.Count; i++)
                {
                    if (this.groups[i] != null &&
                        string.Equals(this.groups[i].Division, division, StringComparison.OrdinalIgnoreCase))
                    {
                        group = this.groups[i];
                        break;
                    }
                }

                if (group == null)
                {
                    if (incoming.Count == 0 && !(clearExisting && replaceExisting))
                    {
                        return;
                    }

                    string label;
                    if (!DivisionLabels.TryGetValue(division, out label))
                    {
                        label = division;
                    }

                    group = new PhlLibraryGroup
                    {
                        Id = division,
                        Label = label,
                        Division = division,
                        RequiresPremium = IsPremiumDivision(division)
                    };
                    List<PhlLibraryGroup> next = new List<PhlLibraryGroup>(this.groups);
                    next.Add(group);
                    this.groups = next;
                }
                else if (clearExisting && replaceExisting)
                {
                    group.Entries.Clear();
                    group.Children.Clear();
                }

                if (incoming.Count == 0)
                {
                    return;
                }

                Dictionary<string, PhlLibraryEntry> byKey = new Dictionary<string, PhlLibraryEntry>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < group.Entries.Count; i++)
                {
                    if (group.Entries[i] != null && !string.IsNullOrEmpty(group.Entries[i].Key))
                    {
                        byKey[group.Entries[i].Key] = group.Entries[i];
                    }
                }

                for (int i = 0; i < incoming.Count; i++)
                {
                    PhlLibraryEntry entry = incoming[i];
                    if (entry == null || string.IsNullOrEmpty(entry.Key))
                    {
                        continue;
                    }

                    PhlLibraryEntry existing;
                    if (byKey.TryGetValue(entry.Key, out existing))
                    {
                        int index = group.Entries.IndexOf(existing);
                        if (index >= 0)
                        {
                            group.Entries[index] = entry;
                        }

                        byKey[entry.Key] = entry;
                    }
                    else
                    {
                        group.Entries.Add(entry);
                        byKey[entry.Key] = entry;
                    }
                }

                SortEntriesRecentFirst(group.Entries);
            }
        }

        private static List<PhlLibraryEntry> ExtractEntries(string division, PhlDivisionManifest manifest)
        {
            List<PhlLibraryEntry> entries = new List<PhlLibraryEntry>();
            if (manifest == null || manifest.Files == null)
            {
                return entries;
            }

            bool requiresPremium = IsPremiumDivision(division);
            for (int i = 0; i < manifest.Files.Count; i++)
            {
                PhlLibraryEntry entry = ToEntry(division, manifest.Files[i], requiresPremium);
                if (entry != null)
                {
                    entries.Add(entry);
                }
            }

            return entries;
        }

        private static void SortEntriesRecentFirst(List<PhlLibraryEntry> entries)
        {
            if (entries == null || entries.Count < 2)
            {
                return;
            }

            entries.Sort(delegate(PhlLibraryEntry left, PhlLibraryEntry right)
            {
                long rightKey = EntryRecencyKey(right);
                long leftKey = EntryRecencyKey(left);
                int compare = rightKey.CompareTo(leftKey);
                if (compare != 0)
                {
                    return compare;
                }

                return string.Compare(left != null ? left.Label : null, right != null ? right.Label : null, StringComparison.OrdinalIgnoreCase);
            });
        }

        private static long EntryRecencyKey(PhlLibraryEntry entry)
        {
            if (entry == null)
            {
                return 0L;
            }

            DateTime parsed;
            if (!string.IsNullOrEmpty(entry.GameDate) && DateTime.TryParse(entry.GameDate, out parsed))
            {
                return parsed.Ticks;
            }

            int week = entry.Week.HasValue ? entry.Week.Value : 0;
            int day = entry.Day.HasValue ? entry.Day.Value : 0;
            if (week > 0 || day > 0)
            {
                return (week * 10L) + day;
            }

            return 0L;
        }

        private void CompleteDivisionLoad(string division, string failure)
        {
            int remaining;
            int loadedCount;
            lock (this.gate)
            {
                this.inFlightDivisions.Remove(division);
                remaining = this.inFlightDivisions.Count;
                loadedCount = this.groups.Count;
            }

            this.catalogLoading = remaining > 0;
            this.catalogRevision++;

            if (!string.IsNullOrEmpty(failure) && loadedCount == 0 && remaining == 0)
            {
                this.SetStatus("Failed to load library: " + DivisionDisplayName(division) + ": " + failure, true);
            }
            else if (remaining > 0)
            {
                this.SetStatus(
                    "Loaded " + DivisionDisplayName(division) + ". Loading remaining…",
                    false);
            }
            else
            {
                int entryCount = CountEntriesForDivision(division);
                if (entryCount > 0)
                {
                    this.SetStatus("Library loaded.", false);
                }
                else
                {
                    this.SetStatus(
                        "No Season " + this.librarySeason + " " + DivisionDisplayName(division) +
                        " games in the catalog yet.",
                        false);
                }

                ReplayModLog.Info(
                    "PHL library refresh complete (divisions=" + loadedCount + ", entries=" + entryCount +
                    ", season=" + this.librarySeason + ").");
            }

            if (remaining == 0 && this.refreshCatalogWhenIdle)
            {
                this.refreshCatalogWhenIdle = false;
                this.RefreshCatalog();
            }
        }

        private void CheckCatalogWatchdog()
        {
            if (!this.catalogLoading || this.catalogSlowNoticePosted || this.catalogLoadStartedUtc == DateTime.MinValue)
            {
                return;
            }

            if ((DateTime.UtcNow - this.catalogLoadStartedUtc).TotalSeconds < 12)
            {
                return;
            }

            this.catalogSlowNoticePosted = true;
            this.SetStatus("PHL is slow to respond… still loading.", false);
            this.catalogRevision++;
        }

        private static bool IsKnownDivision(string division)
        {
            string[] divisions = ReplayModConstants.PhlReplayDivisions;
            for (int i = 0; i < divisions.Length; i++)
            {
                if (string.Equals(divisions[i], division, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static string DivisionDisplayName(string division)
        {
            string label;
            if (!string.IsNullOrEmpty(division) && DivisionLabels.TryGetValue(division, out label))
            {
                return label;
            }

            return division ?? "library";
        }

        public void DownloadAndPlay(PhlLibraryEntry entry, bool autoDeleteAfterPlayback, Action<string, bool> onReadyToPlay)
        {
            if (entry == null || this.downloadInProgress)
            {
                return;
            }

            if (!entry.Available)
            {
                this.SetStatus("That replay is not available yet.", true);
                return;
            }

            if (entry.RequiresPremium && (this.authState != PhlAuthState.SignedIn || !this.isPremium))
            {
                if (!this.TryGetBearerToken(out _))
                {
                    this.SetStatus("Steam session expired. Sign in again.", true);
                }
                else if (this.authState != PhlAuthState.SignedIn)
                {
                    this.SetStatus("Sign in with Steam first.", true);
                }
                else
                {
                    this.SetStatus("PHL Premium is required for league replays.", true);
                }

                return;
            }

            string token;
            if (!this.TryGetBearerToken(out token))
            {
                this.InvalidateBearerToken();
                this.SetStatus(
                    IsPugDivision(entry.Division)
                        ? "Sign in with Steam to download PUG replays."
                        : "Steam session expired. Signing in again…",
                    IsPugDivision(entry.Division));
                if (this.authState != PhlAuthState.Authenticating)
                {
                    this.RefreshSession();
                }

                return;
            }

            this.CancelDownloadToken();
            this.downloadCts = new CancellationTokenSource();
            CancellationToken cancelToken = this.downloadCts.Token;

            this.downloadInProgress = true;
            this.downloadProgress = 0f;
            this.downloadBytesWritten = 0L;
            this.downloadLabel = entry.Label;
            this.downloadStartedUtc = DateTime.UtcNow;
            this.lastDownloadProgressUtc = DateTime.UtcNow;
            this.SetStatus("Resolving " + entry.Label + "…", false);

            string siteLabel = entry.Label;
            string preferredName = !string.IsNullOrEmpty(entry.Filename) ? entry.Filename : entry.Label;
            string authToken = token;
            string replayId = entry.ReplayId;
            string entryDivision = entry.Division;
            ReplayModLog.Info(
                "PHL play start: " + siteLabel +
                " (division=" + entry.Division +
                ", replayId=" + (string.IsNullOrEmpty(replayId) ? "none" : replayId) +
                ", premium=" + this.isPremium + ").");
            ThreadPool.QueueUserWorkItem(delegate
            {
                string tempPath = null;
                try
                {
                    cancelToken.ThrowIfCancellationRequested();

                    this.EnsureEntryDownloadPath(entry, authToken, true);

                    string downloadUrl = null;
                    string filename = !string.IsNullOrEmpty(preferredName)
                        ? preferredName
                        : ("phl_" + entry.Division + "_" + DateTime.UtcNow.ToString("yyyyMMdd_HHmmss") + ReplayModConstants.ReplayFileExtension);

                    // PUG has no static /replays paths (manifest path is always null). The website
                    // always resolves by replayId — do the same. League keeps legacy path first.
                    bool preferResolve = IsPugDivision(entryDivision) || string.IsNullOrEmpty(entry.Path);
                    if (!preferResolve && !string.IsNullOrEmpty(entry.Path))
                    {
                        downloadUrl = BuildDownloadUrl(entry.Path);
                        ReplayModLog.Info("PHL download via legacy path for " + siteLabel + ": " + entry.Path);
                    }
                    else if (!string.IsNullOrEmpty(entry.ReplayId))
                    {
                        if (!string.IsNullOrEmpty(entry.Path) && IsPugDivision(entryDivision))
                        {
                            entry.Path = null;
                        }

                        ReplayModLog.Info(
                            "PHL resolving download URL for " + siteLabel +
                            " (division=" + entryDivision + ").");
                        PhlResolveResponse resolved = this.TryResolveReplayWithAuthRetry(
                            entry.ReplayId,
                            entryDivision,
                            ref authToken,
                            cancelToken);
                        if (resolved == null || string.IsNullOrEmpty(resolved.Url))
                        {
                            string error = resolved != null ? resolved.Error : "resolve_failed";
                            throw new InvalidOperationException(
                                FormatResolveError(error, resolved, this.isPremium, entryDivision));
                        }

                        downloadUrl = resolved.Url;
                        if (!string.IsNullOrEmpty(resolved.Filename))
                        {
                            filename = resolved.Filename;
                        }
                    }
                    else if (!string.IsNullOrEmpty(entry.Path))
                    {
                        downloadUrl = BuildDownloadUrl(entry.Path);
                        ReplayModLog.Info("PHL download via legacy path for " + siteLabel + ": " + entry.Path);
                    }
                    else
                    {
                        throw new InvalidOperationException("Replay entry has no path or replayId.");
                    }

                    cancelToken.ThrowIfCancellationRequested();

                    if (!filename.EndsWith(ReplayModConstants.ReplayFileExtension, StringComparison.OrdinalIgnoreCase))
                    {
                        filename += ReplayModConstants.ReplayFileExtension;
                    }

                    this.Post(delegate
                    {
                        this.lastDownloadProgressUtc = DateTime.UtcNow;
                        this.SetStatus("Downloading " + siteLabel + "…", false);
                    });

                    Directory.CreateDirectory(this.storage.TempDirectory);
                    tempPath = Path.Combine(this.storage.TempDirectory, "phl_dl_" + Guid.NewGuid().ToString("N") + ReplayModConstants.ReplayFileExtension);
                    this.api.DownloadToFile(
                        downloadUrl,
                        tempPath,
                        authToken,
                        cancelToken,
                        delegate(long written, long total)
                        {
                            float progress = total > 0L ? (float)written / (float)total : 0f;
                            this.Post(delegate
                            {
                                this.downloadBytesWritten = written;
                                this.downloadProgress = total > 0L ? progress : 0f;
                                this.lastDownloadProgressUtc = DateTime.UtcNow;
                                if (total <= 0L && written > 0L)
                                {
                                    this.SetStatus(
                                        "Downloading " + siteLabel + "… " + FormatBytes(written),
                                        false);
                                }
                            });
                        });

                    cancelToken.ThrowIfCancellationRequested();

                    string playPath;
                    bool ephemeral = autoDeleteAfterPlayback;
                    if (ephemeral)
                    {
                        playPath = this.storage.StageTempReplay(tempPath, filename);
                    }
                    else
                    {
                        playPath = this.storage.ImportReplay(tempPath, filename, siteLabel);
                    }

                    this.Post(delegate
                    {
                        this.FinishDownloadState();
                        this.SetStatus(
                            ephemeral
                                ? ("Ready: " + siteLabel + " (temp — deletes after watch).")
                                : ("Imported " + siteLabel + "."),
                            false);
                        if (onReadyToPlay != null)
                        {
                            onReadyToPlay(playPath, ephemeral);
                        }
                    });
                }
                catch (OperationCanceledException)
                {
                    this.Post(delegate
                    {
                        this.FinishDownloadState();
                        this.SetStatus("Download canceled.", true);
                    });
                }
                catch (Exception exception)
                {
                    string message = exception.Message;
                    if (exception is WebException ||
                        message.IndexOf("timed out", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        message.IndexOf("Unable to connect", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        message = "Download failed — PHL may be down or unreachable. " + exception.Message;
                    }
                    else if (message.IndexOf("(404)", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        message.IndexOf("Not Found", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        message = "Replay file not found on PHL. It may have been removed or not uploaded yet.";
                    }
                    else if (IsResolveAuthError(message))
                    {
                        // Keep FormatResolveError text when already set; only rewrite raw exceptions.
                        if (message.IndexOf("login_required", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            message.IndexOf("auth_required", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            message.IndexOf("Steam session expired", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            // Prefer the already-formatted message when present.
                            if (message.IndexOf("PHL blocked", StringComparison.OrdinalIgnoreCase) < 0 &&
                                message.IndexOf("PHL Premium", StringComparison.OrdinalIgnoreCase) < 0)
                            {
                                message = IsPugDivision(entryDivision)
                                    ? "Sign in with Steam to download PUG replays (Premium not required)."
                                    : "Steam session expired. Sign in again to download league replays.";
                            }
                        }
                    }

                    bool authFailure = IsResolveAuthError(exception.Message);
                    this.Post(delegate
                    {
                        if (authFailure)
                        {
                            ReplayModLog.Warning(
                                "PHL resolve auth failed for " + siteLabel + ": " + exception.Message);
                        }

                        this.FinishDownloadState();
                        this.SetStatus(message, true);
                    });
                }
                finally
                {
                    try
                    {
                        if (!string.IsNullOrEmpty(tempPath) && File.Exists(tempPath))
                        {
                            File.Delete(tempPath);
                        }
                    }
                    catch
                    {
                    }
                }
            });
        }

        private void FinishDownloadState()
        {
            this.downloadInProgress = false;
            this.downloadProgress = 0f;
            this.downloadBytesWritten = 0L;
            this.CancelDownloadToken();
        }

        private void CancelDownloadToken()
        {
            CancellationTokenSource cts = this.downloadCts;
            this.downloadCts = null;
            if (cts == null)
            {
                return;
            }

            try
            {
                cts.Cancel();
            }
            catch
            {
            }

            try
            {
                cts.Dispose();
            }
            catch
            {
            }
        }

        private void CheckDownloadWatchdog()
        {
            if (!this.downloadInProgress)
            {
                return;
            }

            DateTime now = DateTime.UtcNow;
            if (this.downloadStartedUtc != DateTime.MinValue &&
                (now - this.downloadStartedUtc).TotalSeconds >= DownloadMaxSeconds)
            {
                this.CancelDownload("Download timed out. PHL may be down — try again in a minute.");
                return;
            }

            if (this.lastDownloadProgressUtc != DateTime.MinValue &&
                (now - this.lastDownloadProgressUtc).TotalSeconds >= DownloadStallSeconds)
            {
                this.CancelDownload("Download stalled with no progress. PHL may be down — cancel and retry.");
            }
        }

        private static string FormatBytes(long bytes)
        {
            if (bytes < 1024L)
            {
                return bytes + " B";
            }

            if (bytes < 1024L * 1024L)
            {
                return (bytes / 1024.0).ToString("0.0") + " KB";
            }

            return (bytes / (1024.0 * 1024.0)).ToString("0.0") + " MB";
        }

        private static string ResolveLocalSteamPersonaName()
        {
            try
            {
                if (!SteamManager.IsInitialized || !SteamUser.BLoggedOn())
                {
                    return null;
                }

                string persona = SteamFriends.GetPersonaName();
                return string.IsNullOrEmpty(persona) ? null : persona.Trim();
            }
            catch (Exception exception)
            {
                ReplayModLog.Warning("Failed to read Steam persona name: " + exception.Message);
                return null;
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

        private void PostNext(Action action)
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

                this.nextTickActions.Enqueue(action);
            }
        }

        private void SetStatus(string message, bool isError)
        {
            this.statusMessage = message ?? string.Empty;
            this.statusIsError = isError;
            if (isError && !string.IsNullOrEmpty(this.statusMessage))
            {
                ReplayModLog.Warning("PHL: " + this.statusMessage);
            }
        }

        private PhlResolveResponse TryResolveReplayWithAuthRetry(
            string replayId,
            string division,
            ref string authToken,
            CancellationToken cancelToken)
        {
            cancelToken.ThrowIfCancellationRequested();
            PhlResolveResponse resolved = this.api.ResolveReplay(replayId, authToken, division);
            if (resolved != null && !string.IsNullOrEmpty(resolved.Url))
            {
                return resolved;
            }

            string error = resolved != null ? resolved.Error : "resolve_failed";
            if (!IsLoginRequiredError(error))
            {
                return resolved;
            }

            ReplayModLog.Warning(
                "PHL resolve login_required for replayId=" + (replayId ?? "?") +
                " — retrying with a fresh Steam ticket.");

            string authError;
            PhlAuthResponse auth = this.TryAuthenticateWithFreshTicket(out authError);
            if (auth == null || !auth.Ok || string.IsNullOrEmpty(auth.Token))
            {
                ReplayModLog.Warning(
                    "PHL resolve re-auth failed: " + (authError ?? (auth != null ? auth.Error : "auth_failed")));
                return resolved;
            }

            authToken = auth.Token;
            DateTime expires = ComputeTokenExpiry(auth);
            bool premium = auth.IsPremium;
            try
            {
                PhlMeResponse me = this.api.GetMe(authToken);
                if (me != null && me.Ok)
                {
                    premium = me.IsPremium;
                }
            }
            catch (Exception meException)
            {
                ReplayModLog.Warning("PHL /api/puck/me refresh failed during resolve retry: " + meException.Message);
            }

            string refreshedToken = authToken;
            bool refreshedPremium = premium;
            DateTime refreshedExpires = expires;
            this.Post(delegate
            {
                this.bearerToken = refreshedToken;
                this.tokenExpiresUtc = refreshedExpires;
                this.isPremium = refreshedPremium;
                this.authState = PhlAuthState.SignedIn;
                this.catalogRevision++;
            });

            cancelToken.ThrowIfCancellationRequested();
            return this.api.ResolveReplay(replayId, authToken, division);
        }

        private static DateTime ComputeTokenExpiry(PhlAuthResponse auth)
        {
            if (auth == null)
            {
                return DateTime.UtcNow.AddHours(1);
            }

            if (!string.IsNullOrEmpty(auth.ExpiresAt))
            {
                DateTime parsed;
                if (DateTime.TryParse(
                    auth.ExpiresAt,
                    null,
                    System.Globalization.DateTimeStyles.RoundtripKind,
                    out parsed))
                {
                    return parsed.Kind == DateTimeKind.Utc ? parsed : parsed.ToUniversalTime();
                }
            }

            int expiresIn = auth.ExpiresIn;
            if (expiresIn > 1000000000)
            {
                return DateTimeOffset.FromUnixTimeSeconds(expiresIn).UtcDateTime;
            }

            if (expiresIn > 0)
            {
                return DateTime.UtcNow.AddSeconds(expiresIn);
            }

            return DateTime.UtcNow.AddHours(1);
        }

        private static bool IsLoginRequiredError(string error)
        {
            error = (error ?? string.Empty).Trim();
            return string.Equals(error, "login_required", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(error, "auth_required", StringComparison.OrdinalIgnoreCase);
        }

        private static string BuildDownloadUrl(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return null;
            }

            return path.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                ? path
                : ReplayModConstants.PhlApiBaseUrl.TrimEnd('/') + path;
        }

        private void EnsureEntryDownloadPath(PhlLibraryEntry entry, string token, bool forceRefresh = false)
        {
            if (entry == null || string.IsNullOrEmpty(entry.ReplayId))
            {
                return;
            }

            if (!forceRefresh && !string.IsNullOrEmpty(entry.Path))
            {
                return;
            }

            string path = this.LookupLegacyDownloadPath(
                entry.Division,
                token,
                entry.ReplayId,
                entry.GameId,
                entry.GameDate,
                forceRefresh);
            if (!string.IsNullOrEmpty(path))
            {
                entry.Path = path;
                ReplayModLog.Info(
                    "PHL resolved download path for " + (entry.Label ?? entry.ReplayId) + ": " + path);
            }
        }

        private string LookupLegacyDownloadPath(
            string division,
            string token,
            string replayId,
            string gameId,
            string gameDate,
            bool forceRefresh = false)
        {
            Dictionary<string, string> pathMap = this.GetLegacyReplayPathMap(division, token, forceRefresh);
            if (pathMap != null && pathMap.Count > 0)
            {
                string path;
                if (!string.IsNullOrEmpty(replayId) && pathMap.TryGetValue(replayId, out path) && !string.IsNullOrEmpty(path))
                {
                    return path;
                }

                if (!string.IsNullOrEmpty(gameId) && pathMap.TryGetValue(gameId, out path) && !string.IsNullOrEmpty(path))
                {
                    return path;
                }
            }

            return null;
        }

        private void EnrichEntriesWithLegacyPaths(string division, List<PhlLibraryEntry> entries, string token)
        {
            if (entries == null || entries.Count == 0)
            {
                return;
            }

            bool needsPath = false;
            for (int i = 0; i < entries.Count; i++)
            {
                PhlLibraryEntry entry = entries[i];
                if (entry != null && string.IsNullOrEmpty(entry.Path) && !string.IsNullOrEmpty(entry.ReplayId))
                {
                    needsPath = true;
                    break;
                }
            }

            if (!needsPath)
            {
                return;
            }

            this.GetLegacyReplayPathMap(division, token);
            int enriched = 0;
            for (int i = 0; i < entries.Count; i++)
            {
                PhlLibraryEntry entry = entries[i];
                if (entry == null || !string.IsNullOrEmpty(entry.Path) || string.IsNullOrEmpty(entry.ReplayId))
                {
                    continue;
                }

                string path = this.LookupLegacyDownloadPath(
                    division,
                    token,
                    entry.ReplayId,
                    entry.GameId,
                    entry.GameDate);
                if (!string.IsNullOrEmpty(path))
                {
                    entry.Path = path;
                    enriched++;
                }
            }

            if (enriched > 0)
            {
                ReplayModLog.Info(
                    "PHL catalog " + division + " enriched " + enriched + " entries with legacy download paths.");
            }
        }

        private Dictionary<string, string> GetLegacyReplayPathMap(string division, string token, bool forceRefresh = false)
        {
            if (string.IsNullOrEmpty(division))
            {
                return null;
            }

            lock (this.gate)
            {
                if (!forceRefresh)
                {
                    Dictionary<string, string> cached;
                    if (this.legacyReplayPathsByDivision.TryGetValue(division, out cached))
                    {
                        return cached;
                    }
                }
                else
                {
                    this.legacyReplayPathsByDivision.Remove(division);
                }
            }

            Dictionary<string, string> pathMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!IsPugDivision(division))
            {
                PhlDivisionManifest legacy = this.api.GetLegacyDivisionManifest(division, token);
                if (legacy != null && legacy.Files != null)
                {
                    for (int i = 0; i < legacy.Files.Count; i++)
                    {
                        PhlManifestFile file = legacy.Files[i];
                        if (file == null || string.IsNullOrEmpty(file.Path))
                        {
                            continue;
                        }

                        if (!string.IsNullOrEmpty(file.ReplayId))
                        {
                            pathMap[file.ReplayId] = file.Path;
                        }

                        if (!string.IsNullOrEmpty(file.GameId))
                        {
                            pathMap[file.GameId] = file.Path;
                        }
                    }
                }
                else
                {
                    ReplayModLog.Warning("PHL legacy manifest " + division + " fetch returned no files.");
                }
            }
            else
            {
                ReplayModLog.Info("PHL legacy path map PUG skipped — PUG uses resolve (no static paths).");
            }

            lock (this.gate)
            {
                this.legacyReplayPathsByDivision[division] = pathMap;
            }

            ReplayModLog.Info(
                "PHL legacy path map " + division + " loaded (" + pathMap.Count + " replays).");
            return pathMap;
        }

        private void InvalidateBearerToken()
        {
            this.bearerToken = null;
            this.tokenExpiresUtc = DateTime.MinValue;
            this.catalogRevision++;
        }

        private static bool IsTicketAuthError(string error)
        {
            return string.Equals(error, "bad_ticket", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(error, "invalid_ticket", StringComparison.OrdinalIgnoreCase);
        }

        private static string FormatAuthError(string error)
        {
            if (IsTicketAuthError(error))
            {
                return "Steam ticket was rejected. Wait a few seconds, then sign in again.";
            }

            return "Sign-in failed: " + error;
        }

        private static string FormatResolveError(string error, PhlResolveResponse resolved, bool isPremium, string division)
        {
            error = (error ?? string.Empty).Trim();
            if (string.Equals(error, "premium_required", StringComparison.OrdinalIgnoreCase))
            {
                return "PHL Premium is required. Subscribe at " + ReplayModConstants.PhlPremiumUrl;
            }

            if (string.Equals(error, "auth_required", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(error, "login_required", StringComparison.OrdinalIgnoreCase))
            {
                if (IsPugDivision(division))
                {
                    return "Sign in with Steam to download PUG replays (Premium not required).";
                }

                if (!isPremium)
                {
                    return "PHL Premium is required. Subscribe at " + ReplayModConstants.PhlPremiumUrl;
                }

                return "Steam session expired. Sign in again.";
            }

            return "Could not resolve replay: " + (error ?? "unknown");
        }

        private static bool IsPugDivision(string division)
        {
            return string.Equals(division, "PUG", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsResolveAuthError(string message)
        {
            if (string.IsNullOrEmpty(message))
            {
                return false;
            }

            return message.IndexOf("login_required", StringComparison.OrdinalIgnoreCase) >= 0 ||
                message.IndexOf("auth_required", StringComparison.OrdinalIgnoreCase) >= 0 ||
                message.IndexOf("Steam session expired", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static PhlLibraryGroup BuildGroup(string division, PhlDivisionManifest manifest)
        {
            string label;
            if (!DivisionLabels.TryGetValue(division, out label))
            {
                label = division;
            }

            if (manifest != null && !string.IsNullOrEmpty(manifest.Label) &&
                !string.Equals(division, "D1", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(division, "D2", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(division, "D3", StringComparison.OrdinalIgnoreCase))
            {
                label = manifest.Label;
            }

            bool requiresPremium = IsPremiumDivision(division);
            PhlLibraryGroup root = new PhlLibraryGroup
            {
                Id = division,
                Label = label,
                Division = division,
                RequiresPremium = requiresPremium
            };

            List<PhlManifestFile> files = manifest != null && manifest.Files != null
                ? manifest.Files
                : new List<PhlManifestFile>();

            if (manifest != null && manifest.Categories != null && manifest.Categories.Count > 0)
            {
                Dictionary<string, PhlLibraryGroup> byQueue = new Dictionary<string, PhlLibraryGroup>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < manifest.Categories.Count; i++)
                {
                    PhlManifestCategory category = manifest.Categories[i];
                    if (category == null || string.IsNullOrEmpty(category.Id))
                    {
                        continue;
                    }

                    PhlLibraryGroup child = new PhlLibraryGroup
                    {
                        Id = category.Id,
                        Label = !string.IsNullOrEmpty(category.Label) ? category.Label : category.Id,
                        Division = division,
                        RequiresPremium = false
                    };
                    byQueue[category.Id] = child;
                    root.Children.Add(child);
                }

                for (int i = 0; i < files.Count; i++)
                {
                    PhlManifestFile file = files[i];
                    PhlLibraryEntry entry = ToEntry(division, file, false);
                    if (entry == null)
                    {
                        continue;
                    }

                    PhlLibraryGroup child;
                    if (!string.IsNullOrEmpty(file.Queue) && byQueue.TryGetValue(file.Queue, out child))
                    {
                        child.Entries.Add(entry);
                    }
                    else
                    {
                        root.Entries.Add(entry);
                    }
                }
            }
            else
            {
                for (int i = 0; i < files.Count; i++)
                {
                    PhlLibraryEntry entry = ToEntry(division, files[i], requiresPremium);
                    if (entry != null)
                    {
                        root.Entries.Add(entry);
                    }
                }
            }

            return root;
        }

        private static PhlLibraryEntry ToEntry(string division, PhlManifestFile file, bool requiresPremium)
        {
            if (file == null)
            {
                return null;
            }

            bool available = file.Available ?? (!string.IsNullOrEmpty(file.Path) || !string.IsNullOrEmpty(file.ReplayId));
            if (!available && string.IsNullOrEmpty(file.Path) && string.IsNullOrEmpty(file.ReplayId))
            {
                return null;
            }

            string label = !string.IsNullOrEmpty(file.Label) ? file.Label : file.Filename;
            if (string.IsNullOrEmpty(label))
            {
                label = file.GameId ?? "Replay";
            }

            string detail = BuildDetail(file);
            string key = division + "|" + (file.ReplayId ?? file.Path ?? label);
            return new PhlLibraryEntry
            {
                Key = key,
                Division = division,
                Label = label,
                Detail = detail,
                Path = file.Path,
                ReplayId = file.ReplayId,
                GameId = file.GameId,
                Filename = file.Filename,
                SizeMb = file.SizeMb,
                RequiresPremium = requiresPremium,
                Available = available,
                Mine = file.Mine,
                SteamIds = file.SteamIds != null ? new List<string>(file.SteamIds) : null,
                HomeAbbrev = file.HomeAbbrev,
                AwayAbbrev = file.AwayAbbrev,
                HomeTeamName = file.Team1,
                AwayTeamName = file.Team2,
                HomeLogoUrl = FirstNonEmpty(
                    file.HomeLogoUrl,
                    file.HomeLogo,
                    KitLogoUrl(file.HomeKit)),
                AwayLogoUrl = FirstNonEmpty(
                    file.AwayLogoUrl,
                    file.AwayLogo,
                    KitLogoUrl(file.AwayKit)),
                Season = !string.IsNullOrEmpty(file.Season)
                    ? file.Season
                    : InferSeasonLabel(file.HomeLogoUrl, file.AwayLogoUrl, file.HomeLogo, file.AwayLogo),
                GameDate = file.GameDate,
                Week = file.Week,
                Day = file.Day,
                BlueAbbrev = file.BlueAbbrev,
                RedAbbrev = file.RedAbbrev
            };
        }

        private static string FirstNonEmpty(params string[] values)
        {
            if (values == null)
            {
                return null;
            }

            for (int i = 0; i < values.Length; i++)
            {
                if (!string.IsNullOrEmpty(values[i]))
                {
                    return values[i];
                }
            }

            return null;
        }

        private static string KitLogoUrl(PhlTeamKit kit)
        {
            if (kit == null)
            {
                return null;
            }

            return FirstNonEmpty(kit.LogoUrl, kit.LogoThumbUrl);
        }

        private static string BuildDetail(PhlManifestFile file)
        {
            List<string> parts = new List<string>();
            if (file.Round.HasValue)
            {
                parts.Add("Round " + file.Round.Value);
            }
            else if (file.Week.HasValue && file.Day.HasValue)
            {
                parts.Add("Week " + file.Week.Value + " Day " + file.Day.Value);
            }
            else if (!string.IsNullOrEmpty(file.GameDate))
            {
                parts.Add(file.GameDate);
            }

            if (!string.IsNullOrEmpty(file.Duration))
            {
                parts.Add(file.Duration);
            }

            if (file.SizeMb.HasValue && file.SizeMb.Value > 0)
            {
                parts.Add(file.SizeMb.Value.ToString("0.0") + " MB");
            }

            return string.Join(" · ", parts.ToArray());
        }

        private void RefreshTeamDirectory(string division)
        {
            if (string.IsNullOrEmpty(division) || IsPugDivision(division))
            {
                return;
            }

            try
            {
                PhlTeamKitsResponse kits = this.api.GetTeamKitsByDivision(division, this.librarySeason);
                PhlDivisionTeamDirectory directory = PhlDivisionTeamDirectory.FromKitsResponse(division, kits);
                lock (this.gate)
                {
                    this.teamDirectories[division] = directory;
                }

                ReplayModLog.Info(
                    "PHL team kits " + division + " loaded (" + directory.TeamCount + " teams, requested=S" +
                    this.librarySeason + ", response=" + (directory.Season ?? "?") + ").");
            }
            catch (Exception exception)
            {
                ReplayModLog.Warning("PHL team kits " + division + " failed: " + exception.Message);
            }
        }

        private void EnrichEntriesWithTeamDirectory(string division, List<PhlLibraryEntry> entries)
        {
            if (entries == null || entries.Count == 0)
            {
                return;
            }

            PhlDivisionTeamDirectory directory = this.GetTeamDirectory(division);
            if (directory == null || directory.TeamCount == 0)
            {
                return;
            }

            for (int i = 0; i < entries.Count; i++)
            {
                directory.EnrichEntry(entries[i]);
            }
        }

        private static List<PhlLibraryEntry> FilterEntriesForLibrarySeason(List<PhlLibraryEntry> entries, int season)
        {
            if (entries == null || entries.Count == 0 || season <= 0)
            {
                return entries ?? new List<PhlLibraryEntry>();
            }

            List<PhlLibraryEntry> filtered = new List<PhlLibraryEntry>(entries.Count);
            for (int i = 0; i < entries.Count; i++)
            {
                PhlLibraryEntry entry = entries[i];
                if (entry == null)
                {
                    continue;
                }

                // PUGs are not season-scoped in the PHL catalog.
                if (IsPugDivision(entry.Division) || EntryMatchesLibrarySeason(entry, season))
                {
                    filtered.Add(entry);
                }
            }

            return filtered;
        }

        private static bool EntryMatchesLibrarySeason(PhlLibraryEntry entry, int season)
        {
            int inferred = ParseSeasonNumber(entry != null ? entry.Season : null);
            if (inferred <= 0)
            {
                inferred = InferSeasonNumber(
                    entry != null ? entry.HomeLogoUrl : null,
                    entry != null ? entry.AwayLogoUrl : null);
            }

            // Until the catalog tags S5 rows, Season 4 crest URLs dominate. Prefer explicit match;
            // unknown season only appears on the S4 tab so we do not hide legacy rows there.
            if (inferred <= 0)
            {
                return season == 4;
            }

            return inferred == season;
        }

        private static string InferSeasonLabel(params string[] logoUrls)
        {
            int season = InferSeasonNumber(logoUrls);
            return season > 0 ? season.ToString() : null;
        }

        private static int InferSeasonNumber(params string[] logoUrls)
        {
            if (logoUrls == null)
            {
                return 0;
            }

            bool sawS4 = false;
            for (int i = 0; i < logoUrls.Length; i++)
            {
                string url = logoUrls[i];
                if (string.IsNullOrEmpty(url))
                {
                    continue;
                }

                if (url.IndexOf("signup_logos/s5", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    url.IndexOf("Season%205", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    url.IndexOf("Season 5", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    url.IndexOf("/s5/", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return 5;
                }

                if (url.IndexOf("Season%204", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    url.IndexOf("Season 4", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    url.IndexOf("signup_logos/s4", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    sawS4 = true;
                }
            }

            return sawS4 ? 4 : 0;
        }

        private static int ParseSeasonNumber(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return 0;
            }

            string trimmed = value.Trim();
            if (trimmed.StartsWith("S", StringComparison.OrdinalIgnoreCase) && trimmed.Length > 1)
            {
                trimmed = trimmed.Substring(1);
            }

            int season;
            return int.TryParse(trimmed, out season) ? season : 0;
        }

        private static bool IsPremiumDivision(string division)
        {
            return string.Equals(division, "D1", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(division, "D2", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(division, "D3", StringComparison.OrdinalIgnoreCase);
        }
    }
}
