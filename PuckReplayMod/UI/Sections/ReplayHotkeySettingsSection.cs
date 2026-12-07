using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace PuckReplayMod
{
    internal static class ReplayHotkeySettingsSection
    {
        /// <summary>True while a bind chip is waiting for a key. Blocks other hotkey polls.</summary>
        internal static bool IsListening { get; private set; }

        private static Button listeningButton;
        private static EventCallback<KeyDownEvent> listeningCallback;
        private static Action listeningRestore;

        public static void Create(ReplayModUiService ui, VisualElement parent)
        {
            parent.Add(ReplayUiTools.CreateSectionTitle("Hotkeys"));
            parent.Add(ReplayUiTools.CreateNote("Choose the keys Replay Mod listens for while you are in game. Modifier dropdowns must match exactly for Replay Mod, but Puck may still see the primary key. Defaults avoid Puck's hidden F5-F8 debug bindings."));

            VisualElement warningPanel = CreateWarningPanel();
            parent.Add(warningPanel);

            parent.Add(ReplayUiTools.CreateHeader("Recording"));
            parent.Add(ReplayUiTools.CreateNote("Manual start/stop works in any recording mode. If Save on disconnect is off during an automatic recording, the recording hotkey first marks the current recording to save."));

            parent.Add(CreateKeybindRow(
                ui,
                warningPanel,
                "Start/stop recording",
                "Start/stop recording",
                "Press this while in a match to manually start or stop recording.",
                ui.Settings.ManualRecordingHotkey,
                delegate(ReplayHotkey value)
            {
                ui.Settings.ManualRecordingHotkey = value;
                ui.SaveSettings();
            }));

            parent.Add(CreateKeybindRow(
                ui,
                warningPanel,
                "Save instant replay",
                "Save instant replay",
                "Press this while Instant Replay is buffering to save the recent window as a normal replay file.",
                ui.Settings.InstantReplayHotkey,
                delegate(ReplayHotkey value)
            {
                ui.Settings.InstantReplayHotkey = value;
                ui.SaveSettings();
            }));

            parent.Add(CreateKeybindRow(
                ui,
                warningPanel,
                "Add marker",
                "Add marker",
                "Press this while recording to mark an important moment for later playback/editor tools.",
                ui.Settings.MarkerHotkey,
                delegate(ReplayHotkey value)
            {
                ui.Settings.MarkerHotkey = value;
                ui.SaveSettings();
            }));

            parent.Add(ReplayUiTools.CreateSeparator());
            parent.Add(ReplayUiTools.CreateHeader("Display"));

            parent.Add(CreateKeybindRow(
                ui,
                warningPanel,
                "Toggle capture mode",
                "Toggle capture mode",
                "Press this while watching a replay to hide or restore the UI elements selected in the Playback section.",
                ui.Settings.CaptureModeHotkey,
                delegate(ReplayHotkey value)
            {
                ui.Settings.CaptureModeHotkey = value;
                ui.SaveSettings();
            }));

            parent.Add(CreateKeybindRow(
                ui,
                warningPanel,
                "Screenshot / upload photo",
                "Screenshot / upload photo",
                "While watching a replay, captures the current view and uploads it to phlstats.com/photos (tags players in frame).",
                ui.Settings.ScreenshotHotkey,
                delegate(ReplayHotkey value)
            {
                ui.Settings.ScreenshotHotkey = value;
                ui.SaveSettings();
            }));

            parent.Add(CreateKeybindRow(
                ui,
                warningPanel,
                "Toggle status badge",
                "Toggle status badge",
                "Press this to quickly show or hide the Replay Mod status badge.",
                ui.Settings.ToggleStatusBadgeHotkey,
                delegate(ReplayHotkey value)
            {
                ui.Settings.ToggleStatusBadgeHotkey = value;
                ui.SaveSettings();
            }));

            parent.Add(CreateKeybindRow(
                ui,
                warningPanel,
                "Toggle replay time",
                "Toggle replay time",
                "Press this to quickly show or hide the replay time display while watching a replay.",
                ui.Settings.ToggleReplayTimeHotkey,
                delegate(ReplayHotkey value)
            {
                ui.Settings.ToggleReplayTimeHotkey = value;
                ui.SaveSettings();
            }));
        }

        internal static VisualElement CreateWarningPanel()
        {
            VisualElement panel = new VisualElement();
            panel.style.display = DisplayStyle.None;
            panel.style.backgroundColor = new Color(0.55f, 0.10f, 0.06f, 0.95f);
            panel.style.marginTop = 8f;
            panel.style.marginBottom = 8f;
            panel.style.paddingLeft = 10f;
            panel.style.paddingRight = 10f;
            panel.style.paddingTop = 8f;
            panel.style.paddingBottom = 8f;

            Label label = ReplayUiTools.CreateConfigurationLabel(string.Empty);
            label.name = "PuckReplayModHotkeyWarningLabel";
            label.style.color = Color.white;
            label.style.fontSize = 13f;
            label.style.whiteSpace = WhiteSpace.Normal;
            panel.Add(label);
            return panel;
        }

        /// <summary>
        /// Settings-style row: label | modifier dropdown + 100×32 bind chip.
        /// <paramref name="actionName"/> must match <see cref="GetHotkeyActions"/> for conflict checks.
        /// </summary>
        internal static VisualElement CreateKeybindRow(
            ReplayModUiService ui,
            VisualElement warningPanel,
            string actionName,
            string labelText,
            string tooltip,
            ReplayHotkey currentHotkey,
            Action<ReplayHotkey> onChanged)
        {
            VisualElement row = ReplayUiTools.CreateConfigurationRow();
            ReplayUiTools.AttachHoverTooltip(row, tooltip);
            row.tooltip = tooltip ?? string.Empty;
            row.Add(ReplayUiTools.CreateConfigurationLabel(labelText, tooltip));
            row.Add(CreateHotkeyControls(ui, warningPanel, actionName, tooltip, currentHotkey, onChanged));
            return row;
        }

        /// <summary>
        /// Compact help-overlay row: description | modifier + bind chip (same capture path as Hotkeys tab).
        /// </summary>
        internal static VisualElement CreateHelpKeybindRow(
            ReplayModUiService ui,
            VisualElement warningPanel,
            string actionName,
            string description,
            string tooltip,
            ReplayHotkey currentHotkey,
            Action<ReplayHotkey> onChanged)
        {
            VisualElement row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.minHeight = 36f;
            row.style.marginBottom = 4f;
            row.style.paddingLeft = 8f;
            row.style.paddingRight = 8f;
            row.style.paddingTop = 4f;
            row.style.paddingBottom = 4f;
            row.style.backgroundColor = new Color(61f / 255f, 61f / 255f, 61f / 255f, 1f);
            ReplayUiTools.AttachHoverTooltip(row, tooltip);
            row.tooltip = tooltip ?? string.Empty;

            Label descLabel = new Label(description);
            descLabel.style.flexGrow = 1f;
            descLabel.style.flexShrink = 1f;
            descLabel.style.marginRight = 8f;
            descLabel.style.color = ReplayUiTools.BodyTextColor;
            descLabel.style.fontSize = 12f;
            descLabel.style.unityTextAlign = TextAnchor.MiddleLeft;
            descLabel.style.whiteSpace = WhiteSpace.Normal;
            row.Add(descLabel);

            VisualElement controls = CreateHotkeyControls(ui, warningPanel, actionName, tooltip, currentHotkey, onChanged);
            controls.style.width = StyleKeyword.Auto;
            controls.style.minWidth = StyleKeyword.Auto;
            controls.style.maxWidth = StyleKeyword.None;
            row.Add(controls);
            return row;
        }

        internal static VisualElement CreateHotkeyControls(
            ReplayModUiService ui,
            VisualElement warningPanel,
            string actionName,
            string tooltip,
            ReplayHotkey currentHotkey,
            Action<ReplayHotkey> onChanged)
        {
            ReplayHotkey activeHotkey = currentHotkey != null ? currentHotkey.Clone() : ReplayHotkey.FromKey(KeyCode.None);

            VisualElement controls = new VisualElement();
            controls.style.flexDirection = FlexDirection.Row;
            controls.style.alignItems = Align.Center;
            controls.style.flexShrink = 0f;
            controls.style.width = 248f;
            controls.style.minWidth = 248f;
            controls.style.maxWidth = 248f;

            PopupField<string> modifierDropdown = ReplayUiTools.CreateDropdown(GetModifierChoices(), activeHotkey.FormatModifiers(), delegate(string value) { });
            modifierDropdown.tooltip = "Choose whether this hotkey requires Ctrl, Alt, Shift, or no modifier.";
            modifierDropdown.style.width = 140f;
            modifierDropdown.style.minWidth = 140f;
            modifierDropdown.style.maxWidth = 140f;
            modifierDropdown.style.marginRight = 8f;

            // Guide: bind chips are fixed 100×32; listening label "Press a key…"
            Button keyButton = ReplayUiTools.CreateButton(ReplayHotkey.FormatKey(activeHotkey.Key), null);
            keyButton.tooltip = (tooltip ?? string.Empty) + " Click, then press the primary key. Escape cancels. Click again to cancel.";
            keyButton.style.width = 100f;
            keyButton.style.minWidth = 100f;
            keyButton.style.maxWidth = 100f;
            keyButton.style.height = 32f;
            keyButton.style.minHeight = 32f;
            keyButton.style.maxHeight = 32f;
            keyButton.style.fontSize = 14f;
            keyButton.userData = activeHotkey.Clone();

            Action restoreControls = delegate
            {
                modifierDropdown.SetValueWithoutNotify(activeHotkey.FormatModifiers());
                keyButton.text = ReplayHotkey.FormatKey(activeHotkey.Key);
                keyButton.userData = activeHotkey.Clone();
            };

            Func<ReplayHotkey, bool> tryApply = delegate(ReplayHotkey candidate)
            {
                if (candidate == null || candidate.Key == KeyCode.None)
                {
                    ShowWarning(warningPanel, actionName + " needs a primary key.");
                    restoreControls();
                    return false;
                }

                string conflictName;
                if (FindHotkeyConflict(ui.Settings, actionName, candidate, out conflictName))
                {
                    ShowWarning(warningPanel, actionName + " cannot use " + candidate.Format() + " because " + conflictName + " already uses it.");
                    restoreControls();
                    return false;
                }

                activeHotkey = candidate.Clone();
                HideWarning(warningPanel);
                restoreControls();
                onChanged(activeHotkey.Clone());
                return true;
            };

            modifierDropdown.RegisterValueChangedCallback(delegate(ChangeEvent<string> evt)
            {
                bool ctrl;
                bool alt;
                bool shift;
                ReplayHotkey.TryParseModifierLabel(evt.newValue, out ctrl, out alt, out shift);
                tryApply(activeHotkey.WithModifiers(ctrl, alt, shift));
            });

            keyButton.clicked += delegate
            {
                BeginKeyCapture(keyButton, activeHotkey, tryApply, restoreControls);
            };

            controls.Add(modifierDropdown);
            controls.Add(keyButton);
            return controls;
        }

        private static void BeginKeyCapture(Button button, ReplayHotkey activeHotkey, Func<ReplayHotkey, bool> tryApply, Action restoreControls)
        {
            if (IsListening)
            {
                if (button == listeningButton)
                {
                    CancelListening();
                }

                return;
            }

            IsListening = true;
            listeningButton = button;
            listeningRestore = restoreControls;
            button.text = "Press a key…";
            button.Focus();

            listeningCallback = delegate(KeyDownEvent evt)
            {
                if (evt.keyCode == KeyCode.None)
                {
                    return;
                }

                if (evt.keyCode == KeyCode.Escape)
                {
                    CancelListening();
                    evt.StopPropagation();
                    return;
                }

                ReplayHotkey candidate = activeHotkey.WithKey(evt.keyCode);
                tryApply(candidate);
                ClearListeningState(button);
                evt.StopPropagation();
            };

            button.RegisterCallback(listeningCallback);
        }

        internal static void CancelListening()
        {
            if (!IsListening)
            {
                return;
            }

            Action restore = listeningRestore;
            Button button = listeningButton;
            ClearListeningState(button);
            if (restore != null)
            {
                restore();
            }
        }

        private static void ClearListeningState(Button button)
        {
            if (button != null && listeningCallback != null)
            {
                button.UnregisterCallback(listeningCallback);
            }

            IsListening = false;
            listeningButton = null;
            listeningCallback = null;
            listeningRestore = null;
        }

        private static List<string> GetModifierChoices()
        {
            return new List<string>
            {
                "None",
                "Ctrl",
                "Alt",
                "Shift",
                "Ctrl + Shift",
                "Ctrl + Alt",
                "Alt + Shift",
                "Ctrl + Alt + Shift"
            };
        }

        private static bool FindHotkeyConflict(ReplayModSettings settings, string actionName, ReplayHotkey candidate, out string conflictName)
        {
            conflictName = string.Empty;
            if (settings == null || candidate == null)
            {
                return false;
            }

            List<HotkeyAction> actions = GetHotkeyActions(settings);
            for (int i = 0; i < actions.Count; i++)
            {
                HotkeyAction action = actions[i];
                if (action.Name == actionName || action.Hotkey == null)
                {
                    continue;
                }

                if (candidate.EqualsHotkey(action.Hotkey))
                {
                    conflictName = action.Name;
                    return true;
                }
            }

            return false;
        }

        private static List<HotkeyAction> GetHotkeyActions(ReplayModSettings settings)
        {
            return new List<HotkeyAction>
            {
                new HotkeyAction("Start/stop recording", settings.ManualRecordingHotkey),
                new HotkeyAction("Save instant replay", settings.InstantReplayHotkey),
                new HotkeyAction("Add marker", settings.MarkerHotkey),
                new HotkeyAction("Toggle capture mode", settings.CaptureModeHotkey),
                new HotkeyAction("Screenshot / upload photo", settings.ScreenshotHotkey),
                new HotkeyAction("Toggle status badge", settings.ToggleStatusBadgeHotkey),
                new HotkeyAction("Toggle replay time", settings.ToggleReplayTimeHotkey)
            };
        }

        private static void ShowWarning(VisualElement panel, string message)
        {
            if (panel == null)
            {
                return;
            }

            Label label = panel.Q<Label>("PuckReplayModHotkeyWarningLabel");
            if (label != null)
            {
                label.text = message ?? string.Empty;
            }

            panel.style.display = DisplayStyle.Flex;
        }

        private static void HideWarning(VisualElement panel)
        {
            if (panel != null)
            {
                panel.style.display = DisplayStyle.None;
            }
        }

        private class HotkeyAction
        {
            public HotkeyAction(string name, ReplayHotkey hotkey)
            {
                this.Name = name;
                this.Hotkey = hotkey;
            }

            public string Name;
            public ReplayHotkey Hotkey;
        }
    }
}
