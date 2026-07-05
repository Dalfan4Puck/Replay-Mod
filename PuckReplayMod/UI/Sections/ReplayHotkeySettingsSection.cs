using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace PuckReplayMod
{
    internal static class ReplayHotkeySettingsSection
    {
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
                "Press this while recording to mark an important moment for later playback/editor tools.",
                ui.Settings.MarkerHotkey,
                delegate(ReplayHotkey value)
            {
                ui.Settings.MarkerHotkey = value;
                ui.SaveSettings();
            }));

            parent.Add(ReplayUiTools.CreateSeparator());
            parent.Add(ReplayUiTools.CreateHeader("Playback Controls"));

            parent.Add(CreateKeybindRow(
                ui,
                warningPanel,
                "Playback controls focus",
                "While watching a replay, this switches the mouse between camera look and clicking playback controls. Movement keys still move the observer.",
                ui.Settings.PlaybackUiInputHotkey,
                delegate(ReplayHotkey value)
            {
                ui.Settings.PlaybackUiInputHotkey = value;
                ui.SaveSettings();
            }));

            parent.Add(ReplayUiTools.CreateDropdownRow(
                "UI input behavior",
                "Toggle keeps controls active until you press the key again. Hold only activates controls while the key is held.",
                FormatPlaybackUiInputMode(ui.Settings.PlaybackUiInputMode),
                GetPlaybackUiInputModeChoices(),
                delegate(string value)
            {
                ui.Settings.PlaybackUiInputMode = ParsePlaybackUiInputMode(value);
                ui.SaveSettings();
            }));

            parent.Add(ReplayUiTools.CreateSeparator());
            parent.Add(ReplayUiTools.CreateHeader("Display"));

            parent.Add(CreateKeybindRow(
                ui,
                warningPanel,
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
                "Press this to quickly show or hide the replay time display while watching a replay.",
                ui.Settings.ToggleReplayTimeHotkey,
                delegate(ReplayHotkey value)
            {
                ui.Settings.ToggleReplayTimeHotkey = value;
                ui.SaveSettings();
            }));
        }

        private static VisualElement CreateKeybindRow(
            ReplayModUiService ui,
            VisualElement warningPanel,
            string labelText,
            string tooltip,
            ReplayHotkey currentHotkey,
            Action<ReplayHotkey> onChanged)
        {
            ReplayHotkey activeHotkey = currentHotkey != null ? currentHotkey.Clone() : ReplayHotkey.FromKey(KeyCode.None);
            VisualElement row = ReplayUiTools.CreateConfigurationRow();
            ReplayUiTools.AttachHoverTooltip(row, tooltip);
            row.tooltip = tooltip ?? string.Empty;
            row.Add(ReplayUiTools.CreateConfigurationLabel(labelText, tooltip));

            VisualElement controls = new VisualElement();
            controls.style.flexDirection = FlexDirection.Row;
            controls.style.alignItems = Align.Center;
            controls.style.width = 308f;
            controls.style.minWidth = 308f;
            controls.style.maxWidth = 308f;

            PopupField<string> modifierDropdown = ReplayUiTools.CreateDropdown(GetModifierChoices(), activeHotkey.FormatModifiers(), delegate(string value) { });
            modifierDropdown.tooltip = "Choose whether this hotkey requires Ctrl, Alt, Shift, or no modifier.";
            modifierDropdown.style.width = 138f;
            modifierDropdown.style.minWidth = 138f;
            modifierDropdown.style.maxWidth = 138f;
            modifierDropdown.style.marginRight = 8f;

            Button keyButton = ReplayUiTools.CreateButton(ReplayHotkey.FormatKey(activeHotkey.Key), null);
            keyButton.tooltip = (tooltip ?? string.Empty) + " Click, then press the primary key. Use the modifier dropdown for Ctrl, Alt, or Shift.";
            keyButton.style.width = 162f;
            keyButton.style.minWidth = 162f;
            keyButton.style.maxWidth = 162f;
            keyButton.style.height = 32f;
            keyButton.style.minHeight = 32f;
            keyButton.style.maxHeight = 32f;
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
                    ShowWarning(warningPanel, labelText + " needs a primary key.");
                    restoreControls();
                    return false;
                }

                string conflictName;
                if (FindHotkeyConflict(ui.Settings, labelText, candidate, out conflictName))
                {
                    ShowWarning(warningPanel, labelText + " cannot use " + candidate.Format() + " because " + conflictName + " already uses it.");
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
            row.Add(controls);
            return row;
        }

        private static void BeginKeyCapture(Button button, ReplayHotkey activeHotkey, Func<ReplayHotkey, bool> tryApply, Action restoreControls)
        {
            button.text = "Press key...";
            button.Focus();

            EventCallback<KeyDownEvent> callback = null;
            callback = delegate(KeyDownEvent evt)
            {
                if (evt.keyCode == KeyCode.None)
                {
                    return;
                }

                if (evt.keyCode == KeyCode.Escape)
                {
                    restoreControls();
                    button.UnregisterCallback(callback);
                    evt.StopPropagation();
                    return;
                }

                ReplayHotkey candidate = activeHotkey.WithKey(evt.keyCode);
                tryApply(candidate);
                button.UnregisterCallback(callback);
                evt.StopPropagation();
            };

            button.RegisterCallback(callback);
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
                new HotkeyAction("Playback controls focus", settings.PlaybackUiInputHotkey),
                new HotkeyAction("Toggle capture mode", settings.CaptureModeHotkey),
                new HotkeyAction("Toggle status badge", settings.ToggleStatusBadgeHotkey),
                new HotkeyAction("Toggle replay time", settings.ToggleReplayTimeHotkey)
            };
        }

        private static VisualElement CreateWarningPanel()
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

        private static List<string> GetPlaybackUiInputModeChoices()
        {
            return new List<string>
            {
                "Toggle",
                "Hold"
            };
        }

        private static string FormatPlaybackUiInputMode(ReplayPlaybackUiInputMode mode)
        {
            return mode == ReplayPlaybackUiInputMode.Hold ? "Hold" : "Toggle";
        }

        private static ReplayPlaybackUiInputMode ParsePlaybackUiInputMode(string value)
        {
            return string.Equals(value, "Hold", StringComparison.OrdinalIgnoreCase) ? ReplayPlaybackUiInputMode.Hold : ReplayPlaybackUiInputMode.Toggle;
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
