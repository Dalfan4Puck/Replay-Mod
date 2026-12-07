using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Steamworks;
using UnityEngine;
using UnityEngine.UIElements;

namespace PuckReplayMod
{
    internal static class ReplayLibrarySection
    {
        private const int MaxLibrarySummaries = 500;
        private const int MaxVisibleReplayRows = 200;
        private static readonly Regex PhlLabelMatchupRegex = new Regex(
            @"^([A-Za-z]{2,4})\s*(\d+)\s+vs\.?\s+([A-Za-z]{2,4})\s*(\d+)$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        private sealed class PhlFilterDropdownState
        {
            public Dictionary<string, string> LogoMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public bool PhlMode;
            public bool Hooked;
        }

        public static void Create(ReplayModUiService ui, VisualElement parent)
        {
            parent.style.flexDirection = FlexDirection.Column;
            parent.style.flexGrow = 1f;
            parent.style.flexShrink = 1f;
            parent.style.minHeight = 0f;
            parent.style.paddingTop = 12f;
            parent.style.paddingBottom = 10f;

            // Toolbar chrome must not flex-shrink — otherwise tabs/auth/search
            // collapse to 0 height and paint on top of each other.
            VisualElement chrome = new VisualElement
            {
                name = "PuckReplayModLibraryChrome"
            };
            chrome.style.flexDirection = FlexDirection.Column;
            chrome.style.flexGrow = 0f;
            chrome.style.flexShrink = 0f;
            parent.Add(chrome);

            VisualElement header = new VisualElement();
            header.style.flexDirection = FlexDirection.Row;
            header.style.alignItems = Align.Center;
            header.style.justifyContent = Justify.SpaceBetween;
            header.style.flexShrink = 0f;
            header.style.marginBottom = 8f;
            chrome.Add(header);

            Label title = ReplayUiTools.CreateSectionTitle("Replay Library");
            title.style.marginBottom = 0f;
            header.Add(title);

            VisualElement headerButtons = new VisualElement();
            headerButtons.style.flexDirection = FlexDirection.Row;
            headerButtons.style.alignItems = Align.Center;
            header.Add(headerButtons);

            Label seasonLabel = CreateToolbarLabel("Season");
            seasonLabel.style.marginRight = 6f;
            headerButtons.Add(seasonLabel);

            PopupField<string> seasonDropdown = ReplayUiTools.CreateDropdown(
                new List<string>(ReplayModConstants.PhlLibrarySeasonChoices),
                ui.ReplayLibrarySeason,
                delegate(string value)
                {
                    ui.SetReplayLibrarySeason(value);
                });
            seasonDropdown.name = "PuckReplayModLibrarySeason";
            seasonDropdown.tooltip = "PHL catalog season. S5 is current; switch to S4 for last season's games.";
            seasonDropdown.style.width = 72f;
            seasonDropdown.style.minWidth = 72f;
            seasonDropdown.style.maxWidth = 72f;
            seasonDropdown.style.height = 34f;
            seasonDropdown.style.minHeight = 34f;
            seasonDropdown.style.maxHeight = 34f;
            seasonDropdown.style.marginRight = 8f;
            headerButtons.Add(seasonDropdown);

            Button importButton = ReplayUiTools.CreateButton(ui.IsReplayImportPanelVisible ? "CANCEL IMPORT" : "IMPORT", delegate
            {
                ui.ToggleReplayImportPanel();
            });
            importButton.style.width = ui.IsReplayImportPanelVisible ? 124f : 88f;
            importButton.style.minWidth = importButton.style.width;
            importButton.style.height = 34f;
            importButton.style.minHeight = 34f;
            importButton.style.marginRight = 6f;
            importButton.tooltip = "Open the Imports folder flow for shared .puckreplay files.";
            headerButtons.Add(importButton);

            Button exportsButton = ReplayUiTools.CreateButton("EXPORTS", delegate
            {
                ui.OpenExportsFolder();
            });
            exportsButton.style.width = 94f;
            exportsButton.style.minWidth = 94f;
            exportsButton.style.height = 34f;
            exportsButton.style.minHeight = 34f;
            exportsButton.style.marginRight = 6f;
            exportsButton.tooltip = "Open the folder where exported replays are copied.";
            headerButtons.Add(exportsButton);

            Button refreshButton = ReplayUiTools.CreateButton("REFRESH", delegate
            {
                if (ui.IsLocalLibrarySource)
                {
                    ui.RefreshLibraryText();
                    ui.RefreshReplayList();
                    ui.RefreshPlaybackStatus();
                }
                else
                {
                    ui.RefreshPhlCatalog();
                }
            });
            refreshButton.tooltip = "Refresh replay summaries and library status.";
            refreshButton.style.width = 104f;
            refreshButton.style.minWidth = 104f;
            refreshButton.style.height = 34f;
            refreshButton.style.minHeight = 34f;
            headerButtons.Add(refreshButton);

            chrome.Add(CreateLibrarySourceTabs(ui));
            chrome.Add(CreatePhlAuthBar(ui));
            chrome.Add(CreatePhlFeedbackBanner(ui));
            chrome.Add(CreateLibraryControls(ui));

            VisualElement libraryBody = new VisualElement();
            libraryBody.style.flexDirection = FlexDirection.Row;
            libraryBody.style.flexGrow = 1f;
            libraryBody.style.flexShrink = 1f;
            libraryBody.style.minHeight = 0f;
            libraryBody.style.minWidth = 0f;
            parent.Add(libraryBody);

            VisualElement listFrame = new VisualElement
            {
                name = "PuckReplayModReplayListFrame"
            };
            listFrame.style.flexGrow = 1f;
            listFrame.style.flexShrink = 1f;
            listFrame.style.minHeight = 0f;
            listFrame.style.minWidth = 0f;
            listFrame.style.backgroundColor = ReplayUiTools.PanelColor;
            listFrame.style.borderTopWidth = 1f;
            listFrame.style.borderBottomWidth = 1f;
            listFrame.style.borderLeftWidth = 1f;
            listFrame.style.borderRightWidth = 1f;
            listFrame.style.borderTopColor = new Color(0.58f, 0.58f, 0.60f, 1f);
            listFrame.style.borderBottomColor = new Color(0.58f, 0.58f, 0.60f, 1f);
            listFrame.style.borderLeftColor = new Color(0.58f, 0.58f, 0.60f, 1f);
            listFrame.style.borderRightColor = new Color(0.58f, 0.58f, 0.60f, 1f);
            libraryBody.Add(listFrame);

            ScrollView replayScrollView = new ScrollView(ScrollViewMode.Vertical)
            {
                name = "PuckReplayModReplayListScroll"
            };
            replayScrollView.style.flexGrow = 1f;
            replayScrollView.style.minHeight = 0f;
            replayScrollView.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            listFrame.Add(replayScrollView);

            ui.ReplayList = new VisualElement
            {
                name = "PuckReplayModReplayList"
            };
            ui.ReplayList.style.paddingLeft = 4f;
            ui.ReplayList.style.paddingRight = 4f;
            ui.ReplayList.style.paddingTop = 4f;
            ui.ReplayList.style.paddingBottom = 4f;
            replayScrollView.Add(ui.ReplayList);

            VisualElement miniPanel = CreateLibraryMiniPanel(ui);
            libraryBody.Add(miniPanel);

            ui.RefreshLibraryText();
            ui.RefreshPlaybackStatus();
            ui.RefreshReplayList();
            ui.UpdateLibrarySourceButtons();
        }

        private static VisualElement CreateLibrarySourceTabs(ReplayModUiService ui)
        {
            VisualElement tabs = new VisualElement
            {
                name = "PuckReplayModLibrarySourceTabs"
            };
            tabs.style.flexDirection = FlexDirection.Row;
            tabs.style.alignItems = Align.Center;
            tabs.style.flexWrap = Wrap.Wrap;
            tabs.style.flexShrink = 0f;
            tabs.style.marginBottom = 8f;

            List<Button> buttons = new List<Button>();
            string[] sources = new string[] { "Local", "D1", "D2", "D3", "PUG" };
            string[] labels = new string[] { "Local", "Pro", "Contender", "Prospect", "PUGs" };
            string[] icons = new string[] { null, "phl-pro.png", "phl-contender.png", "phl-prospect.png", "phl-pugs.png" };
            for (int i = 0; i < sources.Length; i++)
            {
                string source = sources[i];
                string label = labels[i];
                string iconName = icons[i];

                Button button = ReplayUiTools.CreateButton(string.Empty, null);
                button.text = string.Empty;
                button.viewDataKey = source;
                button.userData = source;
                button.tooltip = source == "Local"
                    ? "Saved replays on this PC."
                    : (source == "PUG"
                        ? "PHL pickup replays (free Steam sign-in; Premium not required)."
                        : "PHL " + label + " league replays (Steam sign-in + Premium).");

                // Match Johndi CreateButton geometry: content-sized, centered row.
                button.style.flexDirection = FlexDirection.Row;
                button.style.alignItems = Align.Center;
                button.style.justifyContent = Justify.Center;
                button.style.height = 34f;
                button.style.minHeight = 34f;
                button.style.maxHeight = 34f;
                button.style.marginRight = 6f;
                button.style.marginBottom = 4f;
                button.style.paddingLeft = 12f;
                button.style.paddingRight = 12f;
                button.style.paddingTop = 0f;
                button.style.paddingBottom = 0f;
                button.style.width = StyleKeyword.Auto;
                button.style.minWidth = StyleKeyword.Auto;
                button.style.flexGrow = 0f;
                button.style.flexShrink = 0f;
                button.style.backgroundImage = StyleKeyword.None;

                Label defaultText = button.Q<Label>();
                if (defaultText != null)
                {
                    defaultText.style.display = DisplayStyle.None;
                }

                if (!string.IsNullOrEmpty(iconName))
                {
                    VisualElement icon = ReplayUiTools.CreatePngIcon(iconName, 20f);
                    icon.style.marginRight = 6f;
                    button.Add(icon);
                }

                Label text = new Label(label);
                text.pickingMode = PickingMode.Ignore;
                text.name = "PuckReplayModLibrarySourceLabel";
                text.style.fontSize = 13f;
                text.style.color = Color.white;
                text.style.unityTextAlign = TextAnchor.MiddleCenter;
                text.style.flexGrow = 0f;
                text.style.flexShrink = 0f;
                button.Add(text);

                button.clicked += delegate
                {
                    ui.SetReplayLibrarySource(source);
                };
                button.RegisterCallback<MouseEnterEvent>(delegate
                {
                    bool selected = string.Equals(button.viewDataKey, ui.ReplayLibrarySource, StringComparison.OrdinalIgnoreCase);
                    if (!selected)
                    {
                        button.style.backgroundColor = Color.white;
                        SetLibrarySourceTabLabelColor(button, Color.black);
                    }
                });
                button.RegisterCallback<MouseLeaveEvent>(delegate
                {
                    bool selected = string.Equals(button.viewDataKey, ui.ReplayLibrarySource, StringComparison.OrdinalIgnoreCase);
                    StyleLibrarySourceTab(button, selected);
                });

                StyleLibrarySourceTab(button, false);
                tabs.Add(button);
                buttons.Add(button);
            }

            ui.BindLibrarySourceButtons(buttons);
            return tabs;
        }

        private static void StyleLibrarySourceTab(Button button, bool selected)
        {
            if (button == null)
            {
                return;
            }

            button.style.backgroundColor = selected
                ? new StyleColor(new Color(0.7f, 0.7f, 0.7f, 1f))
                : new StyleColor(ReplayUiTools.ControlColor);
            ReplayUiTools.StripDefaultButtonChrome(button);
            button.style.height = 34f;
            button.style.minHeight = 34f;
            button.style.maxHeight = 34f;
            button.style.marginRight = 6f;
            button.style.marginBottom = 4f;
            button.style.paddingLeft = 12f;
            button.style.paddingRight = 12f;
            button.style.paddingTop = 0f;
            button.style.paddingBottom = 0f;
            button.style.borderTopWidth = 0f;
            button.style.borderBottomWidth = 0f;
            button.style.borderLeftWidth = 0f;
            button.style.borderRightWidth = 0f;
            button.style.backgroundImage = StyleKeyword.None;
            button.style.width = StyleKeyword.Auto;
            button.style.minWidth = StyleKeyword.Auto;
            button.style.flexGrow = 0f;
            button.style.flexShrink = 0f;
            button.style.flexDirection = FlexDirection.Row;
            button.style.alignItems = Align.Center;
            button.style.justifyContent = Justify.Center;
            SetLibrarySourceTabLabelColor(button, selected ? Color.black : Color.white);
        }

        private static void SetLibrarySourceTabLabelColor(Button button, Color color)
        {
            if (button == null)
            {
                return;
            }

            Label label = button.Q<Label>("PuckReplayModLibrarySourceLabel");
            if (label != null)
            {
                label.style.color = color;
            }
        }

        private static VisualElement CreatePhlAuthBar(ReplayModUiService ui)
        {
            VisualElement bar = new VisualElement
            {
                name = "PuckReplayModPhlAuthBar"
            };
            bar.style.flexDirection = FlexDirection.Row;
            bar.style.alignItems = Align.Center;
            bar.style.justifyContent = Justify.FlexEnd;
            bar.style.flexShrink = 0f;
            bar.style.minHeight = 32f;
            bar.style.marginBottom = 8f;
            bar.style.display = DisplayStyle.None;

            Button cancelDownloadButton = ReplayUiTools.CreateButton("CANCEL DOWNLOAD", ui.CancelPhlDownload);
            cancelDownloadButton.name = "PuckReplayModPhlCancelDownload";
            cancelDownloadButton.style.height = 32f;
            cancelDownloadButton.style.minHeight = 32f;
            cancelDownloadButton.tooltip = "Cancel a stuck or slow PHL download.";
            bar.Add(cancelDownloadButton);
            ui.PhlCancelDownloadButton = cancelDownloadButton;

            ui.BindPhlLibraryPanel(null, null, null, null, null);
            ui.PhlAuthBar = bar;
            UpdatePhlAuthBar(ui);
            return bar;
        }

        private static VisualElement CreatePhlFeedbackBanner(ReplayModUiService ui)
        {
            Label banner = ReplayUiTools.CreateConfigurationLabel(string.Empty);
            banner.name = "PuckReplayModPhlFeedbackBanner";
            banner.style.display = DisplayStyle.None;
            banner.style.flexShrink = 0f;
            banner.style.marginBottom = 8f;
            banner.style.paddingLeft = 10f;
            banner.style.paddingRight = 10f;
            banner.style.paddingTop = 6f;
            banner.style.paddingBottom = 6f;
            banner.style.backgroundColor = new Color(0.16f, 0.16f, 0.16f, 1f);
            banner.style.color = ReplayUiTools.MutedTextColor;
            banner.style.whiteSpace = WhiteSpace.Normal;
            ui.PhlStatusLabel = banner;
            UpdatePhlFeedbackBanner(ui);
            return banner;
        }

        private static void UpdatePhlFeedbackBanner(ReplayModUiService ui)
        {
            if (ui.PhlStatusLabel == null)
            {
                return;
            }

            if (ui.IsLocalLibrarySource)
            {
                ui.PhlStatusLabel.style.display = DisplayStyle.None;
                return;
            }

            PhlRemoteLibraryService library = ui.PhlLibrary;
            if (library == null)
            {
                ui.PhlStatusLabel.style.display = DisplayStyle.None;
                return;
            }

            if (library.DownloadInProgress)
            {
                int percent = Mathf.Clamp(Mathf.RoundToInt(library.DownloadProgress * 100f), 0, 100);
                string label = string.IsNullOrEmpty(library.DownloadLabel) ? "replay" : library.DownloadLabel;
                ui.PhlStatusLabel.text = "Downloading " + label + "… " + percent + "%";
                ui.PhlStatusLabel.style.color = ReplayUiTools.MutedTextColor;
                ui.PhlStatusLabel.style.display = DisplayStyle.Flex;
                return;
            }

            if (!string.IsNullOrEmpty(library.StatusMessage))
            {
                ui.PhlStatusLabel.text = library.StatusMessage;
                ui.PhlStatusLabel.style.color = library.StatusIsError
                    ? new Color(0.95f, 0.45f, 0.4f, 1f)
                    : ReplayUiTools.MutedTextColor;
                ui.PhlStatusLabel.style.display = DisplayStyle.Flex;
                return;
            }

            ui.PhlStatusLabel.style.display = DisplayStyle.None;
        }

        public static void RefreshPhlFeedbackOnly(ReplayModUiService ui)
        {
            UpdatePhlAuthBar(ui);
            UpdatePhlFeedbackBanner(ui);
            if (ui != null)
            {
                ui.RefreshPremiumBadge();
            }
        }

        private static void UpdatePhlAuthBar(ReplayModUiService ui)
        {
            PhlRemoteLibraryService library = ui.PhlLibrary;
            bool downloading = library != null && library.DownloadInProgress && !ui.IsLocalLibrarySource;

            if (ui.PhlAuthBar != null)
            {
                ui.PhlAuthBar.style.display = downloading ? DisplayStyle.Flex : DisplayStyle.None;
            }

            if (ui.PhlCancelDownloadButton != null)
            {
                ui.PhlCancelDownloadButton.style.display = downloading ? DisplayStyle.Flex : DisplayStyle.None;
            }

            UpdatePhlFeedbackBanner(ui);
        }

        private static VisualElement CreateLibraryMiniPanel(ReplayModUiService ui)
        {
            VisualElement miniPanel = new VisualElement
            {
                name = "PuckReplayModLibraryMiniPanel"
            };
            miniPanel.style.width = 214f;
            miniPanel.style.minWidth = 214f;
            miniPanel.style.flexShrink = 0f;
            miniPanel.style.marginLeft = 10f;
            miniPanel.style.paddingLeft = 10f;
            miniPanel.style.paddingRight = 10f;
            miniPanel.style.paddingTop = 10f;
            miniPanel.style.paddingBottom = 10f;
            miniPanel.style.backgroundColor = new Color(0.24f, 0.24f, 0.235f, 0.98f);
            miniPanel.style.borderTopWidth = 1f;
            miniPanel.style.borderBottomWidth = 1f;
            miniPanel.style.borderLeftWidth = 1f;
            miniPanel.style.borderRightWidth = 1f;
            miniPanel.style.borderTopColor = new Color(0.32f, 0.32f, 0.32f, 1f);
            miniPanel.style.borderBottomColor = new Color(0.32f, 0.32f, 0.32f, 1f);
            miniPanel.style.borderLeftColor = new Color(0.32f, 0.32f, 0.32f, 1f);
            miniPanel.style.borderRightColor = new Color(0.32f, 0.32f, 0.32f, 1f);

            Label nowPlayingTitle = ReplayUiTools.CreateHeader("Now Playing");
            nowPlayingTitle.style.marginTop = 0f;
            nowPlayingTitle.style.marginBottom = 4f;
            miniPanel.Add(nowPlayingTitle);

            ui.PlaybackLabel = ReplayUiTools.CreateConfigurationLabel(string.Empty);
            ui.PlaybackLabel.style.fontSize = 13f;
            ui.PlaybackLabel.style.color = Color.white;
            ui.PlaybackLabel.style.marginBottom = 12f;
            miniPanel.Add(ui.PlaybackLabel);

            VisualElement separator = ReplayUiTools.CreateSeparator();
            separator.style.marginTop = 4f;
            separator.style.marginBottom = 10f;
            miniPanel.Add(separator);

            Label libraryTitle = ReplayUiTools.CreateHeader("Library");
            libraryTitle.style.marginTop = 0f;
            libraryTitle.style.marginBottom = 4f;
            miniPanel.Add(libraryTitle);

            ui.StorageLabel = ReplayUiTools.CreateConfigurationLabel(string.Empty);
            ui.StorageLabel.style.fontSize = 13f;
            ui.StorageLabel.style.color = ReplayUiTools.BodyTextColor;
            miniPanel.Add(ui.StorageLabel);

            return miniPanel;
        }

        private static VisualElement CreateLibraryControls(ReplayModUiService ui)
        {
            VisualElement controls = new VisualElement
            {
                name = "PuckReplayModLibraryControls"
            };
            controls.style.flexDirection = FlexDirection.Row;
            controls.style.alignItems = Align.Center;
            controls.style.flexWrap = Wrap.Wrap;
            controls.style.flexShrink = 0f;
            controls.style.marginBottom = 8f;

            controls.Add(CreateToolbarLabel("Search"));

            TextField searchField = new TextField
            {
                name = "PuckReplayModLibrarySearchField",
                value = ui.ReplayLibrarySearchText ?? string.Empty
            };
            searchField.label = string.Empty;
            searchField.style.flexGrow = 1f;
            searchField.style.minWidth = 190f;
            searchField.style.height = 32f;
            searchField.style.minHeight = 32f;
            searchField.style.marginRight = 8f;
            searchField.style.color = Color.white;
            searchField.style.fontSize = 13f;
            Label searchLabel = searchField.Q<Label>();
            if (searchLabel != null)
            {
                searchLabel.style.display = DisplayStyle.None;
            }
            searchField.RegisterValueChangedCallback(delegate(ChangeEvent<string> evt)
            {
                ui.SetReplayLibrarySearchText(evt.newValue);
            });
            searchField.RegisterCallback<AttachToPanelEvent>(delegate
            {
                Label attachedLabel = searchField.Q<Label>();
                if (attachedLabel != null)
                {
                    attachedLabel.style.display = DisplayStyle.None;
                }

                VisualElement input = searchField.Q<VisualElement>(null, "unity-base-text-field__input");
                if (input != null)
                {
                    input.style.backgroundColor = new Color(0.22f, 0.22f, 0.22f, 1f);
                    input.style.color = Color.white;
                    input.style.paddingLeft = 8f;
                    input.style.paddingRight = 8f;
                    input.style.paddingTop = 0f;
                    input.style.paddingBottom = 0f;
                    input.style.unityTextAlign = TextAnchor.MiddleLeft;
                    input.style.fontSize = 13f;
                }
            });
            controls.Add(searchField);

            Button onlyMyGamesButton = ReplayUiTools.CreateButton("ONLY MY GAMES", null);
            onlyMyGamesButton.name = "PuckReplayModLibraryOnlyMyGames";
            onlyMyGamesButton.tooltip = "Show only PHL games that include your Steam account. Requires Premium sign-in so phlstats can mark your games.";
            onlyMyGamesButton.style.height = 32f;
            onlyMyGamesButton.style.minHeight = 32f;
            onlyMyGamesButton.style.maxHeight = 32f;
            onlyMyGamesButton.style.marginRight = 8f;
            onlyMyGamesButton.style.paddingLeft = 10f;
            onlyMyGamesButton.style.paddingRight = 10f;
            onlyMyGamesButton.style.fontSize = 13f;
            onlyMyGamesButton.clicked += delegate
            {
                ui.SetReplayLibraryOnlyMyGames(!ui.ReplayLibraryOnlyMyGames);
            };
            controls.Add(onlyMyGamesButton);
            ui.LibraryOnlyMyGamesButton = onlyMyGamesButton;
            StyleOnlyMyGamesButton(onlyMyGamesButton, ui.ReplayLibraryOnlyMyGames);

            controls.Add(CreateToolbarLabel("Filter"));

            PopupField<string> filterDropdown = CreateLibraryFilterDropdown(ui);
            filterDropdown.name = "PuckReplayModLibraryFilter";
            filterDropdown.style.width = 156f;
            filterDropdown.style.minWidth = 156f;
            filterDropdown.style.maxWidth = 156f;
            filterDropdown.style.marginRight = 8f;
            controls.Add(filterDropdown);
            ui.LibraryFilterDropdown = filterDropdown;
            RefreshLibraryFilterDropdown(ui);

            controls.Add(CreateToolbarLabel("Sort"));

            PopupField<string> sortDropdown = ReplayUiTools.CreateDropdown(GetLibrarySortCategories(), ui.ReplayLibrarySortCategory, delegate(string value)
            {
                ui.SetReplayLibrarySortCategory(value);
            });
            sortDropdown.style.width = 150f;
            sortDropdown.style.minWidth = 150f;
            sortDropdown.style.maxWidth = 150f;
            sortDropdown.style.marginRight = 8f;
            controls.Add(sortDropdown);

            controls.Add(CreateToolbarLabel("Order"));

            Button orderButton = ReplayUiTools.CreateButton(GetSortDirectionButtonText(ui.ReplayLibrarySortDirection), null);
            orderButton.clicked += delegate
            {
                string nextDirection = ui.ReplayLibrarySortDirection == "Ascending" ? "Descending" : "Ascending";
                orderButton.text = GetSortDirectionButtonText(nextDirection);
                ui.SetReplayLibrarySortDirection(nextDirection);
            };
            orderButton.style.width = 126f;
            orderButton.style.minWidth = 126f;
            orderButton.style.maxWidth = 126f;
            orderButton.style.height = 32f;
            orderButton.style.minHeight = 32f;
            orderButton.style.maxHeight = 32f;
            orderButton.style.paddingLeft = 0f;
            orderButton.style.paddingRight = 0f;
            orderButton.style.unityTextAlign = TextAnchor.MiddleCenter;
            controls.Add(orderButton);

            return controls;
        }

        private static Label CreateToolbarLabel(string text)
        {
            Label label = ReplayUiTools.CreateConfigurationLabel(text);
            label.style.flexGrow = 0f;
            label.style.flexShrink = 0f;
            label.style.marginRight = 3f;
            label.style.fontSize = 13f;
            label.style.color = ReplayUiTools.MutedTextColor;
            label.style.unityTextAlign = TextAnchor.MiddleLeft;
            return label;
        }

        public static void RefreshReplayList(ReplayModUiService ui)
        {
            if (ui.ReplayList == null)
            {
                return;
            }

            RefreshLibraryFilterDropdown(ui);
            RefreshOnlyMyGamesButton(ui);
            UpdatePhlAuthBar(ui);
            ui.ReplayList.Clear();

            if (!ui.IsLocalLibrarySource)
            {
                RefreshPhlReplayList(ui);
                return;
            }

            if (!string.IsNullOrEmpty(ui.ReplayLibraryStatusMessage))
            {
                ui.ReplayList.Add(CreateLibraryStatusPanel(ui));
            }

            if (ui.IsReplayImportPanelVisible)
            {
                ui.ReplayList.Add(CreateImportPanel(ui));
            }

            List<ReplayFileSummary> allReplays = ui.Reader.GetRecentReplays(ui.Storage.ReplaysDirectory, ui.Storage.SummariesDirectory, MaxLibrarySummaries);
            if (allReplays.Count == 0)
            {
                Label emptyLabel = ReplayUiTools.CreateConfigurationLabel("No saved replays yet. Join a server with recording enabled, then leave to save your first replay.");
                emptyLabel.style.color = ReplayUiTools.MutedTextColor;
                ui.ReplayList.Add(emptyLabel);
                return;
            }

            List<ReplayFileSummary> replays = ApplyLibrarySearchFilterAndSort(ui, allReplays);
            if (replays.Count == 0)
            {
                Label emptyLabel = ReplayUiTools.CreateConfigurationLabel("No replays match the current search and filter.");
                emptyLabel.style.color = ReplayUiTools.MutedTextColor;
                ui.ReplayList.Add(emptyLabel);
                return;
            }

            int visibleRows = Math.Min(replays.Count, MaxVisibleReplayRows);
            for (int i = 0; i < visibleRows; i++)
            {
                ui.ReplayList.Add(CreateReplayRow(ui, replays[i]));
            }

            if (replays.Count > MaxVisibleReplayRows)
            {
                Label cappedLabel = ReplayUiTools.CreateConfigurationLabel("Showing " + MaxVisibleReplayRows + " of " + replays.Count + " matches. Refine the search or filter to narrow the list.");
                cappedLabel.style.color = ReplayUiTools.MutedTextColor;
                cappedLabel.style.fontSize = 12f;
                cappedLabel.style.marginTop = 8f;
                ui.ReplayList.Add(cappedLabel);
            }
        }

        private static void RefreshPhlReplayList(ReplayModUiService ui)
        {
            PhlRemoteLibraryService library = ui.PhlLibrary;
            if (library == null)
            {
                ui.ReplayList.Add(ReplayUiTools.CreateNote("PHL remote library is unavailable."));
                return;
            }

            UpdatePhlFeedbackBanner(ui);

            if (library.CatalogLoading && !library.HasDivision(ui.ReplayLibrarySource))
            {
                ui.ReplayList.Add(ReplayUiTools.CreateNote(
                    string.IsNullOrEmpty(library.StatusMessage) ? "Loading PHL library…" : library.StatusMessage));
                return;
            }

            List<PhlLibraryEntry> entries = library.GetEntriesForDivision(ui.ReplayLibrarySource);
            entries = FilterPhlEntries(entries, ui.ReplayLibrarySearchText, ui.ReplayLibraryFilterMode, ui.ReplayLibraryOnlyMyGames, ResolveViewerSteamId(ui));
            SortPhlEntries(entries, ui);
            if (entries.Count == 0)
            {
                string emptyMessage;
                if (ui.ReplayLibraryOnlyMyGames)
                {
                    emptyMessage = library.AuthState != PhlAuthState.SignedIn
                        ? "Sign in with Steam to filter games that include your account."
                        : "No games in this division include your Steam account.";
                }
                else if (!string.Equals(ui.ReplayLibraryFilterMode, "All", StringComparison.OrdinalIgnoreCase))
                {
                    emptyMessage = "No PHL replays match the current team filter.";
                }
                else if (string.Equals(ui.ReplayLibrarySeason, ReplayModConstants.PhlLibrarySeasonS5, StringComparison.OrdinalIgnoreCase))
                {
                    emptyMessage = "No Season 5 replays in this division yet. Switch to S4 for last season, or hit REFRESH.";
                }
                else
                {
                    emptyMessage = "No PHL replays in this division yet. Hit REFRESH to reload the catalog.";
                }

                ui.ReplayList.Add(ReplayUiTools.CreateNote(emptyMessage));
                return;
            }

            HashSet<string> localSaveKeys = BuildLocalPhlSaveKeys(ui);
            int visibleRows = Math.Min(entries.Count, MaxVisibleReplayRows);
            for (int i = 0; i < visibleRows; i++)
            {
                ui.ReplayList.Add(CreatePhlReplayRow(ui, entries[i], localSaveKeys));
            }

            if (library.CatalogLoading)
            {
                Label loadingMore = ReplayUiTools.CreateNote("Loading older games…");
                loadingMore.style.marginTop = 8f;
                ui.ReplayList.Add(loadingMore);
            }

            if (entries.Count > MaxVisibleReplayRows)
            {
                Label cappedLabel = ReplayUiTools.CreateConfigurationLabel("Showing " + MaxVisibleReplayRows + " of " + entries.Count + " matches.");
                cappedLabel.style.color = ReplayUiTools.MutedTextColor;
                cappedLabel.style.fontSize = 12f;
                cappedLabel.style.marginTop = 8f;
                ui.ReplayList.Add(cappedLabel);
            }
        }

        private static HashSet<string> BuildLocalPhlSaveKeys(ReplayModUiService ui)
        {
            HashSet<string> keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (ui == null || ui.Reader == null || ui.Storage == null)
            {
                return keys;
            }

            List<ReplayFileSummary> localReplays = ui.Reader.GetRecentReplays(
                ui.Storage.ReplaysDirectory,
                ui.Storage.SummariesDirectory,
                MaxLibrarySummaries);
            for (int i = 0; i < localReplays.Count; i++)
            {
                ReplayFileSummary summary = localReplays[i];
                if (summary == null)
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(summary.DisplayName))
                {
                    keys.Add("label:" + summary.DisplayName.Trim());
                }

                if (!string.IsNullOrEmpty(summary.FileName))
                {
                    keys.Add("file:" + summary.FileName);
                    keys.Add("file:" + Path.GetFileNameWithoutExtension(summary.FileName));
                }
            }

            return keys;
        }

        private static bool IsPhlEntrySavedLocally(PhlLibraryEntry entry, HashSet<string> localSaveKeys)
        {
            if (entry == null || localSaveKeys == null || localSaveKeys.Count == 0)
            {
                return false;
            }

            if (!string.IsNullOrWhiteSpace(entry.Label) && localSaveKeys.Contains("label:" + entry.Label.Trim()))
            {
                return true;
            }

            if (!string.IsNullOrEmpty(entry.Filename))
            {
                string fileName = entry.Filename.Trim();
                if (!fileName.EndsWith(ReplayModConstants.ReplayFileExtension, StringComparison.OrdinalIgnoreCase))
                {
                    fileName += ReplayModConstants.ReplayFileExtension;
                }

                if (localSaveKeys.Contains("file:" + fileName) ||
                    localSaveKeys.Contains("file:" + Path.GetFileNameWithoutExtension(fileName)))
                {
                    return true;
                }
            }

            return false;
        }

        internal static bool TryResolveLocalPhlReplayPath(ReplayModUiService ui, PhlLibraryEntry entry, out string filePath)
        {
            filePath = null;
            if (ui == null || entry == null || ui.Storage == null || ui.Reader == null)
            {
                return false;
            }

            List<ReplayFileSummary> localReplays = ui.Reader.GetRecentReplays(
                ui.Storage.ReplaysDirectory,
                ui.Storage.SummariesDirectory,
                MaxLibrarySummaries);
            for (int i = 0; i < localReplays.Count; i++)
            {
                ReplayFileSummary summary = localReplays[i];
                if (summary == null || string.IsNullOrEmpty(summary.FilePath))
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(entry.Label) &&
                    !string.IsNullOrWhiteSpace(summary.DisplayName) &&
                    string.Equals(summary.DisplayName.Trim(), entry.Label.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    filePath = summary.FilePath;
                    return true;
                }

                if (!string.IsNullOrEmpty(entry.Filename))
                {
                    string fileName = entry.Filename.Trim();
                    if (!fileName.EndsWith(ReplayModConstants.ReplayFileExtension, StringComparison.OrdinalIgnoreCase))
                    {
                        fileName += ReplayModConstants.ReplayFileExtension;
                    }

                    if (string.Equals(summary.FileName, fileName, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(
                            Path.GetFileNameWithoutExtension(summary.FileName),
                            Path.GetFileNameWithoutExtension(fileName),
                            StringComparison.OrdinalIgnoreCase))
                    {
                        filePath = summary.FilePath;
                        return true;
                    }
                }
            }

            return false;
        }

        private static List<PhlLibraryEntry> FilterPhlEntries(
            List<PhlLibraryEntry> entries,
            string searchText,
            string teamFilter,
            bool onlyMyGames,
            string viewerSteamId)
        {
            if (entries == null || entries.Count == 0)
            {
                return new List<PhlLibraryEntry>();
            }

            string needle = (searchText ?? string.Empty).Trim();
            string[] tokens = string.IsNullOrEmpty(needle)
                ? new string[0]
                : needle.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            bool filterByTeam = !string.IsNullOrEmpty(teamFilter) &&
                !string.Equals(teamFilter, "All", StringComparison.OrdinalIgnoreCase);

            List<PhlLibraryEntry> filtered = new List<PhlLibraryEntry>();
            for (int i = 0; i < entries.Count; i++)
            {
                PhlLibraryEntry entry = entries[i];
                if (entry == null)
                {
                    continue;
                }

                if (onlyMyGames && !PhlEntryIncludesViewer(entry, viewerSteamId))
                {
                    continue;
                }

                if (filterByTeam && !PhlEntryMatchesTeam(entry, teamFilter))
                {
                    continue;
                }

                if (tokens.Length == 0)
                {
                    filtered.Add(entry);
                    continue;
                }

                string haystack = BuildPhlSearchHaystack(entry);
                bool match = true;
                for (int t = 0; t < tokens.Length; t++)
                {
                    if (haystack.IndexOf(tokens[t].ToLowerInvariant(), StringComparison.Ordinal) < 0)
                    {
                        match = false;
                        break;
                    }
                }

                if (match)
                {
                    filtered.Add(entry);
                }
            }

            return filtered;
        }

        private static bool PhlEntryIncludesViewer(PhlLibraryEntry entry, string viewerSteamId)
        {
            if (entry == null)
            {
                return false;
            }

            if (entry.Mine)
            {
                return true;
            }

            if (string.IsNullOrEmpty(viewerSteamId) || entry.SteamIds == null || entry.SteamIds.Count == 0)
            {
                return false;
            }

            for (int i = 0; i < entry.SteamIds.Count; i++)
            {
                if (string.Equals(entry.SteamIds[i], viewerSteamId, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static string ResolveViewerSteamId(ReplayModUiService ui)
        {
            if (ui != null && ui.PhlLibrary != null && !string.IsNullOrEmpty(ui.PhlLibrary.SteamId))
            {
                return ui.PhlLibrary.SteamId;
            }

            try
            {
                if (SteamManager.IsInitialized && SteamUser.BLoggedOn())
                {
                    return SteamUser.GetSteamID().m_SteamID.ToString();
                }
            }
            catch
            {
            }

            return null;
        }

        private static void RefreshOnlyMyGamesButton(ReplayModUiService ui)
        {
            if (ui == null || ui.LibraryOnlyMyGamesButton == null)
            {
                return;
            }

            bool show = !ui.IsLocalLibrarySource;
            ui.LibraryOnlyMyGamesButton.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
            StyleOnlyMyGamesButton(ui.LibraryOnlyMyGamesButton, ui.ReplayLibraryOnlyMyGames);
        }

        private static void StyleOnlyMyGamesButton(Button button, bool selected)
        {
            if (button == null)
            {
                return;
            }

            button.userData = selected;
            button.style.backgroundColor = selected
                ? new StyleColor(new Color(0.7f, 0.7f, 0.7f, 1f))
                : new StyleColor(ReplayUiTools.ControlColor);
            button.style.color = selected ? Color.black : Color.white;
        }

        private static string BuildPhlSearchHaystack(PhlLibraryEntry entry)
        {
            return ((entry.Label ?? string.Empty) + " " +
                BuildPhlEntrySubcaption(entry) + " " +
                (entry.Detail ?? string.Empty) + " " +
                (entry.Division ?? string.Empty) + " " +
                (entry.HomeAbbrev ?? string.Empty) + " " +
                (entry.AwayAbbrev ?? string.Empty) + " " +
                (entry.BlueAbbrev ?? string.Empty) + " " +
                (entry.RedAbbrev ?? string.Empty) + " " +
                (entry.HomeTeamName ?? string.Empty) + " " +
                (entry.AwayTeamName ?? string.Empty)).ToLowerInvariant();
        }

        private static bool PhlEntryMatchesTeam(PhlLibraryEntry entry, string team)
        {
            if (entry == null || string.IsNullOrWhiteSpace(team))
            {
                return false;
            }

            string filterAbbrev;
            string filterName;
            ParsePhlTeamFilterValue(team, out filterAbbrev, out filterName);

            if ((!string.IsNullOrEmpty(filterAbbrev) &&
                    (TeamEquals(entry.HomeAbbrev, filterAbbrev) ||
                     TeamEquals(entry.AwayAbbrev, filterAbbrev) ||
                     TeamEquals(entry.BlueAbbrev, filterAbbrev) ||
                     TeamEquals(entry.RedAbbrev, filterAbbrev))) ||
                (!string.IsNullOrEmpty(filterName) &&
                    (TeamEquals(entry.HomeTeamName, filterName) ||
                     TeamEquals(entry.AwayTeamName, filterName))))
            {
                return true;
            }

            if (TeamEquals(entry.HomeAbbrev, team) ||
                TeamEquals(entry.AwayAbbrev, team) ||
                TeamEquals(entry.BlueAbbrev, team) ||
                TeamEquals(entry.RedAbbrev, team) ||
                TeamEquals(entry.HomeTeamName, team) ||
                TeamEquals(entry.AwayTeamName, team))
            {
                return true;
            }

            string label = entry.Label ?? string.Empty;
            return label.IndexOf(team, StringComparison.OrdinalIgnoreCase) >= 0 ||
                (!string.IsNullOrEmpty(filterAbbrev) && label.IndexOf(filterAbbrev, StringComparison.OrdinalIgnoreCase) >= 0) ||
                (!string.IsNullOrEmpty(filterName) && label.IndexOf(filterName, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static void ParsePhlTeamFilterValue(string value, out string abbrev, out string name)
        {
            abbrev = null;
            name = null;
            if (string.IsNullOrWhiteSpace(value))
            {
                return;
            }

            string trimmed = value.Trim();
            int sep = trimmed.IndexOf(" · ", StringComparison.Ordinal);
            if (sep > 0)
            {
                abbrev = trimmed.Substring(0, sep).Trim();
                name = trimmed.Substring(sep + 3).Trim();
                return;
            }

            if (trimmed.Length >= 2 && trimmed.Length <= 4 && trimmed.IndexOf(' ') < 0)
            {
                abbrev = trimmed.ToUpperInvariant();
                return;
            }

            name = trimmed;
        }

        private static bool TeamEquals(string value, string team)
        {
            return !string.IsNullOrWhiteSpace(value) &&
                string.Equals(value.Trim(), team.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        private static void RefreshLibraryFilterDropdown(ReplayModUiService ui)
        {
            if (ui == null || ui.LibraryFilterDropdown == null)
            {
                return;
            }

            List<string> choices = GetLibraryFilterChoicesForSource(ui);
            if (choices == null || choices.Count == 0)
            {
                choices = new List<string> { "All" };
            }

            string selected = ui.ReplayLibraryFilterMode;
            if (string.IsNullOrEmpty(selected) || !ContainsFilterChoice(choices, selected))
            {
                selected = "All";
                ui.EnsureReplayLibraryFilterMode(selected);
            }

            bool choicesChanged = ui.LibraryFilterDropdown.choices == null ||
                ui.LibraryFilterDropdown.choices.Count != choices.Count;
            if (!choicesChanged)
            {
                for (int i = 0; i < choices.Count; i++)
                {
                    if (!string.Equals(ui.LibraryFilterDropdown.choices[i], choices[i], StringComparison.Ordinal))
                    {
                        choicesChanged = true;
                        break;
                    }
                }
            }

            if (choicesChanged)
            {
                ui.LibraryFilterDropdown.choices = choices;
            }

            if (!string.Equals(ui.LibraryFilterDropdown.value, selected, StringComparison.Ordinal))
            {
                ui.LibraryFilterDropdown.SetValueWithoutNotify(selected);
            }

            ConfigureLibraryFilterDropdown(ui, ui.LibraryFilterDropdown);
        }

        private static PopupField<string> CreateLibraryFilterDropdown(ReplayModUiService ui)
        {
            PopupField<string> dropdown = ReplayUiTools.CreateDropdown(
                GetLibraryFilterChoicesForSource(ui),
                ui.ReplayLibraryFilterMode,
                delegate(string value)
                {
                    if (ui != null)
                    {
                        ui.SetReplayLibraryFilterMode(value);
                    }
                });
            dropdown.userData = new PhlFilterDropdownState();
            dropdown.RegisterValueChangedCallback(delegate
            {
                ConfigureLibraryFilterDropdown(ui, dropdown);
            });
            ConfigureLibraryFilterDropdown(ui, dropdown);
            return dropdown;
        }

        private static void ConfigureLibraryFilterDropdown(ReplayModUiService ui, PopupField<string> dropdown)
        {
            if (dropdown == null)
            {
                return;
            }

            PhlFilterDropdownState state = dropdown.userData as PhlFilterDropdownState;
            if (state == null)
            {
                state = new PhlFilterDropdownState();
                dropdown.userData = state;
            }

            bool phlMode = ui != null && !ui.IsLocalLibrarySource;
            state.PhlMode = phlMode;
            if (phlMode)
            {
                state.LogoMap = BuildPhlTeamLogoMap(ui);
            }
            else
            {
                state.LogoMap.Clear();
            }

            if (!state.Hooked)
            {
                state.Hooked = true;
                dropdown.RegisterCallback<MouseDownEvent>(delegate
                {
                    dropdown.schedule.Execute((Action)delegate
                    {
                        ReplayUiTools.ApplyPhlTeamFilterDropdownPopoverLogos(dropdown, ui.PhlLibrary.Logos, state.LogoMap);
                        RefreshPhlFilterDropdownDisplay(ui, dropdown, state);
                    }).ExecuteLater(3L);
                });
            }

            RefreshPhlFilterDropdownDisplay(ui, dropdown, state);
        }

        private static void RefreshPhlFilterDropdownDisplay(ReplayModUiService ui, PopupField<string> dropdown, PhlFilterDropdownState state)
        {
            if (dropdown == null)
            {
                return;
            }

            bool showLogo = state != null &&
                state.PhlMode &&
                ui != null &&
                ui.PhlLibrary != null &&
                !string.IsNullOrEmpty(dropdown.value) &&
                !string.Equals(dropdown.value, "All", StringComparison.OrdinalIgnoreCase);

            string logoKey = dropdown.value;
            string filterAbbrev;
            string filterName;
            ParsePhlTeamFilterValue(dropdown.value, out filterAbbrev, out filterName);
            if (!string.IsNullOrEmpty(filterAbbrev))
            {
                logoKey = filterAbbrev;
            }

            ReplayUiTools.ApplyPhlTeamFilterDropdownLogo(
                dropdown,
                showLogo ? ui.PhlLibrary.Logos : null,
                showLogo ? state.LogoMap : null,
                showLogo ? logoKey : null,
                "PuckReplayModPhlFilterLogo",
                ReplayUiTools.DropdownTeamLogoSize,
                6f,
                4f,
                2f);
        }

        private static Dictionary<string, string> BuildPhlTeamLogoMap(ReplayModUiService ui)
        {
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (ui == null || ui.PhlLibrary == null)
            {
                return map;
            }

            PhlDivisionTeamDirectory directory = ui.PhlLibrary.GetTeamDirectory(ui.ReplayLibrarySource);
            if (directory != null)
            {
                foreach (PhlTeamDirectoryEntry team in directory.Teams)
                {
                    if (team == null)
                    {
                        continue;
                    }

                    RegisterPhlTeamLogo(map, team.Abbrev, team.LogoUrl);
                    if (!string.IsNullOrEmpty(team.Name))
                    {
                        RegisterPhlTeamLogo(map, team.Name, team.LogoUrl);
                    }
                }
            }

            List<PhlLibraryEntry> entries = ui.PhlLibrary.GetEntriesForDivision(ui.ReplayLibrarySource);
            for (int i = 0; i < entries.Count; i++)
            {
                RegisterPhlTeamLogo(map, entries[i]);
            }

            return map;
        }

        private static void RegisterPhlTeamLogo(Dictionary<string, string> map, PhlLibraryEntry entry)
        {
            if (entry == null || map == null)
            {
                return;
            }

            RegisterPhlTeamLogo(map, entry.AwayAbbrev, entry.AwayLogoUrl);
            RegisterPhlTeamLogo(map, entry.HomeAbbrev, entry.HomeLogoUrl);
            RegisterPhlTeamLogo(map, entry.BlueAbbrev, entry.BlueKit != null ? FirstNonEmpty(entry.BlueKit.LogoUrl, entry.BlueKit.LogoThumbUrl) : null);
            RegisterPhlTeamLogo(map, entry.RedAbbrev, entry.RedKit != null ? FirstNonEmpty(entry.RedKit.LogoUrl, entry.RedKit.LogoThumbUrl) : null);
        }

        private static void RegisterPhlTeamLogo(Dictionary<string, string> map, string abbrev, string url)
        {
            if (map == null || string.IsNullOrWhiteSpace(abbrev) || string.IsNullOrEmpty(url))
            {
                return;
            }

            string key = abbrev.Trim().ToUpperInvariant();
            if (!map.ContainsKey(key))
            {
                map[key] = ResolvePhlLogoUrl(url);
            }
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

        private static List<string> GetLibraryFilterChoicesForSource(ReplayModUiService ui)
        {
            if (ui != null && !ui.IsLocalLibrarySource)
            {
                return GetPhlTeamFilterChoices(ui);
            }

            return GetLibraryFilterChoices();
        }

        private static List<string> GetPhlTeamFilterChoices(ReplayModUiService ui)
        {
            List<string> choices = new List<string> { "All" };
            if (ui == null || ui.PhlLibrary == null)
            {
                return choices;
            }

            Dictionary<string, string> abbrevToName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            PhlDivisionTeamDirectory directory = ui.PhlLibrary.GetTeamDirectory(ui.ReplayLibrarySource);
            if (directory != null)
            {
                foreach (PhlTeamDirectoryEntry team in directory.Teams)
                {
                    if (team == null || string.IsNullOrEmpty(team.Abbrev))
                    {
                        continue;
                    }

                    abbrevToName[team.Abbrev] = !string.IsNullOrEmpty(team.Name) ? team.Name : team.Abbrev;
                }
            }

            List<PhlLibraryEntry> entries = ui.PhlLibrary.GetEntriesForDivision(ui.ReplayLibrarySource);
            for (int i = 0; i < entries.Count; i++)
            {
                CollectPhlTeamNames(entries[i], abbrevToName);
            }

            SortedSet<string> sortedAbbrevs = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string abbrev in abbrevToName.Keys)
            {
                sortedAbbrevs.Add(abbrev);
            }

            foreach (string abbrev in sortedAbbrevs)
            {
                string name;
                abbrevToName.TryGetValue(abbrev, out name);
                choices.Add(FormatPhlTeamFilterChoice(abbrev, name));
            }

            return choices;
        }

        private static void CollectPhlTeamNames(PhlLibraryEntry entry, Dictionary<string, string> abbrevToName)
        {
            if (entry == null || abbrevToName == null)
            {
                return;
            }

            RegisterPhlTeamName(abbrevToName, entry.HomeAbbrev, entry.HomeTeamName);
            RegisterPhlTeamName(abbrevToName, entry.AwayAbbrev, entry.AwayTeamName);
            RegisterPhlTeamName(abbrevToName, entry.BlueAbbrev, null);
            RegisterPhlTeamName(abbrevToName, entry.RedAbbrev, null);
        }

        private static void RegisterPhlTeamName(Dictionary<string, string> abbrevToName, string abbrev, string name)
        {
            if (string.IsNullOrWhiteSpace(abbrev))
            {
                return;
            }

            string key = abbrev.Trim().ToUpperInvariant();
            if (key.Length < 2 || key.Length > 4 || key.IndexOf(' ') >= 0)
            {
                return;
            }

            string existing;
            if (!abbrevToName.TryGetValue(key, out existing) || string.IsNullOrEmpty(existing) || string.Equals(existing, key, StringComparison.OrdinalIgnoreCase))
            {
                abbrevToName[key] = !string.IsNullOrEmpty(name) ? name.Trim() : key;
            }
        }

        private static string FormatPhlTeamFilterChoice(string abbrev, string name)
        {
            if (string.IsNullOrEmpty(abbrev))
            {
                return name ?? string.Empty;
            }

            if (string.IsNullOrEmpty(name) || string.Equals(name, abbrev, StringComparison.OrdinalIgnoreCase))
            {
                return abbrev.ToUpperInvariant();
            }

            return abbrev.ToUpperInvariant() + " · " + name;
        }

        private static void CollectPhlTeams(PhlLibraryEntry entry, SortedSet<string> teams)
        {
            if (entry == null || teams == null)
            {
                return;
            }

            AddPhlTeamTricode(teams, entry.HomeAbbrev);
            AddPhlTeamTricode(teams, entry.AwayAbbrev);
            AddPhlTeamTricode(teams, entry.BlueAbbrev);
            AddPhlTeamTricode(teams, entry.RedAbbrev);
        }

        private static void AddPhlTeamTricode(SortedSet<string> teams, string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return;
            }

            string trimmed = value.Trim();
            if (trimmed.Length < 2 || trimmed.Length > 4 || trimmed.IndexOf(' ') >= 0)
            {
                return;
            }

            teams.Add(trimmed.ToUpperInvariant());
        }

        private static bool ContainsFilterChoice(List<string> choices, string value)
        {
            if (choices == null || string.IsNullOrEmpty(value))
            {
                return false;
            }

            for (int i = 0; i < choices.Count; i++)
            {
                if (string.Equals(choices[i], value, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static VisualElement CreatePhlReplayRow(ReplayModUiService ui, PhlLibraryEntry entry, HashSet<string> localSaveKeys)
        {
            VisualElement container = new VisualElement();
            container.style.marginBottom = 4f;

            VisualElement row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.paddingLeft = 8f;
            row.style.paddingRight = 6f;
            row.style.paddingTop = 6f;
            row.style.paddingBottom = 6f;
            row.style.backgroundColor = ReplayUiTools.RowBgColor;
            row.style.minHeight = 52f;
            container.Add(row);

            VisualElement details = new VisualElement();
            details.style.flexGrow = 1f;
            details.style.flexShrink = 1f;
            row.Add(details);

            VisualElement titleRow = new VisualElement();
            titleRow.style.flexDirection = FlexDirection.Row;
            titleRow.style.alignItems = Align.Center;
            titleRow.style.flexShrink = 1f;
            titleRow.style.overflow = Overflow.Hidden;
            details.Add(titleRow);
            titleRow.Add(CreatePhlReplayTitle(ui, entry));

            titleRow.Add(CreateSourceBadge(GetPhlDivisionBadge(entry.Division), "PHL remote replay", new Color(0.45f, 0.62f, 0.95f, 1f)));
            if (entry.RequiresPremium)
            {
                titleRow.Add(CreateSourceBadge("PREMIUM", "Requires PHL Premium after Steam sign-in.", new Color(0.95f, 0.75f, 0.35f, 1f)));
            }

            bool savedLocally = IsPhlEntrySavedLocally(entry, localSaveKeys);
            if (savedLocally)
            {
                titleRow.Add(CreateSourceBadge("SAVED", "Already saved in your Local library.", new Color(0.45f, 0.78f, 0.55f, 1f)));
            }

            string metaText = BuildPhlEntrySubcaption(entry);
            if (!string.IsNullOrEmpty(metaText))
            {
                details.Add(ReplayUiTools.CreateLibraryRowMetaLabel(metaText));
            }

            PhlRemoteLibraryService library = ui.PhlLibrary;
            bool signedIn = library != null && library.AuthState == PhlAuthState.SignedIn;
            string sessionToken;
            bool validSession = signedIn && library.TryGetBearerToken(out sessionToken);
            bool isPremium = validSession && library.IsPremium;
            bool busy = library != null && (library.DownloadInProgress || library.AuthState == PhlAuthState.Authenticating);
            string buttonText;
            if (busy && library != null && library.DownloadInProgress)
            {
                buttonText = "…";
            }
            else if (savedLocally)
            {
                buttonText = "PLAY";
            }
            else if (!savedLocally && (!signedIn || !validSession))
            {
                buttonText = "SIGN IN";
            }
            else if (entry.RequiresPremium && signedIn && !isPremium)
            {
                buttonText = "PREMIUM";
            }
            else
            {
                buttonText = "PLAY";
            }

            if (!savedLocally)
            {
                Button saveButton = ReplayUiTools.CreateButton("SAVE", delegate
                {
                    ui.RequestPhlSave(entry);
                });
                saveButton.tooltip = !signedIn || !validSession
                    ? (entry.RequiresPremium
                        ? "Sign in with Steam, then save this replay to Local."
                        : "Sign in with Steam (free) to download and save this PUG replay.")
                    : (entry.RequiresPremium && signedIn && !isPremium
                        ? "PHL Premium required. Opens the Premium page."
                        : "Download this PHL replay into your Local library (does not play).");
                saveButton.style.width = 92f;
                saveButton.style.minWidth = 92f;
                saveButton.style.height = ReplayUiTools.LibraryControlHeight;
                saveButton.style.minHeight = ReplayUiTools.LibraryControlHeight;
                saveButton.style.marginRight = 6f;
                saveButton.SetEnabled(entry.Available && !busy);
                row.Add(saveButton);
            }

            Button playButton = ReplayUiTools.CreateButton(buttonText, delegate
            {
                ui.RequestPhlPlay(entry);
            });
            playButton.tooltip = savedLocally
                ? "Play your saved local copy (Active Premium not required)."
                : (!signedIn || !validSession
                ? (entry.RequiresPremium
                    ? "Sign in with Steam, then subscribe to PHL Premium to play."
                    : "Sign in with Steam (free) to download and play this PUG replay.")
                : (entry.RequiresPremium && signedIn && !isPremium
                    ? "PHL Premium required. Opens the Premium page."
                    : (ui.Settings != null && ui.Settings.PhlAutoDeleteAfterPlayback
                        ? "Download this PHL replay, play it, then auto-delete the temp file."
                        : "Download this PHL replay into Local library and play it.")));
            playButton.style.width = 92f;
            playButton.style.minWidth = 92f;
            playButton.style.height = ReplayUiTools.LibraryControlHeight;
            playButton.style.minHeight = ReplayUiTools.LibraryControlHeight;
            playButton.SetEnabled(entry.Available && !busy);
            row.Add(playButton);

            return container;
        }

        private static VisualElement CreatePhlReplayTitle(ReplayModUiService ui, PhlLibraryEntry entry)
        {
            VisualElement row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.flexShrink = 1f;
            row.style.overflow = Overflow.Hidden;

            string label = entry != null ? entry.Label : null;
            if (string.IsNullOrEmpty(label))
            {
                label = "Replay";
            }

            string prefix = null;
            string matchup = label;
            int pipe = label.IndexOf(" | ", StringComparison.Ordinal);
            if (pipe >= 0)
            {
                prefix = label.Substring(0, pipe);
                matchup = label.Substring(pipe + 3);
            }

            if (!string.IsNullOrEmpty(prefix))
            {
                row.Add(ReplayUiTools.CreateLibraryRowTitleLabel(prefix + " | "));
            }

            Match match = PhlLabelMatchupRegex.Match((matchup ?? string.Empty).Trim());
            PhlTeamLogoCache cache = ui != null && ui.PhlLibrary != null ? ui.PhlLibrary.Logos : null;
            if (match.Success)
            {
                row.Add(CreatePhlMatchupTeamCaption(cache, entry, match.Groups[1].Value, match.Groups[2].Value));
                row.Add(ReplayUiTools.CreateLibraryRowTitleLabel(" vs. "));
                row.Add(CreatePhlMatchupTeamCaption(cache, entry, match.Groups[3].Value, match.Groups[4].Value));
                return row;
            }

            row.Add(ReplayUiTools.CreateLibraryRowTitleLabel(matchup));
            return row;
        }

        private static VisualElement CreatePhlMatchupTeamCaption(
            PhlTeamLogoCache cache,
            PhlLibraryEntry entry,
            string abbrev,
            string score)
        {
            VisualElement wrap = new VisualElement();
            wrap.style.flexDirection = FlexDirection.Row;
            wrap.style.alignItems = Align.Center;
            wrap.style.flexShrink = 0f;

            string logoUrl = ResolvePhlTeamLogoUrl(entry, abbrev);
            if (!string.IsNullOrEmpty(logoUrl))
            {
                VisualElement logo = ReplayUiTools.CreateInlineTeamLogo(
                    cache,
                    logoUrl,
                    abbrev,
                    ReplayUiTools.InlineTeamLogoSize);
                logo.style.marginRight = 4f;
                wrap.Add(logo);
            }

            string displayName = ResolvePhlTeamDisplayName(entry, abbrev);
            wrap.tooltip = !string.IsNullOrEmpty(displayName) && !TeamEquals(displayName, abbrev)
                ? displayName
                : abbrev;
            wrap.Add(ReplayUiTools.CreateLibraryRowTitleLabel((abbrev ?? string.Empty) + " "));
            wrap.Add(ReplayUiTools.CreateLibraryRowTitleLabel(score ?? string.Empty));
            return wrap;
        }

        private static string ResolvePhlTeamDisplayName(PhlLibraryEntry entry, string abbrev)
        {
            if (entry == null || string.IsNullOrWhiteSpace(abbrev))
            {
                return abbrev;
            }

            if (TeamEquals(entry.AwayAbbrev, abbrev) && !string.IsNullOrEmpty(entry.AwayTeamName))
            {
                return entry.AwayTeamName;
            }

            if (TeamEquals(entry.HomeAbbrev, abbrev) && !string.IsNullOrEmpty(entry.HomeTeamName))
            {
                return entry.HomeTeamName;
            }

            return abbrev;
        }

        private static string ResolvePhlTeamLogoUrl(PhlLibraryEntry entry, string abbrev)
        {
            if (entry == null || string.IsNullOrWhiteSpace(abbrev))
            {
                return null;
            }

            if (TeamEquals(entry.AwayAbbrev, abbrev))
            {
                return ResolvePhlLogoUrl(entry.AwayLogoUrl);
            }

            if (TeamEquals(entry.HomeAbbrev, abbrev))
            {
                return ResolvePhlLogoUrl(entry.HomeLogoUrl);
            }

            if (TeamEquals(entry.BlueAbbrev, abbrev) && entry.BlueKit != null)
            {
                return ResolvePhlLogoUrl(FirstNonEmpty(entry.BlueKit.LogoUrl, entry.BlueKit.LogoThumbUrl));
            }

            if (TeamEquals(entry.RedAbbrev, abbrev) && entry.RedKit != null)
            {
                return ResolvePhlLogoUrl(FirstNonEmpty(entry.RedKit.LogoUrl, entry.RedKit.LogoThumbUrl));
            }

            return null;
        }

        private static string ResolvePhlLogoUrl(string raw)
        {
            return PhlTeamLogoCache.NormalizeLogoUrl(raw);
        }

        private static void SortPhlEntries(List<PhlLibraryEntry> entries, ReplayModUiService ui)
        {
            if (entries == null || entries.Count < 2)
            {
                return;
            }

            bool ascending = ui != null &&
                string.Equals(ui.ReplayLibrarySortDirection, "Ascending", StringComparison.OrdinalIgnoreCase);
            entries.Sort(delegate(PhlLibraryEntry left, PhlLibraryEntry right)
            {
                int compare = ComparePhlRecency(left, right);
                return ascending ? compare : -compare;
            });
        }

        private static int ComparePhlRecency(PhlLibraryEntry left, PhlLibraryEntry right)
        {
            long leftKey = PhlRecencyKey(left);
            long rightKey = PhlRecencyKey(right);
            int compare = leftKey.CompareTo(rightKey);
            if (compare != 0)
            {
                return compare;
            }

            return string.Compare(left != null ? left.Label : null, right != null ? right.Label : null, StringComparison.OrdinalIgnoreCase);
        }

        private static string BuildPhlEntrySubcaption(PhlLibraryEntry entry)
        {
            if (entry == null)
            {
                return string.Empty;
            }

            List<string> parts = new List<string>();
            if (!string.IsNullOrEmpty(entry.GameId))
            {
                parts.Add(entry.GameId);
            }

            if (!string.IsNullOrEmpty(entry.GameDate))
            {
                parts.Add(entry.GameDate);
            }

            return string.Join(" · ", parts.ToArray());
        }

        private static long PhlRecencyKey(PhlLibraryEntry entry)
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

        private static string GetPhlDivisionBadge(string division)
        {
            if (string.Equals(division, "D1", StringComparison.OrdinalIgnoreCase))
            {
                return "PRO";
            }

            if (string.Equals(division, "D2", StringComparison.OrdinalIgnoreCase))
            {
                return "CONTENDER";
            }

            if (string.Equals(division, "D3", StringComparison.OrdinalIgnoreCase))
            {
                return "PROSPECT";
            }

            if (string.Equals(division, "PUG", StringComparison.OrdinalIgnoreCase))
            {
                return "PUG";
            }

            return "PHL";
        }

        private static List<string> GetLibraryFilterChoices()
        {
            return new List<string>
            {
                "All",
                "Favorites",
                "Imported",
                "Instant Replay",
                "Full Recordings",
                "Uncompressed",
                "Compressed",
                "Optimized",
                "Mixed compression",
                "Current format",
                "Older format",
                "Needs reindex",
                "Indexing",
                "Unsupported"
            };
        }

        private static List<string> GetLibrarySortCategories()
        {
            return new List<string>
            {
                "Recorded date",
                "Server",
                "Duration",
                "Game version",
                "File size",
                "File name"
            };
        }

        private static string GetSortDirectionButtonText(string direction)
        {
            return direction == "Ascending" ? "Ascending" : "Descending";
        }

        private static List<ReplayFileSummary> ApplyLibrarySearchFilterAndSort(ReplayModUiService ui, List<ReplayFileSummary> replays)
        {
            IEnumerable<ReplayFileSummary> query = replays.Where(delegate(ReplayFileSummary replay)
            {
                return MatchesLibraryFilter(replay, ui.ReplayLibraryFilterMode) &&
                    MatchesLibrarySearch(replay, ui.ReplayLibrarySearchText);
            });

            bool ascending = ui.ReplayLibrarySortDirection == "Ascending";
            switch (ui.ReplayLibrarySortCategory)
            {
                case "Server":
                    query = ascending
                        ? query.OrderBy(replay => GetServerTitle(replay), StringComparer.OrdinalIgnoreCase).ThenByDescending(replay => GetRecordedSortTime(replay))
                        : query.OrderByDescending(replay => GetServerTitle(replay), StringComparer.OrdinalIgnoreCase).ThenByDescending(replay => GetRecordedSortTime(replay));
                    break;
                case "Duration":
                    query = ascending
                        ? query.OrderBy(replay => replay.DurationSeconds).ThenByDescending(replay => GetRecordedSortTime(replay))
                        : query.OrderByDescending(replay => replay.DurationSeconds).ThenByDescending(replay => GetRecordedSortTime(replay));
                    break;
                case "Game version":
                    query = ascending
                        ? query.OrderBy(replay => replay.GameVersion ?? string.Empty, StringComparer.OrdinalIgnoreCase).ThenByDescending(replay => GetRecordedSortTime(replay))
                        : query.OrderByDescending(replay => replay.GameVersion ?? string.Empty, StringComparer.OrdinalIgnoreCase).ThenByDescending(replay => GetRecordedSortTime(replay));
                    break;
                case "File size":
                    query = ascending
                        ? query.OrderBy(replay => replay.SizeBytes).ThenByDescending(replay => GetRecordedSortTime(replay))
                        : query.OrderByDescending(replay => replay.SizeBytes).ThenByDescending(replay => GetRecordedSortTime(replay));
                    break;
                case "File name":
                    query = ascending
                        ? query.OrderBy(replay => replay.FileName ?? string.Empty, StringComparer.OrdinalIgnoreCase).ThenByDescending(replay => GetRecordedSortTime(replay))
                        : query.OrderByDescending(replay => replay.FileName ?? string.Empty, StringComparer.OrdinalIgnoreCase).ThenByDescending(replay => GetRecordedSortTime(replay));
                    break;
                case "Recorded date":
                default:
                    query = ascending
                        ? query.OrderBy(replay => GetRecordedSortTime(replay)).ThenBy(replay => GetDisplayTitle(replay), StringComparer.OrdinalIgnoreCase)
                        : query.OrderByDescending(replay => GetRecordedSortTime(replay)).ThenBy(replay => GetDisplayTitle(replay), StringComparer.OrdinalIgnoreCase);
                    break;
            }

            return query.ToList();
        }

        private static bool MatchesLibraryFilter(ReplayFileSummary replay, string filter)
        {
            if (replay == null || string.IsNullOrEmpty(filter) || filter == "All")
            {
                return true;
            }

            CompatibilityBadge badge = GetCompatibilityBadge(replay);
            switch (filter)
            {
                case "Favorites":
                    return replay.IsFavorite;
                case "Imported":
                    return replay.IsImported;
                case "Instant Replay":
                    return IsInstantReplay(replay);
                case "Full Recordings":
                    return !IsInstantReplay(replay);
                case "Uncompressed":
                    return string.Equals(replay.CompressionProfile, "Uncompressed", StringComparison.OrdinalIgnoreCase);
                case "Compressed":
                    return string.Equals(replay.CompressionProfile, "Compressed", StringComparison.OrdinalIgnoreCase);
                case "Optimized":
                    return string.Equals(replay.CompressionProfile, "Optimized", StringComparison.OrdinalIgnoreCase);
                case "Mixed compression":
                    return string.Equals(replay.CompressionProfile, "Mixed", StringComparison.OrdinalIgnoreCase);
                case "Current format":
                    return badge.Text == "CURRENT";
                case "Older format":
                    return badge.Text == "OLDER";
                case "Needs reindex":
                    return badge.Text == "REINDEX";
                case "Indexing":
                    return badge.Text == "INDEXING";
                case "Unsupported":
                    return badge.Text == "UNSUPPORTED";
                default:
                    return true;
            }
        }

        private static bool MatchesLibrarySearch(ReplayFileSummary replay, string searchText)
        {
            if (replay == null || string.IsNullOrWhiteSpace(searchText))
            {
                return true;
            }

            string haystack = BuildLibrarySearchHaystack(replay);
            string[] tokens = searchText
                .Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < tokens.Length; i++)
            {
                if (haystack.IndexOf(tokens[i], StringComparison.OrdinalIgnoreCase) < 0)
                {
                    return false;
                }
            }

            return true;
        }

        private static string BuildLibrarySearchHaystack(ReplayFileSummary replay)
        {
            StringBuilder builder = new StringBuilder();
            AppendSearchValue(builder, GetDisplayTitle(replay));
            AppendSearchValue(builder, GetServerTitle(replay));
            AppendSearchValue(builder, replay.FileName);
            AppendSearchValue(builder, replay.DisplayName);
            AppendSearchValue(builder, replay.RecordedBy);
            AppendSearchValue(builder, replay.GameVersion);
            AppendSearchValue(builder, replay.ModVersion);
            AppendSearchValue(builder, replay.ReplayContainerFormat);
            AppendSearchValue(builder, replay.ReplayContainerVersion.ToString());
            AppendSearchValue(builder, replay.ReplayFormatVersion.ToString());
            AppendSearchValue(builder, GetCompatibilityBadge(replay).Text);
            AppendSearchValue(builder, replay.CompressionProfile);
            AppendSearchValue(builder, IsInstantReplay(replay) ? "instant replay clip" : "recording full recording");
            if (IsServerReplay(replay))
            {
                AppendSearchValue(builder, "server replay dedicated server");
            }
            AppendSearchValue(builder, FormatDuration(replay.DurationSeconds));
            AppendSearchValue(builder, ReplayUiTools.FormatBytes(replay.SizeBytes));
            AppendSearchValue(builder, replay.SizeBytes.ToString());
            AppendSearchValue(builder, replay.TotalTicks.ToString());
            AppendSearchValue(builder, replay.TickRate.ToString());
            AppendSearchValue(builder, replay.EventCount.ToString());
            AppendSearchValue(builder, replay.GoalCount + " goals");
            AppendSearchValue(builder, replay.MarkerCount + " markers");
            AppendSearchValue(builder, replay.GameSegments != null ? replay.GameSegments.Count + " games" : "0 games");

            DateTime recorded = GetRecordedSortTime(replay).ToLocalTime();
            AppendSearchValue(builder, recorded.ToString("MM/dd/yyyy HH:mm"));
            AppendSearchValue(builder, recorded.ToString("yyyy-MM-dd HH:mm"));
            AppendSearchValue(builder, recorded.ToString("MMMM d yyyy"));

            if (replay.IsFavorite)
            {
                AppendSearchValue(builder, "favorite starred");
            }

            if (replay.IsImported)
            {
                AppendSearchValue(builder, "imported shared");
                if (replay.ImportedUtcTicks > 0L)
                {
                    DateTime imported = new DateTime(replay.ImportedUtcTicks, DateTimeKind.Utc).ToLocalTime();
                    AppendSearchValue(builder, imported.ToString("MM/dd/yyyy HH:mm"));
                    AppendSearchValue(builder, imported.ToString("yyyy-MM-dd HH:mm"));
                }
            }

            if (replay.HasGoals)
            {
                AppendSearchValue(builder, "goals");
            }

            if (replay.HasMarkers)
            {
                AppendSearchValue(builder, "markers");
            }

            if (replay.HasChat)
            {
                AppendSearchValue(builder, "chat");
            }

            if (replay.HasScoreboard)
            {
                AppendSearchValue(builder, "scoreboard");
            }

            return builder.ToString();
        }

        private static void AppendSearchValue(StringBuilder builder, string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return;
            }

            builder.Append(value);
            builder.Append(' ');
        }

        private static DateTime GetRecordedSortTime(ReplayFileSummary replay)
        {
            if (replay != null && replay.StartedUtcTicks > 0L)
            {
                return new DateTime(replay.StartedUtcTicks, DateTimeKind.Utc);
            }

            return replay != null ? replay.LastWriteUtc : DateTime.MinValue;
        }

        private static VisualElement CreateLibraryStatusPanel(ReplayModUiService ui)
        {
            VisualElement panel = new VisualElement();
            panel.style.marginTop = 2f;
            panel.style.marginBottom = 6f;
            panel.style.paddingLeft = 10f;
            panel.style.paddingRight = 10f;
            panel.style.paddingTop = 7f;
            panel.style.paddingBottom = 7f;
            panel.style.backgroundColor = ui.ReplayLibraryStatusIsError
                ? new Color(0.35f, 0.08f, 0.06f, 0.98f)
                : new Color(0.11f, 0.24f, 0.14f, 0.98f);

            Label label = ReplayUiTools.CreateConfigurationLabel(ui.ReplayLibraryStatusMessage);
            label.style.color = Color.white;
            label.style.fontSize = 12f;
            label.style.marginBottom = 0f;
            panel.Add(label);
            return panel;
        }

        private static VisualElement CreateImportPanel(ReplayModUiService ui)
        {
            VisualElement panel = new VisualElement();
            panel.style.marginTop = 2f;
            panel.style.marginBottom = 6f;
            panel.style.paddingLeft = 10f;
            panel.style.paddingRight = 10f;
            panel.style.paddingTop = 10f;
            panel.style.paddingBottom = 10f;
            panel.style.backgroundColor = new Color(0.12f, 0.12f, 0.12f, 0.98f);
            panel.style.borderTopWidth = 1f;
            panel.style.borderBottomWidth = 1f;
            panel.style.borderLeftWidth = 1f;
            panel.style.borderRightWidth = 1f;
            panel.style.borderTopColor = new Color(0.32f, 0.32f, 0.32f, 1f);
            panel.style.borderBottomColor = new Color(0.32f, 0.32f, 0.32f, 1f);
            panel.style.borderLeftColor = new Color(0.32f, 0.32f, 0.32f, 1f);
            panel.style.borderRightColor = new Color(0.32f, 0.32f, 0.32f, 1f);

            Label title = ReplayUiTools.CreateHeader("Import Replay");
            title.style.marginTop = 0f;
            title.style.marginBottom = 4f;
            panel.Add(title);

            Label note = ReplayUiTools.CreateConfigurationLabel("Put shared .puckreplay files in the Imports folder, then import them here. Successful imports are copied into your library and moved to Imports/Imported.");
            note.style.color = ReplayUiTools.BodyTextColor;
            note.style.fontSize = 12f;
            note.style.marginBottom = 8f;
            panel.Add(note);

            VisualElement row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            panel.Add(row);

            Button openFolderButton = ReplayUiTools.CreateButton("OPEN IMPORTS FOLDER", delegate
            {
                ui.OpenImportsFolder();
            });
            openFolderButton.tooltip = "Open the folder where shared .puckreplay files should be placed before importing.";
            openFolderButton.style.width = 178f;
            openFolderButton.style.minWidth = 178f;
            openFolderButton.style.height = 32f;
            openFolderButton.style.minHeight = 32f;
            openFolderButton.style.marginRight = 8f;
            row.Add(openFolderButton);

            Button importButton = ReplayUiTools.CreateButton("IMPORT FILES", delegate
            {
                ui.ImportReplaysFromImportsFolder();
            });
            importButton.tooltip = "Copy valid .puckreplay files from Imports into your replay library.";
            importButton.style.width = 112f;
            importButton.style.minWidth = 112f;
            importButton.style.height = 32f;
            importButton.style.minHeight = 32f;
            row.Add(importButton);

            if (!string.IsNullOrEmpty(ui.ReplayImportStatusMessage))
            {
                Label status = ReplayUiTools.CreateConfigurationLabel(ui.ReplayImportStatusMessage);
                status.style.color = ui.ReplayImportStatusMessage.StartsWith("Import failed", StringComparison.OrdinalIgnoreCase)
                    ? new Color(1f, 0.5f, 0.42f, 1f)
                    : ReplayUiTools.MutedTextColor;
                status.style.fontSize = 12f;
                status.style.marginTop = 8f;
                panel.Add(status);
            }

            return panel;
        }

        private static VisualElement CreateReplayRow(ReplayModUiService ui, ReplayFileSummary replay)
        {
            VisualElement container = new VisualElement();
            container.style.marginTop = 2f;
            container.style.backgroundColor = new Color(0.16f, 0.16f, 0.16f, 0.95f);

            VisualElement row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.justifyContent = Justify.SpaceBetween;
            row.style.minHeight = 42f;
            row.style.paddingLeft = 8f;
            row.style.paddingRight = 8f;
            row.style.paddingTop = 3f;
            row.style.paddingBottom = 3f;
            container.Add(row);

            VisualElement details = new VisualElement();
            details.style.flexDirection = FlexDirection.Column;
            details.style.flexGrow = 1f;
            details.style.marginRight = 8f;

            VisualElement titleRow = new VisualElement();
            titleRow.style.flexDirection = FlexDirection.Row;
            titleRow.style.alignItems = Align.Center;
            details.Add(titleRow);

            Label title = ReplayUiTools.CreateConfigurationLabel(GetDisplayTitle(replay));
            title.style.color = Color.white;
            title.style.fontSize = 14f;
            title.style.marginBottom = 0f;
            title.style.whiteSpace = WhiteSpace.NoWrap;
            titleRow.Add(title);

            CompatibilityBadge compatibilityBadge = GetCompatibilityBadge(replay);
            titleRow.Add(CreateCompatibilityBadge(compatibilityBadge));
            if (replay.IsImported)
            {
                titleRow.Add(CreateSourceBadge("IMPORTED", GetImportedTooltip(replay)));
            }

            if (IsInstantReplay(replay))
            {
                titleRow.Add(CreateSourceBadge("CLIP", "Saved as a clip from the Instant Replay buffer.", new Color(0.78f, 0.66f, 0.98f, 1f)));
            }

            if (IsServerReplay(replay))
            {
                titleRow.Add(CreateSourceBadge("SERVER", "Recorded by a dedicated Puck server.", new Color(0.52f, 0.86f, 0.70f, 1f)));
            }

            CompressionBadge compressionBadge = GetCompressionBadge(replay);
            if (!string.IsNullOrEmpty(compressionBadge.Text))
            {
                titleRow.Add(CreateCompressionBadge(compressionBadge));
            }

            string date = replay.LastWriteUtc.ToLocalTime().ToString("MM/dd/yyyy HH:mm");
            string duration = replay.IsMetadataComplete ? FormatDuration(replay.DurationSeconds) : "Indexing...";
            string sourceName = string.IsNullOrEmpty(replay.DisplayName) ? string.Empty : "    " + GetServerTitle(replay);
            string versionInfo = string.IsNullOrEmpty(replay.GameVersion) ? string.Empty : "    Puck " + replay.GameVersion;
            string importedInfo = replay.IsImported && replay.ImportedUtcTicks > 0L
                ? "    Imported " + new DateTime(replay.ImportedUtcTicks, DateTimeKind.Utc).ToLocalTime().ToString("MM/dd/yyyy HH:mm")
                : string.Empty;
            Label meta = ReplayUiTools.CreateConfigurationLabel(date + "    " + duration + "    " + ReplayUiTools.FormatBytes(replay.SizeBytes) + versionInfo + importedInfo + sourceName);
            meta.style.fontSize = 11f;
            meta.style.color = ReplayUiTools.MutedTextColor;
            meta.style.whiteSpace = WhiteSpace.NoWrap;
            details.Add(meta);
            row.Add(details);

            ReplayFileSummary selectedReplay = replay;
            Button playButton = ReplayUiTools.CreateButton("PLAY", delegate
            {
                ui.PlayReplay(selectedReplay.FilePath);
            });
            playButton.tooltip = "Load this replay into a local playback session.";
            playButton.style.width = 74f;
            playButton.style.minWidth = 74f;
            playButton.style.height = 32f;
            playButton.style.minHeight = 32f;
            playButton.style.marginRight = 4f;
            playButton.SetEnabled(!compatibilityBadge.IsUnsupported);
            if (compatibilityBadge.IsUnsupported)
            {
                playButton.tooltip = "This replay was made with a newer replay format than this mod supports.";
            }

            row.Add(playButton);

            VisualElement actionPanel = CreateActionPanel(ui, selectedReplay);
            actionPanel.style.display = DisplayStyle.None;
            container.Add(actionPanel);

            Button actionButton = ReplayUiTools.CreateButton("...", delegate
            {
                actionPanel.style.display = actionPanel.style.display == DisplayStyle.None ? DisplayStyle.Flex : DisplayStyle.None;
            });
            actionButton.tooltip = "Show replay actions.";
            actionButton.style.width = 34f;
            actionButton.style.minWidth = 34f;
            actionButton.style.height = 32f;
            actionButton.style.minHeight = 32f;
            actionButton.style.marginRight = 4f;
            actionButton.style.paddingLeft = 0f;
            actionButton.style.paddingRight = 0f;
            row.Add(actionButton);

            row.Add(CreateFavoriteButton(ui, selectedReplay));

            return container;
        }

        private static Label CreateCompatibilityBadge(CompatibilityBadge badge)
        {
            Label label = new Label(badge.Text);
            label.tooltip = badge.Tooltip;
            label.style.fontSize = 10f;
            label.style.color = badge.TextColor;
            label.style.backgroundColor = badge.BackgroundColor;
            label.style.marginLeft = 8f;
            label.style.paddingLeft = 5f;
            label.style.paddingRight = 5f;
            label.style.paddingTop = 1f;
            label.style.paddingBottom = 1f;
            label.style.unityTextAlign = TextAnchor.MiddleCenter;
            label.style.flexShrink = 0f;
            return label;
        }

        private static Label CreateSourceBadge(string text, string tooltip)
        {
            return CreateSourceBadge(text, tooltip, new Color(0.45f, 0.72f, 0.95f, 1f));
        }

        private static Label CreateSourceBadge(string text, string tooltip, Color backgroundColor)
        {
            Label label = new Label(text);
            label.tooltip = tooltip;
            label.style.fontSize = 10f;
            label.style.color = Color.black;
            label.style.backgroundColor = backgroundColor;
            label.style.marginLeft = 6f;
            label.style.paddingLeft = 5f;
            label.style.paddingRight = 5f;
            label.style.paddingTop = 1f;
            label.style.paddingBottom = 1f;
            label.style.unityTextAlign = TextAnchor.MiddleCenter;
            label.style.flexShrink = 0f;
            return label;
        }

        private static Label CreateCompressionBadge(CompressionBadge badge)
        {
            Label label = new Label(badge.Text);
            label.tooltip = badge.Tooltip;
            label.style.fontSize = 10f;
            label.style.color = badge.TextColor;
            label.style.backgroundColor = badge.BackgroundColor;
            label.style.marginLeft = 6f;
            label.style.paddingLeft = 5f;
            label.style.paddingRight = 5f;
            label.style.paddingTop = 1f;
            label.style.paddingBottom = 1f;
            label.style.unityTextAlign = TextAnchor.MiddleCenter;
            label.style.flexShrink = 0f;
            return label;
        }

        private static CompressionBadge GetCompressionBadge(ReplayFileSummary replay)
        {
            if (replay == null || string.IsNullOrEmpty(replay.CompressionProfile) || replay.CompressionProfile == "Unknown")
            {
                return new CompressionBadge(string.Empty, string.Empty, Color.white, Color.clear);
            }

            string detail = replay.ChunkCount > 0
                ? replay.CompressedChunkCount + "/" + replay.ChunkCount + " chunks compressed"
                : "Storage profile is not indexed yet.";
            if (replay.DeltaEncodedChunkCount > 0)
            {
                detail += ", " + replay.DeltaEncodedChunkCount + " delta encoded";
            }

            switch (replay.CompressionProfile)
            {
                case "Optimized":
                    return new CompressionBadge("OPTIMIZED", "This replay has already passed post-recording optimization. " + detail, Color.black, new Color(0.48f, 0.84f, 0.54f, 1f));
                case "Compressed":
                    return new CompressionBadge("COMPRESSED", "This replay uses replay chunk compression. " + detail, Color.black, new Color(0.70f, 0.82f, 0.95f, 1f));
                case "Uncompressed":
                    return new CompressionBadge("UNCOMPRESSED", "This replay is stored without chunk compression.", Color.black, new Color(0.92f, 0.78f, 0.42f, 1f));
                case "Mixed":
                    return new CompressionBadge("MIXED", "Some chunks are compressed and some are stored raw. " + detail, Color.black, new Color(0.86f, 0.66f, 0.18f, 1f));
                default:
                    return new CompressionBadge(string.Empty, string.Empty, Color.white, Color.clear);
            }
        }

        private static string GetImportedTooltip(ReplayFileSummary replay)
        {
            if (replay == null || replay.ImportedUtcTicks <= 0L)
            {
                return "This replay was imported into this library.";
            }

            return "Imported " + new DateTime(replay.ImportedUtcTicks, DateTimeKind.Utc).ToLocalTime().ToString("MM/dd/yyyy HH:mm");
        }

        private static bool IsInstantReplay(ReplayFileSummary replay)
        {
            return replay != null &&
                string.Equals(replay.RecordingSource, ReplayModConstants.RecordingSourceInstantReplay, StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsServerReplay(ReplayFileSummary replay)
        {
            return replay != null &&
                string.Equals(replay.RecordingSource, ReplayModConstants.RecordingSourceServerReplay, StringComparison.OrdinalIgnoreCase);
        }

        private static CompatibilityBadge GetCompatibilityBadge(ReplayFileSummary replay)
        {
            if (replay == null || !replay.IsMetadataComplete)
            {
                return new CompatibilityBadge(
                    "INDEXING",
                    "Replay metadata is still being indexed.",
                    ReplayUiTools.MutedTextColor,
                    new Color(0.24f, 0.24f, 0.24f, 1f),
                    false);
            }

            if (replay.SummaryCacheVersion > ReplayModConstants.ReplaySummaryCacheVersion ||
                replay.ReplayFormatVersion > ReplayModConstants.ReplayDtoFormatVersion ||
                (replay.ReplayContainerFormat == ReplayModConstants.ReplayBinaryMagic && replay.ReplayContainerVersion > ReplayModConstants.ReplayBinaryFormatVersion))
            {
                return new CompatibilityBadge(
                    "UNSUPPORTED",
                    "This replay uses a newer replay format than this mod supports.",
                    Color.white,
                    new Color(0.55f, 0.05f, 0.06f, 1f),
                    true);
            }

            if (replay.SummaryCacheVersion < ReplayModConstants.ReplaySummaryCacheVersion)
            {
                return new CompatibilityBadge(
                    "REINDEX",
                    "This replay has an older summary cache. Replay Mod will refresh it in the background.",
                    Color.black,
                    new Color(0.95f, 0.7f, 0.18f, 1f),
                    false);
            }

            if (replay.ReplayFormatVersion < ReplayModConstants.ReplayDtoFormatVersion ||
                replay.ReplayContainerFormat != ReplayModConstants.ReplayBinaryMagic ||
                replay.ReplayContainerVersion < ReplayModConstants.ReplayBinaryFormatVersion)
            {
                return new CompatibilityBadge(
                    "OLDER",
                    "This replay is from an older Replay Mod format. It is readable, but newer playback features may be missing.",
                    Color.black,
                    new Color(0.95f, 0.82f, 0.3f, 1f),
                    false);
            }

            return new CompatibilityBadge(
                "CURRENT",
                "This replay uses the current Replay Mod format.",
                Color.white,
                new Color(0.12f, 0.42f, 0.2f, 1f),
                false);
        }

        private struct CompatibilityBadge
        {
            public CompatibilityBadge(string text, string tooltip, Color textColor, Color backgroundColor, bool isUnsupported)
            {
                this.Text = text;
                this.Tooltip = tooltip;
                this.TextColor = textColor;
                this.BackgroundColor = backgroundColor;
                this.IsUnsupported = isUnsupported;
            }

            public string Text;
            public string Tooltip;
            public Color TextColor;
            public Color BackgroundColor;
            public bool IsUnsupported;
        }

        private struct CompressionBadge
        {
            public CompressionBadge(string text, string tooltip, Color textColor, Color backgroundColor)
            {
                this.Text = text;
                this.Tooltip = tooltip;
                this.TextColor = textColor;
                this.BackgroundColor = backgroundColor;
            }

            public string Text;
            public string Tooltip;
            public Color TextColor;
            public Color BackgroundColor;
        }

        private static Button CreateFavoriteButton(ReplayModUiService ui, ReplayFileSummary replay)
        {
            Button favoriteButton = new Button(delegate
            {
                ui.SetReplayFavorite(replay, !replay.IsFavorite);
            });
            ReplayUiTools.StyleConfigButton(favoriteButton);
            favoriteButton.tooltip = replay.IsFavorite ? "Remove from favorites" : "Add to favorites";
            favoriteButton.text = string.Empty;
            favoriteButton.style.width = 34f;
            favoriteButton.style.minWidth = 34f;
            favoriteButton.style.height = 32f;
            favoriteButton.style.minHeight = 32f;
            favoriteButton.style.alignItems = Align.Center;
            favoriteButton.style.justifyContent = Justify.Center;
            favoriteButton.style.paddingLeft = 5f;
            favoriteButton.style.paddingRight = 5f;
            favoriteButton.style.paddingTop = 5f;
            favoriteButton.style.paddingBottom = 5f;
            favoriteButton.Add(new FavoriteStarIcon(replay.IsFavorite, 20f));
            return favoriteButton;
        }

        private sealed class FavoriteStarIcon : VisualElement
        {
            private readonly bool filled;

            public FavoriteStarIcon(bool filled, float size)
            {
                this.filled = filled;
                base.pickingMode = PickingMode.Ignore;
                base.style.width = size;
                base.style.height = size;
                base.generateVisualContent += this.OnGenerateVisualContent;
            }

            private void OnGenerateVisualContent(MeshGenerationContext context)
            {
                Rect rect = base.contentRect;
                float size = Mathf.Min(rect.width, rect.height);
                if (size <= 0f)
                {
                    return;
                }

                Vector2 center = new Vector2(rect.x + (rect.width * 0.5f), rect.y + (rect.height * 0.5f));
                Vector2[] points = this.CreateStarPoints(center, size * 0.43f, size * 0.2f);
                Painter2D painter = context.painter2D;
                painter.lineJoin = LineJoin.Round;
                painter.lineCap = LineCap.Round;
                painter.lineWidth = Mathf.Max(1.8f, size * 0.075f);
                painter.strokeColor = new Color(1f, 0.78f, 0.16f, 1f);
                painter.fillColor = this.filled ? new Color(1f, 0.67f, 0.08f, 1f) : new Color(0f, 0f, 0f, 0f);

                painter.BeginPath();
                painter.MoveTo(points[0]);
                for (int i = 1; i < points.Length; i++)
                {
                    painter.LineTo(points[i]);
                }

                painter.ClosePath();
                if (this.filled)
                {
                    painter.Fill();
                }

                painter.Stroke();
            }

            private Vector2[] CreateStarPoints(Vector2 center, float outerRadius, float innerRadius)
            {
                Vector2[] points = new Vector2[10];
                for (int i = 0; i < points.Length; i++)
                {
                    float radius = i % 2 == 0 ? outerRadius : innerRadius;
                    float angle = (-90f + (36f * i)) * Mathf.Deg2Rad;
                    points[i] = new Vector2(center.x + (Mathf.Cos(angle) * radius), center.y + (Mathf.Sin(angle) * radius));
                }

                return points;
            }
        }

        private static VisualElement CreateActionPanel(ReplayModUiService ui, ReplayFileSummary replay)
        {
            VisualElement panel = new VisualElement();
            panel.style.flexDirection = FlexDirection.Row;
            panel.style.flexWrap = Wrap.Wrap;
            panel.style.alignItems = Align.Center;
            panel.style.justifyContent = Justify.FlexEnd;
            panel.style.paddingLeft = 10f;
            panel.style.paddingRight = 10f;
            panel.style.paddingTop = 8f;
            panel.style.paddingBottom = 8f;
            panel.style.backgroundColor = new Color(0.12f, 0.12f, 0.12f, 0.98f);

            ShowDefaultActions(ui, replay, panel);
            return panel;
        }

        private static void ShowDefaultActions(ReplayModUiService ui, ReplayFileSummary replay, VisualElement panel)
        {
            panel.Clear();
            panel.style.justifyContent = Justify.FlexEnd;

            Button renameButton = CreateActionButton("RENAME", "Set a local display name for this replay.", delegate
            {
                ShowRenameForm(ui, replay, panel);
            });
            panel.Add(renameButton);

            Button openButton = CreateActionButton("OPEN LOCATION", "Open this replay in File Explorer.", delegate
            {
                ui.OpenReplayLocation(replay);
            });
            openButton.style.width = 104f;
            openButton.style.minWidth = 104f;
            panel.Add(openButton);

            Button copyPathButton = CreateActionButton("COPY PATH", "Copy the replay file path to the clipboard.", delegate
            {
                ui.CopyReplayPath(replay);
            });
            panel.Add(copyPathButton);

            Button exportButton = CreateActionButton("EXPORT", "Copy this .puckreplay file to Exports and copy the exported path.", delegate
            {
                ui.ExportReplay(replay);
            });
            panel.Add(exportButton);

            Button optimizeButton = CreateActionButton("OPTIMIZE", "Rewrite this replay with slower post-recording compression. Stop recording or playback before optimizing large files.", delegate
            {
                ui.OptimizeReplay(replay);
            });
            panel.Add(optimizeButton);

            Button deleteButton = ReplayUiTools.CreateButton("DELETE", delegate
            {
                ShowDeleteConfirmation(ui, replay, panel);
            });
            deleteButton.tooltip = "Delete the replay file and its local summary cache.";
            StyleCompactActionButton(deleteButton);
            panel.Add(deleteButton);
        }

        private static Button CreateActionButton(string text, Action action)
        {
            return CreateActionButton(text, null, action);
        }

        private static Button CreateActionButton(string text, string tooltip, Action action)
        {
            Button button = ReplayUiTools.CreateButton(text, action);
            button.tooltip = tooltip ?? string.Empty;
            StyleCompactActionButton(button);
            return button;
        }

        private static void StyleCompactActionButton(Button button)
        {
            button.style.width = 82f;
            button.style.minWidth = 82f;
            button.style.height = 28f;
            button.style.minHeight = 28f;
            button.style.marginLeft = 4f;
            button.style.paddingLeft = 4f;
            button.style.paddingRight = 4f;
            button.style.paddingTop = 4f;
            button.style.paddingBottom = 4f;
            button.style.fontSize = 12f;
        }

        private static void ShowRenameForm(ReplayModUiService ui, ReplayFileSummary replay, VisualElement panel)
        {
            panel.Clear();
            panel.style.justifyContent = Justify.SpaceBetween;

            TextField nameField = new TextField();
            nameField.value = string.IsNullOrEmpty(replay.DisplayName) ? GetServerTitle(replay) : replay.DisplayName;
            nameField.style.flexGrow = 1f;
            nameField.style.marginRight = 8f;
            nameField.style.height = 32f;
            nameField.style.color = Color.white;
            Action saveRename = delegate
            {
                ui.RenameReplay(replay, nameField.value);
            };
            nameField.RegisterCallback<KeyDownEvent>(delegate(KeyDownEvent evt)
            {
                if (evt.keyCode == KeyCode.Return || evt.keyCode == KeyCode.KeypadEnter)
                {
                    saveRename();
                    evt.StopPropagation();
                }
            });
            nameField.RegisterCallback<AttachToPanelEvent>(delegate
            {
                VisualElement input = nameField.Q<VisualElement>(null, "unity-base-text-field__input");
                if (input != null)
                {
                    input.style.backgroundColor = new Color(0.15f, 0.15f, 0.15f, 1f);
                    input.style.color = Color.white;
                    input.style.paddingLeft = 8f;
                    input.style.paddingRight = 8f;
                }
            });
            panel.Add(nameField);
            nameField.schedule.Execute((Action)delegate
            {
                nameField.Focus();
                nameField.SelectAll();
            });

            VisualElement buttons = new VisualElement();
            buttons.style.flexDirection = FlexDirection.Row;
            buttons.style.alignItems = Align.Center;
            panel.Add(buttons);

            Button clearButton = ReplayUiTools.CreateButton("CLEAR", delegate
            {
                ui.RenameReplay(replay, string.Empty);
            });
            clearButton.tooltip = "Remove this replay's local display name.";
            clearButton.style.width = 84f;
            clearButton.style.minWidth = 84f;
            clearButton.style.marginRight = 8f;
            buttons.Add(clearButton);

            Button cancelButton = ReplayUiTools.CreateButton("CANCEL", delegate
            {
                ShowDefaultActions(ui, replay, panel);
            });
            cancelButton.tooltip = "Cancel rename.";
            cancelButton.style.width = 96f;
            cancelButton.style.minWidth = 96f;
            cancelButton.style.marginRight = 8f;
            buttons.Add(cancelButton);

            Button saveButton = ReplayUiTools.CreateButton("SAVE", saveRename);
            saveButton.tooltip = "Save this local display name.";
            saveButton.style.width = 84f;
            saveButton.style.minWidth = 84f;
            buttons.Add(saveButton);
        }

        private static void ShowDeleteConfirmation(ReplayModUiService ui, ReplayFileSummary replay, VisualElement panel)
        {
            panel.Clear();
            panel.style.justifyContent = Justify.SpaceBetween;

            Label confirmation = ReplayUiTools.CreateConfigurationLabel("Delete this replay?");
            confirmation.style.color = Color.white;
            confirmation.style.fontSize = 13f;
            panel.Add(confirmation);

            VisualElement buttons = new VisualElement();
            buttons.style.flexDirection = FlexDirection.Row;
            buttons.style.alignItems = Align.Center;
            panel.Add(buttons);

            Button cancelButton = ReplayUiTools.CreateButton("CANCEL", delegate
            {
                ShowDefaultActions(ui, replay, panel);
            });
            cancelButton.tooltip = "Keep this replay.";
            cancelButton.style.width = 100f;
            cancelButton.style.minWidth = 100f;
            cancelButton.style.marginRight = 8f;
            buttons.Add(cancelButton);

            Button confirmButton = ReplayUiTools.CreateButton("DELETE REPLAY", delegate
            {
                ui.DeleteReplay(replay);
            });
            confirmButton.tooltip = "Permanently delete this replay file.";
            confirmButton.style.width = 150f;
            confirmButton.style.minWidth = 150f;
            confirmButton.style.backgroundColor = new Color(0.55f, 0.05f, 0.06f, 1f);
            buttons.Add(confirmButton);
        }

        private static string GetDisplayTitle(ReplayFileSummary replay)
        {
            string title = string.IsNullOrEmpty(replay.DisplayName) ? GetServerTitle(replay) : replay.DisplayName;
            return title;
        }

        private static string GetServerTitle(ReplayFileSummary replay)
        {
            return string.IsNullOrEmpty(replay.ServerName) ? "Unknown Server" : replay.ServerName;
        }

        private static string FormatDuration(float seconds)
        {
            TimeSpan timeSpan = TimeSpan.FromSeconds(Math.Max(0f, seconds));
            if (timeSpan.TotalHours >= 1.0)
            {
                return string.Format("{0:D2}:{1:D2}:{2:D2}", (int)timeSpan.TotalHours, timeSpan.Minutes, timeSpan.Seconds);
            }

            return string.Format("{0:D2}:{1:D2}", timeSpan.Minutes, timeSpan.Seconds);
        }
    }
}
