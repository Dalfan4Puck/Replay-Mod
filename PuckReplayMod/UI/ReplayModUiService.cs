using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace PuckReplayMod
{
    public class ReplayModUiService
    {
        private readonly ReplayModSettings settings;
        private readonly ClientReplayRecorder recorder;
        private readonly ReplayStorageService storage;
        private readonly ReplayFileReader reader;
        private readonly ReplayPlaybackService playback;
        private readonly List<Button> sectionButtons = new List<Button>();
        private readonly Dictionary<string, ulong> playbackCameraTargets = new Dictionary<string, ulong>();
        private readonly Dictionary<VisualElement, StyleEnum<Visibility>> captureHiddenElements = new Dictionary<VisualElement, StyleEnum<Visibility>>();
        private readonly ReplayCaptureWorldVisibility captureWorldVisibility = new ReplayCaptureWorldVisibility();
        private readonly ReplayClosestPlayerVisibility closestPlayerVisibility = new ReplayClosestPlayerVisibility();
        private readonly ReplayStickVisibility stickVisibility = new ReplayStickVisibility();
        private readonly ReplayVanillaStickOverride vanillaStickOverride = new ReplayVanillaStickOverride();
        private readonly List<string> sectionNames = new List<string>
        {
            "Library",
            "Guide",
            "Recording",
            "Playback",
            "Display / Interface",
            "Hotkeys",
            "Storage",
            "Advanced",
            "About / Updates"
        };
        private readonly PhlRemoteLibraryService phlLibrary;
        private readonly PhlReplayJerseyService phlJerseys = new PhlReplayJerseyService();
        private bool lastPlaybackActiveForJerseys;
        private int lastPhlCatalogRevision = -1;
        private string lastPhlStatusMessage;
        private bool lastPhlDownloadInProgress;
        private float lastPhlDownloadProgress = -1f;
        private PhlAuthState lastPhlAuthState = PhlAuthState.SignedOut;
        private bool lastPhlIsPremium;

        private VisualElement root;
        private VisualElement managerPanel;
        private VisualElement contentHost;
        private VisualElement content;
        private VisualElement playbackControlsAnchor;
        private VisualElement playbackControlsPanel;
        private VisualElement playbackTimelineTrack;
        private VisualElement playbackProgressBar;
        private Label playbackTimelineTooltip;
        private Button playbackPlayPauseButton;
        private Button playbackCaptureModeButton;
        private Button playbackPhotoModeButton;
        private VisualElement playbackPhotoMenu;
        private Button playbackPhotoMenuItemPhoto;
        private Button playbackPhotoMenuItemClosest;
        private Button playbackPhotoMenuItemBodies;
        private Button playbackPhotoMenuItemHideSticks;
        private Button playbackPhotoMenuItemVanillaSticks;
        private Button playbackPhotoMenuItemJersey;
        private bool playbackPhotoMenuOpen;
        private bool playbackPhotoMenuOutsideHooked;
        private PlaybackPlayPauseIcon playbackPlayPauseIcon;
        private Label playbackTimeLabel;
        private Label playbackTimeElapsedLabel;
        private Label playbackTimeTotalLabel;
        private Button playbackKeysHelpButton;
        private VisualElement playbackKeysHelpOverlay;
        private PopupField<string> playbackSpeedDropdown;
        private PopupField<string> playbackGameDropdown;
        private PopupField<string> playbackCameraModeDropdown;
        private PopupField<string> playbackCameraTargetDropdown;
        private Label statusLabel;
        private Label timelineLabel;
        private bool isManagerVisible;
        private bool playbackUiMouseRequiredApplied;
        private bool mainMenuButtonAttached;
        private bool pauseMenuButtonAttached;
        private Button mainMenuReplayButton;
        private Button pauseMenuReplayButton;
        private Label mainMenuReplayUpdateBadge;
        private Label pauseMenuReplayUpdateBadge;
        private bool isMainMenuVisible = true;
        private string selectedSection = "Library";
        private bool isReplayImportPanelVisible;
        private string replayImportStatusMessage = string.Empty;
        private string replayLibraryStatusMessage = string.Empty;
        private bool replayLibraryStatusIsError;
        private string replayLibrarySearchText = string.Empty;
        private string replayLibraryFilterMode = "All";
        private bool replayLibraryOnlyMyGames;
        private string replayLibrarySortCategory = "Recorded date";
        private string replayLibrarySortDirection = "Descending";
        private string replayLibrarySource = "Local";
        private string replayLibrarySeason = ReplayModConstants.PhlLibrarySeasonS5;
        private readonly List<Button> librarySourceButtons = new List<Button>();
        private float nextReplayIndexRealtime;
        private float playbackDropdownInteractionUntil;
        private float nextPlaybackUiDebugRealtime;
        private Task<ReplayUpdateCheckResult> updateCheckTask;
        private Task<ReplayOptimizationResult> optimizationTask;
        private CancellationTokenSource optimizationCancellation;
        private readonly object optimizationProgressLock = new object();
        private ReplayOptimizationProgress optimizationProgress;
        private bool optimizationProgressFinished;
        private bool optimizationProgressIsError;
        private ReplayOptimizationResult optimizationCompletedResult;
        private VisualElement optimizeAllConfirmationOverlay;
        private VisualElement optimizationOverlay;
        private Label optimizationTitleLabel;
        private Label optimizationStatusLabel;
        private Label optimizationDetailLabel;
        private VisualElement optimizationProgressFill;
        private Button optimizationCancelButton;
        private Button optimizationCloseButton;
        private Label updateStatusLabel;
        private Label updatePatchNotesLabel;
        private Button updateBadgeButton;
        private Label premiumStatusLabel;
        private Button premiumBadgeButton;
        private Button premiumSignOutButton;
        private Button storageBadgeButton;
        private ReplayUpdateStatus updateStatus = ReplayUpdateStatus.Unknown;
        private string updateStatusMessage = "Check whether a newer Replay Mod version is available.";
        private string updatePatchNotesMessage = "Check for updates to load the latest patch notes.";
        private string updateDownloadUrl;
        private bool hasStartedAutomaticUpdateCheck;
        private bool captureModeActive;
        private bool closestPlayerOnlyActive;
        private bool hideSticksActive;
        private bool vanillaSticksActive;
        private Action heldPlaybackControlAction;
        private float nextHeldPlaybackControlRealtime;
        private bool suppressNextPlaybackControlClick;
        private float suppressNextPlaybackControlClickUntil;
        private string loadedPlaybackTimelineFilePath;
        private bool playbackTimelineIndexConfirmed;
        private readonly List<PlaybackTimelineMarkerData> playbackTimelineMarkers = new List<PlaybackTimelineMarkerData>();
        private readonly Dictionary<string, ReplayGameSegmentSummary> playbackGameSegments = new Dictionary<string, ReplayGameSegmentSummary>();
        private readonly Dictionary<string, VisualElement> playbackGameSegmentHighlights = new Dictionary<string, VisualElement>();
        private string selectedPlaybackGameChoice = "Full replay";
        private bool screenshotCaptureInProgress;
        private bool screenshotHidePlaybackUi;
        private bool pendingScreenshotAfterAuth;
        private PhlLibraryEntry pendingPhlPlayEntry;
        private PhlLibraryEntry pendingPhlSaveEntry;
        private PhlPhotoTeamContext activePhotoTeamContext;
        private string photoStatusMessage = string.Empty;
        private float photoStatusClearRealtime;
        private Label playbackPhotoStatusLabel;

        internal ReplayModSettings Settings { get { return this.settings; } }
        internal ClientReplayRecorder Recorder { get { return this.recorder; } }
        internal ReplayStorageService Storage { get { return this.storage; } }
        internal ReplayFileReader Reader { get { return this.reader; } }
        internal ReplayPlaybackService Playback { get { return this.playback; } }
        internal PhlRemoteLibraryService PhlLibrary { get { return this.phlLibrary; } }
        internal VisualElement ReplayList { get; set; }
        internal Button PhlAuthButton { get; set; }
        internal Button PhlCancelDownloadButton { get; set; }
        internal Label PhlAuthLabel { get; set; }
        internal Label PhlStatusLabel { get; set; }
        internal Label PhlProgressLabel { get; set; }
        internal VisualElement PhlList { get; set; }
        internal VisualElement PhlAuthBar { get; set; }
        internal PopupField<string> LibraryFilterDropdown { get; set; }
        internal Button LibraryOnlyMyGamesButton { get; set; }
        internal Label StorageLabel { get; set; }
        internal Label StorageUsageLabel { get; set; }
        internal Label StorageRecoveryLabel { get; set; }
        internal Label PlaybackLabel { get; set; }
        internal Label StatusLabel { get { return this.statusLabel; } }
        internal Label TimelineLabel { get { return this.timelineLabel; } }
        internal bool CaptureModeActive { get { return this.captureModeActive; } }
        internal bool IsReplayImportPanelVisible { get { return this.isReplayImportPanelVisible; } }
        internal string ReplayImportStatusMessage { get { return this.replayImportStatusMessage; } }
        internal string ReplayLibraryStatusMessage { get { return this.replayLibraryStatusMessage; } }
        internal bool ReplayLibraryStatusIsError { get { return this.replayLibraryStatusIsError; } }
        internal string ReplayLibrarySearchText { get { return this.replayLibrarySearchText; } }
        internal string ReplayLibraryFilterMode { get { return this.replayLibraryFilterMode; } }
        internal bool ReplayLibraryOnlyMyGames { get { return this.replayLibraryOnlyMyGames; } }
        internal string ReplayLibrarySortCategory { get { return this.replayLibrarySortCategory; } }
        internal string ReplayLibrarySortDirection { get { return this.replayLibrarySortDirection; } }
        internal string ReplayLibrarySource { get { return this.replayLibrarySource; } }
        internal string ReplayLibrarySeason { get { return this.replayLibrarySeason; } }

        public ReplayModUiService(ReplayModSettings settings, ClientReplayRecorder recorder, ReplayStorageService storage, ReplayFileReader reader, ReplayPlaybackService playback)
        {
            this.settings = settings;
            this.recorder = recorder;
            this.storage = storage;
            this.reader = reader;
            this.playback = playback;
            this.phlLibrary = new PhlRemoteLibraryService(storage);
            this.replayLibrarySeason = ReplayModSettings.NormalizePhlLibrarySeason(
                settings != null ? settings.PhlLibrarySeason : ReplayModConstants.PhlLibrarySeasonS5);
            this.phlLibrary.ConfigureLibrarySeason(ReplayModSettings.PhlLibrarySeasonNumber(this.replayLibrarySeason));
            this.recorder.RecordingStateChanged += this.RefreshStatusIndicator;
            this.recorder.TickAdvanced += this.RefreshStatusIndicator;
        }

        public void Initialize()
        {
            LegacyEvents.Add("Event_OnClientStarted", this.Event_HideManager);
            LegacyEvents.Add("Event_OnClientStopped", this.Event_HideManager);
            LegacyEvents.Add("Event_OnMainMenuShow", this.Event_OnMainMenuShow);
            LegacyEvents.Add("Event_OnMainMenuHide", this.Event_OnMainMenuHide);
            LegacyEvents.Add("Event_OnMainMenuClickPlay", this.Event_HideManager);
            LegacyEvents.Add("Event_OnPauseMenuClickSelectTeam", this.Event_HideManager);
            LegacyEvents.Add("Event_OnPauseMenuClickSelectPosition", this.Event_HideManager);
            LegacyEvents.Add("Event_OnPauseMenuClickServerBrowser", this.Event_HideManager);
            LegacyEvents.Add("Event_OnPauseMenuClickDisconnect", this.Event_HideManager);
            LegacyEvents.Add("Event_OnReplayManagerClickClose", this.Event_HideManager);
        }

        public void Dispose()
        {
            LegacyEvents.Remove("Event_OnClientStarted", this.Event_HideManager);
            LegacyEvents.Remove("Event_OnClientStopped", this.Event_HideManager);
            LegacyEvents.Remove("Event_OnMainMenuShow", this.Event_OnMainMenuShow);
            LegacyEvents.Remove("Event_OnMainMenuHide", this.Event_OnMainMenuHide);
            LegacyEvents.Remove("Event_OnMainMenuClickPlay", this.Event_HideManager);
            LegacyEvents.Remove("Event_OnPauseMenuClickSelectTeam", this.Event_HideManager);
            LegacyEvents.Remove("Event_OnPauseMenuClickSelectPosition", this.Event_HideManager);
            LegacyEvents.Remove("Event_OnPauseMenuClickServerBrowser", this.Event_HideManager);
            LegacyEvents.Remove("Event_OnPauseMenuClickDisconnect", this.Event_HideManager);
            LegacyEvents.Remove("Event_OnReplayManagerClickClose", this.Event_HideManager);
            this.recorder.RecordingStateChanged -= this.RefreshStatusIndicator;
            this.recorder.TickAdvanced -= this.RefreshStatusIndicator;
            this.RestoreCaptureHiddenElements();
            this.RemoveInjectedMenuButtons();
            ReplayUiTools.ClearHoverTooltip();
            ReplayPhotoMode.ForceExit();
            this.vanillaStickOverride.Restore();
            this.closestPlayerVisibility.Restore();
            this.stickVisibility.Restore();
            this.captureWorldVisibility.Restore();

            if (this.phlLibrary != null)
            {
                this.phlLibrary.Dispose();
            }

            if (this.phlJerseys != null)
            {
                this.phlJerseys.Dispose();
            }

            this.HidePlaybackPhotoMenu();
            this.UnhookPlaybackPhotoMenuOutsideClose();

            if (this.root != null && this.root.parent != null)
            {
                this.root.parent.Remove(this.root);
            }

            this.root = null;
            this.managerPanel = null;
            this.contentHost = null;
            this.content = null;
            this.playbackControlsAnchor = null;
            this.playbackControlsPanel = null;
            this.playbackTimelineTrack = null;
            this.playbackProgressBar = null;
            this.playbackTimelineTooltip = null;
            this.playbackPlayPauseButton = null;
            this.playbackCaptureModeButton = null;
            this.playbackPhotoModeButton = null;
            this.playbackPhotoMenu = null;
            this.playbackPhotoMenuItemPhoto = null;
            this.playbackPhotoMenuItemClosest = null;
            this.playbackPhotoMenuItemBodies = null;
            this.playbackPhotoMenuItemHideSticks = null;
            this.playbackPhotoMenuItemVanillaSticks = null;
            this.playbackPhotoMenuItemJersey = null;
            this.playbackPhotoMenuOpen = false;
            this.playbackPlayPauseIcon = null;
            this.playbackTimeLabel = null;
            this.playbackTimeElapsedLabel = null;
            this.playbackTimeTotalLabel = null;
            this.playbackKeysHelpButton = null;
            this.HidePlaybackKeysHelpOverlay();
            this.playbackSpeedDropdown = null;
            this.playbackGameDropdown = null;
            this.playbackCameraModeDropdown = null;
            this.playbackCameraTargetDropdown = null;
            this.playbackCameraTargets.Clear();
            this.statusLabel = null;
            this.timelineLabel = null;
            this.playbackUiMouseRequiredApplied = false;
            this.loadedPlaybackTimelineFilePath = null;
            this.playbackTimelineIndexConfirmed = false;
            this.playbackTimelineMarkers.Clear();
            this.playbackGameSegments.Clear();
            this.playbackGameSegmentHighlights.Clear();
            this.selectedPlaybackGameChoice = "Full replay";
            if (this.optimizationCancellation != null)
            {
                this.optimizationCancellation.Cancel();
                this.optimizationCancellation = null;
            }

            this.optimizationTask = null;
            this.optimizationProgress = null;
            this.optimizationCompletedResult = null;
            this.optimizeAllConfirmationOverlay = null;
            this.optimizationOverlay = null;
            this.optimizationTitleLabel = null;
            this.optimizationStatusLabel = null;
            this.optimizationDetailLabel = null;
            this.optimizationProgressFill = null;
            this.optimizationCancelButton = null;
            this.optimizationCloseButton = null;
            this.ReplayList = null;
            this.StorageLabel = null;
            this.StorageUsageLabel = null;
            this.StorageRecoveryLabel = null;
            this.PlaybackLabel = null;
            this.updateStatusLabel = null;
            this.updateBadgeButton = null;
            this.premiumStatusLabel = null;
            this.premiumBadgeButton = null;
            this.premiumSignOutButton = null;
            this.storageBadgeButton = null;
            this.sectionButtons.Clear();
            this.isManagerVisible = false;
            this.isMainMenuVisible = true;
            this.mainMenuButtonAttached = false;
            this.pauseMenuButtonAttached = false;
            this.mainMenuReplayButton = null;
            this.pauseMenuReplayButton = null;
            this.mainMenuReplayUpdateBadge = null;
            this.pauseMenuReplayUpdateBadge = null;
            this.captureModeActive = false;
            this.closestPlayerOnlyActive = false;
            this.hideSticksActive = false;
            this.vanillaSticksActive = false;
            if (this.captureWorldVisibility != null)
            {
                this.captureWorldVisibility.Restore();
            }

            if (this.closestPlayerVisibility != null)
            {
                this.closestPlayerVisibility.Restore();
            }

            if (this.stickVisibility != null)
            {
                this.stickVisibility.Restore();
            }

            if (this.vanillaStickOverride != null)
            {
                this.vanillaStickOverride.Restore();
            }
        }

        private void RemoveInjectedMenuButtons()
        {
            RemoveVisualElement(this.mainMenuReplayButton);
            RemoveVisualElement(this.pauseMenuReplayButton);

            // Fallback if references were lost but buttons remain in the live UI tree.
            UIManager uiManager = PuckRefs.Find<UIManager>();
            VisualElement root = uiManager != null ? uiManager.RootVisualElement : null;
            if (root != null)
            {
                RemoveVisualElement(root.Q<Button>("PuckReplayModMainMenuButton"));
                RemoveVisualElement(root.Q<Button>("PuckReplayModPauseMenuButton"));
            }

            this.mainMenuButtonAttached = false;
            this.pauseMenuButtonAttached = false;
            this.mainMenuReplayButton = null;
            this.pauseMenuReplayButton = null;
            this.mainMenuReplayUpdateBadge = null;
            this.pauseMenuReplayUpdateBadge = null;
        }

        private static void RemoveVisualElement(VisualElement element)
        {
            if (element != null && element.parent != null)
            {
                element.parent.Remove(element);
            }
        }

        public void Tick()
        {
            this.PollManagerCloseHotkey();
            this.PollPlaybackKeysHelpEscape();
            if (!ReplayHotkeySettingsSection.IsListening)
            {
                this.PollPlaybackTransportHotkeys();
                this.PollCaptureModeHotkey();
                this.PollScreenshotHotkey();
                this.PollDisplayHotkeys();
                this.PollHeldPlaybackControl();
            }

            this.TickPendingScreenshotAfterAuth();
            this.TickPhotoStatusLabel();
            if (!(this.screenshotCaptureInProgress && this.screenshotHidePlaybackUi))
            {
                this.RefreshStatusIndicator();
                this.RefreshPlaybackStatus();
                this.ResetCaptureModeWhenPlaybackEnds();
                this.RefreshPlaybackControls();
                this.ApplyCaptureModeVisibility();
            }

            this.TickCaptureWorldVisibility();
            this.TickClosestPlayerVisibility();
            this.TickHideSticksVisibility();
            this.TickPhotoModeFieldOfView();
            this.TickVanillaStickOverride();
            this.TickReplayLibraryIndex();
            this.TickPhlLibrary();
            this.PollUpdateCheck();
            this.PollOptimizationTask();
        }

        public void TryAttachToExistingUi()
        {
            UIManager uiManager = PuckRefs.Find<UIManager>();
            if (uiManager == null || uiManager.RootVisualElement == null)
            {
                return;
            }

            this.AttachRoot(uiManager);
            this.AttachMainMenuButton(uiManager.RootVisualElement);
            this.AttachPauseMenuButton(uiManager.RootVisualElement);
        }

        public void AttachRoot(UIManager uiManager)
        {
            if (uiManager == null || uiManager.RootVisualElement == null)
            {
                return;
            }

            if (this.root != null && this.root.parent == null)
            {
                this.root = null;
                this.managerPanel = null;
                this.contentHost = null;
                this.content = null;
                this.playbackControlsAnchor = null;
                this.playbackControlsPanel = null;
                this.playbackTimelineTrack = null;
                this.playbackProgressBar = null;
                this.playbackTimelineTooltip = null;
                this.playbackPlayPauseButton = null;
                this.playbackCaptureModeButton = null;
                this.HidePlaybackPhotoMenu();
                this.UnhookPlaybackPhotoMenuOutsideClose();
                this.playbackPhotoModeButton = null;
                this.playbackPhotoMenu = null;
                this.playbackPhotoMenuItemPhoto = null;
                this.playbackPhotoMenuItemClosest = null;
                this.playbackPhotoMenuItemBodies = null;
                this.playbackPhotoMenuItemHideSticks = null;
                this.playbackPhotoMenuItemVanillaSticks = null;
                this.playbackPhotoMenuItemJersey = null;
                this.playbackPhotoMenuOpen = false;
                this.playbackPlayPauseIcon = null;
                this.playbackTimeLabel = null;
                this.playbackTimeElapsedLabel = null;
                this.playbackTimeTotalLabel = null;
                this.playbackKeysHelpButton = null;
                this.HidePlaybackKeysHelpOverlay();
                this.playbackSpeedDropdown = null;
                this.playbackGameDropdown = null;
                this.playbackCameraModeDropdown = null;
                this.playbackCameraTargetDropdown = null;
                this.playbackCameraTargets.Clear();
                this.statusLabel = null;
                this.timelineLabel = null;
                this.playbackUiMouseRequiredApplied = false;
                this.loadedPlaybackTimelineFilePath = null;
                this.playbackTimelineIndexConfirmed = false;
                this.playbackTimelineMarkers.Clear();
                this.playbackGameSegments.Clear();
                this.playbackGameSegmentHighlights.Clear();
                this.selectedPlaybackGameChoice = "Full replay";
                this.ReplayList = null;
                this.StorageLabel = null;
                this.StorageUsageLabel = null;
                this.StorageRecoveryLabel = null;
                this.PlaybackLabel = null;
                this.updateStatusLabel = null;
                this.updateBadgeButton = null;
                this.premiumStatusLabel = null;
                this.premiumBadgeButton = null;
                this.premiumSignOutButton = null;
                this.storageBadgeButton = null;
                this.RestoreCaptureHiddenElements();
                this.sectionButtons.Clear();
                this.isManagerVisible = false;
                this.mainMenuButtonAttached = false;
                this.pauseMenuButtonAttached = false;
                this.mainMenuReplayButton = null;
                this.pauseMenuReplayButton = null;
                this.mainMenuReplayUpdateBadge = null;
                this.pauseMenuReplayUpdateBadge = null;
            }

            if (this.root != null)
            {
                return;
            }

            this.root = new VisualElement
            {
                name = "PuckReplayModRoot"
            };
            this.root.style.position = Position.Absolute;
            this.root.style.left = 0f;
            this.root.style.right = 0f;
            this.root.style.top = 0f;
            this.root.style.bottom = 0f;
            this.root.pickingMode = PickingMode.Ignore;

            this.CreateStatusIndicator();
            this.CreateTimelineIndicator();
            this.CreatePlaybackControlsPanel();
            this.CreateManagerPanel();
            uiManager.RootVisualElement.Add(this.root);
            this.SyncMainMenuVisibilityFromUi();
            this.RefreshStatusIndicator();
            this.RefreshTimelineIndicator();
        }

        public void AttachMainMenuButton(VisualElement rootVisualElement)
        {
            if (this.mainMenuButtonAttached)
            {
                return;
            }

            VisualElement mainMenu = rootVisualElement != null ? rootVisualElement.Q<VisualElement>("MainMenu") : null;
            Button button;
            Label badge;
            this.mainMenuButtonAttached = this.AttachReplayButton(mainMenu, "PuckReplayModMainMenuButton", out button, out badge);
            this.mainMenuReplayButton = button;
            this.mainMenuReplayUpdateBadge = badge;
            this.RefreshMenuUpdateBadges();
            this.StartAutomaticUpdateCheck();
        }

        public void AttachPauseMenuButton(VisualElement rootVisualElement)
        {
            if (this.pauseMenuButtonAttached)
            {
                return;
            }

            VisualElement pauseMenu = rootVisualElement != null ? rootVisualElement.Q<VisualElement>("PauseMenu") : null;
            Button button;
            Label badge;
            this.pauseMenuButtonAttached = this.AttachReplayButton(pauseMenu, "PuckReplayModPauseMenuButton", out button, out badge);
            this.pauseMenuReplayButton = button;
            this.pauseMenuReplayUpdateBadge = badge;
            this.RefreshMenuUpdateBadges();
            this.StartAutomaticUpdateCheck();
        }

        internal void SaveSettings()
        {
            this.settings.Save();
            this.RefreshLibraryText();
            this.RefreshStorageUsage();
        }

        internal void RefreshLibraryText()
        {
            if (this.StorageLabel == null)
            {
                return;
            }

            int replayCount = 0;
            if (Directory.Exists(this.storage.ReplaysDirectory))
            {
                replayCount = Directory.GetFiles(this.storage.ReplaysDirectory, "*" + ReplayModConstants.ReplayFileExtension).Length;
            }

            string recordingState = this.recorder.IsInstantReplayBuffering
                ? "Instant Replay buffering"
                : (this.recorder.IsRecording ? "Recording now" : (this.settings.RecordingMode == ReplayRecordingMode.AutomaticSave ? "Ready to record" : "Manual recording mode"));
            this.StorageLabel.text = "Saved replays: " + replayCount + "\nStatus: " + recordingState + "\nRecord rate: " + ReplayRecordingSettingsSection.FormatCaptureRate(this.settings.CaptureTickRate);
        }

        internal void RefreshReplayList()
        {
            ReplayLibrarySection.RefreshReplayList(this);
        }

        internal void SetReplayLibrarySearchText(string value)
        {
            this.replayLibrarySearchText = value ?? string.Empty;
            this.RefreshReplayList();
        }

        internal void SetReplayLibraryFilterMode(string value)
        {
            this.replayLibraryFilterMode = string.IsNullOrEmpty(value) ? "All" : value;
            this.RefreshReplayList();
        }

        internal void EnsureReplayLibraryFilterMode(string value)
        {
            this.replayLibraryFilterMode = string.IsNullOrEmpty(value) ? "All" : value;
        }

        internal void SetReplayLibraryOnlyMyGames(bool value)
        {
            this.replayLibraryOnlyMyGames = value;
            if (value && this.phlLibrary != null && this.phlLibrary.AuthState != PhlAuthState.SignedIn)
            {
                this.SignInPhlLibrary();
            }
            else if (value && this.phlLibrary != null && this.phlLibrary.AuthState == PhlAuthState.SignedIn)
            {
                this.phlLibrary.RefreshCatalog(this.IsLocalLibrarySource ? null : this.replayLibrarySource);
            }

            this.RefreshReplayList();
        }

        internal void SetReplayLibrarySortCategory(string value)
        {
            this.replayLibrarySortCategory = string.IsNullOrEmpty(value) ? "Recorded date" : value;
            this.RefreshReplayList();
        }

        internal void SetReplayLibrarySortDirection(string value)
        {
            this.replayLibrarySortDirection = string.IsNullOrEmpty(value) ? "Descending" : value;
            this.RefreshReplayList();
        }

        internal void SetReplayLibrarySource(string value)
        {
            string next = string.IsNullOrEmpty(value) ? "Local" : value;
            if (string.Equals(this.replayLibrarySource, next, StringComparison.Ordinal))
            {
                this.RefreshReplayList();
                this.UpdateLibrarySourceButtons();
                return;
            }

            this.replayLibrarySource = next;
            if (!this.IsLocalLibrarySource && this.phlLibrary != null)
            {
                this.phlLibrary.EnsureDivisionLoaded(next);
            }

            this.RefreshReplayList();
            this.UpdateLibrarySourceButtons();
            this.RefreshPhlLibraryPanel();
        }

        internal void SetReplayLibrarySeason(string value)
        {
            string next = ReplayModSettings.NormalizePhlLibrarySeason(value);
            if (string.Equals(this.replayLibrarySeason, next, StringComparison.Ordinal))
            {
                return;
            }

            this.replayLibrarySeason = next;
            if (this.settings != null)
            {
                this.settings.PhlLibrarySeason = next;
                this.settings.Save();
            }

            if (this.phlLibrary != null)
            {
                this.phlLibrary.SetLibrarySeason(ReplayModSettings.PhlLibrarySeasonNumber(next));
            }

            this.EnsureReplayLibraryFilterMode("All");
            this.RefreshPhlLibraryPanel();
            this.RefreshReplayList();
        }

        internal bool IsLocalLibrarySource
        {
            get { return string.IsNullOrEmpty(this.replayLibrarySource) || string.Equals(this.replayLibrarySource, "Local", StringComparison.OrdinalIgnoreCase); }
        }

        internal void BindLibrarySourceButtons(IEnumerable<Button> buttons)
        {
            this.librarySourceButtons.Clear();
            if (buttons != null)
            {
                this.librarySourceButtons.AddRange(buttons);
            }

            this.UpdateLibrarySourceButtons();
        }

        internal void UpdateLibrarySourceButtons()
        {
            for (int i = 0; i < this.librarySourceButtons.Count; i++)
            {
                Button button = this.librarySourceButtons[i];
                if (button == null)
                {
                    continue;
                }

                string source = !string.IsNullOrEmpty(button.viewDataKey)
                    ? button.viewDataKey
                    : (button.userData as string ?? "Local");
                bool selected = string.Equals(source, this.replayLibrarySource, StringComparison.OrdinalIgnoreCase);
                button.userData = source;
                button.style.backgroundColor = selected
                    ? new StyleColor(new Color(0.7f, 0.7f, 0.7f, 1f))
                    : new StyleColor(ReplayUiTools.ControlColor);
                button.style.height = 34f;
                button.style.minHeight = 34f;
                button.style.maxHeight = 34f;
                button.style.marginRight = 6f;
                button.style.paddingLeft = 12f;
                button.style.paddingRight = 12f;
                button.style.width = StyleKeyword.Auto;
                button.style.minWidth = StyleKeyword.Auto;
                button.style.flexGrow = 0f;
                button.style.flexShrink = 0f;
                button.style.flexDirection = FlexDirection.Row;
                button.style.alignItems = Align.Center;
                button.style.justifyContent = Justify.Center;
                Label label = button.Q<Label>("PuckReplayModLibrarySourceLabel");
                if (label != null)
                {
                    label.style.color = selected ? Color.black : Color.white;
                }
            }
        }

        internal void SignInPhlLibrary()
        {
            if (this.phlLibrary == null)
            {
                return;
            }

            this.phlLibrary.SignIn();
            this.lastPhlAuthState = this.phlLibrary.AuthState;
            this.lastPhlIsPremium = this.phlLibrary.IsPremium;
            this.RefreshPremiumBadge();
            this.RefreshPhlLibraryPanel();
            this.RefreshReplayList();
        }

        internal void SignOutPhlLibrary()
        {
            if (this.phlLibrary == null)
            {
                return;
            }

            this.pendingPhlPlayEntry = null;
            this.pendingPhlSaveEntry = null;
            this.phlLibrary.SignOut();
            this.RefreshPhlLibraryPanel();
            this.RefreshReplayList();
        }

        internal void CancelPhlDownload()
        {
            if (this.phlLibrary == null || !this.phlLibrary.DownloadInProgress)
            {
                return;
            }

            this.pendingPhlPlayEntry = null;
            this.pendingPhlSaveEntry = null;
            this.phlLibrary.CancelDownload("Download canceled.");
            this.RefreshPhlLibraryPanel();
            this.RefreshReplayList();
        }

        internal void RequestPhlPlay(PhlLibraryEntry entry)
        {
            if (entry == null || this.phlLibrary == null)
            {
                return;
            }

            if (!entry.Available)
            {
                return;
            }

            if (this.phlLibrary.DownloadInProgress || this.phlLibrary.AuthState == PhlAuthState.Authenticating)
            {
                return;
            }

            this.pendingPhlSaveEntry = null;
            string localPath;
            if (ReplayLibrarySection.TryResolveLocalPhlReplayPath(this, entry, out localPath))
            {
                this.pendingPhlPlayEntry = null;
                this.PlaySavedPhlReplay(entry, localPath);
                return;
            }

            if (!this.EnsurePhlSteamSession(entry, true))
            {
                return;
            }

            this.pendingPhlPlayEntry = null;
            this.BeginPhlDownloadAndPlay(entry);
        }

        internal void RequestPhlSave(PhlLibraryEntry entry)
        {
            if (entry == null || this.phlLibrary == null)
            {
                return;
            }

            if (!entry.Available)
            {
                return;
            }

            if (this.phlLibrary.DownloadInProgress || this.phlLibrary.AuthState == PhlAuthState.Authenticating)
            {
                return;
            }

            this.pendingPhlPlayEntry = null;
            if (!this.EnsurePhlSteamSession(entry, false))
            {
                return;
            }

            this.pendingPhlSaveEntry = null;
            this.BeginPhlDownloadAndSave(entry);
        }

        /// <summary>
        /// Returns false when play/save should wait for Steam sign-in or (league only) Premium.
        /// PUGs need a free Steam sign-in; D1/D2/D3 also require PHL Premium.
        /// </summary>
        private bool EnsurePhlSteamSession(PhlLibraryEntry entry, bool forPlay)
        {
            string token;
            bool hasToken = this.phlLibrary.TryGetBearerToken(out token);
            if (!hasToken)
            {
                if (forPlay)
                {
                    this.pendingPhlPlayEntry = entry;
                }
                else
                {
                    this.pendingPhlSaveEntry = entry;
                }

                this.SignInPhlLibrary();
                return false;
            }

            if (entry != null && entry.RequiresPremium && !this.phlLibrary.IsPremium)
            {
                if (forPlay)
                {
                    this.pendingPhlPlayEntry = null;
                }
                else
                {
                    this.pendingPhlSaveEntry = null;
                }

                Application.OpenURL(ReplayModConstants.PhlPremiumUrl);
                this.RefreshPhlLibraryPanel();
                return false;
            }

            return true;
        }

        private void PlaySavedPhlReplay(PhlLibraryEntry entry, string localPath)
        {
            if (entry == null || string.IsNullOrEmpty(localPath) || !File.Exists(localPath))
            {
                return;
            }

            this.activePhotoTeamContext = PhlPhotoTeamContext.FromLibraryEntry(entry);
            string bearerToken = null;
            if (this.phlLibrary != null)
            {
                this.phlLibrary.TryGetBearerToken(out bearerToken);
            }

            this.phlJerseys.PrepareAndEquip(entry, bearerToken, delegate
            {
                this.PlayReplay(localPath, false);
                if (this.playback == null || !this.playback.IsPlaybackActive)
                {
                    this.phlJerseys.Restore();
                }
            });
        }

        private void BeginPhlDownloadAndPlay(PhlLibraryEntry entry)
        {
            if (entry == null || this.phlLibrary == null)
            {
                return;
            }

            bool autoDelete = this.settings != null && this.settings.PhlAutoDeleteAfterPlayback;
            this.phlLibrary.DownloadAndPlay(entry, autoDelete, delegate(string path, bool ephemeral)
            {
                this.RefreshLibraryText();
                if (!ephemeral)
                {
                    this.SetReplayLibrarySource("Local");
                    this.RefreshReplayList();
                }
                else
                {
                    this.RefreshReplayList();
                }

                string bearerToken = null;
                if (this.phlLibrary != null)
                {
                    this.phlLibrary.TryGetBearerToken(out bearerToken);
                }

                this.activePhotoTeamContext = PhlPhotoTeamContext.FromLibraryEntry(entry);
                this.phlJerseys.PrepareAndEquip(entry, bearerToken, delegate
                {
                    this.PlayReplay(path, ephemeral);
                    if (this.playback == null || !this.playback.IsPlaybackActive)
                    {
                        this.phlJerseys.Restore();
                        this.activePhotoTeamContext = null;
                    }

                    this.RefreshPlaybackPhotoMenu();
                });
            });
            ReplayLibrarySection.RefreshPhlFeedbackOnly(this);
            this.RefreshReplayList();
        }

        private void BeginPhlDownloadAndSave(PhlLibraryEntry entry)
        {
            if (entry == null || this.phlLibrary == null)
            {
                return;
            }

            this.phlLibrary.DownloadAndPlay(entry, false, delegate(string path, bool ephemeral)
            {
                this.RefreshLibraryText();
                this.RefreshReplayList();
            });
            ReplayLibrarySection.RefreshPhlFeedbackOnly(this);
            this.RefreshReplayList();
        }

        private void TryConsumePendingPhlPlayAfterAuth()
        {
            if (this.phlLibrary == null || this.phlLibrary.AuthState == PhlAuthState.Authenticating)
            {
                return;
            }

            if (this.pendingPhlSaveEntry != null)
            {
                PhlLibraryEntry saveEntry = this.pendingPhlSaveEntry;
                if (this.phlLibrary.AuthState == PhlAuthState.Authenticating)
                {
                    return;
                }

                if (this.phlLibrary.AuthState != PhlAuthState.SignedIn)
                {
                    this.pendingPhlSaveEntry = null;
                    return;
                }

                string saveToken;
                if (!this.phlLibrary.TryGetBearerToken(out saveToken))
                {
                    return;
                }

                this.pendingPhlSaveEntry = null;
                if (saveEntry.RequiresPremium && !this.phlLibrary.IsPremium)
                {
                    Application.OpenURL(ReplayModConstants.PhlPremiumUrl);
                    this.RefreshPhlLibraryPanel();
                    return;
                }

                this.BeginPhlDownloadAndSave(saveEntry);
                return;
            }

            if (this.pendingPhlPlayEntry == null)
            {
                return;
            }

            PhlLibraryEntry entry = this.pendingPhlPlayEntry;
            if (this.phlLibrary.AuthState == PhlAuthState.Authenticating)
            {
                return;
            }

            if (this.phlLibrary.AuthState != PhlAuthState.SignedIn)
            {
                this.pendingPhlPlayEntry = null;
                return;
            }

            string playToken;
            if (!this.phlLibrary.TryGetBearerToken(out playToken))
            {
                return;
            }

            this.pendingPhlPlayEntry = null;
            string localPath;
            if (ReplayLibrarySection.TryResolveLocalPhlReplayPath(this, entry, out localPath))
            {
                this.PlaySavedPhlReplay(entry, localPath);
                return;
            }

            if (entry.RequiresPremium && !this.phlLibrary.IsPremium)
            {
                Application.OpenURL(ReplayModConstants.PhlPremiumUrl);
                this.RefreshPhlLibraryPanel();
                return;
            }

            this.BeginPhlDownloadAndPlay(entry);
        }

        internal void RefreshPhlCatalog()
        {
            if (this.phlLibrary == null)
            {
                return;
            }

            this.phlLibrary.RefreshCatalog(this.IsLocalLibrarySource ? null : this.replayLibrarySource);
            this.RefreshPhlLibraryPanel();
            this.RefreshReplayList();
        }

        internal void RefreshStorageUsage()
        {
            ReplayStorageSection.RefreshStorageUsage(this);
            this.RefreshStorageBadge();
        }

        internal void PlayReplay(string filePath)
        {
            // Local library / non-PHL plays should not keep a prior cloud gameId on photos.
            this.activePhotoTeamContext = null;
            this.PlayReplay(filePath, false);
        }

        internal void PlayReplay(string filePath, bool deleteAfterPlayback)
        {
            if (this.recorder.IsRecording)
            {
                ReplayModLog.Warning("Cannot start replay playback while recording a live session.");
                return;
            }

            try
            {
                this.playback.Play(filePath, deleteAfterPlayback);
                this.RefreshPlaybackStatus();
                this.RefreshPlaybackControls();
                this.HideManager();
            }
            catch (Exception exception)
            {
                ReplayModLog.Warning("Failed to play replay " + filePath + ": " + exception.Message);
            }
        }

        internal void DeleteReplay(ReplayFileSummary replay)
        {
            if (replay == null || string.IsNullOrEmpty(replay.FilePath))
            {
                return;
            }

            try
            {
                this.storage.DeleteReplay(replay.FilePath);
                this.RefreshLibraryText();
                this.RefreshReplayList();
                this.RefreshStorageUsage();
            }
            catch (Exception exception)
            {
                ReplayModLog.Warning("Failed to delete replay " + replay.FilePath + ": " + exception.Message);
            }
        }

        internal void RenameReplay(ReplayFileSummary replay, string displayName)
        {
            if (replay == null || string.IsNullOrEmpty(replay.FilePath))
            {
                return;
            }

            try
            {
                this.storage.SetReplayDisplayName(replay.FilePath, displayName);
                this.RefreshReplayList();
            }
            catch (Exception exception)
            {
                ReplayModLog.Warning("Failed to rename replay " + replay.FilePath + ": " + exception.Message);
            }
        }

        internal void SetReplayFavorite(ReplayFileSummary replay, bool isFavorite)
        {
            if (replay == null || string.IsNullOrEmpty(replay.FilePath))
            {
                return;
            }

            try
            {
                this.storage.SetReplayFavorite(replay.FilePath, isFavorite);
                this.RefreshReplayList();
            }
            catch (Exception exception)
            {
                ReplayModLog.Warning("Failed to update replay favorite " + replay.FilePath + ": " + exception.Message);
            }
        }

        internal void OptimizeReplay(ReplayFileSummary replay)
        {
            if (replay == null || string.IsNullOrEmpty(replay.FilePath))
            {
                return;
            }

            if (this.recorder != null && this.recorder.IsRecording)
            {
                this.SetReplayLibraryStatus("Stop recording before optimizing replay files.", true);
                this.RefreshReplayList();
                return;
            }

            if (this.playback != null && this.playback.IsPlaybackActive)
            {
                this.SetReplayLibraryStatus("Exit replay playback before optimizing replay files.", true);
                this.RefreshReplayList();
                return;
            }

            if (this.IsOptimizationRunning())
            {
                this.RefreshReplayList();
                return;
            }

            string filePath = replay.FilePath;
            string fileName = replay.FileName;
            this.StartOptimizationTask("Optimizing Replay", fileName, delegate(Action<ReplayOptimizationProgress> progress, CancellationToken cancellationToken)
            {
                return this.storage.OptimizeReplay(filePath, progress, cancellationToken);
            });
        }

        internal void OptimizeAllReplays()
        {
            if (this.recorder != null && this.recorder.IsRecording)
            {
                this.SetReplayLibraryStatus("Stop recording before optimizing replay files.", true);
                return;
            }

            if (this.playback != null && this.playback.IsPlaybackActive)
            {
                this.SetReplayLibraryStatus("Exit replay playback before optimizing replay files.", true);
                return;
            }

            if (this.IsOptimizationRunning())
            {
                return;
            }

            this.ShowOptimizeAllConfirmation();
        }

        private void StartOptimizeAllReplays()
        {
            this.HideOptimizeAllConfirmation();
            if (this.recorder != null && this.recorder.IsRecording)
            {
                this.SetReplayLibraryStatus("Stop recording before optimizing replay files.", true);
                return;
            }

            if (this.playback != null && this.playback.IsPlaybackActive)
            {
                this.SetReplayLibraryStatus("Exit replay playback before optimizing replay files.", true);
                return;
            }

            if (this.IsOptimizationRunning())
            {
                return;
            }

            this.StartOptimizationTask("Optimizing Replay Library", "Preparing replay optimization...", delegate(Action<ReplayOptimizationProgress> progress, CancellationToken cancellationToken)
            {
                return this.storage.OptimizeAllReplays(progress, cancellationToken);
            });
        }

        private void ShowOptimizeAllConfirmation()
        {
            if (this.managerPanel == null)
            {
                this.StartOptimizeAllReplays();
                return;
            }

            this.HideOptimizeAllConfirmation();

            this.optimizeAllConfirmationOverlay = new VisualElement();
            this.optimizeAllConfirmationOverlay.style.position = Position.Absolute;
            this.optimizeAllConfirmationOverlay.style.left = 0f;
            this.optimizeAllConfirmationOverlay.style.right = 0f;
            this.optimizeAllConfirmationOverlay.style.top = 0f;
            this.optimizeAllConfirmationOverlay.style.bottom = 0f;
            this.optimizeAllConfirmationOverlay.style.alignItems = Align.Center;
            this.optimizeAllConfirmationOverlay.style.justifyContent = Justify.Center;
            this.optimizeAllConfirmationOverlay.style.backgroundColor = new Color(0f, 0f, 0f, 0.58f);
            this.optimizeAllConfirmationOverlay.pickingMode = PickingMode.Position;

            VisualElement dialog = new VisualElement();
            dialog.style.width = 520f;
            dialog.style.maxWidth = new StyleLength(new Length(86f, LengthUnit.Percent));
            dialog.style.backgroundColor = new Color(0.11f, 0.11f, 0.11f, 1f);
            dialog.style.paddingLeft = 18f;
            dialog.style.paddingRight = 18f;
            dialog.style.paddingTop = 16f;
            dialog.style.paddingBottom = 16f;
            dialog.style.borderTopLeftRadius = 6f;
            dialog.style.borderTopRightRadius = 6f;
            dialog.style.borderBottomLeftRadius = 6f;
            dialog.style.borderBottomRightRadius = 6f;

            Label title = ReplayUiTools.CreateConfigurationLabel("Optimize All Replays?");
            title.style.fontSize = 18f;
            title.style.color = Color.white;
            title.style.marginBottom = 8f;
            dialog.Add(title);

            Label warning = ReplayUiTools.CreateConfigurationLabel(
                "Replay optimization rewrites saved replay files using slower post-recording compression. It is designed to keep the original file until the optimized file is ready, but you should back up important replays before running a large batch.\n\n" +
                "If anything looks wrong afterward, keep the original backup and let us know which replay file caused trouble.");
            warning.style.whiteSpace = WhiteSpace.Normal;
            warning.style.color = ReplayUiTools.MutedTextColor;
            warning.style.marginBottom = 14f;
            dialog.Add(warning);

            VisualElement actionRow = new VisualElement();
            actionRow.style.flexDirection = FlexDirection.Row;
            actionRow.style.justifyContent = Justify.FlexEnd;
            dialog.Add(actionRow);

            Button openFolderButton = ReplayUiTools.CreateButton("OPEN REPLAY FOLDER", this.OpenReplayFolder);
            openFolderButton.style.marginRight = 8f;
            actionRow.Add(openFolderButton);

            Button cancelButton = ReplayUiTools.CreateButton("CANCEL", this.HideOptimizeAllConfirmation);
            cancelButton.style.marginRight = 8f;
            actionRow.Add(cancelButton);

            Button confirmButton = ReplayUiTools.CreateButton("OPTIMIZE ALL", this.StartOptimizeAllReplays);
            actionRow.Add(confirmButton);

            this.optimizeAllConfirmationOverlay.Add(dialog);
            this.managerPanel.Add(this.optimizeAllConfirmationOverlay);
        }

        private void HideOptimizeAllConfirmation()
        {
            if (this.optimizeAllConfirmationOverlay != null && this.optimizeAllConfirmationOverlay.parent != null)
            {
                this.optimizeAllConfirmationOverlay.parent.Remove(this.optimizeAllConfirmationOverlay);
            }

            this.optimizeAllConfirmationOverlay = null;
        }

        private bool IsOptimizationRunning()
        {
            if (this.optimizationTask != null && !this.optimizationTask.IsCompleted)
            {
                this.SetReplayLibraryStatus("Replay optimization is already running.", true);
                this.ShowOptimizationOverlay("Optimizing Replays", "Replay optimization is already running...");
                return true;
            }

            return false;
        }

        private void StartOptimizationTask(string title, string initialMessage, Func<Action<ReplayOptimizationProgress>, CancellationToken, ReplayOptimizationResult> action)
        {
            if (action == null)
            {
                return;
            }

            lock (this.optimizationProgressLock)
            {
                this.optimizationProgress = new ReplayOptimizationProgress
                {
                    FoundCount = 1,
                    ProcessedCount = 0,
                    Message = initialMessage ?? "Preparing replay optimization..."
                };
                this.optimizationCompletedResult = null;
                this.optimizationProgressFinished = false;
                this.optimizationProgressIsError = false;
            }

            if (this.optimizationCancellation != null)
            {
                this.optimizationCancellation.Cancel();
            }

            this.optimizationCancellation = new CancellationTokenSource();
            this.ShowOptimizationOverlay(title, initialMessage);
            CancellationToken cancellationToken = this.optimizationCancellation.Token;
            this.optimizationTask = Task.Run(delegate
            {
                return action(this.StoreOptimizationProgress, cancellationToken);
            });
        }

        private void StoreOptimizationProgress(ReplayOptimizationProgress progress)
        {
            lock (this.optimizationProgressLock)
            {
                this.optimizationProgress = progress != null ? progress.Clone() : null;
            }
        }

        private void PollOptimizationTask()
        {
            if (this.optimizationTask == null)
            {
                return;
            }

            this.RefreshOptimizationOverlay();
            if (!this.optimizationTask.IsCompleted || this.optimizationProgressFinished)
            {
                return;
            }

            ReplayOptimizationResult result = null;
            bool isError = false;
            string message;
            try
            {
                result = this.optimizationTask.Result;
                message = this.FormatOptimizationResult(result);
            }
            catch (Exception exception)
            {
                isError = true;
                message = "Replay optimization failed: " + this.GetTaskExceptionMessage(exception);
                ReplayModLog.Warning(message);
            }

            lock (this.optimizationProgressLock)
            {
                this.optimizationCompletedResult = result;
                this.optimizationProgressFinished = true;
                this.optimizationProgressIsError = isError || (result != null && result.FailedCount > 0);
            }

            this.SetReplayLibraryStatus(message, this.optimizationProgressIsError);
            this.RefreshLibraryText();
            this.RefreshReplayList();
            this.RefreshStorageUsage();
            this.RefreshOptimizationOverlay();
            this.optimizationTask = null;
            if (this.optimizationCancellation != null)
            {
                this.optimizationCancellation.Dispose();
                this.optimizationCancellation = null;
            }
        }

        private string FormatOptimizationResult(ReplayOptimizationResult result)
        {
            result = result ?? new ReplayOptimizationResult();
            long savedBytes = Math.Max(0L, result.OriginalBytes - result.OptimizedBytes);
            string prefix = result.Canceled ? "Optimization canceled. " : string.Empty;
            string message = prefix + "Optimized " + result.OptimizedCount + " replay" + (result.OptimizedCount == 1 ? string.Empty : "s") +
                ", skipped " + result.SkippedCount +
                (result.FailedCount > 0 ? ", failed " + result.FailedCount : string.Empty) +
                ". Saved " + ReplayUiTools.FormatBytes(savedBytes) + ".";
            if (result.Errors != null && result.Errors.Count > 0)
            {
                message += " " + result.Errors[0];
            }

            return message;
        }

        private string GetTaskExceptionMessage(Exception exception)
        {
            AggregateException aggregateException = exception as AggregateException;
            if (aggregateException != null && aggregateException.InnerExceptions != null && aggregateException.InnerExceptions.Count > 0)
            {
                return aggregateException.InnerExceptions[0].Message;
            }

            return exception != null ? exception.Message : "Unknown error.";
        }

        private void RequestOptimizationCancel()
        {
            if (this.optimizationCancellation == null || this.optimizationCancellation.IsCancellationRequested)
            {
                return;
            }

            this.optimizationCancellation.Cancel();
            lock (this.optimizationProgressLock)
            {
                if (this.optimizationProgress != null)
                {
                    this.optimizationProgress.Canceled = true;
                    this.optimizationProgress.Message = "Canceling after the current safe checkpoint...";
                }
            }

            if (this.optimizationCancelButton != null)
            {
                this.optimizationCancelButton.text = "CANCELING...";
                this.optimizationCancelButton.SetEnabled(false);
            }

            this.RefreshOptimizationOverlay();
        }

        private void ShowOptimizationOverlay(string title, string initialMessage)
        {
            if (this.managerPanel == null)
            {
                return;
            }

            if (this.optimizationOverlay == null || this.optimizationOverlay.parent == null)
            {
                this.CreateOptimizationOverlay();
            }

            if (this.optimizationTitleLabel != null)
            {
                this.optimizationTitleLabel.text = title ?? "Optimizing Replays";
            }

            if (this.optimizationStatusLabel != null)
            {
                this.optimizationStatusLabel.text = initialMessage ?? "Preparing replay optimization...";
                this.optimizationStatusLabel.style.color = Color.white;
            }

            if (this.optimizationDetailLabel != null)
            {
                this.optimizationDetailLabel.text = "Please keep Puck open while replay files are being rewritten.";
            }

            if (this.optimizationProgressFill != null)
            {
                this.optimizationProgressFill.style.width = new StyleLength(new Length(0f, LengthUnit.Percent));
            }

            if (this.optimizationCloseButton != null)
            {
                this.optimizationCloseButton.style.display = DisplayStyle.None;
            }

            if (this.optimizationCancelButton != null)
            {
                this.optimizationCancelButton.text = "CANCEL";
                this.optimizationCancelButton.SetEnabled(true);
                this.optimizationCancelButton.style.display = DisplayStyle.Flex;
            }

            this.optimizationOverlay.style.display = DisplayStyle.Flex;
        }

        private void CreateOptimizationOverlay()
        {
            if (this.managerPanel == null)
            {
                return;
            }

            this.HideOptimizationOverlay();
            this.optimizationOverlay = new VisualElement();
            this.optimizationOverlay.style.position = Position.Absolute;
            this.optimizationOverlay.style.left = 0f;
            this.optimizationOverlay.style.right = 0f;
            this.optimizationOverlay.style.top = 0f;
            this.optimizationOverlay.style.bottom = 0f;
            this.optimizationOverlay.style.alignItems = Align.Center;
            this.optimizationOverlay.style.justifyContent = Justify.Center;
            this.optimizationOverlay.style.backgroundColor = new Color(0f, 0f, 0f, 0.58f);
            this.optimizationOverlay.pickingMode = PickingMode.Position;

            VisualElement dialog = new VisualElement();
            dialog.style.width = 460f;
            dialog.style.maxWidth = new StyleLength(new Length(82f, LengthUnit.Percent));
            dialog.style.backgroundColor = new Color(0.11f, 0.11f, 0.11f, 1f);
            dialog.style.paddingLeft = 18f;
            dialog.style.paddingRight = 18f;
            dialog.style.paddingTop = 16f;
            dialog.style.paddingBottom = 16f;
            dialog.style.borderTopLeftRadius = 6f;
            dialog.style.borderTopRightRadius = 6f;
            dialog.style.borderBottomLeftRadius = 6f;
            dialog.style.borderBottomRightRadius = 6f;

            this.optimizationTitleLabel = ReplayUiTools.CreateConfigurationLabel("Optimizing Replays");
            this.optimizationTitleLabel.style.fontSize = 18f;
            this.optimizationTitleLabel.style.color = Color.white;
            this.optimizationTitleLabel.style.marginBottom = 8f;
            dialog.Add(this.optimizationTitleLabel);

            this.optimizationStatusLabel = ReplayUiTools.CreateConfigurationLabel("Preparing replay optimization...");
            this.optimizationStatusLabel.style.color = Color.white;
            this.optimizationStatusLabel.style.marginBottom = 8f;
            this.optimizationStatusLabel.style.whiteSpace = WhiteSpace.Normal;
            dialog.Add(this.optimizationStatusLabel);

            VisualElement progressTrack = new VisualElement();
            progressTrack.style.height = 12f;
            progressTrack.style.backgroundColor = new Color(0.25f, 0.25f, 0.25f, 1f);
            progressTrack.style.marginBottom = 8f;
            progressTrack.style.overflow = Overflow.Hidden;
            progressTrack.style.borderTopLeftRadius = 4f;
            progressTrack.style.borderTopRightRadius = 4f;
            progressTrack.style.borderBottomLeftRadius = 4f;
            progressTrack.style.borderBottomRightRadius = 4f;
            dialog.Add(progressTrack);

            this.optimizationProgressFill = new VisualElement();
            this.optimizationProgressFill.style.height = new StyleLength(new Length(100f, LengthUnit.Percent));
            this.optimizationProgressFill.style.width = new StyleLength(new Length(0f, LengthUnit.Percent));
            this.optimizationProgressFill.style.backgroundColor = new Color(0.48f, 0.84f, 0.54f, 1f);
            progressTrack.Add(this.optimizationProgressFill);

            this.optimizationDetailLabel = ReplayUiTools.CreateConfigurationLabel("Please keep Puck open while replay files are being rewritten.");
            this.optimizationDetailLabel.style.color = ReplayUiTools.MutedTextColor;
            this.optimizationDetailLabel.style.fontSize = 12f;
            this.optimizationDetailLabel.style.whiteSpace = WhiteSpace.Normal;
            this.optimizationDetailLabel.style.marginBottom = 12f;
            dialog.Add(this.optimizationDetailLabel);

            VisualElement actionRow = new VisualElement();
            actionRow.style.flexDirection = FlexDirection.Row;
            actionRow.style.justifyContent = Justify.FlexEnd;
            dialog.Add(actionRow);

            this.optimizationCancelButton = ReplayUiTools.CreateButton("CANCEL", this.RequestOptimizationCancel);
            this.optimizationCancelButton.style.marginRight = 8f;
            actionRow.Add(this.optimizationCancelButton);

            this.optimizationCloseButton = ReplayUiTools.CreateButton("CLOSE", this.HideOptimizationOverlay);
            this.optimizationCloseButton.style.display = DisplayStyle.None;
            actionRow.Add(this.optimizationCloseButton);

            this.optimizationOverlay.Add(dialog);
            this.managerPanel.Add(this.optimizationOverlay);
        }

        private void RefreshOptimizationOverlay()
        {
            if (this.optimizationOverlay == null || this.optimizationOverlay.parent == null)
            {
                return;
            }

            ReplayOptimizationProgress progress;
            ReplayOptimizationResult completedResult;
            bool finished;
            bool isError;
            lock (this.optimizationProgressLock)
            {
                progress = this.optimizationProgress != null ? this.optimizationProgress.Clone() : null;
                completedResult = this.optimizationCompletedResult;
                finished = this.optimizationProgressFinished;
                isError = this.optimizationProgressIsError;
            }

            int foundCount = progress != null ? Math.Max(0, progress.FoundCount) : 0;
            int processedCount = progress != null ? Math.Max(0, progress.ProcessedCount) : 0;
            bool canceled = (progress != null && progress.Canceled) || (completedResult != null && completedResult.Canceled);
            float percent = foundCount > 0 ? Mathf.Clamp01(processedCount / (float)foundCount) * 100f : (finished ? 100f : 0f);
            if (finished)
            {
                percent = 100f;
            }

            if (this.optimizationProgressFill != null)
            {
                this.optimizationProgressFill.style.width = new StyleLength(new Length(percent, LengthUnit.Percent));
                this.optimizationProgressFill.style.backgroundColor = new StyleColor(isError ? new Color(0.78f, 0.18f, 0.14f, 1f) : new Color(0.48f, 0.84f, 0.54f, 1f));
            }

            if (this.optimizationStatusLabel != null)
            {
                this.optimizationStatusLabel.text = finished ? this.FormatOptimizationResult(completedResult) : (progress != null ? progress.Message : "Optimizing replay files...");
                this.optimizationStatusLabel.style.color = isError ? new Color(1f, 0.62f, 0.55f, 1f) : (canceled ? new Color(1f, 0.86f, 0.42f, 1f) : Color.white);
            }

            if (this.optimizationDetailLabel != null)
            {
                long originalBytes = progress != null ? progress.OriginalBytes : 0L;
                long optimizedBytes = progress != null ? progress.OptimizedBytes : 0L;
                if (finished && completedResult != null)
                {
                    originalBytes = completedResult.OriginalBytes;
                    optimizedBytes = completedResult.OptimizedBytes;
                    processedCount = completedResult.FoundCount;
                    foundCount = completedResult.FoundCount;
                }

                long savedBytes = Math.Max(0L, originalBytes - optimizedBytes);
                string current = progress != null && !string.IsNullOrEmpty(progress.CurrentFileName) && !finished
                    ? "\nCurrent: " + progress.CurrentFileName
                    : string.Empty;
                int optimizedCount = progress != null ? progress.OptimizedCount : 0;
                int skippedCount = progress != null ? progress.SkippedCount : 0;
                int failedCount = progress != null ? progress.FailedCount : 0;
                if (finished && completedResult != null)
                {
                    optimizedCount = completedResult.OptimizedCount;
                    skippedCount = completedResult.SkippedCount;
                    failedCount = completedResult.FailedCount;
                }

                this.optimizationDetailLabel.text =
                    "Processed: " + processedCount + " / " + foundCount +
                    "\nOptimized: " + optimizedCount + "    Skipped: " + skippedCount + "    Failed: " + failedCount +
                    "\nSaved so far: " + ReplayUiTools.FormatBytes(savedBytes) +
                    current;
            }

            if (this.optimizationCloseButton != null)
            {
                this.optimizationCloseButton.style.display = finished ? DisplayStyle.Flex : DisplayStyle.None;
            }

            if (this.optimizationCancelButton != null)
            {
                this.optimizationCancelButton.style.display = finished ? DisplayStyle.None : DisplayStyle.Flex;
                if (canceled && !finished)
                {
                    this.optimizationCancelButton.text = "CANCELING...";
                    this.optimizationCancelButton.SetEnabled(false);
                }
            }
        }

        private void HideOptimizationOverlay()
        {
            if (this.optimizationOverlay != null && this.optimizationOverlay.parent != null)
            {
                this.optimizationOverlay.parent.Remove(this.optimizationOverlay);
            }

            this.optimizationOverlay = null;
            this.optimizationTitleLabel = null;
            this.optimizationStatusLabel = null;
            this.optimizationDetailLabel = null;
            this.optimizationProgressFill = null;
            this.optimizationCancelButton = null;
            this.optimizationCloseButton = null;
        }

        internal void OpenReplayLocation(ReplayFileSummary replay)
        {
            if (replay == null || string.IsNullOrEmpty(replay.FilePath))
            {
                return;
            }

            try
            {
                if (File.Exists(replay.FilePath))
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "explorer.exe",
                        Arguments = "/select,\"" + replay.FilePath + "\"",
                        UseShellExecute = true
                    });
                    return;
                }

                if (Directory.Exists(this.storage.ReplaysDirectory))
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = this.storage.ReplaysDirectory,
                        UseShellExecute = true
                    });
                }
            }
            catch (Exception exception)
            {
                ReplayModLog.Warning("Failed to open replay location " + replay.FilePath + ": " + exception.Message);
            }
        }

        internal void CopyReplayPath(ReplayFileSummary replay)
        {
            if (replay == null || string.IsNullOrEmpty(replay.FilePath))
            {
                return;
            }

            GUIUtility.systemCopyBuffer = replay.FilePath;
            ReplayModLog.Info("Copied replay path to clipboard: " + replay.FilePath);
        }

        internal void ToggleReplayImportPanel()
        {
            this.isReplayImportPanelVisible = !this.isReplayImportPanelVisible;
            if (this.isReplayImportPanelVisible)
            {
                this.replayImportStatusMessage = "Put .puckreplay files in the Imports folder, then click Import Files.";
                this.OpenImportsFolder();
            }

            this.RefreshReplayList();
        }

        internal void ImportReplaysFromImportsFolder()
        {
            try
            {
                ReplayImportBatchResult result = this.storage.ImportReplaysFromImportsFolder();
                if (result.FoundCount == 0)
                {
                    this.SetReplayLibraryStatus("No .puckreplay files were found in the Imports folder.", false);
                    this.replayImportStatusMessage = "No .puckreplay files were found in the Imports folder.";
                    this.RefreshReplayList();
                    return;
                }

                if (result.FailedCount > 0)
                {
                    string firstError = result.Errors != null && result.Errors.Count > 0 ? " " + result.Errors[0] : string.Empty;
                    this.SetReplayLibraryStatus("Imported " + result.ImportedCount + " of " + result.FoundCount + " replay files." + firstError, true);
                    this.replayImportStatusMessage = this.replayLibraryStatusMessage;
                }
                else
                {
                    this.SetReplayLibraryStatus("Imported " + result.ImportedCount + " replay file" + (result.ImportedCount == 1 ? string.Empty : "s") + ".", false);
                    this.replayImportStatusMessage = this.replayLibraryStatusMessage;
                    this.isReplayImportPanelVisible = false;
                }

                this.RefreshLibraryText();
                this.RefreshReplayList();
                this.RefreshStorageUsage();
            }
            catch (Exception exception)
            {
                this.replayImportStatusMessage = "Import failed: " + exception.Message;
                this.SetReplayLibraryStatus(this.replayImportStatusMessage, true);
                ReplayModLog.Warning("Failed to import replay: " + exception.Message);
                this.RefreshReplayList();
            }
        }

        internal void ExportReplay(ReplayFileSummary replay)
        {
            if (replay == null || string.IsNullOrEmpty(replay.FilePath))
            {
                return;
            }

            try
            {
                string exportedPath = this.storage.ExportReplay(replay.FilePath, string.IsNullOrEmpty(replay.DisplayName) ? replay.ServerName : replay.DisplayName);
                GUIUtility.systemCopyBuffer = exportedPath;
                this.SetReplayLibraryStatus("Exported " + Path.GetFileName(exportedPath) + ". Path copied to clipboard.", false);
                this.OpenExportsFolder();
                this.RefreshReplayList();
            }
            catch (Exception exception)
            {
                this.SetReplayLibraryStatus("Export failed: " + exception.Message, true);
                ReplayModLog.Warning("Failed to export replay " + replay.FilePath + ": " + exception.Message);
                this.RefreshReplayList();
            }
        }

        internal void OpenImportsFolder()
        {
            this.OpenFolder(this.storage.ImportsDirectory);
        }

        internal void OpenExportsFolder()
        {
            this.OpenFolder(this.storage.ExportsDirectory);
        }

        internal void OpenReplayFolder()
        {
            this.OpenFolder(this.storage.ReplaysDirectory);
        }

        private void OpenFolder(string folderPath)
        {
            try
            {
                if (!string.IsNullOrEmpty(folderPath))
                {
                    Directory.CreateDirectory(folderPath);
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = folderPath,
                        UseShellExecute = true
                    });
                }
            }
            catch (Exception exception)
            {
                ReplayModLog.Warning("Failed to open file location: " + exception.Message);
            }
        }

        private void SetReplayLibraryStatus(string message, bool isError)
        {
            this.replayLibraryStatusMessage = message ?? string.Empty;
            this.replayLibraryStatusIsError = isError;
        }

        internal void BindUpdateLabels(Label statusLabel, Label patchNotesLabel)
        {
            this.updateStatusLabel = statusLabel;
            this.updatePatchNotesLabel = patchNotesLabel;
            if (this.updateStatusLabel != null)
            {
                this.updateStatusLabel.text = this.updateStatusMessage;
            }

            if (this.updatePatchNotesLabel != null)
            {
                this.updatePatchNotesLabel.text = this.updatePatchNotesMessage;
            }
        }

        internal void CheckForUpdates(Label statusLabel)
        {
            this.updateStatusLabel = statusLabel;
            if (this.updateCheckTask == null || this.updateCheckTask.IsCompleted)
            {
                this.updateStatus = ReplayUpdateStatus.Unknown;
                this.updateDownloadUrl = null;
                this.SetUpdatePatchNotes("Check for updates to load the latest patch notes.");
                this.RefreshUpdateBadge();
            }

            if (this.updateCheckTask != null && !this.updateCheckTask.IsCompleted)
            {
                this.SetUpdateStatus("Already checking for updates...");
                return;
            }

            if (string.IsNullOrEmpty(ReplayModConstants.UpdateManifestUrl))
            {
                this.SetUpdateStatus("Update checking is not configured yet. Set ReplayModConstants.UpdateManifestUrl to a GitHub raw manifest URL before release.");
                return;
            }

            this.SetUpdateStatus("Checking for updates...");
            this.updateCheckTask = Task.Run(delegate
            {
                return CheckForUpdatesCore();
            });
        }

        internal string GetUpdateStatusMessage()
        {
            return this.updateStatusMessage;
        }

        internal string GetUpdatePatchNotesMessage()
        {
            return this.updatePatchNotesMessage;
        }

        internal void OpenUpdateDownloadUrl()
        {
            string url = !string.IsNullOrEmpty(this.updateDownloadUrl)
                ? this.updateDownloadUrl
                : ReplayModConstants.UpdateDownloadUrl;
            if (string.IsNullOrEmpty(url))
            {
                this.SetUpdateStatus("No update page is configured yet.");
                return;
            }

            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = url,
                    UseShellExecute = true
                });
            }
            catch (Exception exception)
            {
                ReplayModLog.Warning("Failed to open update URL " + url + ": " + exception.Message);
                this.SetUpdateStatus("Could not open update page.");
            }
        }

        internal void RefreshPlaybackStatus()
        {
            this.RefreshTimelineIndicator();
            if (this.PlaybackLabel == null)
            {
                return;
            }

            if (this.playback.IsPlaying)
            {
                this.PlaybackLabel.text = "Watching replay: " + this.FormatPlaybackTime(this.playback.CurrentTick) + " / " + this.FormatPlaybackTime(this.playback.TotalTicks);
                return;
            }

            this.PlaybackLabel.text = "Not watching a replay.";
        }

        private void RefreshPlaybackControls()
        {
            if (this.playbackControlsPanel == null)
            {
                return;
            }

            bool shouldShow = this.playback != null && this.playback.IsPlaybackActive && !this.isManagerVisible && !this.IsCaptureModeHidingPlaybackControls() && !this.screenshotHidePlaybackUi;
            this.playbackControlsPanel.style.display = shouldShow ? DisplayStyle.Flex : DisplayStyle.None;
            if (this.playbackPhotoStatusLabel != null)
            {
                bool showPhotoStatus = this.playback != null &&
                    this.playback.IsPlaybackActive &&
                    !this.isManagerVisible &&
                    !string.IsNullOrEmpty(this.photoStatusMessage);
                this.playbackPhotoStatusLabel.style.display = showPhotoStatus ? DisplayStyle.Flex : DisplayStyle.None;
                if (showPhotoStatus)
                {
                    this.playbackPhotoStatusLabel.text = this.photoStatusMessage;
                }
            }
            if (!shouldShow)
            {
                this.HidePlaybackKeysHelpOverlay();
                this.HidePlaybackPhotoMenu();
                if (this.playback == null || !this.playback.IsPlaybackActive)
                {
                    this.ClearPlaybackTimelineMarkers();
                    this.SetPlaybackUiMouseRequired(false);
                }
                else if (!this.isManagerVisible)
                {
                    this.SetPlaybackUiMouseRequired(true);
                }
                else
                {
                    this.SetPlaybackUiMouseRequired(false);
                }

                return;
            }

            this.playbackControlsPanel.pickingMode = PickingMode.Position;
            if (this.playbackProgressBar != null)
            {
                this.playbackProgressBar.pickingMode = PickingMode.Ignore;
            }

            this.SetPlaybackUiMouseRequired(true);

            int currentTick = Math.Max(0, this.playback.CurrentTick);
            int totalTicks = Math.Max(currentTick, this.playback.TotalTicks);
            this.RefreshPlaybackTimelineMarkers(totalTicks);
            if (this.playbackPlayPauseIcon != null)
            {
                this.playbackPlayPauseIcon.SetMode(this.playback.IsPaused ? PlaybackPlayPauseIconMode.Play : PlaybackPlayPauseIconMode.Pause);
            }

            if (this.playbackTimeElapsedLabel != null)
            {
                this.playbackTimeElapsedLabel.text = this.FormatPlaybackTime(currentTick);
            }

            if (this.playbackTimeTotalLabel != null)
            {
                this.playbackTimeTotalLabel.text = this.FormatPlaybackTime(totalTicks);
            }

            if (this.playbackTimeLabel != null)
            {
                this.playbackTimeLabel.text = this.FormatPlaybackTime(currentTick) + " / " + this.FormatPlaybackTime(totalTicks);
            }

            if (this.playbackCaptureModeButton != null)
            {
                this.playbackCaptureModeButton.text = this.GetPlaybackCaptureModeButtonText();
            }

            this.RefreshPlaybackPhotoMenu();

            if (this.playbackProgressBar != null)
            {
                float percent = totalTicks > 0 ? Mathf.Clamp01(currentTick / (float)totalTicks) * 100f : 0f;
                this.playbackProgressBar.style.width = new StyleLength(new Length(percent, LengthUnit.Percent));
            }

            this.RefreshPlaybackGameSegmentHighlight(totalTicks);

            bool shouldSyncDropdowns = !this.IsPlaybackDropdownInteractionActive();
            if (this.playbackSpeedDropdown != null && shouldSyncDropdowns)
            {
                string speedText = FormatSpeed(this.playback.PlaybackSpeed);
                if (this.playbackSpeedDropdown.value != speedText)
                {
                    this.playbackSpeedDropdown.SetValueWithoutNotify(speedText);
                }
            }

            if (this.playbackCameraModeDropdown != null && shouldSyncDropdowns)
            {
                string cameraModeText = FormatCameraMode(this.playback.CameraMode);
                if (this.playbackCameraModeDropdown.value != cameraModeText)
                {
                    this.playbackCameraModeDropdown.SetValueWithoutNotify(cameraModeText);
                }
            }

            this.RefreshPlaybackCameraTargetDropdown(shouldSyncDropdowns);
        }

        private void OnPlaybackTimelinePointerDown(PointerDownEvent evt)
        {
            if (!this.IsPlaybackControlInputAllowed())
            {
                this.LogPlaybackUiDebug("Blocked playback timeline pointer down: " + this.GetPlaybackInputDebugState(evt), true);
                evt.StopImmediatePropagation();
                return;
            }

            VisualElement target = evt.currentTarget as VisualElement;
            if (target == null || this.playback == null || !this.playback.IsPlaying || this.playback.TotalTicks <= 0)
            {
                return;
            }

            float normalized;
            string positionDebug;
            if (!this.TryGetPlaybackTimelineNormalizedPosition(evt.position, target, out normalized, out positionDebug))
            {
                this.LogPlaybackUiDebug("Ignored playback timeline pointer down with invalid coordinates: " + positionDebug, false);
                return;
            }

            int maxPlayableTick = Math.Max(0, this.playback.TotalTicks - 2);
            int targetTick = Mathf.Clamp(Mathf.RoundToInt(maxPlayableTick * normalized), 0, maxPlayableTick);
            this.LogPlaybackUiDebug(
                "Playback timeline seek: normalized=" + normalized.ToString("0.000", CultureInfo.InvariantCulture) +
                ", targetTick=" + targetTick +
                ", currentTick=" + this.playback.CurrentTick +
                ", totalTicks=" + this.playback.TotalTicks +
                ", " + positionDebug,
                false);
            this.SelectPlaybackGameForTick(targetTick);
            this.playback.SeekToTick(targetTick);
            this.RefreshPlaybackControls();
            this.RefreshPlaybackStatus();
            evt.StopPropagation();
        }

        private void OnPlaybackTimelinePointerMove(PointerMoveEvent evt)
        {
            if (this.playbackTimelineTrack == null || this.playbackTimelineTooltip == null)
            {
                this.HidePlaybackTimelineTooltip();
                return;
            }

            float width = this.playbackTimelineTrack.contentRect.width;
            if (width <= 0f)
            {
                this.HidePlaybackTimelineTooltip();
                return;
            }

            float normalized;
            string positionDebug;
            if (!this.TryGetPlaybackTimelineNormalizedPosition(evt.position, this.playbackTimelineTrack, out normalized, out positionDebug))
            {
                this.HidePlaybackTimelineTooltip();
                return;
            }

            float pointerX = Mathf.Clamp(normalized * width, 0f, width);
            PlaybackTimelineMarkerData nearest = null;
            float nearestDistance = 11f;
            for (int i = 0; i < this.playbackTimelineMarkers.Count; i++)
            {
                PlaybackTimelineMarkerData marker = this.playbackTimelineMarkers[i];
                float markerX = marker.NormalizedTick * width;
                float distance = Mathf.Abs(pointerX - markerX);
                if (distance <= nearestDistance)
                {
                    nearest = marker;
                    nearestDistance = distance;
                }
            }

            if (nearest == null)
            {
                ReplayGameSegmentSummary segment = this.GetPlaybackGameSegmentAtNormalizedPosition(width > 0f ? pointerX / width : 0f);
                if (segment == null)
                {
                    this.HidePlaybackTimelineTooltip();
                    return;
                }

                this.ShowPlaybackTimelineTooltip(this.GetPlaybackGameSegmentTooltip(segment), pointerX);
                return;
            }

            this.ShowPlaybackTimelineTooltip(nearest.Tooltip, pointerX);
        }

        private void ShowPlaybackTimelineTooltip(string text, float pointerX)
        {
            if (this.playbackTimelineTooltip == null || this.playbackTimelineTrack == null || this.playbackControlsPanel == null)
            {
                return;
            }

            this.playbackTimelineTooltip.text = text ?? string.Empty;
            this.playbackTimelineTooltip.style.display = DisplayStyle.Flex;
            float tooltipWidth = this.playbackTimelineTooltip.resolvedStyle.width > 0f ? this.playbackTimelineTooltip.resolvedStyle.width : 180f;
            float trackLeft = this.playbackTimelineTrack.worldBound.xMin - this.playbackControlsPanel.worldBound.xMin;
            float left = Mathf.Clamp(trackLeft + pointerX - tooltipWidth * 0.5f, 4f, Mathf.Max(4f, this.playbackControlsPanel.contentRect.width - tooltipWidth - 4f));
            this.playbackTimelineTooltip.style.left = left;
        }

        private void ShowPlaybackTimelineMarkerTooltip(string text, VisualElement markerHit)
        {
            if (markerHit == null || this.playbackTimelineTrack == null)
            {
                return;
            }

            float centerX = markerHit.worldBound.center.x - this.playbackTimelineTrack.worldBound.xMin;
            this.ShowPlaybackTimelineTooltip(text, centerX);
        }

        private void OnPlaybackTimelinePointerLeave(PointerLeaveEvent evt)
        {
            this.HidePlaybackTimelineTooltip();
        }

        private bool TryGetPlaybackTimelineNormalizedPosition(Vector3 panelPosition, VisualElement timelineTrack, out float normalized, out string debug)
        {
            normalized = 0f;
            debug = "track unavailable";
            if (timelineTrack == null)
            {
                return false;
            }

            Rect worldBound = timelineTrack.worldBound;
            float width = worldBound.width > 0f ? worldBound.width : timelineTrack.contentRect.width;
            if (width <= 0f)
            {
                debug = "track width=" + width.ToString("0.00", CultureInfo.InvariantCulture);
                return false;
            }

            float localX = panelPosition.x - worldBound.xMin;
            float rawNormalized = localX / width;
            debug = "panelX=" + panelPosition.x.ToString("0.00", CultureInfo.InvariantCulture) +
                ", trackLeft=" + worldBound.xMin.ToString("0.00", CultureInfo.InvariantCulture) +
                ", trackWidth=" + width.ToString("0.00", CultureInfo.InvariantCulture) +
                ", localX=" + localX.ToString("0.00", CultureInfo.InvariantCulture) +
                ", rawNormalized=" + rawNormalized.ToString("0.000", CultureInfo.InvariantCulture);

            if (float.IsNaN(rawNormalized) || float.IsInfinity(rawNormalized) || rawNormalized < -0.05f || rawNormalized > 1.05f)
            {
                return false;
            }

            normalized = Mathf.Clamp01(rawNormalized);
            return true;
        }

        private void HidePlaybackTimelineTooltip()
        {
            if (this.playbackTimelineTooltip != null)
            {
                this.playbackTimelineTooltip.style.display = DisplayStyle.None;
            }
        }

        private void RefreshPlaybackTimelineMarkers(int totalTicks)
        {
            if (this.playbackTimelineTrack == null || this.playback == null || !this.playback.IsPlaybackActive || totalTicks <= 0)
            {
                this.ClearPlaybackTimelineMarkers();
                return;
            }

            string filePath = this.playback.CurrentFilePath;
            if (string.IsNullOrEmpty(filePath))
            {
                this.ClearPlaybackTimelineMarkers();
                return;
            }

            // Keep an already-built index for this file (including confirmed-empty).
            if (this.playbackTimelineIndexConfirmed &&
                string.Equals(this.loadedPlaybackTimelineFilePath, filePath, StringComparison.Ordinal))
            {
                return;
            }

            this.ClearPlaybackTimelineMarkers();
            this.loadedPlaybackTimelineFilePath = filePath;
            this.playbackTimelineMarkers.Clear();

            try
            {
                string summaryDirectory = this.storage != null
                    ? this.storage.GetSummaryDirectoryFor(filePath)
                    : null;
                ReplayFileSummary summary = !string.IsNullOrEmpty(summaryDirectory)
                    ? this.reader.TryReadCachedSummary(filePath, summaryDirectory)
                    : null;
                List<ReplayTimelineEntrySummary> timelineEvents = null;
                List<ReplayGameSegmentSummary> gameSegments = null;

                bool cacheHasTimeline = summary != null &&
                    summary.SummaryCacheVersion >= ReplayModConstants.ReplaySummaryCacheVersion &&
                    summary.TimelineEvents != null &&
                    summary.TimelineEvents.Count > 0;
                if (cacheHasTimeline)
                {
                    timelineEvents = summary.TimelineEvents;
                    gameSegments = summary.GameSegments;
                }
                else if (!string.IsNullOrEmpty(summaryDirectory))
                {
                    // Full-file index only. Never use the lazy playback session — it only
                    // contains the currently loaded window and will miss later goals/periods.
                    summary = this.reader.ReadSummary(filePath, summaryDirectory);
                    if (summary != null)
                    {
                        timelineEvents = summary.TimelineEvents;
                        gameSegments = summary.GameSegments;
                    }
                }

                this.playbackTimelineIndexConfirmed = true;
                if (summary == null)
                {
                    return;
                }

                // RefreshPlaybackGameDropdown needs GameSegments on the summary object.
                if (gameSegments != null)
                {
                    summary.GameSegments = gameSegments;
                }

                this.RefreshPlaybackGameDropdown(summary);
                this.RebuildPlaybackGameSegmentHighlights(totalTicks);
                if (timelineEvents == null || timelineEvents.Count == 0)
                {
                    return;
                }

                for (int i = 0; i < timelineEvents.Count; i++)
                {
                    ReplayTimelineEntrySummary entry = timelineEvents[i];
                    if (entry == null)
                    {
                        continue;
                    }

                    VisualElement markerHit = this.CreatePlaybackTimelineMarker(entry, totalTicks, out VisualElement markerLine);
                    Color markerColor = GetPlaybackTimelineMarkerColor(entry);
                    this.playbackTimelineTrack.Add(markerHit);
                    markerHit.BringToFront();
                    this.playbackTimelineMarkers.Add(new PlaybackTimelineMarkerData(
                        Math.Max(0, entry.Tick),
                        Mathf.Clamp01(entry.Tick / (float)totalTicks),
                        this.GetPlaybackTimelineMarkerTooltip(entry),
                        markerLine,
                        markerColor));
                }

                if (this.playbackProgressBar != null)
                {
                    this.playbackProgressBar.SendToBack();
                }

                this.RefreshPlaybackTimelineMarkerEmphasis();
            }
            catch (Exception exception)
            {
                // Confirm anyway so we do not re-parse the file every Tick on failure.
                this.playbackTimelineIndexConfirmed = true;
                ReplayModLog.Warning("Failed to load playback timeline markers: " + exception.Message);
            }
        }

        private void RefreshPlaybackGameDropdown(ReplayFileSummary summary)
        {
            this.playbackGameSegments.Clear();

            if (summary == null || summary.GameSegments == null)
            {
                this.selectedPlaybackGameChoice = "Full replay";
                return;
            }

            for (int i = 0; i < summary.GameSegments.Count; i++)
            {
                ReplayGameSegmentSummary segment = summary.GameSegments[i];
                if (segment == null || segment.EndTick <= segment.StartTick)
                {
                    continue;
                }

                string label = string.IsNullOrEmpty(segment.Label) ? "Game " + segment.Index : segment.Label;
                if (this.playbackGameSegments.ContainsKey(label))
                {
                    label = label + " #" + segment.Index;
                }

                this.playbackGameSegments[label] = segment;
            }

            if (this.selectedPlaybackGameChoice != "Full replay" &&
                !this.playbackGameSegments.ContainsKey(this.selectedPlaybackGameChoice))
            {
                this.selectedPlaybackGameChoice = "Full replay";
            }
        }

        private void RefreshPlaybackGameSegmentHighlight(int totalTicks)
        {
            if (totalTicks <= 0 || this.playbackGameSegmentHighlights.Count == 0)
            {
                return;
            }

            bool hasSelectedGame = this.selectedPlaybackGameChoice != "Full replay" && this.playbackGameSegments.ContainsKey(this.selectedPlaybackGameChoice);
            foreach (KeyValuePair<string, VisualElement> entry in this.playbackGameSegmentHighlights)
            {
                if (entry.Value == null)
                {
                    continue;
                }

                bool isSelected = hasSelectedGame && entry.Key == this.selectedPlaybackGameChoice;
                entry.Value.style.backgroundColor = isSelected
                    ? new Color(0.42f, 0.68f, 1f, 0.36f)
                    : new Color(0.42f, 0.62f, 0.95f, hasSelectedGame ? 0.13f : 0.22f);
                entry.Value.style.display = DisplayStyle.Flex;
            }

            this.RefreshPlaybackTimelineMarkerEmphasis();
        }

        private void RebuildPlaybackGameSegmentHighlights(int totalTicks)
        {
            this.ClearPlaybackGameSegmentHighlights();
            if (this.playbackTimelineTrack == null || totalTicks <= 0)
            {
                return;
            }

            foreach (KeyValuePair<string, ReplayGameSegmentSummary> entry in this.playbackGameSegments)
            {
                ReplayGameSegmentSummary segment = entry.Value;
                if (segment == null || segment.EndTick <= segment.StartTick)
                {
                    continue;
                }

                float startPercent = Mathf.Clamp01(segment.StartTick / (float)totalTicks) * 100f;
                float endPercent = Mathf.Clamp01(segment.EndTick / (float)totalTicks) * 100f;
                VisualElement highlight = new VisualElement
                {
                    name = "PuckReplayModPlaybackGameSegmentHighlight"
                };
                highlight.style.position = Position.Absolute;
                highlight.style.top = 0f;
                highlight.style.bottom = 0f;
                highlight.style.left = new StyleLength(new Length(startPercent, LengthUnit.Percent));
                highlight.style.width = new StyleLength(new Length(Mathf.Max(0.5f, endPercent - startPercent), LengthUnit.Percent));
                highlight.style.backgroundColor = new Color(0.42f, 0.62f, 0.95f, 0.22f);
                highlight.pickingMode = PickingMode.Ignore;
                this.playbackTimelineTrack.Add(highlight);
                this.playbackGameSegmentHighlights[entry.Key] = highlight;
            }

            this.RefreshPlaybackGameSegmentHighlight(totalTicks);
        }

        private void ClearPlaybackGameSegmentHighlights()
        {
            if (this.playbackTimelineTrack != null)
            {
                for (int i = this.playbackTimelineTrack.childCount - 1; i >= 0; i--)
                {
                    VisualElement child = this.playbackTimelineTrack.ElementAt(i);
                    if (child != null && child.name == "PuckReplayModPlaybackGameSegmentHighlight")
                    {
                        this.playbackTimelineTrack.Remove(child);
                    }
                }
            }

            this.playbackGameSegmentHighlights.Clear();
        }

        private VisualElement CreatePlaybackTimelineMarker(ReplayTimelineEntrySummary entry, int totalTicks, out VisualElement markerLine)
        {
            float percent = totalTicks > 0 ? Mathf.Clamp01(entry.Tick / (float)totalTicks) * 100f : 0f;
            Color markerColor = GetPlaybackTimelineMarkerColor(entry);
            string tooltipText = this.GetPlaybackTimelineMarkerTooltip(entry);

            VisualElement hit = new VisualElement
            {
                name = "PuckReplayModPlaybackTimelineMarker"
            };
            hit.style.position = Position.Absolute;
            hit.style.left = new StyleLength(new Length(percent, LengthUnit.Percent));
            hit.style.top = 0f;
            hit.style.bottom = 0f;
            hit.style.width = 10f;
            hit.style.marginLeft = -5f;
            hit.style.backgroundColor = Color.clear;
            hit.pickingMode = PickingMode.Position;

            markerLine = new VisualElement
            {
                name = "PuckReplayModPlaybackTimelineMarkerLine"
            };
            markerLine.style.position = Position.Absolute;
            markerLine.style.left = new StyleLength(new Length(50f, LengthUnit.Percent));
            markerLine.style.marginLeft = -3f;
            markerLine.style.top = 1f;
            markerLine.style.bottom = 1f;
            markerLine.style.width = 6f;
            markerLine.style.backgroundColor = markerColor;
            markerLine.style.borderTopLeftRadius = 2f;
            markerLine.style.borderTopRightRadius = 2f;
            markerLine.style.borderBottomLeftRadius = 2f;
            markerLine.style.borderBottomRightRadius = 2f;
            markerLine.pickingMode = PickingMode.Ignore;
            hit.Add(markerLine);

            hit.RegisterCallback<PointerEnterEvent>(delegate(PointerEnterEvent evt)
            {
                this.ShowPlaybackTimelineMarkerTooltip(tooltipText, hit);
                evt.StopPropagation();
            });
            hit.RegisterCallback<PointerLeaveEvent>(delegate(PointerLeaveEvent evt)
            {
                this.HidePlaybackTimelineTooltip();
            });

            return hit;
        }

        private void ClearPlaybackTimelineMarkers()
        {
            this.loadedPlaybackTimelineFilePath = null;
            this.playbackTimelineIndexConfirmed = false;
            this.playbackTimelineMarkers.Clear();
            this.playbackGameSegments.Clear();
            this.playbackGameSegmentHighlights.Clear();
            this.selectedPlaybackGameChoice = "Full replay";
            this.HidePlaybackTimelineTooltip();
            this.ClearPlaybackGameSegmentHighlights();

            if (this.playbackTimelineTrack == null)
            {
                return;
            }

            for (int i = this.playbackTimelineTrack.childCount - 1; i >= 0; i--)
            {
                VisualElement child = this.playbackTimelineTrack.ElementAt(i);
                if (child != null && child.name == "PuckReplayModPlaybackTimelineMarker")
                {
                    this.playbackTimelineTrack.Remove(child);
                }
            }
        }

        private static Color GetPlaybackTimelineMarkerColor(ReplayTimelineEntrySummary entry)
        {
            if (entry != null && entry.Type == "Goal")
            {
                if (entry.Team == "Blue")
                {
                    return new Color(0.18f, 0.56f, 1f, 1f);
                }

                if (entry.Team == "Red")
                {
                    return new Color(1f, 0.22f, 0.18f, 1f);
                }

                return new Color(0.95f, 0.95f, 0.95f, 1f);
            }

            if (entry != null && entry.Type == "PeriodStart")
            {
                return new Color(0.62f, 0.92f, 0.62f, 1f);
            }

            if (entry != null && entry.Type == "PeriodEnd")
            {
                return new Color(0.78f, 0.78f, 0.86f, 1f);
            }

            return new Color(1f, 0.82f, 0.18f, 1f);
        }

        private string GetPlaybackTimelineMarkerTooltip(ReplayTimelineEntrySummary entry)
        {
            if (entry == null)
            {
                return string.Empty;
            }

            string label = !string.IsNullOrEmpty(entry.Tooltip) ? entry.Tooltip : (string.IsNullOrEmpty(entry.Label) ? entry.Type : entry.Label);
            return label + " - " + this.FormatPlaybackTime(Math.Max(0, entry.Tick));
        }

        private ReplayGameSegmentSummary GetPlaybackGameSegmentAtNormalizedPosition(float normalized)
        {
            if (this.playback == null || this.playback.TotalTicks <= 0)
            {
                return null;
            }

            int tick = Mathf.RoundToInt(Mathf.Clamp01(normalized) * this.playback.TotalTicks);
            foreach (ReplayGameSegmentSummary segment in this.playbackGameSegments.Values)
            {
                if (segment != null && tick >= segment.StartTick && tick <= segment.EndTick)
                {
                    return segment;
                }
            }

            return null;
        }

        private string GetPlaybackGameSegmentTooltip(ReplayGameSegmentSummary segment)
        {
            if (segment == null)
            {
                return string.Empty;
            }

            string label = string.IsNullOrEmpty(segment.Label) ? "Game " + segment.Index : segment.Label;
            return label + " - " + this.FormatPlaybackTime(Math.Max(0, segment.StartTick)) + " to " + this.FormatPlaybackTime(Math.Max(0, segment.EndTick));
        }

        private void RefreshPlaybackTimelineMarkerEmphasis()
        {
            bool hasSelectedGame = this.selectedPlaybackGameChoice != "Full replay" && this.playbackGameSegments.ContainsKey(this.selectedPlaybackGameChoice);
            ReplayGameSegmentSummary selectedSegment = null;
            if (hasSelectedGame)
            {
                this.playbackGameSegments.TryGetValue(this.selectedPlaybackGameChoice, out selectedSegment);
            }

            for (int i = 0; i < this.playbackTimelineMarkers.Count; i++)
            {
                PlaybackTimelineMarkerData marker = this.playbackTimelineMarkers[i];
                if (marker == null || marker.Element == null)
                {
                    continue;
                }

                bool isInsideSelectedGame = selectedSegment != null && marker.Tick >= selectedSegment.StartTick && marker.Tick <= selectedSegment.EndTick;
                float alpha = !hasSelectedGame || isInsideSelectedGame ? marker.BaseColor.a : 0.28f;
                marker.Element.style.backgroundColor = new Color(marker.BaseColor.r, marker.BaseColor.g, marker.BaseColor.b, alpha);
            }
        }

        private sealed class PlaybackTimelineMarkerData
        {
            public PlaybackTimelineMarkerData(int tick, float normalizedTick, string tooltip, VisualElement element, Color baseColor)
            {
                this.Tick = tick;
                this.NormalizedTick = normalizedTick;
                this.Tooltip = tooltip ?? string.Empty;
                this.Element = element;
                this.BaseColor = baseColor;
            }

            public int Tick { get; private set; }

            public float NormalizedTick { get; private set; }

            public string Tooltip { get; private set; }

            public VisualElement Element { get; private set; }

            public Color BaseColor { get; private set; }
        }

        private bool IsPlaybackControlInputAllowed()
        {
            if (this.playback == null || !this.playback.IsPlaybackActive || this.isManagerVisible)
            {
                return false;
            }

            return !this.IsCaptureModeHidingPlaybackControls();
        }

        private void OnPlaybackSpeedChanged(string value)
        {
            if (string.IsNullOrEmpty(value) || this.playback == null)
            {
                return;
            }

            string rawValue = value.Replace("x", string.Empty);
            float speed;
            if (!float.TryParse(rawValue, NumberStyles.Float, CultureInfo.InvariantCulture, out speed))
            {
                return;
            }

            this.playback.SetPlaybackSpeed(speed);
            this.RefreshPlaybackControls();
        }

        private void OnPlaybackGameChanged(string value)
        {
            if (this.playback == null || string.IsNullOrEmpty(value))
            {
                return;
            }

            this.selectedPlaybackGameChoice = value;
            ReplayGameSegmentSummary segment;
            if (this.playbackGameSegments.TryGetValue(value, out segment) && segment != null)
            {
                this.playback.SeekToTick(Math.Max(0, segment.StartTick));
            }

            this.RefreshPlaybackControls();
            this.RefreshPlaybackStatus();
        }

        private void SelectPlaybackGameForTick(int tick)
        {
            string selected = "Full replay";
            foreach (KeyValuePair<string, ReplayGameSegmentSummary> entry in this.playbackGameSegments)
            {
                ReplayGameSegmentSummary segment = entry.Value;
                if (segment == null)
                {
                    continue;
                }

                if (tick >= segment.StartTick && tick <= segment.EndTick)
                {
                    selected = entry.Key;
                    break;
                }
            }

            this.selectedPlaybackGameChoice = selected;
        }

        private void OnPlaybackCameraModeChanged(string value)
        {
            if (this.playback == null)
            {
                return;
            }

            this.playback.SetCameraMode(ParseCameraMode(value));
            this.RefreshPlaybackControls();
            this.RefreshPlaybackCameraTargetDropdown(true);
        }

        private void OnPlaybackCameraTargetChanged(string value)
        {
            if (this.playback == null || string.IsNullOrEmpty(value))
            {
                return;
            }

            ulong ownerClientId;
            if (!this.playbackCameraTargets.TryGetValue(value, out ownerClientId))
            {
                this.playback.SetCameraTarget(null);
                return;
            }

            this.playback.SetCameraTarget(ownerClientId);
        }

        private static string FormatSpeed(float speed)
        {
            if (Math.Abs(speed - 1f) < 0.01f)
            {
                return "1x";
            }

            return speed.ToString("0.##", CultureInfo.InvariantCulture) + "x";
        }

        private static string FormatCameraMode(ReplayPlaybackCameraMode mode)
        {
            if (mode == ReplayPlaybackCameraMode.FirstPerson)
            {
                return "1st person";
            }

            if (mode == ReplayPlaybackCameraMode.ThirdPerson)
            {
                return "3rd person";
            }

            return "Free";
        }

        private static ReplayPlaybackCameraMode ParseCameraMode(string value)
        {
            if (string.Equals(value, "1st person", StringComparison.OrdinalIgnoreCase))
            {
                return ReplayPlaybackCameraMode.FirstPerson;
            }

            if (string.Equals(value, "3rd person", StringComparison.OrdinalIgnoreCase))
            {
                return ReplayPlaybackCameraMode.ThirdPerson;
            }

            return ReplayPlaybackCameraMode.Free;
        }

        private void RefreshPlaybackCameraTargetDropdown(bool syncValue)
        {
            if (this.playbackCameraTargetDropdown == null || this.playback == null)
            {
                return;
            }

            this.playbackCameraTargets.Clear();
            List<string> choices = new List<string>();
            List<ReplayPlaybackPlayerTarget> targets = this.playback.CameraTargets;
            for (int i = 0; i < targets.Count; i++)
            {
                ReplayPlaybackPlayerTarget target = targets[i];
                string label = target.DisplayName;
                if (string.IsNullOrEmpty(label))
                {
                    label = "Replay Player " + target.OwnerClientId;
                }

                if (this.playbackCameraTargets.ContainsKey(label))
                {
                    label += " (" + target.OwnerClientId + ")";
                }

                this.playbackCameraTargets[label] = target.OwnerClientId;
                choices.Add(label);
            }

            if (choices.Count == 0)
            {
                choices.Add("No players");
            }

            bool choicesChanged = this.playbackCameraTargetDropdown.choices == null || this.playbackCameraTargetDropdown.choices.Count != choices.Count;
            if (!choicesChanged)
            {
                for (int i = 0; i < choices.Count; i++)
                {
                    if (this.playbackCameraTargetDropdown.choices[i] != choices[i])
                    {
                        choicesChanged = true;
                        break;
                    }
                }
            }

            if (choicesChanged)
            {
                this.playbackCameraTargetDropdown.choices = choices;
            }

            string selected = choices[0];
            if (this.playback.CameraTargetClientId.HasValue)
            {
                foreach (KeyValuePair<string, ulong> entry in this.playbackCameraTargets)
                {
                    if (entry.Value == this.playback.CameraTargetClientId.Value)
                    {
                        selected = entry.Key;
                        break;
                    }
                }
            }

            if (syncValue && this.playbackCameraTargetDropdown.value != selected)
            {
                this.playbackCameraTargetDropdown.SetValueWithoutNotify(selected);
            }
            else if (!syncValue)
            {
                this.LogPlaybackUiDebug("Skipped POV player selected-value sync during active dropdown interaction.", true);
            }

            this.playbackCameraTargetDropdown.SetEnabled(this.playbackCameraTargets.Count > 0);
        }

        internal void RefreshTimelineIndicator()
        {
            if (this.timelineLabel == null)
            {
                return;
            }

            if (!this.settings.ShowPlaybackTimeline || !this.playback.IsPlaying || this.IsCaptureModeHidingReplayOverlays())
            {
                this.timelineLabel.style.display = DisplayStyle.None;
                return;
            }

            int currentTick = Math.Max(0, this.playback.CurrentTick);
            int totalTicks = Math.Max(currentTick, this.playback.TotalTicks);
            this.timelineLabel.text = "REPLAY  " + this.FormatPlaybackTime(currentTick) + " / " + this.FormatPlaybackTime(totalTicks);
            this.timelineLabel.style.display = DisplayStyle.Flex;
        }

        internal void RefreshStatusIndicator()
        {
            if (this.statusLabel == null)
            {
                return;
            }

            if (!this.settings.ShowStatusIndicator || this.isMainMenuVisible || this.IsCaptureModeHidingReplayOverlays())
            {
                this.statusLabel.style.display = DisplayStyle.None;
                return;
            }

            bool shouldShowWithScoreboard = this.settings.StatusIndicatorVisibility == ReplayIndicatorVisibility.ScoreboardOnly && this.IsScoreboardHeld();
            bool shouldShowReady = this.settings.StatusIndicatorVisibility == ReplayIndicatorVisibility.Always ||
                shouldShowWithScoreboard;
            bool shouldShowPlayback = this.settings.StatusIndicatorVisibility == ReplayIndicatorVisibility.Always ||
                this.settings.StatusIndicatorVisibility == ReplayIndicatorVisibility.RecordingAndPlayback ||
                shouldShowWithScoreboard;
            bool shouldShowRecording = this.settings.StatusIndicatorVisibility == ReplayIndicatorVisibility.Always ||
                this.settings.StatusIndicatorVisibility == ReplayIndicatorVisibility.RecordingAndPlayback ||
                this.settings.StatusIndicatorVisibility == ReplayIndicatorVisibility.RecordingOnly ||
                shouldShowWithScoreboard;

            if (this.recorder.IsInstantReplayBuffering)
            {
                this.statusLabel.style.display = shouldShowRecording ? DisplayStyle.Flex : DisplayStyle.None;
                this.statusLabel.text = "REPLAY MOD  CLIP BUFFER  " + FormatElapsedTime(this.recorder.InstantReplayBufferedSeconds);
                this.statusLabel.style.backgroundColor = new Color(0.10f, 0.32f, 0.26f, 0.9f);
                return;
            }

            if (this.recorder.IsRecording)
            {
                this.statusLabel.style.display = shouldShowRecording ? DisplayStyle.Flex : DisplayStyle.None;
                this.statusLabel.text = !this.settings.SaveOnDisconnect && !this.recorder.IsCurrentRecordingSaveConfirmed
                    ? "REPLAY MOD  REC UNSAVED  " + FormatRecorderElapsedTime(this.recorder)
                    : "REPLAY MOD  REC  " + FormatRecorderElapsedTime(this.recorder);
                this.statusLabel.style.backgroundColor = new Color(0.55f, 0.05f, 0.06f, 0.9f);
                return;
            }

            if (this.recorder.IsRecordingSuppressed)
            {
                this.statusLabel.style.display = shouldShowPlayback ? DisplayStyle.Flex : DisplayStyle.None;
                this.statusLabel.text = "REPLAY MOD  PLAYBACK";
                this.statusLabel.style.backgroundColor = new Color(0.1f, 0.18f, 0.32f, 0.9f);
                return;
            }

            this.statusLabel.style.display = shouldShowReady ? DisplayStyle.Flex : DisplayStyle.None;
            this.statusLabel.text = "REPLAY MOD  READY";
            this.statusLabel.style.backgroundColor = new Color(0.05f, 0.05f, 0.05f, 0.72f);
        }

        private static string FormatRecorderElapsedTime(ClientReplayRecorder recorder)
        {
            if (recorder == null)
            {
                return "0s";
            }

            return FormatElapsedTime(recorder.CurrentElapsedSeconds);
        }

        private static string FormatElapsedTime(float totalSeconds)
        {
            totalSeconds = Mathf.Max(0f, totalSeconds);
            if (totalSeconds < 60f)
            {
                return totalSeconds.ToString("0.00") + "s";
            }

            int minutes = Mathf.FloorToInt(totalSeconds / 60f);
            float seconds = totalSeconds - minutes * 60f;
            return minutes + "m " + seconds.ToString("00.00") + "s";
        }

        internal void ApplyOverlayPosition(VisualElement element, ReplayOverlayPosition position, float offset)
        {
            if (element == null)
            {
                return;
            }

            element.style.left = StyleKeyword.Auto;
            element.style.right = StyleKeyword.Auto;
            element.style.top = StyleKeyword.Auto;
            element.style.bottom = StyleKeyword.Auto;

            switch (position)
            {
                case ReplayOverlayPosition.TopLeft:
                    element.style.left = 18f;
                    element.style.top = offset;
                    break;
                case ReplayOverlayPosition.BottomRight:
                    element.style.right = 18f;
                    element.style.bottom = offset;
                    break;
                case ReplayOverlayPosition.BottomLeft:
                    element.style.left = 18f;
                    element.style.bottom = offset;
                    break;
                default:
                    element.style.right = 18f;
                    element.style.top = offset;
                    break;
            }
        }

        private bool AttachReplayButton(VisualElement menu, string name, out Button attachedButton, out Label updateBadge)
        {
            attachedButton = null;
            updateBadge = null;
            if (menu == null || menu.Q<Button>(name) != null)
            {
                attachedButton = menu != null ? menu.Q<Button>(name) : null;
                updateBadge = attachedButton != null ? attachedButton.Q<Label>("PuckReplayModMenuUpdateBadge") : null;
                return menu != null;
            }

            Button referenceButton = menu.Q<Button>("ModsButton") ?? menu.Q<Button>("SettingsButton") ?? menu.Q<Button>("ServerBrowserButton");
            Button button = new Button(this.ToggleManager)
            {
                name = name,
                text = "REPLAYS"
            };
            ReplayUiTools.StyleMenuAccessButton(referenceButton, button);
            attachedButton = button;
            updateBadge = this.CreateReplayMenuUpdateBadge();
            button.style.position = Position.Relative;
            button.style.overflow = Overflow.Visible;
            button.Add(updateBadge);

            if (referenceButton != null && referenceButton.parent == menu)
            {
                menu.Insert(referenceButton.parent.IndexOf(referenceButton) + 1, button);
            }
            else
            {
                menu.Add(button);
            }

            return true;
        }

        private Label CreateReplayMenuUpdateBadge()
        {
            Label badge = new Label("!");
            badge.name = "PuckReplayModMenuUpdateBadge";
            badge.pickingMode = PickingMode.Ignore;
            badge.style.position = Position.Absolute;
            badge.style.right = 7f;
            badge.style.top = new StyleLength(new Length(50f, LengthUnit.Percent));
            badge.style.translate = new StyleTranslate(new Translate(0f, new Length(-50f, LengthUnit.Percent), 0f));
            badge.style.minWidth = 24f;
            badge.style.height = 24f;
            badge.style.paddingLeft = 7f;
            badge.style.paddingRight = 7f;
            badge.style.paddingTop = 0f;
            badge.style.paddingBottom = 0f;
            badge.style.fontSize = 15f;
            badge.style.unityFontStyleAndWeight = FontStyle.Bold;
            badge.style.unityTextAlign = TextAnchor.MiddleCenter;
            badge.style.color = Color.black;
            badge.style.backgroundColor = new Color(0.86f, 0.66f, 0.18f, 1f);
            badge.style.borderTopLeftRadius = 12f;
            badge.style.borderTopRightRadius = 12f;
            badge.style.borderBottomLeftRadius = 12f;
            badge.style.borderBottomRightRadius = 12f;
            badge.style.display = DisplayStyle.None;
            return badge;
        }

        private void CreateStatusIndicator()
        {
            this.statusLabel = new Label("IDLE")
            {
                name = "PuckReplayModStatus"
            };
            this.statusLabel.style.position = Position.Absolute;
            this.statusLabel.style.paddingLeft = 8f;
            this.statusLabel.style.paddingRight = 8f;
            this.statusLabel.style.paddingTop = 4f;
            this.statusLabel.style.paddingBottom = 4f;
            this.statusLabel.style.backgroundColor = new Color(0.05f, 0.05f, 0.05f, 0.72f);
            this.statusLabel.style.color = Color.white;
            this.statusLabel.style.fontSize = 13f;
            this.statusLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            this.statusLabel.pickingMode = PickingMode.Ignore;
            this.ApplyOverlayPosition(this.statusLabel, this.settings.StatusIndicatorPosition, 76f);
            this.root.Add(this.statusLabel);
        }

        private void CreateTimelineIndicator()
        {
            this.timelineLabel = new Label
            {
                name = "PuckReplayModTimeline"
            };
            this.timelineLabel.style.position = Position.Absolute;
            this.timelineLabel.style.paddingLeft = 8f;
            this.timelineLabel.style.paddingRight = 8f;
            this.timelineLabel.style.paddingTop = 4f;
            this.timelineLabel.style.paddingBottom = 4f;
            this.timelineLabel.style.backgroundColor = new Color(0.04f, 0.06f, 0.08f, 0.78f);
            this.timelineLabel.style.color = Color.white;
            this.timelineLabel.style.fontSize = 12f;
            this.timelineLabel.style.display = DisplayStyle.None;
            this.timelineLabel.pickingMode = PickingMode.Ignore;
            this.ApplyOverlayPosition(this.timelineLabel, this.settings.PlaybackTimelinePosition, 110f);
            this.root.Add(this.timelineLabel);
        }

        private void CreatePlaybackControlsPanel()
        {
            this.playbackControlsAnchor = new VisualElement
            {
                name = "PuckReplayModPlaybackControlsAnchor"
            };
            this.playbackControlsAnchor.style.position = Position.Absolute;
            this.playbackControlsAnchor.style.left = 0f;
            this.playbackControlsAnchor.style.right = 0f;
            this.playbackControlsAnchor.style.bottom = 22f;
            this.playbackControlsAnchor.style.height = 86f;
            this.playbackControlsAnchor.style.flexDirection = FlexDirection.Row;
            this.playbackControlsAnchor.style.alignItems = Align.Center;
            this.playbackControlsAnchor.style.justifyContent = Justify.Center;
            this.playbackControlsAnchor.pickingMode = PickingMode.Ignore;

            this.playbackPhotoStatusLabel = new Label
            {
                name = "PuckReplayModPhotoStatus"
            };
            this.playbackPhotoStatusLabel.style.position = Position.Absolute;
            this.playbackPhotoStatusLabel.style.bottom = 96f;
            this.playbackPhotoStatusLabel.style.alignSelf = Align.Center;
            this.playbackPhotoStatusLabel.style.left = 0f;
            this.playbackPhotoStatusLabel.style.right = 0f;
            this.playbackPhotoStatusLabel.style.unityTextAlign = TextAnchor.MiddleCenter;
            this.playbackPhotoStatusLabel.style.backgroundColor = new Color(0.02f, 0.025f, 0.03f, 0.94f);
            this.playbackPhotoStatusLabel.style.color = Color.white;
            this.playbackPhotoStatusLabel.style.fontSize = 12f;
            this.playbackPhotoStatusLabel.style.paddingLeft = 10f;
            this.playbackPhotoStatusLabel.style.paddingRight = 10f;
            this.playbackPhotoStatusLabel.style.paddingTop = 5f;
            this.playbackPhotoStatusLabel.style.paddingBottom = 5f;
            this.playbackPhotoStatusLabel.style.borderTopLeftRadius = 3f;
            this.playbackPhotoStatusLabel.style.borderTopRightRadius = 3f;
            this.playbackPhotoStatusLabel.style.borderBottomLeftRadius = 3f;
            this.playbackPhotoStatusLabel.style.borderBottomRightRadius = 3f;
            this.playbackPhotoStatusLabel.style.display = DisplayStyle.None;
            this.playbackPhotoStatusLabel.pickingMode = PickingMode.Ignore;
            this.root.Add(this.playbackPhotoStatusLabel);

            this.playbackControlsPanel = new VisualElement
            {
                name = "PuckReplayModPlaybackControls"
            };
            this.playbackControlsPanel.style.position = Position.Relative;
            this.playbackControlsPanel.style.width = StyleKeyword.Auto;
            this.playbackControlsPanel.style.maxWidth = new StyleLength(new Length(94f, LengthUnit.Percent));
            this.playbackControlsPanel.style.minWidth = StyleKeyword.Auto;
            this.playbackControlsPanel.style.height = 86f;
            this.playbackControlsPanel.style.minHeight = 86f;
            this.playbackControlsPanel.style.flexDirection = FlexDirection.Column;
            this.playbackControlsPanel.style.flexGrow = 0f;
            this.playbackControlsPanel.style.flexShrink = 1f;
            this.playbackControlsPanel.style.alignSelf = Align.Center;
            this.playbackControlsPanel.style.paddingLeft = 12f;
            this.playbackControlsPanel.style.paddingRight = 12f;
            this.playbackControlsPanel.style.paddingTop = 8f;
            this.playbackControlsPanel.style.paddingBottom = 8f;
            this.playbackControlsPanel.style.backgroundColor = new Color(48f / 255f, 48f / 255f, 47f / 255f, 0.94f);
            this.playbackControlsPanel.style.display = DisplayStyle.None;
            this.playbackControlsPanel.style.overflow = Overflow.Hidden;
            this.playbackControlsPanel.pickingMode = PickingMode.Position;
            this.playbackControlsPanel.RegisterCallback<PointerDownEvent>(this.OnPlaybackControlsPointerDown, TrickleDown.TrickleDown);

            // VLC-style scrub: elapsed | track | total
            VisualElement scrubRow = new VisualElement();
            scrubRow.style.flexDirection = FlexDirection.Row;
            scrubRow.style.alignItems = Align.Center;
            scrubRow.style.height = 22f;
            scrubRow.style.marginBottom = 8f;

            this.playbackTimeElapsedLabel = new Label("00:00");
            this.playbackTimeElapsedLabel.style.width = 48f;
            this.playbackTimeElapsedLabel.style.minWidth = 48f;
            this.playbackTimeElapsedLabel.style.color = Color.white;
            this.playbackTimeElapsedLabel.style.fontSize = 12f;
            this.playbackTimeElapsedLabel.style.unityTextAlign = TextAnchor.MiddleRight;
            this.playbackTimeElapsedLabel.style.marginRight = 8f;
            this.playbackTimeElapsedLabel.pickingMode = PickingMode.Ignore;
            scrubRow.Add(this.playbackTimeElapsedLabel);

            VisualElement timelineTrack = new VisualElement
            {
                name = "PuckReplayModPlaybackScrubTrack"
            };
            this.playbackTimelineTrack = timelineTrack;
            timelineTrack.style.flexGrow = 1f;
            timelineTrack.style.height = 18f;
            timelineTrack.style.position = Position.Relative;
            timelineTrack.style.overflow = Overflow.Visible;
            timelineTrack.style.backgroundColor = new Color(61f / 255f, 61f / 255f, 61f / 255f, 1f);
            timelineTrack.RegisterCallback<PointerDownEvent>(this.OnPlaybackTimelinePointerDown);
            timelineTrack.RegisterCallback<PointerMoveEvent>(this.OnPlaybackTimelinePointerMove);
            timelineTrack.RegisterCallback<PointerLeaveEvent>(this.OnPlaybackTimelinePointerLeave);

            this.playbackProgressBar = new VisualElement
            {
                name = "PuckReplayModPlaybackScrubProgress"
            };
            this.playbackProgressBar.style.position = Position.Absolute;
            this.playbackProgressBar.style.left = 0f;
            this.playbackProgressBar.style.top = 0f;
            this.playbackProgressBar.style.bottom = 0f;
            this.playbackProgressBar.style.width = new StyleLength(new Length(0f, LengthUnit.Percent));
            this.playbackProgressBar.style.backgroundColor = new Color(0.78f, 0.78f, 0.78f, 0.7f);
            this.playbackProgressBar.pickingMode = PickingMode.Ignore;
            timelineTrack.Add(this.playbackProgressBar);
            scrubRow.Add(timelineTrack);

            this.playbackTimeTotalLabel = new Label("00:00");
            this.playbackTimeTotalLabel.style.width = 48f;
            this.playbackTimeTotalLabel.style.minWidth = 48f;
            this.playbackTimeTotalLabel.style.color = Color.white;
            this.playbackTimeTotalLabel.style.fontSize = 12f;
            this.playbackTimeTotalLabel.style.unityTextAlign = TextAnchor.MiddleLeft;
            this.playbackTimeTotalLabel.style.marginLeft = 8f;
            this.playbackTimeTotalLabel.pickingMode = PickingMode.Ignore;
            scrubRow.Add(this.playbackTimeTotalLabel);

            this.playbackTimeLabel = null;
            this.playbackControlsPanel.Add(scrubRow);

            this.playbackTimelineTooltip = new Label();
            this.playbackTimelineTooltip.style.position = Position.Absolute;
            this.playbackTimelineTooltip.style.bottom = 92f;
            this.playbackTimelineTooltip.style.left = 0f;
            this.playbackTimelineTooltip.style.display = DisplayStyle.None;
            this.playbackTimelineTooltip.style.backgroundColor = new Color(0.02f, 0.025f, 0.03f, 0.96f);
            this.playbackTimelineTooltip.style.color = Color.white;
            this.playbackTimelineTooltip.style.fontSize = 12f;
            this.playbackTimelineTooltip.style.paddingLeft = 8f;
            this.playbackTimelineTooltip.style.paddingRight = 8f;
            this.playbackTimelineTooltip.style.paddingTop = 4f;
            this.playbackTimelineTooltip.style.paddingBottom = 4f;
            this.playbackTimelineTooltip.style.borderTopLeftRadius = 3f;
            this.playbackTimelineTooltip.style.borderTopRightRadius = 3f;
            this.playbackTimelineTooltip.style.borderBottomLeftRadius = 3f;
            this.playbackTimelineTooltip.style.borderBottomRightRadius = 3f;
            this.playbackTimelineTooltip.style.maxWidth = 280f;
            this.playbackTimelineTooltip.style.whiteSpace = WhiteSpace.Normal;
            this.playbackTimelineTooltip.pickingMode = PickingMode.Ignore;
            this.playbackControlsPanel.Add(this.playbackTimelineTooltip);

            VisualElement controlsRow = new VisualElement();
            controlsRow.style.flexDirection = FlexDirection.Row;
            controlsRow.style.alignItems = Align.Center;
            controlsRow.style.height = 34f;
            controlsRow.style.flexShrink = 0f;

            // Transport group (VLC: primary play + seek together)
            VisualElement transportGroup = this.CreatePlaybackControlGroup();

            Button stopButton = ReplayUiTools.CreateButton("EXIT", this.OnPlaybackExitClicked);
            stopButton.style.width = 64f;
            stopButton.style.minWidth = 64f;
            stopButton.style.height = 32f;
            stopButton.style.minHeight = 32f;
            stopButton.style.marginRight = 6f;
            this.CenterPlaybackTextButton(stopButton);
            transportGroup.Add(stopButton);

            this.playbackPlayPauseButton = ReplayUiTools.CreateButton(string.Empty, this.OnPlaybackPlayPauseClicked);
            this.playbackPlayPauseButton.style.width = 44f;
            this.playbackPlayPauseButton.style.minWidth = 44f;
            this.playbackPlayPauseButton.style.height = 32f;
            this.playbackPlayPauseButton.style.minHeight = 32f;
            this.playbackPlayPauseButton.style.marginRight = 4f;
            this.playbackPlayPauseButton.style.alignItems = Align.Center;
            this.playbackPlayPauseButton.style.justifyContent = Justify.Center;
            this.playbackPlayPauseButton.style.paddingLeft = 0f;
            this.playbackPlayPauseButton.style.paddingRight = 0f;
            this.playbackPlayPauseButton.style.paddingTop = 0f;
            this.playbackPlayPauseButton.style.paddingBottom = 0f;
            this.playbackPlayPauseButton.tooltip = "Play / Pause (Space)";
            this.playbackPlayPauseIcon = new PlaybackPlayPauseIcon(PlaybackPlayPauseIconMode.Pause, 18f);
            this.playbackPlayPauseButton.Add(this.playbackPlayPauseIcon);
            this.playbackPlayPauseButton.RegisterCallback<MouseEnterEvent>(delegate
            {
                this.playbackPlayPauseIcon.SetColor(Color.black);
            });
            this.playbackPlayPauseButton.RegisterCallback<MouseLeaveEvent>(delegate
            {
                this.playbackPlayPauseIcon.SetColor(Color.white);
            });
            transportGroup.Add(this.playbackPlayPauseButton);

            Button backFiveButton = this.CreatePlaybackControlButton("seek-backward-5.svg", 22f, 40f, false, delegate
            {
                this.SeekPlaybackRelativeSeconds(-5f);
            });
            backFiveButton.tooltip = "Back 5 seconds (←)";
            transportGroup.Add(backFiveButton);

            Button backTickButton = this.CreatePlaybackControlButton("frame-previous.svg", 18f, 34f, true, delegate
            {
                this.SeekPlaybackRelativeTicks(-1);
            });
            backTickButton.tooltip = "Back 1 replay tick";
            transportGroup.Add(backTickButton);

            Button forwardTickButton = this.CreatePlaybackControlButton("frame-next.svg", 18f, 34f, true, delegate
            {
                this.SeekPlaybackRelativeTicks(1);
            });
            forwardTickButton.tooltip = "Forward 1 replay tick";
            transportGroup.Add(forwardTickButton);

            Button forwardFiveButton = this.CreatePlaybackControlButton("seek-forward-5.svg", 22f, 40f, false, delegate
            {
                this.SeekPlaybackRelativeSeconds(5f);
            });
            forwardFiveButton.tooltip = "Forward 5 seconds (→)";
            transportGroup.Add(forwardFiveButton);
            controlsRow.Add(transportGroup);

            controlsRow.Add(this.CreatePlaybackGroupSpacer());

            // View / capture tools
            VisualElement toolsGroup = this.CreatePlaybackControlGroup();

            this.playbackCaptureModeButton = ReplayUiTools.CreateButton(this.GetPlaybackCaptureModeButtonText(), delegate
            {
                this.SetCaptureModeActive(!this.captureModeActive);
            });
            this.playbackCaptureModeButton.style.width = 72f;
            this.playbackCaptureModeButton.style.minWidth = 72f;
            this.playbackCaptureModeButton.style.maxWidth = 72f;
            this.playbackCaptureModeButton.style.height = 32f;
            this.playbackCaptureModeButton.style.minHeight = 32f;
            this.playbackCaptureModeButton.tooltip = "Toggle clean-screen Capture Mode for recording clips. Hotkey: " +
                (this.settings != null ? this.settings.CaptureModeHotkey.Format() : "Alt");
            this.CenterPlaybackTextButton(this.playbackCaptureModeButton);
            toolsGroup.Add(this.playbackCaptureModeButton);

            Button screenshotButton = this.CreatePlaybackControlButton("camera.svg", 20f, 40f, false, this.OnPlaybackScreenshotClicked);
            screenshotButton.style.marginLeft = 4f;
            string screenshotKey = this.settings != null ? this.settings.ScreenshotHotkey.Format() : "Print Screen";
            screenshotButton.tooltip = "Screenshot current view and upload to phlstats.com/photos (tags players in frame). Hotkey: " + screenshotKey;
            toolsGroup.Add(screenshotButton);

            this.playbackPhotoModeButton = ReplayUiTools.CreateButton("Photo ▾", this.TogglePlaybackPhotoMenu);
            this.playbackPhotoModeButton.name = "PuckReplayModPhotoButton";
            this.playbackPhotoModeButton.style.width = 92f;
            this.playbackPhotoModeButton.style.minWidth = 92f;
            this.playbackPhotoModeButton.style.maxWidth = 92f;
            this.playbackPhotoModeButton.style.height = 32f;
            this.playbackPhotoModeButton.style.minHeight = 32f;
            this.playbackPhotoModeButton.style.marginLeft = 4f;
            this.playbackPhotoModeButton.tooltip = "Photo tools: FOV, visibility, sticks, and jersey swaps.";
            this.CenterPlaybackTextButton(this.playbackPhotoModeButton);
            toolsGroup.Add(this.playbackPhotoModeButton);

            this.playbackPhotoMenu = this.CreatePlaybackPhotoMenu();
            this.root.Add(this.playbackPhotoMenu);
            this.RefreshPlaybackPhotoMenu();

            controlsRow.Add(toolsGroup);

            controlsRow.Add(this.CreatePlaybackGroupSpacer());

            // Camera / speed settings (far right, like VLC volume cluster)
            VisualElement settingsGroup = this.CreatePlaybackControlGroup();

            this.playbackSpeedDropdown = ReplayUiTools.CreateDropdown(new List<string>
            {
                "0.25x",
                "0.5x",
                "1x",
                "2x",
                "4x"
            }, "1x", this.OnPlaybackSpeedChanged);
            this.playbackSpeedDropdown.style.width = 72f;
            this.playbackSpeedDropdown.style.minWidth = 72f;
            this.playbackSpeedDropdown.style.maxWidth = 72f;
            this.playbackSpeedDropdown.style.flexShrink = 0f;
            // Popover fits chip + checkmark; avoid the old 210px settings default.
            this.playbackSpeedDropdown.userData = 100f;
            this.playbackSpeedDropdown.tooltip = "Playback speed";
            this.RegisterPlaybackDropdownDebugCallbacks(this.playbackSpeedDropdown, "speed");
            settingsGroup.Add(this.playbackSpeedDropdown);

            this.playbackCameraModeDropdown = ReplayUiTools.CreateDropdown(new List<string>
            {
                "Free",
                "1st person",
                "3rd person"
            }, "Free", this.OnPlaybackCameraModeChanged);
            this.playbackCameraModeDropdown.style.width = 104f;
            this.playbackCameraModeDropdown.style.minWidth = 104f;
            this.playbackCameraModeDropdown.style.maxWidth = 104f;
            this.playbackCameraModeDropdown.style.flexShrink = 0f;
            this.playbackCameraModeDropdown.style.marginLeft = 6f;
            this.playbackCameraModeDropdown.tooltip = "Camera mode";
            this.RegisterPlaybackDropdownDebugCallbacks(this.playbackCameraModeDropdown, "camera mode");
            settingsGroup.Add(this.playbackCameraModeDropdown);

            this.playbackCameraTargetDropdown = ReplayUiTools.CreateDropdown(new List<string>
            {
                "No players"
            }, "No players", this.OnPlaybackCameraTargetChanged);
            this.playbackCameraTargetDropdown.style.width = 150f;
            this.playbackCameraTargetDropdown.style.minWidth = 150f;
            this.playbackCameraTargetDropdown.style.maxWidth = 150f;
            this.playbackCameraTargetDropdown.style.flexShrink = 0f;
            this.playbackCameraTargetDropdown.style.marginLeft = 6f;
            this.playbackCameraTargetDropdown.tooltip = "POV player";
            this.RegisterPlaybackDropdownDebugCallbacks(this.playbackCameraTargetDropdown, "POV player");
            settingsGroup.Add(this.playbackCameraTargetDropdown);

            this.playbackKeysHelpButton = ReplayUiTools.CreateButton("?", this.TogglePlaybackKeysHelpOverlay);
            this.playbackKeysHelpButton.style.width = 36f;
            this.playbackKeysHelpButton.style.minWidth = 36f;
            this.playbackKeysHelpButton.style.maxWidth = 36f;
            this.playbackKeysHelpButton.style.height = 32f;
            this.playbackKeysHelpButton.style.minHeight = 32f;
            this.playbackKeysHelpButton.style.marginLeft = 8f;
            this.playbackKeysHelpButton.tooltip = "Keyboard shortcuts";
            this.CenterPlaybackTextButton(this.playbackKeysHelpButton);
            settingsGroup.Add(this.playbackKeysHelpButton);

            controlsRow.Add(settingsGroup);

            this.playbackControlsPanel.Add(controlsRow);

            this.playbackControlsAnchor.Add(this.playbackControlsPanel);
            this.root.Add(this.playbackControlsAnchor);
        }

        private void TogglePlaybackKeysHelpOverlay()
        {
            if (this.playbackKeysHelpOverlay != null)
            {
                this.HidePlaybackKeysHelpOverlay();
                return;
            }

            this.ShowPlaybackKeysHelpOverlay();
        }

        private void ShowPlaybackKeysHelpOverlay()
        {
            if (this.root == null || this.playback == null || !this.playback.IsPlaybackActive)
            {
                return;
            }

            this.HidePlaybackKeysHelpOverlay();

            this.SetPlaybackUiMouseRequired(true);

            this.playbackKeysHelpOverlay = new VisualElement
            {
                name = "PuckReplayModPlaybackKeysHelp"
            };
            this.playbackKeysHelpOverlay.style.position = Position.Absolute;
            this.playbackKeysHelpOverlay.style.left = 0f;
            this.playbackKeysHelpOverlay.style.right = 0f;
            this.playbackKeysHelpOverlay.style.top = 0f;
            this.playbackKeysHelpOverlay.style.bottom = 0f;
            this.playbackKeysHelpOverlay.style.alignItems = Align.Center;
            this.playbackKeysHelpOverlay.style.justifyContent = Justify.Center;
            this.playbackKeysHelpOverlay.style.backgroundColor = new Color(0f, 0f, 0f, 0.55f);
            this.playbackKeysHelpOverlay.pickingMode = PickingMode.Position;
            this.playbackKeysHelpOverlay.RegisterCallback<PointerDownEvent>(delegate(PointerDownEvent evt)
            {
                // Do not close mid-key-listen (UI guide §6.9 / §8).
                if (ReplayHotkeySettingsSection.IsListening)
                {
                    return;
                }

                if (evt.target == this.playbackKeysHelpOverlay)
                {
                    this.HidePlaybackKeysHelpOverlay();
                }
            });

            VisualElement panel = new VisualElement();
            panel.style.width = 580f;
            panel.style.maxWidth = new StyleLength(new Length(92f, LengthUnit.Percent));
            panel.style.maxHeight = new StyleLength(new Length(78f, LengthUnit.Percent));
            panel.style.backgroundColor = new Color(48f / 255f, 48f / 255f, 47f / 255f, 0.98f);
            panel.style.paddingLeft = 16f;
            panel.style.paddingRight = 16f;
            panel.style.paddingTop = 14f;
            panel.style.paddingBottom = 14f;
            panel.style.borderTopWidth = 1f;
            panel.style.borderBottomWidth = 1f;
            panel.style.borderLeftWidth = 1f;
            panel.style.borderRightWidth = 1f;
            panel.style.borderTopColor = new Color(0.58f, 0.58f, 0.60f, 1f);
            panel.style.borderBottomColor = new Color(0.58f, 0.58f, 0.60f, 1f);
            panel.style.borderLeftColor = new Color(0.58f, 0.58f, 0.60f, 1f);
            panel.style.borderRightColor = new Color(0.58f, 0.58f, 0.60f, 1f);
            panel.RegisterCallback<PointerDownEvent>(delegate(PointerDownEvent evt)
            {
                evt.StopPropagation();
            });

            VisualElement header = new VisualElement();
            header.style.flexDirection = FlexDirection.Row;
            header.style.alignItems = Align.Center;
            header.style.justifyContent = Justify.SpaceBetween;
            header.style.marginBottom = 10f;

            Label title = ReplayUiTools.CreateConfigurationLabel("KEYBOARD SHORTCUTS");
            title.style.fontSize = 16f;
            title.style.color = Color.white;
            title.style.marginBottom = 0f;
            header.Add(title);

            Button closeButton = ReplayUiTools.CreateButton("CLOSE", this.HidePlaybackKeysHelpOverlay);
            closeButton.style.width = 88f;
            closeButton.style.minWidth = 88f;
            closeButton.style.height = 32f;
            closeButton.style.minHeight = 32f;
            this.CenterPlaybackTextButton(closeButton);
            header.Add(closeButton);
            panel.Add(header);

            VisualElement warningPanel = ReplayHotkeySettingsSection.CreateWarningPanel();
            panel.Add(warningPanel);

            Label hint = ReplayUiTools.CreateNote("Click a key chip to rebind (same Hotkeys settings). Escape cancels listening first, then closes this panel.");
            hint.style.marginTop = 0f;
            hint.style.marginBottom = 8f;
            panel.Add(hint);

            ScrollView scroll = new ScrollView();
            scroll.style.flexGrow = 1f;
            scroll.style.minHeight = 0f;
            scroll.style.maxHeight = 440f;

            this.AddPlaybackKeysHelpSection(scroll, "TRANSPORT", new[]
            {
                new KeyValuePair<string, string>("Space", "Play / pause"),
                new KeyValuePair<string, string>("← / →", "Seek 5 seconds"),
                new KeyValuePair<string, string>("Shift + ← / →", "Seek 0.5 seconds"),
                new KeyValuePair<string, string>("Ctrl + ← / →", "Seek 30 seconds")
            });

            this.AddPlaybackKeysHelpSection(scroll, "FREE CAMERA", new[]
            {
                new KeyValuePair<string, string>("W A S D", "Move"),
                new KeyValuePair<string, string>("E", "Raise camera"),
                new KeyValuePair<string, string>("Q", "Lower camera"),
                new KeyValuePair<string, string>("Shift", "Move 2.5x faster"),
                new KeyValuePair<string, string>("RMB + drag", "Look around")
            });

            this.AddPlaybackKeysHelpHeading(scroll, "PLAYBACK UI");
            if (this.settings != null)
            {
                scroll.Add(ReplayHotkeySettingsSection.CreateHelpKeybindRow(
                    this,
                    warningPanel,
                    "Toggle capture mode",
                    "Hide / show UI (capture mode)",
                    "Hides or restores capture-mode UI elements while watching a replay.",
                    this.settings.CaptureModeHotkey,
                    delegate(ReplayHotkey value)
                    {
                        this.settings.CaptureModeHotkey = value;
                        this.SaveSettings();
                    }));

                scroll.Add(ReplayHotkeySettingsSection.CreateHelpKeybindRow(
                    this,
                    warningPanel,
                    "Screenshot / upload photo",
                    "Screenshot and upload photo",
                    "Captures the current view and uploads to phlstats.com/photos.",
                    this.settings.ScreenshotHotkey,
                    delegate(ReplayHotkey value)
                    {
                        this.settings.ScreenshotHotkey = value;
                        this.SaveSettings();
                    }));

                scroll.Add(ReplayHotkeySettingsSection.CreateHelpKeybindRow(
                    this,
                    warningPanel,
                    "Toggle status badge",
                    "Toggle status badge",
                    "Show or hide the Replay Mod status badge.",
                    this.settings.ToggleStatusBadgeHotkey,
                    delegate(ReplayHotkey value)
                    {
                        this.settings.ToggleStatusBadgeHotkey = value;
                        this.SaveSettings();
                    }));

                scroll.Add(ReplayHotkeySettingsSection.CreateHelpKeybindRow(
                    this,
                    warningPanel,
                    "Toggle replay time",
                    "Toggle replay time overlay",
                    "Show or hide the replay time display.",
                    this.settings.ToggleReplayTimeHotkey,
                    delegate(ReplayHotkey value)
                    {
                        this.settings.ToggleReplayTimeHotkey = value;
                        this.SaveSettings();
                    }));
            }

            this.AddPlaybackKeysHelpSection(scroll, "PANEL", new[]
            {
                new KeyValuePair<string, string>("Esc", "Cancel key listen / close this help")
            });

            panel.Add(scroll);
            this.playbackKeysHelpOverlay.Add(panel);
            this.root.Add(this.playbackKeysHelpOverlay);
            this.RefreshPlaybackControls();
        }

        private void AddPlaybackKeysHelpHeading(VisualElement parent, string heading)
        {
            Label section = ReplayUiTools.CreateConfigurationLabel(heading);
            section.style.fontSize = 12f;
            section.style.color = new Color(0.90f, 0.90f, 0.50f, 1f);
            section.style.marginTop = 6f;
            section.style.marginBottom = 6f;
            parent.Add(section);
        }

        private void AddPlaybackKeysHelpSection(VisualElement parent, string heading, KeyValuePair<string, string>[] rows)
        {
            this.AddPlaybackKeysHelpHeading(parent, heading);

            for (int i = 0; i < rows.Length; i++)
            {
                VisualElement row = new VisualElement();
                row.style.flexDirection = FlexDirection.Row;
                row.style.alignItems = Align.Center;
                row.style.minHeight = 28f;
                row.style.marginBottom = 4f;
                row.style.paddingLeft = 8f;
                row.style.paddingRight = 8f;
                row.style.paddingTop = 4f;
                row.style.paddingBottom = 4f;
                row.style.backgroundColor = new Color(61f / 255f, 61f / 255f, 61f / 255f, 1f);

                Label keyLabel = new Label(rows[i].Key);
                keyLabel.style.width = 160f;
                keyLabel.style.minWidth = 160f;
                keyLabel.style.color = Color.white;
                keyLabel.style.fontSize = 12f;
                keyLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
                keyLabel.style.unityTextAlign = TextAnchor.MiddleLeft;
                row.Add(keyLabel);

                Label descLabel = new Label(rows[i].Value);
                descLabel.style.flexGrow = 1f;
                descLabel.style.color = ReplayUiTools.BodyTextColor;
                descLabel.style.fontSize = 12f;
                descLabel.style.unityTextAlign = TextAnchor.MiddleLeft;
                descLabel.style.whiteSpace = WhiteSpace.Normal;
                row.Add(descLabel);

                parent.Add(row);
            }
        }

        private void HidePlaybackKeysHelpOverlay()
        {
            ReplayHotkeySettingsSection.CancelListening();

            if (this.playbackKeysHelpOverlay != null && this.playbackKeysHelpOverlay.parent != null)
            {
                this.playbackKeysHelpOverlay.parent.Remove(this.playbackKeysHelpOverlay);
            }

            this.playbackKeysHelpOverlay = null;
        }

        private void PollPlaybackKeysHelpEscape()
        {
            if (this.playbackKeysHelpOverlay == null)
            {
                return;
            }

            if (!this.IsKeyPressed(KeyCode.Escape))
            {
                return;
            }

            // Escape cancels an in-progress bind first; second press closes the panel.
            if (ReplayHotkeySettingsSection.IsListening)
            {
                ReplayHotkeySettingsSection.CancelListening();
                return;
            }

            this.HidePlaybackKeysHelpOverlay();
        }

        private VisualElement CreatePlaybackControlGroup()
        {
            VisualElement group = new VisualElement();
            group.style.flexDirection = FlexDirection.Row;
            group.style.alignItems = Align.Center;
            group.style.flexShrink = 0f;
            return group;
        }

        private VisualElement CreatePlaybackGroupSpacer()
        {
            VisualElement spacer = new VisualElement();
            spacer.style.flexGrow = 1f;
            spacer.style.minWidth = 12f;
            spacer.style.height = 1f;
            spacer.pickingMode = PickingMode.Ignore;
            return spacer;
        }

        private void SeekPlaybackRelativeSeconds(float deltaSeconds)
        {
            if (this.playback == null || !this.playback.IsPlaybackActive)
            {
                return;
            }

            this.playback.SeekRelativeSeconds(deltaSeconds);
            this.RefreshPlaybackControls();
            this.RefreshPlaybackStatus();
        }

        private void SeekPlaybackRelativeTicks(int deltaTicks)
        {
            if (this.playback == null || !this.playback.IsPlaybackActive)
            {
                return;
            }

            this.playback.SeekRelativeTicks(deltaTicks);
            this.RefreshPlaybackControls();
            this.RefreshPlaybackStatus();
        }

        private Button CreatePlaybackControlButton(string iconFileName, float iconSize, float width, bool repeatOnHold, Action action)
        {
            return this.CreatePlaybackControlButton(iconFileName, iconSize, width, repeatOnHold, action, true);
        }

        private Button CreatePlaybackControlButton(
            string iconFileName,
            float iconSize,
            float width,
            bool repeatOnHold,
            Action action,
            bool manageIconHover)
        {
            Button button = ReplayUiTools.CreateButton(string.Empty, delegate
            {
                if (this.suppressNextPlaybackControlClick)
                {
                    if (Time.realtimeSinceStartup <= this.suppressNextPlaybackControlClickUntil)
                    {
                        this.suppressNextPlaybackControlClick = false;
                        return;
                    }

                    this.suppressNextPlaybackControlClick = false;
                }

                if (!this.IsPlaybackControlInputAllowed())
                {
                    return;
                }

                action();
            });
            button.style.width = width;
            button.style.minWidth = width;
            button.style.height = 32f;
            button.style.minHeight = 32f;
            button.style.marginRight = 4f;
            button.style.paddingLeft = 0f;
            button.style.paddingRight = 0f;
            button.style.paddingTop = 0f;
            button.style.paddingBottom = 0f;
            button.style.alignItems = Align.Center;
            button.style.justifyContent = Justify.Center;

            VisualElement icon = ReplayUiTools.CreateSvgIcon(iconFileName, iconSize, Color.white);
            button.Add(icon);
            if (manageIconHover)
            {
                button.RegisterCallback<MouseEnterEvent>(delegate
                {
                    ReplayUiTools.SetSvgIconColor(icon, Color.black);
                });
                button.RegisterCallback<MouseLeaveEvent>(delegate
                {
                    ReplayUiTools.SetSvgIconColor(icon, Color.white);
                });
            }

            if (repeatOnHold)
            {
                button.RegisterCallback<PointerDownEvent>(delegate(PointerDownEvent evt)
                {
                    this.BeginHeldPlaybackControl(action);
                    evt.StopPropagation();
                }, TrickleDown.TrickleDown);

                button.RegisterCallback<PointerUpEvent>(delegate
                {
                    this.EndHeldPlaybackControl(action);
                }, TrickleDown.TrickleDown);

                button.RegisterCallback<PointerCancelEvent>(delegate
                {
                    this.EndHeldPlaybackControl(action);
                }, TrickleDown.TrickleDown);

                button.RegisterCallback<PointerLeaveEvent>(delegate
                {
                    this.EndHeldPlaybackControl(action);
                }, TrickleDown.TrickleDown);

                button.RegisterCallback<DetachFromPanelEvent>(delegate
                {
                    this.EndHeldPlaybackControl(action);
                });
            }

            return button;
        }

        private void BeginHeldPlaybackControl(Action action)
        {
            if (action == null || !this.IsPlaybackControlInputAllowed())
            {
                return;
            }

            this.heldPlaybackControlAction = action;
            this.nextHeldPlaybackControlRealtime = Time.realtimeSinceStartup + 0.28f;
            this.suppressNextPlaybackControlClick = true;
            this.suppressNextPlaybackControlClickUntil = Time.realtimeSinceStartup + 0.5f;
            this.LogPlaybackUiDebug("Held playback control started.", false);
            action();
        }

        private void EndHeldPlaybackControl(Action action)
        {
            if (this.heldPlaybackControlAction == action)
            {
                this.heldPlaybackControlAction = null;
                this.suppressNextPlaybackControlClick = true;
                this.suppressNextPlaybackControlClickUntil = Time.realtimeSinceStartup + 0.15f;
                this.LogPlaybackUiDebug("Held playback control ended.", false);
            }
        }

        private void PollHeldPlaybackControl()
        {
            if (this.heldPlaybackControlAction == null)
            {
                return;
            }

            if (!this.IsPlaybackControlInputAllowed())
            {
                this.heldPlaybackControlAction = null;
                return;
            }

            float realtime = Time.realtimeSinceStartup;
            if (realtime < this.nextHeldPlaybackControlRealtime)
            {
                return;
            }

            this.nextHeldPlaybackControlRealtime = realtime + 0.08f;
            this.LogPlaybackUiDebug("Held playback control repeat.", true);
            this.heldPlaybackControlAction();
        }

        private void CenterPlaybackTextButton(Button button)
        {
            if (button == null)
            {
                return;
            }

            button.style.alignItems = Align.Center;
            button.style.justifyContent = Justify.Center;
            button.style.unityTextAlign = TextAnchor.MiddleCenter;
            button.style.paddingLeft = 0f;
            button.style.paddingRight = 0f;
            button.style.paddingTop = 0f;
            button.style.paddingBottom = 0f;
        }

        private void OnPlaybackControlsPointerDown(PointerDownEvent evt)
        {
            if (IsUnderElement(evt.target as VisualElement, this.playbackKeysHelpButton))
            {
                return;
            }

            if (this.IsPlaybackControlInputAllowed())
            {
                this.LogPlaybackUiDebug("Allowed playback controls pointer down: " + this.GetPlaybackInputDebugState(evt), true);
                return;
            }

            this.LogPlaybackUiDebug("Blocked playback controls pointer down: " + this.GetPlaybackInputDebugState(evt), true);
            evt.StopImmediatePropagation();
        }

        private static bool IsUnderElement(VisualElement element, VisualElement ancestor)
        {
            if (element == null || ancestor == null)
            {
                return false;
            }

            VisualElement current = element;
            while (current != null)
            {
                if (current == ancestor)
                {
                    return true;
                }

                current = current.parent;
            }

            return false;
        }

        private void RegisterPlaybackDropdownDebugCallbacks(PopupField<string> dropdown, string name)
        {
            if (dropdown == null)
            {
                return;
            }

            dropdown.RegisterCallback<PointerDownEvent>(delegate(PointerDownEvent evt)
            {
                this.ExtendPlaybackDropdownInteractionWindow();
                this.LogPlaybackUiDebug("Dropdown pointer down (" + name + "): " + this.GetPlaybackInputDebugState(evt), false);
                this.SchedulePlaybackDropdownGeometryDiagnostics(dropdown, name);
            }, TrickleDown.TrickleDown);

            dropdown.RegisterCallback<FocusInEvent>(delegate
            {
                this.ExtendPlaybackDropdownInteractionWindow();
                this.LogPlaybackUiDebug("Dropdown focus in (" + name + "), value=" + dropdown.value + ".", false);
            });

            dropdown.RegisterCallback<FocusOutEvent>(delegate
            {
                this.ExtendPlaybackDropdownInteractionWindow();
                this.LogPlaybackUiDebug("Dropdown focus out (" + name + "), value=" + dropdown.value + ".", false);
            });

            dropdown.RegisterValueChangedCallback(delegate(ChangeEvent<string> evt)
            {
                this.ExtendPlaybackDropdownInteractionWindow();
                this.LogPlaybackUiDebug("Dropdown changed (" + name + "): " + evt.previousValue + " -> " + evt.newValue + ".", false);
                this.SchedulePlaybackDropdownGeometryDiagnostics(dropdown, name);
            });
        }

        private void SchedulePlaybackDropdownGeometryDiagnostics(PopupField<string> dropdown, string name)
        {
            if (this.settings == null || !this.settings.EnableDebugProfiling || dropdown == null)
            {
                return;
            }

            dropdown.schedule.Execute((Action)delegate
            {
                this.LogPlaybackDropdownGeometry(dropdown, name, "2ms");
            }).ExecuteLater(2L);

            dropdown.schedule.Execute((Action)delegate
            {
                this.LogPlaybackDropdownGeometry(dropdown, name, "40ms");
            }).ExecuteLater(40L);

            dropdown.schedule.Execute((Action)delegate
            {
                this.LogPlaybackDropdownGeometry(dropdown, name, "120ms");
            }).ExecuteLater(120L);
        }

        private void LogPlaybackDropdownGeometry(PopupField<string> dropdown, string name, string phase)
        {
            if (this.settings == null || !this.settings.EnableDebugProfiling || dropdown == null)
            {
                return;
            }

            IPanel panel = dropdown.panel;
            VisualElement visualTree = panel != null ? panel.visualTree : null;
            VisualElement popup = this.FindClosestDropdownPopup(visualTree, dropdown.worldBound);
            VisualElement popupInner = this.FindClosestDropdownInner(visualTree, dropdown.worldBound);
            Rect dropdownRect = dropdown.worldBound;
            Rect popupRect = popup != null ? popup.worldBound : default(Rect);
            Rect popupInnerRect = popupInner != null ? popupInner.worldBound : default(Rect);
            float verticalGap = popupInner != null ? GetVerticalGap(dropdownRect, popupInnerRect) : -1f;
            bool suspicious = popupInner == null || verticalGap > 24f;

            ReplayModLog.Info(
                "[Playback UI Dropdown Diagnostics] " +
                "name=" + name +
                ", phase=" + phase +
                ", suspicious=" + suspicious +
                ", value=" + dropdown.value +
                ", dropdown=" + FormatRect(dropdownRect) +
                ", popup=" + (popup != null ? FormatRect(popupRect) : "none") +
                ", inner=" + (popupInner != null ? FormatRect(popupInnerRect) : "none") +
                ", verticalGap=" + verticalGap.ToString("0.0", CultureInfo.InvariantCulture) +
                ", items=" + FormatDropdownItemRects(popupInner) +
                ", anchor=" + FormatElementRect(this.playbackControlsAnchor) +
                ", panel=" + FormatElementRect(this.playbackControlsPanel) +
                ", root=" + FormatElementRect(this.root) +
                ", managerVisible=" + this.isManagerVisible +
                ", captureMode=" + this.captureModeActive +
                ", mouseRequired=" + this.playbackUiMouseRequiredApplied);
        }

        private VisualElement FindClosestDropdownPopup(VisualElement visualTree, Rect dropdownRect)
        {
            if (visualTree == null)
            {
                return null;
            }

            VisualElement closest = null;
            float closestDistance = float.MaxValue;
            foreach (VisualElement popup in visualTree.Query<VisualElement>(null, "unity-base-dropdown").Build())
            {
                if (popup == null)
                {
                    continue;
                }

                float distance = Mathf.Abs(GetRectCenterX(popup.worldBound) - GetRectCenterX(dropdownRect)) +
                    Mathf.Abs(GetRectCenterY(popup.worldBound) - GetRectCenterY(dropdownRect));
                if (distance < closestDistance)
                {
                    closestDistance = distance;
                    closest = popup;
                }
            }

            return closest;
        }

        private VisualElement FindClosestDropdownInner(VisualElement visualTree, Rect dropdownRect)
        {
            if (visualTree == null)
            {
                return null;
            }

            VisualElement closest = null;
            float closestDistance = float.MaxValue;
            foreach (VisualElement inner in visualTree.Query<VisualElement>(null, "unity-base-dropdown__container-inner").Build())
            {
                if (inner == null)
                {
                    continue;
                }

                Rect rect = inner.worldBound;
                float distance = Mathf.Abs(GetRectCenterX(rect) - GetRectCenterX(dropdownRect)) +
                    Mathf.Abs(GetRectCenterY(rect) - GetRectCenterY(dropdownRect));
                if (distance < closestDistance)
                {
                    closestDistance = distance;
                    closest = inner;
                }
            }

            return closest;
        }

        private static string FormatDropdownItemRects(VisualElement popupInner)
        {
            if (popupInner == null)
            {
                return "none";
            }

            List<VisualElement> items = popupInner.Query<VisualElement>(null, "unity-base-dropdown__item").Build().ToList();
            if (items.Count == 0)
            {
                return "0";
            }

            return items.Count +
                ",first=" + FormatRect(items[0].worldBound) +
                ",last=" + FormatRect(items[items.Count - 1].worldBound);
        }

        private static float GetVerticalGap(Rect first, Rect second)
        {
            if (second.yMin > first.yMax)
            {
                return second.yMin - first.yMax;
            }

            if (first.yMin > second.yMax)
            {
                return first.yMin - second.yMax;
            }

            return 0f;
        }

        private static float GetRectCenterX(Rect rect)
        {
            return rect.xMin + rect.width * 0.5f;
        }

        private static float GetRectCenterY(Rect rect)
        {
            return rect.yMin + rect.height * 0.5f;
        }

        private static string FormatElementRect(VisualElement element)
        {
            return element != null ? FormatRect(element.worldBound) : "none";
        }

        private static string FormatRect(Rect rect)
        {
            return "x=" + rect.x.ToString("0.0", CultureInfo.InvariantCulture) +
                ",y=" + rect.y.ToString("0.0", CultureInfo.InvariantCulture) +
                ",w=" + rect.width.ToString("0.0", CultureInfo.InvariantCulture) +
                ",h=" + rect.height.ToString("0.0", CultureInfo.InvariantCulture);
        }

        private void ExtendPlaybackDropdownInteractionWindow()
        {
            this.playbackDropdownInteractionUntil = Mathf.Max(this.playbackDropdownInteractionUntil, Time.realtimeSinceStartup + 1.25f);
        }

        private bool IsPlaybackDropdownInteractionActive()
        {
            return Time.realtimeSinceStartup < this.playbackDropdownInteractionUntil;
        }

        private string GetPlaybackInputDebugState(EventBase evt)
        {
            VisualElement target = evt != null ? evt.target as VisualElement : null;
            string targetName = target != null ? (string.IsNullOrEmpty(target.name) ? target.GetType().Name : target.name) : "unknown";
            return "target=" + targetName +
                ", mouseRequiredApplied=" + this.playbackUiMouseRequiredApplied +
                ", managerVisible=" + this.isManagerVisible +
                ", playbackActive=" + (this.playback != null && this.playback.IsPlaybackActive);
        }

        private void LogPlaybackUiDebug(string message, bool throttle)
        {
            if (this.settings == null || !this.settings.EnableDebugProfiling)
            {
                return;
            }

            float realtime = Time.realtimeSinceStartup;
            if (throttle && realtime < this.nextPlaybackUiDebugRealtime)
            {
                return;
            }

            if (throttle)
            {
                this.nextPlaybackUiDebugRealtime = realtime + 0.25f;
            }

            ReplayModLog.Info("[Playback UI] " + message);
        }

        private void OnPlaybackExitClicked()
        {
            if (!this.IsPlaybackControlInputAllowed())
            {
                return;
            }

            this.SetCaptureModeActive(false);
            this.playback.Close();
            this.RefreshPlaybackControls();
            this.RefreshPlaybackStatus();
        }

        private void OnPlaybackPlayPauseClicked()
        {
            if (!this.IsPlaybackControlInputAllowed())
            {
                return;
            }

            this.playback.TogglePause();
            this.RefreshPlaybackControls();
        }

        private enum PlaybackPlayPauseIconMode
        {
            Play,
            Pause
        }

        private sealed class PlaybackPlayPauseIcon : VisualElement
        {
            private PlaybackPlayPauseIconMode mode;
            private Color iconColor = Color.white;

            public PlaybackPlayPauseIcon(PlaybackPlayPauseIconMode mode, float size)
            {
                this.mode = mode;
                base.pickingMode = PickingMode.Ignore;
                base.style.width = size;
                base.style.height = size;
                base.generateVisualContent += this.OnGenerateVisualContent;
            }

            public void SetMode(PlaybackPlayPauseIconMode value)
            {
                if (this.mode == value)
                {
                    return;
                }

                this.mode = value;
                base.MarkDirtyRepaint();
            }

            public void SetColor(Color color)
            {
                if (this.iconColor == color)
                {
                    return;
                }

                this.iconColor = color;
                base.MarkDirtyRepaint();
            }

            private void OnGenerateVisualContent(MeshGenerationContext context)
            {
                Rect rect = base.contentRect;
                float size = Mathf.Min(rect.width, rect.height);
                if (size <= 0f)
                {
                    return;
                }

                Painter2D painter = context.painter2D;
                painter.fillColor = this.iconColor;
                if (this.mode == PlaybackPlayPauseIconMode.Play)
                {
                    this.DrawPlay(painter, rect, size);
                    return;
                }

                this.DrawPause(painter, rect, size);
            }

            private void DrawPlay(Painter2D painter, Rect rect, float size)
            {
                float left = rect.x + (rect.width * 0.34f);
                float right = rect.x + (rect.width * 0.72f);
                float top = rect.y + (rect.height * 0.22f);
                float middle = rect.y + (rect.height * 0.5f);
                float bottom = rect.y + (rect.height * 0.78f);

                painter.BeginPath();
                painter.MoveTo(new Vector2(left, top));
                painter.LineTo(new Vector2(right, middle));
                painter.LineTo(new Vector2(left, bottom));
                painter.ClosePath();
                painter.Fill();
            }

            private void DrawPause(Painter2D painter, Rect rect, float size)
            {
                float top = rect.y + (rect.height * 0.18f);
                float bottom = rect.y + (rect.height * 0.82f);
                float barWidth = size * 0.18f;
                float gap = size * 0.18f;
                float totalWidth = (barWidth * 2f) + gap;
                float left = rect.x + ((rect.width - totalWidth) * 0.5f);

                this.DrawRect(painter, left, top, barWidth, bottom - top);
                this.DrawRect(painter, left + barWidth + gap, top, barWidth, bottom - top);
            }

            private void DrawRect(Painter2D painter, float x, float y, float width, float height)
            {
                painter.BeginPath();
                painter.MoveTo(new Vector2(x, y));
                painter.LineTo(new Vector2(x + width, y));
                painter.LineTo(new Vector2(x + width, y + height));
                painter.LineTo(new Vector2(x, y + height));
                painter.ClosePath();
                painter.Fill();
            }
        }

        private void CreateManagerPanel()
        {
            this.managerPanel = new VisualElement
            {
                name = "PuckReplayModManager"
            };
            this.managerPanel.style.position = Position.Absolute;
            this.managerPanel.style.left = new StyleLength(new Length(50f, LengthUnit.Percent));
            this.managerPanel.style.top = new StyleLength(new Length(50f, LengthUnit.Percent));
            this.managerPanel.style.translate = new Translate(new Length(-50f, LengthUnit.Percent), new Length(-50f, LengthUnit.Percent));
            this.managerPanel.style.minWidth = 620f;
            this.managerPanel.style.maxWidth = new StyleLength(new Length(96f, LengthUnit.Percent));
            this.managerPanel.style.minHeight = 420f;
            this.managerPanel.style.maxHeight = new StyleLength(new Length(94f, LengthUnit.Percent));
            this.managerPanel.style.backgroundColor = new StyleColor(ReplayUiTools.PanelColor);
            this.managerPanel.style.display = DisplayStyle.None;
            this.managerPanel.pickingMode = PickingMode.Ignore;

            this.CreateManagerHeader();
            this.CreateManagerBody();
            this.CreateManagerFooter();
            this.ApplyManagerWindowSize();
            this.ApplyManagerScale();

            this.root.Add(this.managerPanel);
            this.ShowSection(this.selectedSection);
        }

        private void CreateManagerHeader()
        {
            VisualElement header = new VisualElement();
            header.style.flexDirection = FlexDirection.Row;
            header.style.alignItems = Align.Center;
            header.style.justifyContent = Justify.SpaceBetween;
            header.style.height = 70f;
            header.style.minHeight = 70f;
            header.style.paddingLeft = 14f;
            header.style.paddingRight = 14f;
            header.style.backgroundColor = new StyleColor(ReplayUiTools.HeaderColor);

            Label title = new Label("Replay Manager");
            title.style.fontSize = 28f;
            title.style.color = Color.white;
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            header.Add(title);

            VisualElement headerActions = new VisualElement();
            headerActions.style.flexDirection = FlexDirection.Row;
            headerActions.style.alignItems = Align.Center;
            header.Add(headerActions);

            this.updateBadgeButton = ReplayUiTools.CreateButton("UPDATE AVAILABLE", delegate
            {
                this.ShowSection("About / Updates");
            });
            this.updateBadgeButton.style.height = 32f;
            this.updateBadgeButton.style.minHeight = 32f;
            this.updateBadgeButton.style.marginRight = 10f;
            this.updateBadgeButton.style.paddingLeft = 10f;
            this.updateBadgeButton.style.paddingRight = 10f;
            this.updateBadgeButton.style.fontSize = 13f;
            this.updateBadgeButton.style.backgroundColor = new StyleColor(new Color(0.86f, 0.66f, 0.18f, 1f));
            this.updateBadgeButton.style.color = Color.black;
            this.updateBadgeButton.style.display = DisplayStyle.None;
            this.updateBadgeButton.RegisterCallback<MouseLeaveEvent>(delegate
            {
                this.RefreshUpdateBadge();
            });
            headerActions.Add(this.updateBadgeButton);

            this.premiumBadgeButton = ReplayUiTools.CreateButton("Premium Sign in", this.OnPremiumHeaderClicked);
            this.premiumBadgeButton.style.height = 32f;
            this.premiumBadgeButton.style.minHeight = 32f;
            this.premiumBadgeButton.style.marginRight = 8f;
            this.premiumBadgeButton.style.paddingLeft = 10f;
            this.premiumBadgeButton.style.paddingRight = 10f;
            this.premiumBadgeButton.style.fontSize = 13f;
            this.premiumBadgeButton.style.backgroundColor = new StyleColor(new Color(0.86f, 0.66f, 0.18f, 1f));
            this.premiumBadgeButton.style.color = Color.black;
            this.premiumBadgeButton.RegisterCallback<MouseLeaveEvent>(delegate
            {
                this.RefreshPremiumBadge();
            });
            headerActions.Add(this.premiumBadgeButton);

            this.premiumSignOutButton = ReplayUiTools.CreateButton("SIGN OUT", this.SignOutPhlLibrary);
            this.premiumSignOutButton.style.height = 32f;
            this.premiumSignOutButton.style.minHeight = 32f;
            this.premiumSignOutButton.style.marginRight = 10f;
            this.premiumSignOutButton.style.paddingLeft = 10f;
            this.premiumSignOutButton.style.paddingRight = 10f;
            this.premiumSignOutButton.style.fontSize = 13f;
            this.premiumSignOutButton.style.display = DisplayStyle.None;
            this.premiumSignOutButton.tooltip = "Sign out of PHL / Steam session used for league downloads.";
            headerActions.Add(this.premiumSignOutButton);

            this.storageBadgeButton = ReplayUiTools.CreateButton("STORAGE 0%", delegate
            {
                this.ShowSection("Storage");
            });
            this.storageBadgeButton.style.height = 32f;
            this.storageBadgeButton.style.minHeight = 32f;
            this.storageBadgeButton.style.marginRight = 10f;
            this.storageBadgeButton.style.paddingLeft = 10f;
            this.storageBadgeButton.style.paddingRight = 10f;
            this.storageBadgeButton.style.fontSize = 13f;
            this.storageBadgeButton.style.backgroundColor = new StyleColor(new Color(0.86f, 0.66f, 0.18f, 1f));
            this.storageBadgeButton.style.color = Color.black;
            this.storageBadgeButton.style.display = DisplayStyle.None;
            this.storageBadgeButton.RegisterCallback<MouseLeaveEvent>(delegate
            {
                this.RefreshStorageBadge();
            });
            headerActions.Add(this.storageBadgeButton);

            headerActions.Add(this.CreateVanillaCloseButton());
            this.managerPanel.Add(header);
            this.RefreshUpdateBadge();
            this.RefreshPremiumBadge();
            this.RefreshStorageBadge();
        }

        private VisualElement CreateVanillaCloseButton()
        {
            VisualElement closeButtonContainer = new VisualElement
            {
                name = "CloseIconButtonContainer"
            };
            closeButtonContainer.AddToClassList("CloseIconButtonContainer");
            closeButtonContainer.style.width = 42f;
            closeButtonContainer.style.minWidth = 42f;
            closeButtonContainer.style.height = 42f;
            closeButtonContainer.style.minHeight = 42f;
            closeButtonContainer.style.alignItems = Align.Center;
            closeButtonContainer.style.justifyContent = Justify.Center;

            Button closeButton = new Button(this.RequestManagerClose)
            {
                name = "IconButton",
                text = "X"
            };
            closeButton.AddToClassList("IconButton");
            closeButton.AddToClassList("CloseIconButton");
            ReplayUiTools.StyleConfigButton(closeButton);
            closeButton.style.width = 42f;
            closeButton.style.minWidth = 42f;
            closeButton.style.height = 42f;
            closeButton.style.minHeight = 42f;
            closeButton.style.paddingLeft = 0f;
            closeButton.style.paddingRight = 0f;
            closeButton.style.paddingTop = 0f;
            closeButton.style.paddingBottom = 0f;
            closeButton.style.fontSize = 22f;
            closeButton.style.unityFontStyleAndWeight = FontStyle.Bold;
            closeButtonContainer.Add(closeButton);
            return closeButtonContainer;
        }

        private void CreateManagerBody()
        {
            VisualElement body = new VisualElement();
            body.style.flexDirection = FlexDirection.Row;
            body.style.flexGrow = 1f;
            body.style.minHeight = 0f;
            body.style.overflow = Overflow.Hidden;

            VisualElement sidebar = new VisualElement();
            sidebar.style.width = new StyleLength(new Length(28f, LengthUnit.Percent));
            sidebar.style.minWidth = 190f;
            sidebar.style.maxWidth = 250f;
            sidebar.style.backgroundColor = new StyleColor(ReplayUiTools.ControlColor);
            sidebar.style.flexShrink = 0f;
            sidebar.style.minHeight = 0f;
            body.Add(sidebar);

            ScrollView sidebarScroll = new ScrollView();
            sidebarScroll.style.flexGrow = 1f;
            sidebarScroll.style.minHeight = 0f;
            sidebar.Add(sidebarScroll);

            for (int i = 0; i < this.sectionNames.Count; i++)
            {
                string sectionName = this.sectionNames[i];
                Button sectionButton = ReplayUiTools.CreateSidebarButton(this.GetSectionDisplayName(sectionName), delegate
                {
                    this.ShowSection(sectionName);
                });
                this.sectionButtons.Add(sectionButton);
                sidebarScroll.Add(sectionButton);
            }

            this.contentHost = new VisualElement
            {
                name = "PuckReplayModManagerContentHost"
            };
            this.contentHost.style.flexDirection = FlexDirection.Column;
            this.contentHost.style.flexGrow = 1f;
            this.contentHost.style.flexShrink = 1f;
            this.contentHost.style.minHeight = 0f;
            this.contentHost.style.minWidth = 0f;
            this.contentHost.style.overflow = Overflow.Hidden;
            body.Add(this.contentHost);
            this.managerPanel.Add(body);
        }

        private void CreateManagerFooter()
        {
            VisualElement footer = new VisualElement();
            footer.style.height = 10f;
            footer.style.minHeight = 10f;
            footer.style.backgroundColor = new StyleColor(ReplayUiTools.HeaderColor);
            this.managerPanel.Add(footer);
        }

        internal void ShowSection(string sectionName)
        {
            if (this.contentHost == null)
            {
                return;
            }

            if (sectionName == "Display" || sectionName == "Interface")
            {
                sectionName = "Display / Interface";
            }
            else if (sectionName == "Capture")
            {
                sectionName = "Playback";
            }

            this.selectedSection = sectionName;
            this.ReplayList = null;
            this.StorageLabel = null;
            this.StorageUsageLabel = null;
            this.StorageRecoveryLabel = null;
            this.PlaybackLabel = null;
            this.updateStatusLabel = null;
            this.content = null;
            this.contentHost.Clear();

            if (sectionName == "Library")
            {
                this.content = this.CreateSectionContent();
                this.contentHost.Add(this.content);
            }
            else
            {
                ScrollView scrollView = new ScrollView(ScrollViewMode.Vertical);
                scrollView.style.flexGrow = 1f;
                scrollView.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
                this.contentHost.Add(scrollView);

                this.content = this.CreateSectionContent();
                scrollView.Add(this.content);
            }

            this.content.Clear();
            this.ClearPhlLibraryPanelBindings();
            this.librarySourceButtons.Clear();

            if (sectionName == "Recording")
            {
                ReplayRecordingSettingsSection.Create(this, this.content);
            }
            else if (sectionName == "Hotkeys")
            {
                ReplayHotkeySettingsSection.Create(this, this.content);
            }
            else if (sectionName == "Display / Interface")
            {
                ReplayOverlaySettingsSection.Create(this, this.content);
            }
            else if (sectionName == "Playback")
            {
                ReplayPlaybackSettingsSection.Create(this, this.content);
            }
            else if (sectionName == "Storage")
            {
                ReplayStorageSection.Create(this, this.content);
            }
            else if (sectionName == "Guide")
            {
                ReplayGuideSection.Create(this, this.content);
            }
            else if (sectionName == "About / Updates")
            {
                ReplayAboutSection.Create(this, this.content);
            }
            else if (sectionName == "Advanced")
            {
                ReplayAdvancedSettingsSection.Create(this, this.content);
            }
            else
            {
                ReplayLibrarySection.Create(this, this.content);
            }

            this.UpdateSidebarSelection();
        }

        private void PollUpdateCheck()
        {
            if (this.updateCheckTask == null || !this.updateCheckTask.IsCompleted)
            {
                return;
            }

            ReplayUpdateCheckResult result;
            try
            {
                result = this.updateCheckTask.Result;
            }
            catch (Exception exception)
            {
                result = new ReplayUpdateCheckResult
                {
                    Status = ReplayUpdateStatus.Error,
                    Message = "Update check failed: " + exception.GetBaseException().Message
                };
            }

            this.updateCheckTask = null;
            if (result == null)
            {
                this.updateStatus = ReplayUpdateStatus.Error;
                this.SetUpdateStatus("Update check failed.");
                this.RefreshUpdateBadge();
                return;
            }

            this.updateStatus = result.Status;
            this.updateDownloadUrl = result.DownloadUrl;
            this.SetUpdateStatus(result.Message);
            this.SetUpdatePatchNotes(result.PatchNotes);
            this.RefreshUpdateBadge();
        }

        private void SetUpdateStatus(string message)
        {
            this.updateStatusMessage = string.IsNullOrEmpty(message)
                ? "Check whether a newer Replay Mod version is available."
                : message;

            if (this.updateStatusLabel != null)
            {
                this.updateStatusLabel.text = this.updateStatusMessage;
            }

            ReplayModLog.Info("Update check: " + this.updateStatusMessage);
        }

        private void SetUpdatePatchNotes(string message)
        {
            this.updatePatchNotesMessage = string.IsNullOrEmpty(message)
                ? "No patch notes were provided by the update manifest."
                : message;

            if (this.updatePatchNotesLabel != null)
            {
                this.updatePatchNotesLabel.text = this.updatePatchNotesMessage;
            }
        }

        private void RefreshUpdateBadge()
        {
            this.RefreshMenuUpdateBadges();
            if (this.updateBadgeButton == null)
            {
                return;
            }

            bool shouldShow = this.updateStatus == ReplayUpdateStatus.UpdateAvailable ||
                this.updateStatus == ReplayUpdateStatus.UpdateRecommended;
            this.updateBadgeButton.style.display = shouldShow ? DisplayStyle.Flex : DisplayStyle.None;
            if (!shouldShow)
            {
                this.UpdateSidebarSelection();
                return;
            }

            bool recommended = this.updateStatus == ReplayUpdateStatus.UpdateRecommended;
            this.updateBadgeButton.text = recommended ? "UPDATE RECOMMENDED" : "UPDATE AVAILABLE";
            this.updateBadgeButton.tooltip = this.updateStatusMessage;
            this.updateBadgeButton.style.backgroundColor = new StyleColor(recommended
                ? new Color(0.9f, 0.28f, 0.2f, 1f)
                : new Color(0.86f, 0.66f, 0.18f, 1f));
            this.updateBadgeButton.style.color = Color.black;
            this.UpdateSidebarSelection();
        }

        private void RefreshMenuUpdateBadges()
        {
            bool shouldShow = this.updateStatus == ReplayUpdateStatus.UpdateAvailable ||
                this.updateStatus == ReplayUpdateStatus.UpdateRecommended;
            bool recommended = this.updateStatus == ReplayUpdateStatus.UpdateRecommended;
            this.RefreshMenuUpdateBadge(this.mainMenuReplayButton, this.mainMenuReplayUpdateBadge, shouldShow, recommended);
            this.RefreshMenuUpdateBadge(this.pauseMenuReplayButton, this.pauseMenuReplayUpdateBadge, shouldShow, recommended);
        }

        private void RefreshMenuUpdateBadge(Button button, Label badge, bool shouldShow, bool recommended)
        {
            if (button == null)
            {
                return;
            }

            button.text = "REPLAYS";
            button.tooltip = shouldShow
                ? (recommended ? "Replay Mod update recommended. Open About / Updates for details." : "Replay Mod update available. Open About / Updates for details.")
                : "Open Replay Mod.";

            if (badge == null)
            {
                return;
            }

            badge.style.display = shouldShow ? DisplayStyle.Flex : DisplayStyle.None;
            badge.text = recommended ? "!" : "!";
            badge.tooltip = button.tooltip;
            badge.style.backgroundColor = new StyleColor(recommended
                ? new Color(0.9f, 0.16f, 0.12f, 1f)
                : new Color(0.95f, 0.72f, 0.16f, 1f));
            badge.style.color = Color.black;
        }

        private void OnPremiumHeaderClicked()
        {
            if (this.phlLibrary == null)
            {
                Application.OpenURL(ReplayModConstants.PhlPremiumUrl);
                return;
            }

            if (this.phlLibrary.AuthState == PhlAuthState.Authenticating)
            {
                return;
            }

            if (this.phlLibrary.AuthState != PhlAuthState.SignedIn)
            {
                this.SignInPhlLibrary();
                return;
            }

            if (!this.phlLibrary.IsPremium)
            {
                Application.OpenURL(ReplayModConstants.PhlPremiumUrl);
                return;
            }

            Application.OpenURL(ReplayModConstants.PhlPremiumUrl);
        }

        internal void RefreshPremiumBadge()
        {
            Color gold = new Color(0.86f, 0.66f, 0.18f, 1f);

            if (this.premiumStatusLabel != null)
            {
                this.premiumStatusLabel.style.display = DisplayStyle.None;
            }

            if (this.premiumBadgeButton != null)
            {
                this.premiumBadgeButton.style.display = DisplayStyle.Flex;
                this.premiumBadgeButton.style.backgroundColor = new StyleColor(gold);
                this.premiumBadgeButton.style.color = Color.black;

                bool authenticating = this.phlLibrary != null && this.phlLibrary.AuthState == PhlAuthState.Authenticating;
                bool signedIn = this.phlLibrary != null && this.phlLibrary.AuthState == PhlAuthState.SignedIn;
                string sessionToken;
                bool validSession = signedIn && this.phlLibrary.TryGetBearerToken(out sessionToken);
                bool premium = validSession && this.phlLibrary.IsPremium;
                string displayName = signedIn ? this.phlLibrary.DisplayName : null;

                this.premiumBadgeButton.SetEnabled(!authenticating);
                if (authenticating)
                {
                    this.premiumBadgeButton.text = "Signing in…";
                    this.premiumBadgeButton.tooltip = "Signing in with Steam…";
                }
                else if (signedIn && !validSession)
                {
                    this.premiumBadgeButton.text = "Session expired";
                    this.premiumBadgeButton.tooltip = "Steam session expired. Click to sign in again.";
                }
                else if (signedIn && !string.IsNullOrEmpty(displayName))
                {
                    this.premiumBadgeButton.text = TruncatePremiumDisplayName(displayName);
                    this.premiumBadgeButton.tooltip = premium
                        ? (displayName + " — PHL Premium connected. Click to manage on phlstats.com.")
                        : (displayName + " — signed in. PHL Premium required for league downloads.");
                }
                else if (signedIn)
                {
                    this.premiumBadgeButton.text = premium ? "Premium" : "Signed in";
                    this.premiumBadgeButton.tooltip = premium
                        ? "PHL Premium connected. Click to manage on phlstats.com."
                        : "Signed in, but PHL Premium is required. Opens phlstats.com/premium.";
                }
                else
                {
                    this.premiumBadgeButton.text = "Premium Sign in";
                    this.premiumBadgeButton.tooltip = "Sign in with Steam. League replays also need PHL Premium; PUGs do not.";
                }
            }

            if (this.premiumSignOutButton != null)
            {
                bool signedIn = this.phlLibrary != null && this.phlLibrary.AuthState == PhlAuthState.SignedIn;
                bool authenticating = this.phlLibrary != null && this.phlLibrary.AuthState == PhlAuthState.Authenticating;
                this.premiumSignOutButton.style.display = signedIn ? DisplayStyle.Flex : DisplayStyle.None;
                this.premiumSignOutButton.SetEnabled(signedIn && !authenticating);
            }
        }

        private static string TruncatePremiumDisplayName(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return "Premium";
            }

            const int maxChars = 18;
            if (name.Length <= maxChars)
            {
                return name;
            }

            return name.Substring(0, maxChars - 1) + "…";
        }

        private void RefreshStorageBadge()
        {
            if (this.storageBadgeButton == null)
            {
                return;
            }

            if (this.settings == null || this.settings.StorageLimitMb <= 0 || this.storage == null)
            {
                this.storageBadgeButton.style.display = DisplayStyle.None;
                return;
            }

            long usedBytes = this.GetReplayStorageBytes();
            long limitBytes = (long)this.settings.StorageLimitMb * 1024L * 1024L;
            if (limitBytes <= 0L)
            {
                this.storageBadgeButton.style.display = DisplayStyle.None;
                return;
            }

            float ratio = usedBytes / (float)limitBytes;
            bool critical = ratio >= 0.95f;
            bool warning = ratio >= 0.8f;
            int percent = Mathf.RoundToInt(ratio * 100f);
            this.storageBadgeButton.style.display = DisplayStyle.Flex;
            this.storageBadgeButton.text = "STORAGE " + percent + "%";
            this.storageBadgeButton.tooltip =
                "Replay storage is at " + percent + "% of the configured " + this.settings.StorageLimitMb +
                " MB limit. Oldest replays are cleaned up automatically after saves.";
            this.storageBadgeButton.style.backgroundColor = new StyleColor(critical
                ? new Color(0.9f, 0.28f, 0.2f, 1f)
                : (warning ? new Color(0.86f, 0.66f, 0.18f, 1f) : new Color(0.24f, 0.58f, 0.32f, 1f)));
            this.storageBadgeButton.style.color = Color.black;
        }

        internal long GetReplayStorageBytes()
        {
            if (this.storage == null || string.IsNullOrEmpty(this.storage.ReplaysDirectory) || !Directory.Exists(this.storage.ReplaysDirectory))
            {
                return 0L;
            }

            long totalBytes = 0L;
            FileInfo[] files = new DirectoryInfo(this.storage.ReplaysDirectory).GetFiles("*" + ReplayModConstants.ReplayFileExtension);
            for (int i = 0; i < files.Length; i++)
            {
                totalBytes += files[i].Length;
            }

            return totalBytes;
        }

        private static ReplayUpdateCheckResult CheckForUpdatesCore()
        {
            try
            {
                using (WebClient client = new WebClient())
                {
                    client.Headers.Add("User-Agent", "PuckReplayMod/" + ReplayModConstants.ModVersion);
                    string json = client.DownloadString(ReplayModConstants.UpdateManifestUrl);
                    ReplayUpdateManifest manifest = JsonConvert.DeserializeObject<ReplayUpdateManifest>(json);
                    if (manifest == null || string.IsNullOrEmpty(manifest.LatestVersion))
                    {
                        return new ReplayUpdateCheckResult
                        {
                            Status = ReplayUpdateStatus.Error,
                            Message = "Update manifest did not include a latest version."
                        };
                    }

                    string latest = manifest.LatestVersion.Trim();
                    string minimum = manifest.MinimumRecommendedVersion != null ? manifest.MinimumRecommendedVersion.Trim() : string.Empty;
                    string downloadUrl = !string.IsNullOrEmpty(manifest.DownloadUrl) ? manifest.DownloadUrl : ReplayModConstants.UpdateDownloadUrl;
                    int latestCompare = CompareVersions(ReplayModConstants.ModVersion, latest);
                    int minimumCompare = string.IsNullOrEmpty(minimum) ? 0 : CompareVersions(ReplayModConstants.ModVersion, minimum);
                    bool isBehindLatest = latestCompare < 0;
                    string patchNotes = BuildPatchNotesMessage(manifest, latest, isBehindLatest);

                    if (minimumCompare < 0)
                    {
                        return new ReplayUpdateCheckResult
                        {
                            Status = ReplayUpdateStatus.UpdateRecommended,
                            DownloadUrl = downloadUrl,
                            Message = "Update recommended. Installed " + ReplayModConstants.ModVersion + ", recommended " + minimum + ", latest " + latest + ".",
                            PatchNotes = patchNotes
                        };
                    }

                    if (isBehindLatest)
                    {
                        return new ReplayUpdateCheckResult
                        {
                            Status = ReplayUpdateStatus.UpdateAvailable,
                            DownloadUrl = downloadUrl,
                            Message = "Update available. Installed " + ReplayModConstants.ModVersion + ", latest " + latest + ".",
                            PatchNotes = patchNotes
                        };
                    }

                    return new ReplayUpdateCheckResult
                    {
                        Status = ReplayUpdateStatus.UpToDate,
                        DownloadUrl = downloadUrl,
                        Message = "Replay Mod is up to date. Installed " + ReplayModConstants.ModVersion + ", latest " + latest + ".",
                        PatchNotes = patchNotes
                    };
                }
            }
            catch (Exception exception)
            {
                return new ReplayUpdateCheckResult
                {
                    Status = ReplayUpdateStatus.Error,
                    Message = "Update check failed: " + exception.Message,
                    PatchNotes = "Patch notes could not be loaded because the update check failed."
                };
            }
        }

        private static string BuildPatchNotesMessage(ReplayUpdateManifest manifest, string latestVersion, bool isBehindLatest)
        {
            List<ReplayUpdateRelease> releases = manifest.Releases ?? new List<ReplayUpdateRelease>();
            releases.RemoveAll(delegate(ReplayUpdateRelease release)
            {
                return release == null || string.IsNullOrEmpty(release.Version) || string.IsNullOrEmpty(release.Notes);
            });
            releases.Sort(delegate(ReplayUpdateRelease left, ReplayUpdateRelease right)
            {
                return CompareVersions(right.Version, left.Version);
            });

            if (releases.Count > 0)
            {
                List<ReplayUpdateRelease> selected = new List<ReplayUpdateRelease>();
                for (int i = 0; i < releases.Count; i++)
                {
                    ReplayUpdateRelease release = releases[i];
                    if (isBehindLatest && CompareVersions(ReplayModConstants.ModVersion, release.Version) < 0)
                    {
                        selected.Add(release);
                    }
                    else if (!isBehindLatest && CompareVersions(release.Version, latestVersion) == 0)
                    {
                        selected.Add(release);
                    }

                    if (selected.Count >= 5)
                    {
                        break;
                    }
                }

                if (selected.Count == 0)
                {
                    selected.Add(releases[0]);
                }

                string header = isBehindLatest ? "Changes Since Your Version" : "Latest Patch Notes";
                List<string> blocks = new List<string>
                {
                    header
                };
                for (int i = 0; i < selected.Count; i++)
                {
                    string version = selected[i].Version.Trim();
                    string notes = selected[i].Notes.Trim();
                    blocks.Add("v" + version + "\n" + notes);
                }

                return string.Join("\n\n", blocks.ToArray());
            }

            if (!string.IsNullOrEmpty(manifest.Notes))
            {
                return "Latest Patch Notes - v" + latestVersion + "\n" + manifest.Notes.Trim();
            }

            return "No patch notes were provided by the update manifest.";
        }

        private static int CompareVersions(string installedVersion, string remoteVersion)
        {
            Version installed;
            Version remote;
            if (Version.TryParse(NormalizeVersion(installedVersion), out installed) &&
                Version.TryParse(NormalizeVersion(remoteVersion), out remote))
            {
                return installed.CompareTo(remote);
            }

            return string.Compare(installedVersion ?? string.Empty, remoteVersion ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        }

        private static string NormalizeVersion(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return "0.0.0";
            }

            value = value.Trim();
            if (value.StartsWith("v", StringComparison.OrdinalIgnoreCase))
            {
                value = value.Substring(1);
            }

            int suffixIndex = value.IndexOf('-');
            if (suffixIndex >= 0)
            {
                value = value.Substring(0, suffixIndex);
            }

            return string.IsNullOrEmpty(value) ? "0.0.0" : value;
        }

        private class ReplayUpdateManifest
        {
            public string LatestVersion { get; set; }
            public string MinimumRecommendedVersion { get; set; }
            public string DownloadUrl { get; set; }
            public string Notes { get; set; }
            public List<ReplayUpdateRelease> Releases { get; set; }
        }

        private class ReplayUpdateRelease
        {
            public string Version { get; set; }
            public string Date { get; set; }
            public string Notes { get; set; }
        }

        private class ReplayUpdateCheckResult
        {
            public ReplayUpdateStatus Status { get; set; }
            public string Message { get; set; }
            public string DownloadUrl { get; set; }
            public string PatchNotes { get; set; }
        }

        private enum ReplayUpdateStatus
        {
            Unknown,
            UpToDate,
            UpdateAvailable,
            UpdateRecommended,
            Error
        }

        private VisualElement CreateSectionContent()
        {
            VisualElement sectionContent = new VisualElement
            {
                name = "PuckReplayModManagerContent"
            };
            sectionContent.style.flexDirection = FlexDirection.Column;
            sectionContent.style.flexGrow = 1f;
            sectionContent.style.flexShrink = 1f;
            sectionContent.style.minHeight = 0f;
            sectionContent.style.minWidth = 0f;
            sectionContent.style.paddingLeft = 18f;
            sectionContent.style.paddingRight = 18f;
            sectionContent.style.paddingTop = 16f;
            sectionContent.style.paddingBottom = 16f;
            return sectionContent;
        }

        internal void ApplyManagerScale()
        {
            if (this.managerPanel == null)
            {
                return;
            }

            float scale = this.settings != null ? Mathf.Clamp(this.settings.ManagerUiScale, 0.85f, 1.3f) : 1f;
            this.managerPanel.style.scale = new StyleScale(new Scale(new Vector2(scale, scale)));
        }

        internal void ApplyManagerWindowSize()
        {
            if (this.managerPanel == null)
            {
                return;
            }

            float widthPercent = this.settings != null ? Mathf.Clamp(this.settings.ManagerWindowWidthPercent, 58f, 94f) : 72f;
            float heightPercent = this.settings != null ? Mathf.Clamp(this.settings.ManagerWindowHeightPercent, 58f, 92f) : 76f;
            this.managerPanel.style.width = new StyleLength(new Length(widthPercent, LengthUnit.Percent));
            this.managerPanel.style.height = new StyleLength(new Length(heightPercent, LengthUnit.Percent));
        }

        private void UpdateSidebarSelection()
        {
            for (int i = 0; i < this.sectionButtons.Count; i++)
            {
                if (i < this.sectionNames.Count)
                {
                    this.sectionButtons[i].text = this.GetSectionDisplayName(this.sectionNames[i]);
                }

                bool selected = i < this.sectionNames.Count && this.sectionNames[i] == this.selectedSection;
                ReplayUiTools.SetSidebarButtonSelected(this.sectionButtons[i], selected);
            }
        }

        private string GetSectionDisplayName(string sectionName)
        {
            if (sectionName == "About / Updates" &&
                (this.updateStatus == ReplayUpdateStatus.UpdateAvailable || this.updateStatus == ReplayUpdateStatus.UpdateRecommended))
            {
                return "About / Updates !";
            }

            return sectionName;
        }

        private void ToggleManager()
        {
            if (this.isManagerVisible)
            {
                this.HideManager();
                return;
            }

            this.ShowManager();
        }

        private void ShowManager()
        {
            if (this.managerPanel == null)
            {
                return;
            }

            this.isManagerVisible = true;
            this.managerPanel.style.display = DisplayStyle.Flex;
            this.root.pickingMode = PickingMode.Ignore;
            this.managerPanel.pickingMode = PickingMode.Position;
            this.ShowSection(this.selectedSection);
            this.RefreshPlaybackControls();
            this.RefreshPremiumBadge();
            this.RefreshStorageBadge();
            this.StartAutomaticUpdateCheck();

            try
            {
                PuckRefs.SetMouseRequired(true);
            }
            catch (Exception)
            {
            }
        }

        private void StartAutomaticUpdateCheck()
        {
            if (this.hasStartedAutomaticUpdateCheck ||
                string.IsNullOrEmpty(ReplayModConstants.UpdateManifestUrl) ||
                (this.updateCheckTask != null && !this.updateCheckTask.IsCompleted))
            {
                return;
            }

            this.hasStartedAutomaticUpdateCheck = true;
            this.updateCheckTask = Task.Run(delegate
            {
                return CheckForUpdatesCore();
            });
        }

        private void TickReplayLibraryIndex()
        {
            if (!this.isManagerVisible || this.ReplayList == null || this.reader == null || this.storage == null)
            {
                return;
            }

            float realtime = Time.realtimeSinceStartup;
            if (realtime < this.nextReplayIndexRealtime)
            {
                return;
            }

            this.nextReplayIndexRealtime = realtime + 0.2f;
            if (this.reader.IndexNextMissingSummary(this.storage.ReplaysDirectory, this.storage.SummariesDirectory, 12))
            {
                this.RefreshReplayList();
            }
        }

        internal void BindPhlLibraryPanel(Button authButton, Label authLabel, Label statusLabel, Label progressLabel, VisualElement list)
        {
            this.PhlAuthButton = authButton;
            this.PhlAuthLabel = authLabel;
            this.PhlStatusLabel = statusLabel;
            this.PhlProgressLabel = progressLabel;
            this.PhlList = list;
            this.lastPhlCatalogRevision = -1;
            this.lastPhlStatusMessage = null;
            this.lastPhlDownloadInProgress = false;
            this.lastPhlDownloadProgress = -1f;
            this.lastPhlAuthState = PhlAuthState.SignedOut;
            this.lastPhlIsPremium = false;
        }

        internal void ClearPhlLibraryPanelBindings()
        {
            this.PhlAuthButton = null;
            this.PhlCancelDownloadButton = null;
            this.PhlAuthLabel = null;
            this.PhlStatusLabel = null;
            this.PhlProgressLabel = null;
            this.PhlList = null;
            this.PhlAuthBar = null;
        }

        internal void RefreshPhlLibraryPanel()
        {
            if (this.phlLibrary == null)
            {
                return;
            }

            this.lastPhlCatalogRevision = this.phlLibrary.CatalogRevision;
            this.lastPhlStatusMessage = this.phlLibrary.StatusMessage;
            this.lastPhlDownloadInProgress = this.phlLibrary.DownloadInProgress;
            this.lastPhlDownloadProgress = this.phlLibrary.DownloadProgress;

            ReplayLibrarySection.RefreshPhlFeedbackOnly(this);
            if (this.isManagerVisible && this.selectedSection == "Library")
            {
                this.RefreshReplayList();
            }
        }

        private void TickPhlLibrary()
        {
            if (this.phlLibrary == null)
            {
                return;
            }

            this.phlLibrary.Tick();
            if (this.phlJerseys != null)
            {
                this.phlJerseys.Tick();
                bool playbackActive = this.playback != null && this.playback.IsPlaybackActive;
                if (this.lastPlaybackActiveForJerseys && !playbackActive)
                {
                    this.phlJerseys.Restore();
                    this.activePhotoTeamContext = null;
                    this.RefreshPlaybackPhotoMenu();
                }

                this.lastPlaybackActiveForJerseys = playbackActive;
            }

            // Header Premium auth must update even on Local / non-Library tabs.
            PhlAuthState authState = this.phlLibrary.AuthState;
            bool isPremium = this.phlLibrary.IsPremium;
            bool authChanged = authState != this.lastPhlAuthState || isPremium != this.lastPhlIsPremium;
            if (authChanged)
            {
                this.lastPhlAuthState = authState;
                this.lastPhlIsPremium = isPremium;
                this.RefreshPremiumBadge();
            }

            this.TryConsumePendingPhlPlayAfterAuth();
            if (!this.isManagerVisible || this.selectedSection != "Library" || this.IsLocalLibrarySource)
            {
                return;
            }

            bool downloadStateChanged = this.phlLibrary.DownloadInProgress != this.lastPhlDownloadInProgress;
            bool catalogChanged = this.phlLibrary.CatalogRevision != this.lastPhlCatalogRevision;
            bool statusChanged = !string.Equals(this.phlLibrary.StatusMessage, this.lastPhlStatusMessage, StringComparison.Ordinal);
            bool progressChanged = Mathf.Abs(this.phlLibrary.DownloadProgress - this.lastPhlDownloadProgress) >= 0.01f;

            if (catalogChanged || downloadStateChanged || statusChanged || authChanged)
            {
                this.RefreshPhlLibraryPanel();
                return;
            }

            // Progress ticks only update the sticky banner — avoid rebuilding the list (scroll jump).
            if (progressChanged || this.phlLibrary.DownloadInProgress)
            {
                this.lastPhlDownloadProgress = this.phlLibrary.DownloadProgress;
                this.lastPhlStatusMessage = this.phlLibrary.StatusMessage;
                ReplayLibrarySection.RefreshPhlFeedbackOnly(this);
            }
        }

        private void HideManager()
        {
            if (this.managerPanel == null)
            {
                return;
            }

            ReplayUiTools.DismissOpenDropdownPopovers(this.root);
            this.isManagerVisible = false;
            this.managerPanel.style.display = DisplayStyle.None;
            this.root.pickingMode = PickingMode.Ignore;
            this.managerPanel.pickingMode = PickingMode.Ignore;
            this.RefreshPlaybackControls();
        }

        internal bool TryCloseManager()
        {
            if (!this.isManagerVisible)
            {
                return false;
            }

            this.RequestManagerClose();
            return true;
        }

        private void RequestManagerClose()
        {
            LegacyEvents.Trigger("Event_OnReplayManagerClickClose", null);
        }

        private void PollManagerCloseHotkey()
        {
            if (!this.isManagerVisible)
            {
                return;
            }

            if (this.IsKeyPressed(KeyCode.Escape))
            {
                this.RequestManagerClose();
            }
        }

        private void PollPlaybackTransportHotkeys()
        {
            if (this.playback == null || !this.playback.IsPlaybackActive || this.isManagerVisible)
            {
                return;
            }

            if (this.IsKeyPressed(KeyCode.Space))
            {
                this.playback.TogglePause();
                this.RefreshPlaybackControls();
                return;
            }

            float seekSeconds;
            if (this.TryGetPlaybackArrowSeekSeconds(out seekSeconds))
            {
                this.SeekPlaybackRelativeSeconds(seekSeconds);
            }
        }

        private bool TryGetPlaybackArrowSeekSeconds(out float deltaSeconds)
        {
            deltaSeconds = 0f;
            float magnitude;
            if (this.TryGetArrowSeekMagnitude(KeyCode.LeftArrow, out magnitude))
            {
                deltaSeconds = -magnitude;
                return true;
            }

            if (this.TryGetArrowSeekMagnitude(KeyCode.RightArrow, out magnitude))
            {
                deltaSeconds = magnitude;
                return true;
            }

            return false;
        }

        private bool TryGetArrowSeekMagnitude(KeyCode arrow, out float seconds)
        {
            seconds = 0f;
            if (this.IsKeyPressed(ReplayHotkey.FromKey(arrow).WithModifiers(true, false, false)))
            {
                seconds = 30f;
                return true;
            }

            if (this.IsKeyPressed(ReplayHotkey.FromKey(arrow).WithModifiers(false, false, true)))
            {
                seconds = 0.5f;
                return true;
            }

            if (this.IsKeyPressed(ReplayHotkey.FromKey(arrow)))
            {
                seconds = 5f;
                return true;
            }

            return false;
        }

        private void OnPlaybackScreenshotClicked()
        {
            if (this.screenshotCaptureInProgress || this.pendingScreenshotAfterAuth)
            {
                this.SetPhotoStatus("Screenshot already in progress…", 2.5f);
                return;
            }

            if (this.playback == null || !this.playback.IsPlaybackActive)
            {
                this.SetPhotoStatus("Start a replay first.", 3f);
                return;
            }

            if (this.phlLibrary == null)
            {
                this.SetPhotoStatus("PHL client unavailable.", 3f);
                return;
            }

            if (this.phlLibrary.AuthState != PhlAuthState.SignedIn || !this.phlLibrary.TryGetBearerToken(out _))
            {
                this.pendingScreenshotAfterAuth = true;
                this.SetPhotoStatus("Signing in with Steam to upload…", 8f);
                this.phlLibrary.RefreshSession();
                return;
            }

            this.BeginScreenshotCaptureAndUpload();
        }

        private void TickPendingScreenshotAfterAuth()
        {
            if (!this.pendingScreenshotAfterAuth || this.phlLibrary == null)
            {
                return;
            }

            if (this.phlLibrary.AuthState == PhlAuthState.Authenticating)
            {
                return;
            }

            if (this.phlLibrary.AuthState == PhlAuthState.SignedIn && this.phlLibrary.TryGetBearerToken(out _))
            {
                this.pendingScreenshotAfterAuth = false;
                this.BeginScreenshotCaptureAndUpload();
                return;
            }

            if (this.phlLibrary.AuthState == PhlAuthState.Failed || this.phlLibrary.AuthState == PhlAuthState.SignedOut)
            {
                this.pendingScreenshotAfterAuth = false;
                this.SetPhotoStatus(
                    string.IsNullOrEmpty(this.phlLibrary.StatusMessage)
                        ? "Sign-in failed. Open Library → Sign in with Steam."
                        : this.phlLibrary.StatusMessage,
                    5f);
            }
        }

        private void BeginScreenshotCaptureAndUpload()
        {
            if (this.screenshotCaptureInProgress)
            {
                return;
            }

            ReplayModController controller = ReplayModController.Instance;
            if (controller == null)
            {
                this.SetPhotoStatus("Replay mod controller missing.", 3f);
                return;
            }

            this.screenshotCaptureInProgress = true;
            controller.RunCoroutine(this.ScreenshotCaptureRoutine());
        }

        private IEnumerator ScreenshotCaptureRoutine()
        {
            Camera camera = PhlScreenshotCapture.FindActiveReplayCamera();
            float previousFov = 0f;
            bool fovOverridden = false;
            if (camera != null)
            {
                previousFov = camera.fieldOfView;
                camera.fieldOfView = PhlScreenshotCapture.PhotoFieldOfView;
                fovOverridden = true;
            }

            ulong? preferredSubject = this.playback != null ? this.playback.CameraTargetClientId : null;
            List<PhlPhotoPlayerTag> players = PhlScreenshotCapture.CollectPlayersInFrame(
                camera,
                preferredSubject,
                this.activePhotoTeamContext,
                this.closestPlayerOnlyActive);
            int replayTick = this.playback != null ? this.playback.CurrentTick : 0;

            // Hide mod + game UI before capture. Camera.Render excludes UI Toolkit,
            // but status/minimap can still flash; keep the view clean for a couple frames.
            this.screenshotHidePlaybackUi = true;
            this.RefreshPlaybackControls();
            this.HideModOverlaysForScreenshot();
            this.HideGameUiForScreenshot();

            yield return null;
            yield return new WaitForEndOfFrame();

            byte[] pngBytes = null;
            Exception captureError = null;
            try
            {
                pngBytes = PhlScreenshotCapture.CapturePngBytesFromCamera(camera);
                PhlScreenshotCapture.SaveLocalCopy(this.storage, pngBytes);
            }
            catch (Exception exception)
            {
                captureError = exception;
            }
            finally
            {
                if (fovOverridden && camera != null)
                {
                    camera.fieldOfView = previousFov;
                }
            }

            this.RestoreCaptureHiddenElements();
            this.screenshotHidePlaybackUi = false;
            this.RefreshPlaybackControls();
            this.RefreshStatusIndicator();
            this.RefreshTimelineIndicator();

            if (captureError != null || pngBytes == null)
            {
                this.screenshotCaptureInProgress = false;
                this.SetPhotoStatus("Capture failed: " + (captureError != null ? captureError.Message : "empty"), 5f);
                yield break;
            }

            string subjectLabel = players.Count > 0
                ? (!string.IsNullOrEmpty(players[0].Username) ? players[0].Username : ("#" + players[0].Number))
                : null;
            this.SetPhotoStatus(
                players.Count > 0
                    ? ("Uploading… subject " + subjectLabel + (players.Count > 1 ? " +" + (players.Count - 1) : string.Empty))
                    : "Uploading… (no players tagged)",
                12f);

            this.phlLibrary.UploadScreenshot(
                pngBytes,
                players,
                replayTick,
                PhlScreenshotCapture.MaxTagDistanceMeters,
                this.activePhotoTeamContext != null ? this.activePhotoTeamContext.GameId : null,
                delegate(PhlPhotoUploadResponse response)
            {
                this.screenshotCaptureInProgress = false;
                if (response != null && response.Ok)
                {
                    string url = !string.IsNullOrEmpty(response.Url) ? response.Url : ReplayModConstants.PhlPhotosUrl;
                    this.SetPhotoStatus(
                        "Uploaded" + (players.Count > 0 ? " (" + subjectLabel + ")" : string.Empty) + ". Opening Photos…",
                        4f);
                    try
                    {
                        Application.OpenURL(url);
                    }
                    catch (Exception openException)
                    {
                        ReplayModLog.Warning("Could not open photos URL: " + openException.Message);
                    }

                    return;
                }

                string error = response != null && !string.IsNullOrEmpty(response.Error) ? response.Error : "upload_failed";
                if (string.Equals(error, "auth_required", StringComparison.OrdinalIgnoreCase) ||
                    error.IndexOf("401", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    this.SetPhotoStatus("Sign-in required. Signing in with Steam…", 6f);
                    if (this.phlLibrary != null)
                    {
                        this.pendingScreenshotAfterAuth = true;
                        this.phlLibrary.RefreshSession();
                    }
                }
                else
                {
                    this.SetPhotoStatus("Upload failed: " + error + " (saved locally under Photos/)", 6f);
                }
            });
        }

        private void HideModOverlaysForScreenshot()
        {
            this.HideForCapture(this.statusLabel);
            this.HideForCapture(this.timelineLabel);
            this.HideForCapture(this.playbackPhotoStatusLabel);
            this.HideForCapture(this.playbackControlsAnchor);
            this.HideForCapture(this.playbackControlsPanel);
            this.HideForCapture(this.playbackKeysHelpOverlay);
            this.HideForCapture(this.updateBadgeButton);
            this.HideForCapture(this.premiumStatusLabel);
            this.HideForCapture(this.premiumBadgeButton);
            this.HideForCapture(this.premiumSignOutButton);
            this.HideForCapture(this.storageBadgeButton);
        }

        private void HideGameUiForScreenshot()
        {
            UIManager uiManager = PuckRefs.Find<UIManager>();
            if (uiManager == null)
            {
                return;
            }

            this.HideForCapture(uiManager.GetComponent<UIGameState>() != null ? uiManager.GetComponent<UIGameState>().View : null);
            this.HideForCapture(uiManager.GetComponent<UIHUD>() != null ? uiManager.GetComponent<UIHUD>().View : null);
            this.HideForCapture(uiManager.GetComponent<UIScoreboard>() != null ? uiManager.GetComponent<UIScoreboard>().View : null);
            this.HideForCapture(uiManager.GetComponent<UIChat>() != null ? uiManager.GetComponent<UIChat>().View : null);
            this.HideForCapture(uiManager.GetComponent<UIMinimap>() != null ? uiManager.GetComponent<UIMinimap>().View : null);
            this.HideForCapture(uiManager.GetComponent<UIUsernames>() != null ? uiManager.GetComponent<UIUsernames>().View : null);
            this.HideForCapture(uiManager.GetComponent<UIAnnouncements>() != null ? uiManager.GetComponent<UIAnnouncements>().View : null);
        }

        private void SetPhotoStatus(string message, float secondsVisible)
        {
            this.photoStatusMessage = message ?? string.Empty;
            this.photoStatusClearRealtime = Time.realtimeSinceStartup + Math.Max(1f, secondsVisible);
            if (this.playbackPhotoStatusLabel != null)
            {
                this.playbackPhotoStatusLabel.text = this.photoStatusMessage;
                this.playbackPhotoStatusLabel.style.display =
                    string.IsNullOrEmpty(this.photoStatusMessage) ? DisplayStyle.None : DisplayStyle.Flex;
            }
        }

        private void TickPhotoStatusLabel()
        {
            if (string.IsNullOrEmpty(this.photoStatusMessage))
            {
                return;
            }

            if (Time.realtimeSinceStartup < this.photoStatusClearRealtime)
            {
                return;
            }

            this.photoStatusMessage = string.Empty;
            if (this.playbackPhotoStatusLabel != null)
            {
                this.playbackPhotoStatusLabel.style.display = DisplayStyle.None;
            }
        }

        private void PollCaptureModeHotkey()
        {
            if (this.settings == null)
            {
                return;
            }

            if (!this.IsKeyPressed(this.settings.CaptureModeHotkey))
            {
                return;
            }

            this.SetCaptureModeActive(!this.captureModeActive);
        }

        private void PollScreenshotHotkey()
        {
            if (this.settings == null || this.playback == null || !this.playback.IsPlaybackActive)
            {
                return;
            }

            if (this.isManagerVisible)
            {
                return;
            }

            if (!this.IsKeyPressed(this.settings.ScreenshotHotkey))
            {
                return;
            }

            this.OnPlaybackScreenshotClicked();
        }

        private void ResetCaptureModeWhenPlaybackEnds()
        {
            if (this.playback != null && this.playback.IsPlaybackActive)
            {
                return;
            }

            if (this.captureModeActive)
            {
                this.SetCaptureModeActive(false);
            }

            if (this.closestPlayerOnlyActive)
            {
                this.closestPlayerOnlyActive = false;
                this.closestPlayerVisibility.Restore();
            }

            if (ReplayPhotoMode.IsActive)
            {
                this.SetPhotoModeActive(false);
            }

            if (this.hideSticksActive)
            {
                this.hideSticksActive = false;
                this.stickVisibility.Restore();
            }

            if (this.vanillaSticksActive)
            {
                this.vanillaSticksActive = false;
                this.vanillaStickOverride.Restore();
            }

            this.HidePlaybackPhotoMenu();
            this.RefreshPlaybackPhotoMenu();
        }

        private string GetPlaybackCaptureModeButtonText()
        {
            return this.captureModeActive ? "Show UI" : "Hide UI";
        }

        private void TickPhotoModeFieldOfView()
        {
            if (!ReplayPhotoMode.IsActive)
            {
                return;
            }

            if (this.playback == null || !this.playback.IsPlaybackActive)
            {
                this.SetPhotoModeActive(false);
                return;
            }

            // Free-cam and other paths may reset FOV from SettingsManager; re-assert every tick.
            ReplayPhotoMode.ApplyToActiveCamera();
        }

        private void TickVanillaStickOverride()
        {
            bool shouldUseVanilla = this.vanillaSticksActive &&
                this.playback != null &&
                this.playback.IsPlaybackActive;
            this.vanillaStickOverride.Tick(shouldUseVanilla);
        }

        private void SetPhotoModeActive(bool isActive)
        {
            ReplayPhotoMode.SetActive(isActive);
            this.RefreshPlaybackPhotoMenu();
        }

        private VisualElement CreatePlaybackPhotoMenu()
        {
            VisualElement menu = new VisualElement
            {
                name = "PuckReplayModPhotoMenu"
            };
            menu.style.position = Position.Absolute;
            menu.style.left = 0f;
            menu.style.top = 0f;
            menu.style.minWidth = 280f;
            menu.style.width = StyleKeyword.Auto;
            menu.style.backgroundColor = new Color(0.18f, 0.18f, 0.18f, 0.96f);
            menu.style.borderTopWidth = 1f;
            menu.style.borderBottomWidth = 1f;
            menu.style.borderLeftWidth = 1f;
            menu.style.borderRightWidth = 1f;
            menu.style.borderTopColor = new Color(0.7f, 0.7f, 0.7f, 1f);
            menu.style.borderBottomColor = new Color(0.7f, 0.7f, 0.7f, 1f);
            menu.style.borderLeftColor = new Color(0.7f, 0.7f, 0.7f, 1f);
            menu.style.borderRightColor = new Color(0.7f, 0.7f, 0.7f, 1f);
            menu.style.paddingTop = 2f;
            menu.style.paddingBottom = 2f;
            menu.style.paddingLeft = 0f;
            menu.style.paddingRight = 0f;
            menu.style.display = DisplayStyle.None;
            menu.pickingMode = PickingMode.Position;

            this.playbackPhotoMenuItemPhoto = this.CreatePlaybackPhotoMenuItem(
                "Enter Photo Mode",
                "Lock spectator FOV to 35° (in memory only).",
                delegate { this.SetPhotoModeActive(!ReplayPhotoMode.IsActive); });
            menu.Add(this.playbackPhotoMenuItemPhoto);

            this.playbackPhotoMenuItemClosest = this.CreatePlaybackPhotoMenuItem(
                "Show only closest player",
                "Hide every player except the one closest to the camera.",
                this.OnPlaybackClosestPlayerClicked);
            menu.Add(this.playbackPhotoMenuItemClosest);

            this.playbackPhotoMenuItemBodies = this.CreatePlaybackPhotoMenuItem(
                "Hide Non-Player Assets",
                "Show only player bodies and sticks (hide rink / world meshes).",
                this.OnPlaybackBodiesOnlyClicked);
            menu.Add(this.playbackPhotoMenuItemBodies);

            this.playbackPhotoMenuItemHideSticks = this.CreatePlaybackPhotoMenuItem(
                "Hide Sticks",
                "Hide all player sticks.",
                this.OnPlaybackHideSticksClicked);
            menu.Add(this.playbackPhotoMenuItemHideSticks);

            this.playbackPhotoMenuItemVanillaSticks = this.CreatePlaybackPhotoMenuItem(
                "Show Vanilla Stick Textures",
                "Use base-game stick/tape skins and ignore TRL stick reskins.",
                this.OnPlaybackVanillaSticksClicked);
            menu.Add(this.playbackPhotoMenuItemVanillaSticks);

            this.playbackPhotoMenuItemJersey = this.CreatePlaybackPhotoMenuItem(
                "Swap jerseys (home/away)",
                "Switch each team between their home and away jersey variants.",
                this.OnPlaybackJerseySwapClicked);
            menu.Add(this.playbackPhotoMenuItemJersey);

            return menu;
        }

        private Button CreatePlaybackPhotoMenuItem(string label, string tooltip, Action onClick)
        {
            Button button = new Button(onClick);
            ReplayUiTools.StripDefaultButtonChrome(button);
            button.tooltip = tooltip ?? string.Empty;
            button.style.flexDirection = FlexDirection.Row;
            button.style.alignItems = Align.Center;
            button.style.justifyContent = Justify.SpaceBetween;
            button.style.width = StyleKeyword.Auto;
            button.style.minWidth = 280f;
            button.style.height = 28f;
            button.style.minHeight = 28f;
            button.style.marginTop = 0f;
            button.style.marginBottom = 0f;
            button.style.marginLeft = 0f;
            button.style.marginRight = 0f;
            button.style.paddingLeft = 10f;
            button.style.paddingRight = 10f;
            button.style.paddingTop = 0f;
            button.style.paddingBottom = 0f;
            button.style.borderTopWidth = 0f;
            button.style.borderBottomWidth = 0f;
            button.style.borderLeftWidth = 0f;
            button.style.borderRightWidth = 0f;
            button.style.borderTopLeftRadius = 0f;
            button.style.borderTopRightRadius = 0f;
            button.style.borderBottomLeftRadius = 0f;
            button.style.borderBottomRightRadius = 0f;
            button.style.backgroundColor = new Color(0.2f, 0.2f, 0.2f, 0.92f);
            button.style.color = Color.white;
            button.style.fontSize = 14f;
            button.style.alignSelf = Align.Stretch;

            // Own labels so we never fight Unity PopupField's checkmark column.
            button.text = string.Empty;
            Label textLabel = new Label(label);
            textLabel.name = "PuckReplayModPhotoMenuLabel";
            textLabel.pickingMode = PickingMode.Ignore;
            textLabel.style.flexGrow = 1f;
            textLabel.style.color = Color.white;
            textLabel.style.fontSize = 14f;
            textLabel.style.unityTextAlign = TextAnchor.MiddleLeft;
            button.Add(textLabel);

            Label check = new Label(string.Empty);
            check.name = "PuckReplayModPhotoMenuCheck";
            check.pickingMode = PickingMode.Ignore;
            check.style.color = Color.white;
            check.style.fontSize = 14f;
            check.style.marginLeft = 12f;
            check.style.minWidth = 14f;
            check.style.unityTextAlign = TextAnchor.MiddleRight;
            button.Add(check);

            button.RegisterCallback<MouseEnterEvent>(delegate
            {
                bool active = button.userData is bool && (bool)button.userData;
                if (active)
                {
                    return;
                }

                button.style.backgroundColor = Color.white;
                textLabel.style.color = Color.black;
                check.style.color = Color.black;
            });
            button.RegisterCallback<MouseLeaveEvent>(delegate
            {
                bool active = button.userData is bool && (bool)button.userData;
                button.style.backgroundColor = active
                    ? Color.white
                    : new Color(0.2f, 0.2f, 0.2f, 0.92f);
                Color fg = active ? Color.black : Color.white;
                textLabel.style.color = fg;
                check.style.color = fg;
            });

            return button;
        }

        private void TogglePlaybackPhotoMenu()
        {
            if (this.playbackPhotoMenuOpen)
            {
                this.HidePlaybackPhotoMenu();
            }
            else
            {
                this.ShowPlaybackPhotoMenu();
            }
        }

        private void ShowPlaybackPhotoMenu()
        {
            if (this.playbackPhotoMenu == null || this.playbackPhotoModeButton == null || this.root == null)
            {
                return;
            }

            this.playbackPhotoMenuOpen = true;
            this.SetPlaybackUiMouseRequired(true);
            this.playbackPhotoMenu.style.display = DisplayStyle.Flex;
            this.RefreshPlaybackPhotoMenu();
            this.PositionPlaybackPhotoMenu();
            this.playbackPhotoMenu.BringToFront();
            this.HookPlaybackPhotoMenuOutsideClose();
            this.playbackPhotoMenu.schedule.Execute(this.PositionPlaybackPhotoMenu).ExecuteLater(1L);
            this.playbackPhotoMenu.schedule.Execute(this.PositionPlaybackPhotoMenu).ExecuteLater(16L);
        }

        private void PositionPlaybackPhotoMenu()
        {
            if (this.playbackPhotoMenu == null || this.playbackPhotoModeButton == null || this.root == null)
            {
                return;
            }

            if (this.playbackPhotoMenu.style.display == DisplayStyle.None)
            {
                return;
            }

            Rect rootBounds = this.root.worldBound;
            Rect buttonBounds = this.playbackPhotoModeButton.worldBound;

            float menuHeight = this.playbackPhotoMenu.layout.height;
            if (menuHeight < 1f)
            {
                menuHeight = 6f * 28f + 4f;
            }

            float menuWidth = this.playbackPhotoMenu.layout.width;
            if (menuWidth < 1f)
            {
                menuWidth = 280f;
            }

            // Sit directly above the Photo chip (not the scrubber panel), tight like speed's popover.
            float left = buttonBounds.xMin - rootBounds.xMin;
            float top = buttonBounds.yMin - rootBounds.yMin - menuHeight - 2f;
            float maxLeft = Mathf.Max(4f, rootBounds.width - menuWidth - 4f);
            this.playbackPhotoMenu.style.left = Mathf.Clamp(left, 4f, maxLeft);
            this.playbackPhotoMenu.style.top = Mathf.Max(4f, top);
            this.playbackPhotoMenu.BringToFront();
        }

        private void HookPlaybackPhotoMenuOutsideClose()
        {
            if (this.playbackPhotoMenuOutsideHooked || this.root == null)
            {
                return;
            }

            this.root.RegisterCallback<PointerDownEvent>(this.OnPlaybackPhotoMenuOutsidePointerDown, TrickleDown.TrickleDown);
            this.playbackPhotoMenuOutsideHooked = true;
        }

        private void UnhookPlaybackPhotoMenuOutsideClose()
        {
            if (!this.playbackPhotoMenuOutsideHooked || this.root == null)
            {
                this.playbackPhotoMenuOutsideHooked = false;
                return;
            }

            this.root.UnregisterCallback<PointerDownEvent>(this.OnPlaybackPhotoMenuOutsidePointerDown, TrickleDown.TrickleDown);
            this.playbackPhotoMenuOutsideHooked = false;
        }

        private void OnPlaybackPhotoMenuOutsidePointerDown(PointerDownEvent evt)
        {
            if (!this.playbackPhotoMenuOpen)
            {
                return;
            }

            VisualElement target = evt.target as VisualElement;
            if (target == null)
            {
                return;
            }

            if (this.playbackPhotoMenu != null && (this.playbackPhotoMenu == target || this.playbackPhotoMenu.Contains(target)))
            {
                return;
            }

            if (this.playbackPhotoModeButton != null &&
                (this.playbackPhotoModeButton == target || this.playbackPhotoModeButton.Contains(target)))
            {
                return;
            }

            this.HidePlaybackPhotoMenu();
        }

        private void HidePlaybackPhotoMenu()
        {
            this.playbackPhotoMenuOpen = false;
            this.UnhookPlaybackPhotoMenuOutsideClose();
            if (this.playbackPhotoMenu != null)
            {
                this.playbackPhotoMenu.style.display = DisplayStyle.None;
            }

            this.RefreshPlaybackPhotoMenu();
        }

        private void RefreshPlaybackPhotoMenu()
        {
            bool anyActive = ReplayPhotoMode.IsActive ||
                this.closestPlayerOnlyActive ||
                this.hideSticksActive ||
                this.vanillaSticksActive ||
                (this.settings != null && this.settings.CaptureModeBodiesAndSticksOnly) ||
                (this.phlJerseys != null && this.phlJerseys.Swapped);

            if (this.playbackPhotoModeButton != null)
            {
                bool highlight = anyActive || this.playbackPhotoMenuOpen;
                this.playbackPhotoModeButton.style.backgroundColor = highlight
                    ? new StyleColor(Color.white)
                    : new StyleColor(ReplayUiTools.ControlColor);
                this.playbackPhotoModeButton.style.color = highlight ? Color.black : Color.white;
                this.playbackPhotoModeButton.tooltip = this.playbackPhotoMenuOpen
                    ? "Photo tools open — click outside or Hide UI to close."
                    : "Photo tools: FOV, visibility, sticks, and jersey swaps.";
            }

            this.StylePlaybackPhotoMenuItem(this.playbackPhotoMenuItemPhoto, "Enter Photo Mode", ReplayPhotoMode.IsActive, true);
            this.StylePlaybackPhotoMenuItem(this.playbackPhotoMenuItemClosest, "Show only closest player", this.closestPlayerOnlyActive, true);
            this.StylePlaybackPhotoMenuItem(
                this.playbackPhotoMenuItemBodies,
                "Hide Non-Player Assets",
                this.settings != null && this.settings.CaptureModeBodiesAndSticksOnly,
                true);
            this.StylePlaybackPhotoMenuItem(this.playbackPhotoMenuItemHideSticks, "Hide Sticks", this.hideSticksActive, true);
            this.StylePlaybackPhotoMenuItem(this.playbackPhotoMenuItemVanillaSticks, "Show Vanilla Stick Textures", this.vanillaSticksActive, true);

            bool canSwap = this.phlJerseys != null && this.phlJerseys.CanSwap;
            bool swapped = this.phlJerseys != null && this.phlJerseys.Swapped;
            this.StylePlaybackPhotoMenuItem(this.playbackPhotoMenuItemJersey, "Swap jerseys (home/away)", swapped, canSwap);
            if (this.playbackPhotoMenuItemJersey != null)
            {
                this.playbackPhotoMenuItemJersey.tooltip = !canSwap
                    ? "PHL team jerseys unavailable for this replay."
                    : (swapped
                        ? "Showing each team's other jersey variant. Click to restore defaults."
                        : "Switch each team between their home and away jersey variants.");
            }

            if (this.playbackPhotoMenuOpen)
            {
                this.PositionPlaybackPhotoMenu();
            }
        }

        private void StylePlaybackPhotoMenuItem(Button button, string label, bool active, bool enabled)
        {
            if (button == null)
            {
                return;
            }

            button.SetEnabled(enabled);
            button.style.opacity = enabled ? 1f : 0.4f;
            button.userData = active;
            button.style.backgroundColor = active
                ? Color.white
                : new Color(0.2f, 0.2f, 0.2f, 0.92f);

            Color fg = active ? Color.black : Color.white;
            Label textLabel = button.Q<Label>("PuckReplayModPhotoMenuLabel");
            if (textLabel != null)
            {
                textLabel.text = label;
                textLabel.style.color = fg;
            }

            Label check = button.Q<Label>("PuckReplayModPhotoMenuCheck");
            if (check != null)
            {
                check.text = active ? "✓" : string.Empty;
                check.style.color = fg;
            }
        }

        internal void SetCaptureModeActive(bool isActive)
        {
            if (this.captureModeActive == isActive)
            {
                return;
            }

            this.captureModeActive = isActive;
            if (this.captureModeActive)
            {
                this.HidePlaybackPhotoMenu();
            }

            if (!this.captureModeActive)
            {
                this.RestoreCaptureHiddenElements();
                this.captureWorldVisibility.Restore();
            }

            this.RefreshStatusIndicator();
            this.RefreshTimelineIndicator();
            this.RefreshPlaybackControls();
            this.ApplyCaptureModeVisibility();
        }

        internal void RefreshCaptureModeVisibility()
        {
            this.RestoreCaptureHiddenElements();
            this.captureWorldVisibility.Restore();
            this.RefreshStatusIndicator();
            this.RefreshTimelineIndicator();
            this.RefreshPlaybackControls();
            this.RefreshPlaybackPhotoMenu();
            this.ApplyCaptureModeVisibility();
            this.TickCaptureWorldVisibility();
        }

        private bool IsCaptureModeApplicable()
        {
            return this.captureModeActive && this.playback != null && this.playback.IsPlaybackActive && !this.isManagerVisible;
        }

        private bool IsCaptureModeHidingPlaybackControls()
        {
            return this.IsCaptureModeApplicable() && this.settings != null && this.settings.CaptureModeHidePlaybackControls;
        }

        private bool IsCaptureModeHidingReplayOverlays()
        {
            return this.IsCaptureModeApplicable() && this.settings != null && this.settings.CaptureModeHideReplayOverlays;
        }

        private void TickCaptureWorldVisibility()
        {
            bool shouldHideWorld = this.playback != null &&
                this.playback.IsPlaybackActive &&
                !this.isManagerVisible &&
                this.settings != null &&
                this.settings.CaptureModeBodiesAndSticksOnly;
            bool keepPuck = this.settings == null || this.settings.CaptureModeKeepPuckVisible;
            this.captureWorldVisibility.Tick(shouldHideWorld, keepPuck);
        }

        private void TickClosestPlayerVisibility()
        {
            bool shouldFocus = this.closestPlayerOnlyActive &&
                this.playback != null &&
                this.playback.IsPlaybackActive &&
                !this.isManagerVisible;
            this.closestPlayerVisibility.Tick(shouldFocus);
        }

        private void TickHideSticksVisibility()
        {
            bool shouldHide = this.hideSticksActive &&
                this.playback != null &&
                this.playback.IsPlaybackActive;
            this.stickVisibility.Tick(shouldHide);
        }

        private void OnPlaybackBodiesOnlyClicked()
        {
            if (this.settings == null)
            {
                return;
            }

            this.settings.CaptureModeBodiesAndSticksOnly = !this.settings.CaptureModeBodiesAndSticksOnly;
            this.SaveSettings();
            this.RefreshPlaybackPhotoMenu();
            this.TickCaptureWorldVisibility();
        }

        private void OnPlaybackClosestPlayerClicked()
        {
            this.closestPlayerOnlyActive = !this.closestPlayerOnlyActive;
            this.RefreshPlaybackPhotoMenu();
            this.TickClosestPlayerVisibility();
        }

        private void OnPlaybackHideSticksClicked()
        {
            this.hideSticksActive = !this.hideSticksActive;
            this.RefreshPlaybackPhotoMenu();
            this.TickHideSticksVisibility();
        }

        private void OnPlaybackVanillaSticksClicked()
        {
            this.vanillaSticksActive = !this.vanillaSticksActive;
            this.vanillaStickOverride.SetActive(
                this.vanillaSticksActive && this.playback != null && this.playback.IsPlaybackActive);
            this.RefreshPlaybackPhotoMenu();
        }

        private void OnPlaybackJerseySwapClicked()
        {
            if (this.phlJerseys == null || !this.phlJerseys.CanSwap)
            {
                return;
            }

            this.phlJerseys.ToggleHomeAwaySwap();
            if (this.playback != null)
            {
                this.playback.RequestReskinRefresh();
            }

            // Jersey/TRL refresh re-enables body meshes; re-assert closest-player / stick hides.
            this.closestPlayerVisibility.RefreshIfApplied();
            this.TickHideSticksVisibility();
            if (this.vanillaSticksActive)
            {
                this.vanillaStickOverride.SetActive(true);
            }

            this.RefreshPlaybackPhotoMenu();
        }

        private void ApplyCaptureModeVisibility()
        {
            if (!this.IsCaptureModeApplicable() || this.settings == null)
            {
                this.RestoreCaptureHiddenElements();
                this.captureWorldVisibility.Restore();
                return;
            }

            UIManager uiManager = PuckRefs.Find<UIManager>();
            if (uiManager == null)
            {
                return;
            }

            if (this.settings.CaptureModeHideGameHud)
            {
                this.HideForCapture(uiManager.GetComponent<UIGameState>() != null ? uiManager.GetComponent<UIGameState>().View : null);
                this.HideForCapture(uiManager.GetComponent<UIHUD>() != null ? uiManager.GetComponent<UIHUD>().View : null);
                this.HideForCapture(uiManager.GetComponent<UIScoreboard>() != null ? uiManager.GetComponent<UIScoreboard>().View : null);
            }

            if (this.settings.CaptureModeHideChat)
            {
                this.HideForCapture(uiManager.GetComponent<UIChat>() != null ? uiManager.GetComponent<UIChat>().View : null);
            }

            if (this.settings.CaptureModeHideMinimap)
            {
                this.HideForCapture(uiManager.GetComponent<UIMinimap>() != null ? uiManager.GetComponent<UIMinimap>().View : null);
            }

            if (this.settings.CaptureModeHidePlayerNames)
            {
                this.HideForCapture(uiManager.GetComponent<UIUsernames>() != null ? uiManager.GetComponent<UIUsernames>().View : null);
                this.HideForCapture(uiManager.GetComponent<UIAnnouncements>() != null ? uiManager.GetComponent<UIAnnouncements>().View : null);
            }

            this.TickCaptureWorldVisibility();
        }

        private void HideForCapture(VisualElement element)
        {
            if (element == null)
            {
                return;
            }

            if (!this.captureHiddenElements.ContainsKey(element))
            {
                this.captureHiddenElements[element] = element.style.visibility;
            }

            element.style.visibility = Visibility.Hidden;
        }

        private void RestoreCaptureHiddenElements()
        {
            if (this.captureHiddenElements.Count == 0)
            {
                return;
            }

            foreach (KeyValuePair<VisualElement, StyleEnum<Visibility>> entry in this.captureHiddenElements)
            {
                if (entry.Key != null)
                {
                    entry.Key.style.visibility = entry.Value;
                }
            }

            this.captureHiddenElements.Clear();
        }

        private void SetPlaybackUiMouseRequired(bool isRequired)
        {
            if (isRequired)
            {
                // Spectator camera startup can hide the cursor after our first apply; keep re-asserting
                // every frame while playback UI mode is active so RMB+drag look works by default.
                try
                {
                    PuckRefs.SetMouseRequired(true);
                    UnityEngine.Cursor.visible = true;
                    UnityEngine.Cursor.lockState = CursorLockMode.None;
                }
                catch (Exception)
                {
                }

                this.playbackUiMouseRequiredApplied = true;
                return;
            }

            if (!this.playbackUiMouseRequiredApplied)
            {
                return;
            }

            this.playbackUiMouseRequiredApplied = false;
            try
            {
                PuckRefs.SetMouseRequired(false);
            }
            catch (Exception)
            {
            }
        }

        private void PollDisplayHotkeys()
        {
            if (this.settings == null)
            {
                return;
            }

            if (this.IsKeyPressed(this.settings.ToggleStatusBadgeHotkey))
            {
                this.settings.ShowStatusIndicator = !this.settings.ShowStatusIndicator;
                this.settings.Save();
                this.RefreshStatusIndicator();
            }

            if (this.IsKeyPressed(this.settings.ToggleReplayTimeHotkey))
            {
                this.settings.ShowPlaybackTimeline = !this.settings.ShowPlaybackTimeline;
                this.settings.Save();
                this.RefreshTimelineIndicator();
            }
        }

        private bool IsKeyPressed(KeyCode keyCode)
        {
            return ReplayHotkeyInput.WasPressedThisFrame(ReplayHotkey.FromKey(keyCode));
        }

        private bool IsKeyPressed(ReplayHotkey hotkey)
        {
            return ReplayHotkeyInput.WasPressedThisFrame(hotkey);
        }

        private bool IsKeyHeld(ReplayHotkey hotkey)
        {
            return ReplayHotkeyInput.IsHeld(hotkey);
        }

        private bool IsScoreboardHeld()
        {
            try
            {
                if (InputManager.ScoreboardAction != null)
                {
                    return InputManager.ScoreboardAction.IsPressed();
                }
            }
            catch
            {
            }

            Keyboard keyboard = Keyboard.current;
            return keyboard != null && keyboard.tabKey != null && keyboard.tabKey.isPressed;
        }

        private void Event_HideManager(Dictionary<string, object> message)
        {
            this.HideManager();
            this.SyncMainMenuVisibilityFromUi();
            this.RefreshStatusIndicator();
        }

        private void Event_OnMainMenuShow(Dictionary<string, object> message)
        {
            this.isMainMenuVisible = true;
            this.RefreshStatusIndicator();
        }

        private void Event_OnMainMenuHide(Dictionary<string, object> message)
        {
            this.isMainMenuVisible = false;
            this.HideManager();
            this.RefreshStatusIndicator();
        }

        private void SyncMainMenuVisibilityFromUi()
        {
            UIManager uiManager = PuckRefs.Find<UIManager>();
            this.isMainMenuVisible = uiManager == null || uiManager.GetComponent<UIMainMenu>() == null || uiManager.GetComponent<UIMainMenu>().IsVisible;
        }

        private string FormatPlaybackTime(int tick)
        {
            int tickRate = Math.Max(1, this.playback.TickRate);
            TimeSpan timeSpan = TimeSpan.FromSeconds((double)tick / tickRate);
            if (timeSpan.TotalHours >= 1.0)
            {
                return string.Format("{0:D2}:{1:D2}:{2:D2}", (int)timeSpan.TotalHours, timeSpan.Minutes, timeSpan.Seconds);
            }

            return string.Format("{0:D2}:{1:D2}", timeSpan.Minutes, timeSpan.Seconds);
        }
    }
}
