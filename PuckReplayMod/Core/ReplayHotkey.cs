using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace PuckReplayMod
{
    [Serializable]
    public class ReplayHotkey
    {
        public KeyCode Key;
        public bool Ctrl;
        public bool Alt;
        public bool Shift;

        public ReplayHotkey()
        {
            this.Key = KeyCode.None;
        }

        public ReplayHotkey(KeyCode key)
        {
            this.Key = key;
        }

        public ReplayHotkey(KeyCode key, bool ctrl, bool alt, bool shift)
        {
            this.Key = key;
            this.Ctrl = ctrl;
            this.Alt = alt;
            this.Shift = shift;
        }

        public static ReplayHotkey FromKey(KeyCode key)
        {
            return new ReplayHotkey(key);
        }

        public ReplayHotkey Clone()
        {
            return new ReplayHotkey(this.Key, this.Ctrl, this.Alt, this.Shift);
        }

        public ReplayHotkey WithModifiers(bool ctrl, bool alt, bool shift)
        {
            return new ReplayHotkey(this.Key, ctrl, alt, shift);
        }

        public ReplayHotkey WithKey(KeyCode key)
        {
            return new ReplayHotkey(key, this.Ctrl, this.Alt, this.Shift);
        }

        public bool EqualsHotkey(ReplayHotkey other)
        {
            return other != null &&
                this.Key == other.Key &&
                this.Ctrl == other.Ctrl &&
                this.Alt == other.Alt &&
                this.Shift == other.Shift;
        }

        public string Serialize()
        {
            List<string> parts = new List<string>(4);
            if (this.Ctrl)
            {
                parts.Add("Ctrl");
            }

            if (this.Alt)
            {
                parts.Add("Alt");
            }

            if (this.Shift)
            {
                parts.Add("Shift");
            }

            parts.Add(this.Key.ToString());
            return string.Join("+", parts.ToArray());
        }

        public string Format()
        {
            List<string> parts = new List<string>(4);
            if (this.Ctrl)
            {
                parts.Add("Ctrl");
            }

            if (this.Alt)
            {
                parts.Add("Alt");
            }

            if (this.Shift)
            {
                parts.Add("Shift");
            }

            parts.Add(FormatKey(this.Key));
            return string.Join(" + ", parts.ToArray());
        }

        public string FormatModifiers()
        {
            if (this.Ctrl && this.Alt && this.Shift)
            {
                return "Ctrl + Alt + Shift";
            }

            if (this.Ctrl && this.Alt)
            {
                return "Ctrl + Alt";
            }

            if (this.Ctrl && this.Shift)
            {
                return "Ctrl + Shift";
            }

            if (this.Alt && this.Shift)
            {
                return "Alt + Shift";
            }

            if (this.Ctrl)
            {
                return "Ctrl";
            }

            if (this.Alt)
            {
                return "Alt";
            }

            if (this.Shift)
            {
                return "Shift";
            }

            return "None";
        }

        public static ReplayHotkey Parse(string value, ReplayHotkey fallback)
        {
            fallback = fallback != null ? fallback : FromKey(KeyCode.None);
            if (string.IsNullOrEmpty(value))
            {
                return fallback.Clone();
            }

            bool ctrl = false;
            bool alt = false;
            bool shift = false;
            KeyCode key = KeyCode.None;
            string[] parts = value.Split(new[] { '+' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string part = NormalizeToken(parts[i]);
                if (part == "ctrl" || part == "control")
                {
                    ctrl = true;
                    continue;
                }

                if (part == "alt")
                {
                    alt = true;
                    continue;
                }

                if (part == "shift")
                {
                    shift = true;
                    continue;
                }

                KeyCode parsed;
                if (TryParseKey(part, out parsed))
                {
                    key = parsed;
                }
            }

            if (key == KeyCode.None)
            {
                return fallback.Clone();
            }

            return new ReplayHotkey(key, ctrl, alt, shift);
        }

        public static bool TryParseModifierLabel(string value, out bool ctrl, out bool alt, out bool shift)
        {
            ctrl = false;
            alt = false;
            shift = false;
            value = value ?? "None";
            string[] parts = value.Split(new[] { '+' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string part = NormalizeToken(parts[i]);
                if (part == "none")
                {
                    continue;
                }

                if (part == "ctrl" || part == "control")
                {
                    ctrl = true;
                    continue;
                }

                if (part == "alt")
                {
                    alt = true;
                    continue;
                }

                if (part == "shift")
                {
                    shift = true;
                }
            }

            return true;
        }

        public static string FormatKey(KeyCode keyCode)
        {
            switch (keyCode)
            {
                case KeyCode.LeftAlt:
                case KeyCode.RightAlt:
                    return "Alt";
                case KeyCode.LeftControl:
                    return "Left Ctrl";
                case KeyCode.RightControl:
                    return "Right Ctrl";
                case KeyCode.LeftShift:
                    return "Left Shift";
                case KeyCode.RightShift:
                    return "Right Shift";
                case KeyCode.Return:
                    return "Enter";
                case KeyCode.Print:
                case KeyCode.SysReq:
                    return "Print Screen";
                default:
                    return keyCode.ToString();
            }
        }

        private static bool TryParseKey(string value, out KeyCode keyCode)
        {
            keyCode = KeyCode.None;
            if (string.IsNullOrEmpty(value))
            {
                return false;
            }

            if (value == "ctrl")
            {
                value = "leftcontrol";
            }
            else if (value == "control")
            {
                value = "leftcontrol";
            }
            else if (value == "alt")
            {
                value = "leftalt";
            }
            else if (value == "shift")
            {
                value = "leftshift";
            }
            else if (value == "enter")
            {
                value = "return";
            }
            else if (value == "printscreen" || value == "prtscn" || value == "prntscrn" || value == "sysreq")
            {
                keyCode = KeyCode.Print;
                return true;
            }

            return Enum.TryParse(value, true, out keyCode);
        }

        private static string NormalizeToken(string value)
        {
            return (value ?? string.Empty)
                .Trim()
                .Replace(" ", string.Empty)
                .Replace("_", string.Empty)
                .ToLowerInvariant();
        }
    }

    internal static class ReplayHotkeyInput
    {
        public static bool WasPressedThisFrame(ReplayHotkey hotkey)
        {
            return IsMatched(hotkey, true);
        }

        public static bool IsHeld(ReplayHotkey hotkey)
        {
            return IsMatched(hotkey, false);
        }

        private static bool IsMatched(ReplayHotkey hotkey, bool requirePressedThisFrame)
        {
            if (hotkey == null || hotkey.Key == KeyCode.None)
            {
                return false;
            }

            Keyboard keyboard = Keyboard.current;
            if (keyboard == null)
            {
                return false;
            }

            Key key;
            if (!TryConvertKey(hotkey.Key, out key))
            {
                return false;
            }

            bool keyMatched;
            if (hotkey.Key == KeyCode.LeftAlt || hotkey.Key == KeyCode.RightAlt)
            {
                // Treat either Alt key as the capture-mode bind when Alt is the primary key.
                bool leftMatched = keyboard.leftAltKey != null &&
                    (requirePressedThisFrame ? keyboard.leftAltKey.wasPressedThisFrame : keyboard.leftAltKey.isPressed);
                bool rightMatched = keyboard.rightAltKey != null &&
                    (requirePressedThisFrame ? keyboard.rightAltKey.wasPressedThisFrame : keyboard.rightAltKey.isPressed);
                keyMatched = leftMatched || rightMatched;
            }
            else
            {
                KeyControl control = keyboard[key];
                if (control == null)
                {
                    return false;
                }

                keyMatched = requirePressedThisFrame ? control.wasPressedThisFrame : control.isPressed;
            }

            return keyMatched && AreModifiersMatched(keyboard, hotkey);
        }

        private static bool AreModifiersMatched(Keyboard keyboard, ReplayHotkey hotkey)
        {
            bool ctrl = IsModifierHeld(keyboard.leftCtrlKey, keyboard.rightCtrlKey, hotkey.Key, KeyCode.LeftControl, KeyCode.RightControl);
            bool alt = IsModifierHeld(keyboard.leftAltKey, keyboard.rightAltKey, hotkey.Key, KeyCode.LeftAlt, KeyCode.RightAlt);
            bool shift = IsModifierHeld(keyboard.leftShiftKey, keyboard.rightShiftKey, hotkey.Key, KeyCode.LeftShift, KeyCode.RightShift);
            return ctrl == hotkey.Ctrl && alt == hotkey.Alt && shift == hotkey.Shift;
        }

        private static bool IsModifierHeld(KeyControl left, KeyControl right, KeyCode primaryKey, KeyCode leftKey, KeyCode rightKey)
        {
            bool leftHeld = left != null && left.isPressed;
            bool rightHeld = right != null && right.isPressed;
            if (primaryKey == leftKey)
            {
                leftHeld = false;
            }
            else if (primaryKey == rightKey)
            {
                rightHeld = false;
            }

            return leftHeld || rightHeld;
        }

        private static bool TryConvertKey(KeyCode keyCode, out Key key)
        {
            string keyName = keyCode.ToString();
            if (keyName.StartsWith("Alpha", StringComparison.Ordinal))
            {
                keyName = "Digit" + keyName.Substring("Alpha".Length);
            }
            else if (keyName.StartsWith("Keypad", StringComparison.Ordinal))
            {
                keyName = "Numpad" + keyName.Substring("Keypad".Length);
            }
            else if (keyName.EndsWith("Control", StringComparison.Ordinal))
            {
                keyName = keyName.Substring(0, keyName.Length - "Control".Length) + "Ctrl";
            }
            else if (keyName == "Return")
            {
                keyName = "Enter";
            }
            else if (keyName == "Print" || keyName == "PrintScreen" || keyName == "SysReq")
            {
                key = Key.PrintScreen;
                return true;
            }

            if (Enum.TryParse(keyName, true, out key))
            {
                return key != Key.None;
            }

            return false;
        }
    }
}
