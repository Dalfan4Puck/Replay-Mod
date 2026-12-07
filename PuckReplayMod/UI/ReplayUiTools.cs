using System;
using System.Collections.Generic;
using System.IO;
using Unity.VectorGraphics;
using UnityEngine;
using UnityEngine.UIElements;

namespace PuckReplayMod
{
    internal static class ReplayUiTools
    {
        public static readonly Color PanelColor = new Color(0.196f, 0.196f, 0.196f, 0.98f);
        public static readonly Color HeaderColor = new Color(0.14f, 0.14f, 0.14f, 1f);
        public static readonly Color ControlColor = new Color(0.25f, 0.25f, 0.25f, 1f);
        public static readonly Color FieldColor = new Color(0.15f, 0.15f, 0.15f, 1f);
        public static readonly Color BodyTextColor = new Color(0.82f, 0.86f, 0.9f, 1f);
        public static readonly Color MutedTextColor = new Color(0.68f, 0.72f, 0.76f, 1f);
        public static readonly Color RowBgColor = new Color(61f / 255f, 61f / 255f, 61f / 255f, 1f);
        public static readonly Color ButtonBgColor = new Color(57f / 255f, 57f / 255f, 57f / 255f, 1f);
        public static readonly Color PrimaryTextColor = new Color(0.93f, 0.93f, 0.93f, 1f);
        public const float LibraryControlHeight = 32f;
        public const float LibraryRowTitleFontSize = 14f;
        public const float LibraryRowMetaFontSize = 11f;
        public const float InlineTeamLogoSize = 24f;
        public const float DropdownTeamLogoSize = 18f;
        private const string SvgResourcePrefix = "PuckReplayMod.Assets.";
        private static readonly Dictionary<string, VectorImage> SvgIconCache = new Dictionary<string, VectorImage>();
        private static readonly Dictionary<string, Texture2D> PngIconCache = new Dictionary<string, Texture2D>();
        private static Label activeTooltipLabel;
        private static VisualElement activeTooltipRoot;

        public static VisualElement CreateConfigurationRow()
        {
            VisualElement row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.justifyContent = Justify.SpaceBetween;
            row.style.marginTop = 5f;
            row.style.marginBottom = 5f;
            row.style.minHeight = 32f;
            row.style.overflow = Overflow.Visible;
            return row;
        }

        public static void AttachHoverTooltip(VisualElement target, string tooltip)
        {
            if (target == null || string.IsNullOrEmpty(tooltip))
            {
                return;
            }

            target.tooltip = tooltip;
            target.style.position = Position.Relative;
            target.style.overflow = Overflow.Visible;

            target.RegisterCallback<MouseEnterEvent>(delegate
            {
                ShowHoverTooltip(target, tooltip);
            });
            target.RegisterCallback<MouseLeaveEvent>(delegate
            {
                HideHoverTooltip();
            });
        }

        private static void ShowHoverTooltip(VisualElement target, string tooltip)
        {
            if (target == null || target.panel == null || string.IsNullOrEmpty(tooltip))
            {
                return;
            }

            VisualElement root = target.panel.visualTree;
            if (root == null)
            {
                return;
            }

            if (activeTooltipLabel == null || activeTooltipRoot != root)
            {
                activeTooltipLabel = CreateHoverTooltipLabel();
                activeTooltipRoot = root;
                root.Add(activeTooltipLabel);
            }
            else if (activeTooltipLabel.parent == null)
            {
                root.Add(activeTooltipLabel);
            }

            activeTooltipLabel.text = tooltip;
            activeTooltipLabel.style.display = DisplayStyle.Flex;
            activeTooltipLabel.BringToFront();
            PositionHoverTooltip(target, root, activeTooltipLabel);
            activeTooltipLabel.schedule.Execute((Action)delegate
            {
                PositionHoverTooltip(target, root, activeTooltipLabel);
                activeTooltipLabel.BringToFront();
            }).ExecuteLater(1L);
        }

        private static void HideHoverTooltip()
        {
            if (activeTooltipLabel != null)
            {
                activeTooltipLabel.style.display = DisplayStyle.None;
            }
        }

        public static void ClearHoverTooltip()
        {
            HideHoverTooltip();
            if (activeTooltipLabel != null && activeTooltipLabel.parent != null)
            {
                activeTooltipLabel.parent.Remove(activeTooltipLabel);
            }

            activeTooltipLabel = null;
            activeTooltipRoot = null;
        }

        private static Label CreateHoverTooltipLabel()
        {
            Label tooltipLabel = new Label();
            tooltipLabel.pickingMode = PickingMode.Ignore;
            tooltipLabel.style.display = DisplayStyle.None;
            tooltipLabel.style.position = Position.Absolute;
            tooltipLabel.style.width = 560f;
            tooltipLabel.style.maxWidth = 560f;
            tooltipLabel.style.backgroundColor = new StyleColor(new Color(0.06f, 0.06f, 0.06f, 1f));
            tooltipLabel.style.color = Color.white;
            tooltipLabel.style.fontSize = 14f;
            tooltipLabel.style.whiteSpace = WhiteSpace.Normal;
            tooltipLabel.style.paddingLeft = 10f;
            tooltipLabel.style.paddingRight = 10f;
            tooltipLabel.style.paddingTop = 8f;
            tooltipLabel.style.paddingBottom = 8f;
            tooltipLabel.style.borderTopColor = new StyleColor(new Color(0.6f, 0.6f, 0.6f, 1f));
            tooltipLabel.style.borderBottomColor = new StyleColor(new Color(0.6f, 0.6f, 0.6f, 1f));
            tooltipLabel.style.borderLeftColor = new StyleColor(new Color(0.6f, 0.6f, 0.6f, 1f));
            tooltipLabel.style.borderRightColor = new StyleColor(new Color(0.6f, 0.6f, 0.6f, 1f));
            tooltipLabel.style.borderTopWidth = 1f;
            tooltipLabel.style.borderBottomWidth = 1f;
            tooltipLabel.style.borderLeftWidth = 1f;
            tooltipLabel.style.borderRightWidth = 1f;
            return tooltipLabel;
        }

        private static void PositionHoverTooltip(VisualElement target, VisualElement root, VisualElement tooltipLabel)
        {
            if (target == null || root == null || tooltipLabel == null)
            {
                return;
            }

            Rect targetRect = target.worldBound;
            Rect rootRect = root.worldBound;
            float width = tooltipLabel.resolvedStyle.width > 0f ? tooltipLabel.resolvedStyle.width : 560f;
            float height = tooltipLabel.resolvedStyle.height > 0f ? tooltipLabel.resolvedStyle.height : 54f;
            float left = Mathf.Clamp(targetRect.x - rootRect.x, 8f, Mathf.Max(8f, rootRect.width - width - 8f));
            float top = targetRect.yMax - rootRect.y + 4f;
            if (top + height > rootRect.height - 8f)
            {
                top = Mathf.Max(8f, targetRect.y - rootRect.y - height - 4f);
            }

            tooltipLabel.style.left = left;
            tooltipLabel.style.top = top;
        }

        public static Label CreateConfigurationLabel(string text)
        {
            return CreateConfigurationLabel(text, null);
        }

        public static Label CreateConfigurationLabel(string text, string tooltip)
        {
            Label label = new Label(text);
            label.style.fontSize = 15f;
            label.style.color = BodyTextColor;
            label.style.whiteSpace = WhiteSpace.Normal;
            label.style.flexGrow = 1f;
            if (!string.IsNullOrEmpty(tooltip))
            {
                label.tooltip = tooltip;
            }

            return label;
        }

        public static Label CreateSectionTitle(string text)
        {
            Label label = new Label(text);
            label.style.fontSize = 24f;
            label.style.color = Color.white;
            label.style.unityFontStyleAndWeight = FontStyle.Bold;
            label.style.marginBottom = 8f;
            return label;
        }

        public static Label CreateHeader(string text)
        {
            Label label = new Label("<b>" + text + "</b>");
            label.style.fontSize = 18f;
            label.style.color = Color.white;
            label.style.marginTop = 10f;
            label.style.marginBottom = 6f;
            return label;
        }

        public static Label CreateNote(string text)
        {
            Label label = CreateConfigurationLabel(text);
            label.style.fontSize = 13f;
            label.style.color = MutedTextColor;
            label.style.marginBottom = 8f;
            return label;
        }

        public static Label CreateLibraryRowTitleLabel(string text)
        {
            Label label = new Label(text ?? string.Empty);
            label.style.fontSize = LibraryRowTitleFontSize;
            label.style.color = PrimaryTextColor;
            label.style.unityFontStyleAndWeight = FontStyle.Bold;
            label.style.whiteSpace = WhiteSpace.NoWrap;
            label.style.flexShrink = 0f;
            return label;
        }

        public static Label CreateLibraryRowMetaLabel(string text)
        {
            Label label = new Label(text ?? string.Empty);
            label.style.fontSize = LibraryRowMetaFontSize;
            label.style.color = MutedTextColor;
            label.style.whiteSpace = WhiteSpace.NoWrap;
            label.style.textOverflow = TextOverflow.Ellipsis;
            label.style.overflow = Overflow.Hidden;
            return label;
        }

        public static VisualElement CreateInlineTeamLogo(PhlTeamLogoCache cache, string url, string abbrev, float size)
        {
            VisualElement icon = new VisualElement();
            icon.pickingMode = PickingMode.Ignore;
            icon.style.width = size;
            icon.style.height = size;
            icon.style.flexShrink = 0f;
            icon.style.backgroundSize = new BackgroundSize(BackgroundSizeType.Contain);
            icon.style.backgroundRepeat = new BackgroundRepeat(Repeat.NoRepeat, Repeat.NoRepeat);
            icon.style.backgroundPositionX = new BackgroundPosition(BackgroundPositionKeyword.Center);
            icon.style.backgroundPositionY = new BackgroundPosition(BackgroundPositionKeyword.Center);
            if (!string.IsNullOrEmpty(abbrev))
            {
                icon.tooltip = abbrev;
            }

            if (cache != null)
            {
                cache.Bind(icon, url);
            }

            return icon;
        }

        public static void ApplyPhlTeamFilterDropdownLogo(
            PopupField<string> dropdown,
            PhlTeamLogoCache cache,
            Dictionary<string, string> logoMap,
            string team,
            string logoElementName,
            float logoSize,
            float logoMarginLeft,
            float logoMarginRight,
            float textPaddingLeft)
        {
            if (dropdown == null)
            {
                return;
            }

            VisualElement input = dropdown.Q<VisualElement>(null, "unity-base-popup-field__input");
            if (input == null)
            {
                return;
            }

            VisualElement existing = input.Q(logoElementName);
            if (existing != null)
            {
                existing.RemoveFromHierarchy();
            }

            VisualElement textElement = input.Q<VisualElement>(null, "unity-base-popup-field__text");
            if (textElement != null)
            {
                textElement.style.paddingLeft = 12f;
            }

            if (cache == null || logoMap == null || string.IsNullOrEmpty(team) ||
                string.Equals(team, "All", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            string url;
            if (!logoMap.TryGetValue(team, out url) || string.IsNullOrEmpty(url))
            {
                return;
            }

            VisualElement logo = CreateInlineTeamLogo(cache, url, team, logoSize);
            logo.name = logoElementName;
            logo.style.marginLeft = logoMarginLeft;
            logo.style.marginRight = logoMarginRight;
            input.Insert(0, logo);

            if (textElement != null)
            {
                textElement.style.paddingLeft = textPaddingLeft;
            }
        }

        public static void ApplyPhlTeamFilterDropdownPopoverLogos(
            PopupField<string> dropdown,
            PhlTeamLogoCache cache,
            Dictionary<string, string> logoMap)
        {
            if (dropdown == null || cache == null || logoMap == null)
            {
                return;
            }

            IPanel panel = dropdown.panel;
            VisualElement visualTree = panel != null ? panel.visualTree : null;
            if (visualTree == null)
            {
                return;
            }

            VisualElement popup = visualTree.Q<VisualElement>(null, "unity-base-dropdown");
            if (popup == null)
            {
                return;
            }

            foreach (VisualElement item in popup.Query<VisualElement>(null, "unity-base-dropdown__item").Build())
            {
                Label label = item.Q<Label>(null, "unity-base-dropdown__label");
                if (label == null || item.Q("PuckReplayModPhlFilterItemLogo") != null)
                {
                    continue;
                }

                string team = label.text;
                item.style.flexDirection = FlexDirection.Row;
                item.style.alignItems = Align.Center;
                if (string.IsNullOrEmpty(team) || string.Equals(team, "All", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string url;
                if (!logoMap.TryGetValue(team, out url) || string.IsNullOrEmpty(url))
                {
                    continue;
                }

                VisualElement logo = CreateInlineTeamLogo(cache, url, team, DropdownTeamLogoSize);
                logo.name = "PuckReplayModPhlFilterItemLogo";
                logo.style.marginLeft = 8f;
                logo.style.marginRight = 6f;
                item.Insert(0, logo);
                label.style.paddingLeft = 4f;
            }
        }

        public static VisualElement CreateSeparator()
        {
            VisualElement separator = new VisualElement();
            separator.style.height = 1f;
            separator.style.backgroundColor = new Color(0.38f, 0.38f, 0.38f, 1f);
            separator.style.marginTop = 14f;
            separator.style.marginBottom = 14f;
            return separator;
        }

        public static Button CreateButton(string text, Action onClick)
        {
            Button button = new Button(onClick)
            {
                text = text
            };
            StyleConfigButton(button);
            return button;
        }

        public static VisualElement CreateSvgIcon(string fileName, float size, Color color)
        {
            VisualElement icon = new VisualElement();
            icon.pickingMode = PickingMode.Ignore;
            icon.style.width = size;
            icon.style.height = size;
            icon.style.backgroundSize = new BackgroundSize(BackgroundSizeType.Contain);
            SetSvgIconColor(icon, color);

            VectorImage image = LoadSvgIcon(fileName);
            if (image != null)
            {
                icon.style.backgroundImage = new StyleBackground(image);
            }

            return icon;
        }

        public static void SetSvgIconColor(VisualElement icon, Color color)
        {
            if (icon == null)
            {
                return;
            }

            icon.style.unityBackgroundImageTintColor = color;
        }

        public static Button CreateSidebarButton(string text, Action onClick)
        {
            Button button = new Button(onClick)
            {
                text = text
            };
            button.style.height = 48f;
            button.style.minHeight = 48f;
            button.style.maxHeight = 48f;
            button.style.width = new StyleLength(new Length(100f, LengthUnit.Percent));
            button.style.unityTextAlign = TextAnchor.MiddleLeft;
            button.style.paddingLeft = 15f;
            StyleConfigButton(button);
            button.style.fontSize = 17f;
            return button;
        }

        public static void SetSidebarButtonSelected(Button button, bool selected)
        {
            if (button == null)
            {
                return;
            }

            button.userData = selected;
            button.style.backgroundColor = selected ? new StyleColor(new Color(0.7f, 0.7f, 0.7f, 1f)) : new StyleColor(ControlColor);
            button.style.color = selected ? Color.black : Color.white;
        }

        public static void StyleConfigButton(Button button)
        {
            StripDefaultButtonChrome(button);
            button.style.backgroundColor = new StyleColor(ControlColor);
            button.style.color = Color.white;
            button.style.unityTextAlign = TextAnchor.MiddleCenter;
            button.style.fontSize = 15f;
            button.style.paddingTop = 7f;
            button.style.paddingBottom = 7f;
            button.style.paddingLeft = 14f;
            button.style.paddingRight = 14f;
            button.style.borderTopWidth = 0f;
            button.style.borderBottomWidth = 0f;
            button.style.borderLeftWidth = 0f;
            button.style.borderRightWidth = 0f;
            AddHoverEffectsForButton(button);
        }

        /// <summary>
        /// Unity's default Button 9-slice reads as a black smudge on dark panels.
        /// </summary>
        public static void StripDefaultButtonChrome(Button button)
        {
            if (button == null)
            {
                return;
            }

            button.style.backgroundImage = StyleKeyword.None;
            button.style.overflow = Overflow.Hidden;
            button.style.borderTopWidth = 0f;
            button.style.borderBottomWidth = 0f;
            button.style.borderLeftWidth = 0f;
            button.style.borderRightWidth = 0f;
            button.style.borderTopLeftRadius = 2f;
            button.style.borderTopRightRadius = 2f;
            button.style.borderBottomLeftRadius = 2f;
            button.style.borderBottomRightRadius = 2f;
        }

        public static void AddHoverEffectsForButton(Button button)
        {
            button.RegisterCallback<MouseEnterEvent>(delegate
            {
                button.style.backgroundColor = Color.white;
                button.style.color = Color.black;
            });
            button.RegisterCallback<MouseLeaveEvent>(delegate
            {
                bool selected = button.userData is bool && (bool)button.userData;
                button.style.backgroundColor = selected ? new StyleColor(new Color(0.7f, 0.7f, 0.7f, 1f)) : new StyleColor(ControlColor);
                button.style.color = selected ? Color.black : Color.white;
            });
        }

        public static VisualElement CreatePngIcon(string fileName, float size)
        {
            VisualElement icon = new VisualElement();
            icon.pickingMode = PickingMode.Ignore;
            icon.style.width = size;
            icon.style.height = size;
            icon.style.flexShrink = 0f;
            icon.style.backgroundSize = new BackgroundSize(BackgroundSizeType.Contain);
            icon.style.unityBackgroundScaleMode = ScaleMode.ScaleToFit;

            Texture2D texture = LoadPngIcon(fileName);
            if (texture != null)
            {
                icon.style.backgroundImage = new StyleBackground(texture);
            }

            return icon;
        }

        public static Texture2D LoadPngIcon(string fileName)
        {
            if (string.IsNullOrEmpty(fileName))
            {
                return null;
            }

            Texture2D cached;
            if (PngIconCache.TryGetValue(fileName, out cached))
            {
                return cached;
            }

            string resourceName = SvgResourcePrefix + fileName;
            try
            {
                using (Stream stream = typeof(ReplayUiTools).Assembly.GetManifestResourceStream(resourceName))
                {
                    if (stream == null)
                    {
                        ReplayModLog.Warning("PNG icon resource not found: " + resourceName);
                        PngIconCache[fileName] = null;
                        return null;
                    }

                    byte[] bytes = new byte[stream.Length];
                    int offset = 0;
                    while (offset < bytes.Length)
                    {
                        int read = stream.Read(bytes, offset, bytes.Length - offset);
                        if (read <= 0)
                        {
                            break;
                        }

                        offset += read;
                    }

                    Texture2D texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    if (!texture.LoadImage(bytes))
                    {
                        UnityEngine.Object.Destroy(texture);
                        PngIconCache[fileName] = null;
                        return null;
                    }

                    texture.wrapMode = TextureWrapMode.Clamp;
                    texture.filterMode = FilterMode.Bilinear;
                    PngIconCache[fileName] = texture;
                    return texture;
                }
            }
            catch (Exception exception)
            {
                ReplayModLog.Warning("Failed to load PNG icon " + fileName + ": " + exception.Message);
                PngIconCache[fileName] = null;
                return null;
            }
        }

        private static VectorImage LoadSvgIcon(string fileName)
        {
            if (string.IsNullOrEmpty(fileName))
            {
                return null;
            }

            VectorImage cached;
            if (SvgIconCache.TryGetValue(fileName, out cached))
            {
                return cached;
            }

            string resourceName = SvgResourcePrefix + fileName;
            try
            {
                using (Stream stream = typeof(ReplayUiTools).Assembly.GetManifestResourceStream(resourceName))
                {
                    if (stream == null)
                    {
                        ReplayModLog.Warning("SVG icon resource not found: " + resourceName);
                        SvgIconCache[fileName] = null;
                        return null;
                    }

                    using (StreamReader reader = new StreamReader(stream))
                    {
                        SVGParser.SceneInfo sceneInfo = SVGParser.ImportSVG(reader, 1f, 1f, 0, 0, false);
                        VectorImage image = VectorUtils.BuildVectorImage(sceneInfo);
                        SvgIconCache[fileName] = image;
                        return image;
                    }
                }
            }
            catch (Exception exception)
            {
                ReplayModLog.Warning("Failed to load SVG icon " + fileName + ": " + exception.Message);
                SvgIconCache[fileName] = null;
                return null;
            }
        }

        public static Toggle CreateToggle(bool value, Action<bool> onChanged)
        {
            Toggle toggle = new Toggle();
            toggle.value = value;
            StyleToggle(toggle);
            toggle.RegisterValueChangedCallback(delegate(ChangeEvent<bool> evt)
            {
                onChanged(evt.newValue);
            });
            return toggle;
        }

        public static PopupField<string> CreateDropdown(List<string> choices, string value, Action<string> onChanged)
        {
            return CreateDropdown(choices, value, onChanged, null, null);
        }

        public static PopupField<string> CreateDropdown(
            List<string> choices,
            string value,
            Action<string> onChanged,
            Func<string, string> formatSelectedValue,
            Func<string, string> formatListItem)
        {
            string initial = choices != null && choices.Count > 0
                ? (choices.Contains(value) ? value : choices[0])
                : (value ?? string.Empty);
            PopupField<string> dropdown = new PopupField<string>(
                choices ?? new List<string> { initial },
                initial,
                formatSelectedValue,
                formatListItem);
            dropdown.style.width = 210f;
            dropdown.style.minWidth = 210f;
            dropdown.style.maxWidth = 210f;
            dropdown.style.fontSize = 14f;
            dropdown.style.height = 32f;
            dropdown.style.minHeight = 32f;
            dropdown.style.maxHeight = 32f;
            dropdown.style.overflow = Overflow.Hidden;
            dropdown.style.backgroundColor = new StyleColor(FieldColor);
            dropdown.style.color = Color.white;
            dropdown.style.paddingLeft = 0f;
            dropdown.style.paddingRight = 0f;
            dropdown.style.paddingTop = 0f;
            dropdown.style.paddingBottom = 0f;
            dropdown.RegisterValueChangedCallback(delegate(ChangeEvent<string> evt)
            {
                if (onChanged != null)
                {
                    onChanged(evt.newValue);
                }
            });
            StyleDropdown(dropdown);
            return dropdown;
        }

        internal static void ApplyDropdownStyle(VisualElement dropdown)
        {
            StyleDropdown(dropdown);
        }

        public static IntegerField CreateIntegerField(int value, Action<int> onChanged)
        {
            IntegerField field = new IntegerField();
            field.value = value;
            field.style.width = 210f;
            field.style.minWidth = 210f;
            field.style.maxWidth = 210f;
            field.RegisterValueChangedCallback(delegate(ChangeEvent<int> evt)
            {
                onChanged(evt.newValue);
            });
            StyleTextField(field);
            return field;
        }

        public static FloatField CreateFloatField(float value, Action<float> onChanged)
        {
            FloatField field = new FloatField();
            field.value = value;
            field.style.width = 210f;
            field.style.minWidth = 210f;
            field.style.maxWidth = 210f;
            field.RegisterValueChangedCallback(delegate(ChangeEvent<float> evt)
            {
                onChanged(evt.newValue);
            });
            StyleTextField(field);
            return field;
        }

        public static VisualElement CreateToggleRow(string labelText, bool value, Action<bool> onChanged)
        {
            return CreateToggleRow(labelText, null, value, onChanged);
        }

        public static VisualElement CreateToggleRow(string labelText, string tooltip, bool value, Action<bool> onChanged)
        {
            VisualElement row = CreateConfigurationRow();
            AttachHoverTooltip(row, tooltip);
            row.Add(CreateConfigurationLabel(labelText, tooltip));
            row.Add(CreateToggle(value, onChanged));
            return row;
        }

        public static VisualElement CreateDropdownRow(string labelText, string value, List<string> choices, Action<string> onChanged)
        {
            return CreateDropdownRow(labelText, null, value, choices, onChanged);
        }

        public static VisualElement CreateDropdownRow(string labelText, string tooltip, string value, List<string> choices, Action<string> onChanged)
        {
            VisualElement row = CreateConfigurationRow();
            AttachHoverTooltip(row, tooltip);
            row.Add(CreateConfigurationLabel(labelText, tooltip));
            PopupField<string> dropdown = CreateDropdown(choices, value, onChanged);
            dropdown.tooltip = tooltip ?? string.Empty;
            row.Add(dropdown);
            return row;
        }

        public static VisualElement CreateIntegerRow(string labelText, int value, Action<int> onChanged)
        {
            return CreateIntegerRow(labelText, null, value, onChanged);
        }

        public static VisualElement CreateIntegerRow(string labelText, string tooltip, int value, Action<int> onChanged)
        {
            VisualElement row = CreateConfigurationRow();
            AttachHoverTooltip(row, tooltip);
            row.Add(CreateConfigurationLabel(labelText, tooltip));
            IntegerField field = CreateIntegerField(value, onChanged);
            field.tooltip = tooltip ?? string.Empty;
            row.Add(field);
            return row;
        }

        public static VisualElement CreateFloatRow(string labelText, float value, Action<float> onChanged)
        {
            return CreateFloatRow(labelText, null, value, onChanged);
        }

        public static VisualElement CreateFloatRow(string labelText, string tooltip, float value, Action<float> onChanged)
        {
            VisualElement row = CreateConfigurationRow();
            AttachHoverTooltip(row, tooltip);
            row.Add(CreateConfigurationLabel(labelText, tooltip));
            FloatField field = CreateFloatField(value, onChanged);
            field.tooltip = tooltip ?? string.Empty;
            row.Add(field);
            return row;
        }

        public static VisualElement CreateFloatSliderRow(string labelText, string tooltip, float value, float min, float max, Action<float> onChanged)
        {
            VisualElement row = CreateConfigurationRow();
            AttachHoverTooltip(row, tooltip);
            row.Add(CreateConfigurationLabel(labelText, tooltip));

            float clampedValue = Mathf.Clamp(value, min, max);
            bool isSyncing = false;
            Slider slider = new Slider();
            slider.lowValue = min;
            slider.highValue = max;
            slider.value = clampedValue;
            slider.showInputField = true;
            slider.tooltip = tooltip ?? string.Empty;
            slider.style.width = 260f;
            slider.style.minWidth = 260f;
            slider.style.maxWidth = 260f;
            slider.style.height = 32f;
            slider.style.minHeight = 32f;
            slider.style.maxHeight = 32f;
            slider.style.fontSize = 14f;
            slider.style.overflow = Overflow.Visible;
            slider.style.alignSelf = Align.Center;
            StyleSlider(slider);

            slider.RegisterValueChangedCallback(delegate(ChangeEvent<float> evt)
            {
                if (isSyncing)
                {
                    return;
                }

                float clamped = Mathf.Clamp(evt.newValue, min, max);
                isSyncing = true;
                slider.SetValueWithoutNotify(clamped);
                isSyncing = false;
                onChanged(clamped);
            });

            row.Add(slider);
            return row;
        }

        public static VisualElement CreateFloatSliderApplyRow(string labelText, string tooltip, float value, float min, float max, Action<float> onApply)
        {
            VisualElement row = CreateConfigurationRow();
            AttachHoverTooltip(row, tooltip);
            row.Add(CreateConfigurationLabel(labelText, tooltip));

            float clampedValue = Mathf.Clamp(value, min, max);
            Slider slider = CreateFloatSlider(clampedValue, min, max, tooltip);
            slider.style.width = 190f;
            slider.style.minWidth = 190f;
            slider.style.maxWidth = 190f;

            Button applyButton = CreateButton("Apply", delegate
            {
                float clamped = Mathf.Clamp(slider.value, min, max);
                slider.SetValueWithoutNotify(clamped);
                onApply(clamped);
            });
            applyButton.tooltip = tooltip ?? string.Empty;
            applyButton.style.width = 64f;
            applyButton.style.minWidth = 64f;
            applyButton.style.maxWidth = 64f;
            applyButton.style.height = 32f;
            applyButton.style.minHeight = 32f;
            applyButton.style.maxHeight = 32f;
            applyButton.style.marginLeft = 8f;
            applyButton.style.paddingLeft = 0f;
            applyButton.style.paddingRight = 0f;

            VisualElement controls = new VisualElement();
            controls.style.flexDirection = FlexDirection.Row;
            controls.style.alignItems = Align.Center;
            controls.style.width = 262f;
            controls.style.minWidth = 262f;
            controls.style.maxWidth = 262f;
            controls.Add(slider);
            controls.Add(applyButton);
            row.Add(controls);
            return row;
        }

        private static Slider CreateFloatSlider(float value, float min, float max, string tooltip)
        {
            Slider slider = new Slider();
            slider.lowValue = min;
            slider.highValue = max;
            slider.value = Mathf.Clamp(value, min, max);
            slider.showInputField = true;
            slider.tooltip = tooltip ?? string.Empty;
            slider.style.width = 260f;
            slider.style.minWidth = 260f;
            slider.style.maxWidth = 260f;
            slider.style.height = 32f;
            slider.style.minHeight = 32f;
            slider.style.maxHeight = 32f;
            slider.style.fontSize = 14f;
            slider.style.overflow = Overflow.Visible;
            slider.style.alignSelf = Align.Center;
            StyleSlider(slider);
            return slider;
        }

        public static void StyleMenuAccessButton(Button referenceButton, Button button)
        {
            if (referenceButton == null || button == null)
            {
                return;
            }

            foreach (string className in referenceButton.GetClasses())
            {
                button.AddToClassList(className);
            }

            if (!float.IsNaN(referenceButton.resolvedStyle.width) && referenceButton.resolvedStyle.width > 0f)
            {
                button.style.width = referenceButton.resolvedStyle.width;
            }

            if (!float.IsNaN(referenceButton.resolvedStyle.height) && referenceButton.resolvedStyle.height > 0f)
            {
                button.style.height = referenceButton.resolvedStyle.height;
                button.style.marginLeft = referenceButton.resolvedStyle.marginLeft;
                button.style.marginRight = referenceButton.resolvedStyle.marginRight;
                button.style.marginTop = referenceButton.resolvedStyle.marginTop;
                button.style.marginBottom = referenceButton.resolvedStyle.marginBottom;
                button.style.paddingLeft = referenceButton.resolvedStyle.paddingLeft;
                button.style.paddingRight = referenceButton.resolvedStyle.paddingRight;
                button.style.paddingTop = referenceButton.resolvedStyle.paddingTop;
                button.style.paddingBottom = referenceButton.resolvedStyle.paddingBottom;
            }

            button.style.fontSize = referenceButton.resolvedStyle.fontSize;
            button.style.unityTextAlign = referenceButton.resolvedStyle.unityTextAlign;
            button.style.unityFontStyleAndWeight = referenceButton.resolvedStyle.unityFontStyleAndWeight;
            AddHoverEffectsForButton(button);
        }

        public static string FormatBytes(long bytes)
        {
            if (bytes >= 1024L * 1024L * 1024L)
            {
                return (bytes / (1024f * 1024f * 1024f)).ToString("0.00") + " GB";
            }

            if (bytes >= 1024L * 1024L)
            {
                return (bytes / (1024f * 1024f)).ToString("0.0") + " MB";
            }

            return (bytes / 1024f).ToString("0.0") + " KB";
        }

        private static void StyleToggle(Toggle toggle)
        {
            toggle.RegisterCallback<AttachToPanelEvent>(delegate
            {
                VisualElement input = toggle.Q<VisualElement>(null, "unity-toggle__input");
                if (input == null)
                {
                    return;
                }

                input.style.backgroundColor = new StyleColor(FieldColor);
                input.style.borderTopColor = new StyleColor(new Color(0.4f, 0.4f, 0.4f, 1f));
                input.style.borderBottomColor = new StyleColor(new Color(0.4f, 0.4f, 0.4f, 1f));
                input.style.borderLeftColor = new StyleColor(new Color(0.4f, 0.4f, 0.4f, 1f));
                input.style.borderRightColor = new StyleColor(new Color(0.4f, 0.4f, 0.4f, 1f));
            });
        }

        private static void StyleTextField(IntegerField field)
        {
            field.RegisterCallback<AttachToPanelEvent>(delegate
            {
                VisualElement input = field.Q<VisualElement>(null, "unity-base-text-field__input");
                if (input == null)
                {
                    return;
                }

                input.style.backgroundColor = new StyleColor(FieldColor);
                input.style.color = Color.white;
                input.style.paddingLeft = 8f;
                input.style.paddingRight = 8f;
                input.style.paddingTop = 4f;
                input.style.paddingBottom = 4f;
            });
        }

        private static void StyleTextField(FloatField field)
        {
            field.RegisterCallback<AttachToPanelEvent>(delegate
            {
                VisualElement input = field.Q<VisualElement>(null, "unity-base-text-field__input");
                if (input == null)
                {
                    return;
                }

                input.style.backgroundColor = new StyleColor(FieldColor);
                input.style.color = Color.white;
                input.style.paddingLeft = 8f;
                input.style.paddingRight = 8f;
                input.style.paddingTop = 4f;
                input.style.paddingBottom = 4f;
            });
        }

        private static void StyleSlider(Slider slider)
        {
            slider.RegisterCallback<AttachToPanelEvent>(delegate
            {
                ApplySliderStyle(slider);
                slider.schedule.Execute((Action)delegate
                {
                    ApplySliderStyle(slider);
                }).ExecuteLater(1L);
            });

            slider.RegisterCallback<GeometryChangedEvent>(delegate
            {
                ApplySliderStyle(slider);
            });
        }

        private static void ApplySliderStyle(Slider slider)
        {
            VisualElement dragContainer = slider.Q<VisualElement>(null, "unity-base-slider__drag-container");
            if (dragContainer != null)
            {
                dragContainer.style.height = 32f;
                dragContainer.style.minHeight = 32f;
                dragContainer.style.maxHeight = 32f;
                dragContainer.style.alignSelf = Align.Center;
                dragContainer.style.justifyContent = Justify.Center;
                dragContainer.style.marginTop = 0f;
                dragContainer.style.marginBottom = 0f;
            }

            VisualElement tracker = slider.Q<VisualElement>(null, "unity-base-slider__tracker");
            if (tracker != null)
            {
                tracker.style.backgroundColor = new StyleColor(new Color(0.35f, 0.35f, 0.35f, 1f));
                tracker.style.height = 4f;
                tracker.style.alignSelf = Align.Center;
                tracker.style.marginTop = 0f;
                tracker.style.marginBottom = 0f;
                tracker.style.borderTopLeftRadius = 2f;
                tracker.style.borderTopRightRadius = 2f;
                tracker.style.borderBottomLeftRadius = 2f;
                tracker.style.borderBottomRightRadius = 2f;
            }

            VisualElement dragger = slider.Q<VisualElement>(null, "unity-base-slider__dragger");
            if (dragger != null)
            {
                dragger.style.backgroundColor = Color.white;
                dragger.style.width = 12f;
                dragger.style.height = 12f;
                dragger.style.marginTop = 0f;
                dragger.style.marginBottom = 0f;
                dragger.style.borderTopLeftRadius = 6f;
                dragger.style.borderTopRightRadius = 6f;
                dragger.style.borderBottomLeftRadius = 6f;
                dragger.style.borderBottomRightRadius = 6f;
            }

            VisualElement draggerBorder = slider.Q<VisualElement>(null, "unity-base-slider__dragger-border");
            if (draggerBorder != null)
            {
                draggerBorder.style.backgroundColor = new StyleColor(FieldColor);
            }

            VisualElement input = slider.Q<VisualElement>(null, "unity-base-text-field__input");
            if (input != null)
            {
                input.style.backgroundColor = new StyleColor(FieldColor);
                input.style.color = Color.white;
                input.style.paddingLeft = 6f;
                input.style.paddingRight = 6f;
                input.style.paddingTop = 4f;
                input.style.paddingBottom = 4f;
            }
        }

        private static void StyleDropdown(VisualElement dropdown)
        {
            dropdown.RegisterCallback<AttachToPanelEvent>(delegate
            {
                ApplyDropdownInputStyle(dropdown);
                dropdown.schedule.Execute((Action)delegate
                {
                    ApplyDropdownInputStyle(dropdown);
                }).ExecuteLater(1L);
            });

            dropdown.RegisterCallback<GeometryChangedEvent>(delegate
            {
                ApplyDropdownInputStyle(dropdown);
            });

            dropdown.RegisterCallback<MouseDownEvent>(delegate
            {
                dropdown.schedule.Execute((Action)delegate
                {
                    StyleDropdownPopover(dropdown);
                }).ExecuteLater(2L);
            });
        }

        private static void ApplyDropdownInputStyle(VisualElement dropdown)
        {
            VisualElement input = dropdown.Q<VisualElement>(null, "unity-base-popup-field__input");
            if (input == null)
            {
                return;
            }

            input.style.backgroundColor = new StyleColor(FieldColor);
            input.style.color = Color.white;
            input.style.flexDirection = FlexDirection.Row;
            input.style.justifyContent = Justify.Center;
            input.style.alignItems = Align.Center;
            input.style.position = Position.Relative;
            input.style.height = 32f;
            input.style.minHeight = 32f;
            input.style.maxHeight = 32f;
            input.style.paddingLeft = 0f;
            input.style.paddingRight = 0f;
            input.style.paddingTop = 0f;
            input.style.paddingBottom = 0f;
            input.style.marginTop = 0f;
            input.style.marginBottom = 0f;

            VisualElement textElement = input.Q<VisualElement>(null, "unity-base-popup-field__text");
            if (textElement != null)
            {
                StyleDropdownSelectedText(textElement);
            }

            foreach (TextElement label in input.Query<TextElement>().Build())
            {
                StyleDropdownSelectedText(label);
            }

            VisualElement arrow = input.Q<VisualElement>(null, "unity-base-popup-field__arrow");
            if (arrow != null)
            {
                arrow.style.position = Position.Absolute;
                arrow.style.right = 8f;
                arrow.style.top = new StyleLength(new Length(50f, LengthUnit.Percent));
                arrow.style.translate = new StyleTranslate(new Translate(0f, new Length(-50f, LengthUnit.Percent), 0f));
                arrow.style.flexGrow = 0f;
                arrow.style.flexShrink = 0f;
            }
        }

        private static void StyleDropdownSelectedText(VisualElement textElement)
        {
            textElement.style.flexGrow = 1f;
            textElement.style.flexShrink = 1f;
            textElement.style.alignSelf = Align.Stretch;
            textElement.style.height = 32f;
            textElement.style.minHeight = 32f;
            textElement.style.maxHeight = 32f;
            textElement.style.unityTextAlign = TextAnchor.MiddleCenter;
            textElement.style.marginLeft = 0f;
            textElement.style.marginRight = 0f;
            textElement.style.marginTop = 0f;
            textElement.style.marginBottom = 0f;
            textElement.style.paddingLeft = 12f;
            textElement.style.paddingRight = 24f;
            textElement.style.paddingTop = 0f;
            textElement.style.paddingBottom = 0f;
        }

        public static void DismissOpenDropdownPopovers(VisualElement scope)
        {
            if (scope == null)
            {
                return;
            }

            IPanel panel = scope.panel;
            if (panel != null && panel.focusController != null && panel.focusController.focusedElement is VisualElement focused)
            {
                focused.Blur();
            }

            VisualElement visualTree = panel != null ? panel.visualTree : scope;
            if (visualTree == null)
            {
                return;
            }

            List<VisualElement> popups = new List<VisualElement>();
            foreach (VisualElement popup in visualTree.Query<VisualElement>(null, "unity-base-dropdown").Build())
            {
                popups.Add(popup);
            }

            for (int i = 0; i < popups.Count; i++)
            {
                VisualElement popup = popups[i];
                if (popup != null)
                {
                    popup.RemoveFromHierarchy();
                }
            }
        }

        private static void StyleDropdownPopover(VisualElement dropdown)
        {
            IPanel panel = dropdown.panel;
            VisualElement visualTree = panel != null ? panel.visualTree : null;
            if (visualTree == null)
            {
                return;
            }

            VisualElement popup = visualTree.Q<VisualElement>(null, "unity-base-dropdown");
            if (popup == null)
            {
                return;
            }

            float popoverMinWidth;
            if (dropdown.userData is float)
            {
                popoverMinWidth = (float)dropdown.userData;
            }
            else
            {
                // Match the closed field width. Do not force the settings-panel 210px default onto
                // compact playback chips (speed / camera), or those menus stretch absurdly wide.
                float fieldWidth = dropdown.resolvedStyle.width;
                if (float.IsNaN(fieldWidth) || fieldWidth < 1f)
                {
                    fieldWidth = dropdown.layout.width;
                }

                popoverMinWidth = fieldWidth >= 1f ? fieldWidth : 96f;
            }

            popup.style.minWidth = popoverMinWidth;
            popup.style.width = StyleKeyword.Auto;

            VisualElement inner = popup.Q<VisualElement>(null, "unity-base-dropdown__container-inner");
            if (inner != null)
            {
                inner.style.minWidth = popoverMinWidth;
                inner.style.backgroundColor = new Color(0.18f, 0.18f, 0.18f, 0.96f);
                inner.style.borderTopWidth = 1f;
                inner.style.borderBottomWidth = 1f;
                inner.style.borderLeftWidth = 1f;
                inner.style.borderRightWidth = 1f;
                inner.style.borderTopColor = new Color(0.7f, 0.7f, 0.7f, 1f);
                inner.style.borderBottomColor = new Color(0.7f, 0.7f, 0.7f, 1f);
                inner.style.borderLeftColor = new Color(0.7f, 0.7f, 0.7f, 1f);
                inner.style.borderRightColor = new Color(0.7f, 0.7f, 0.7f, 1f);
            }

            foreach (VisualElement item in popup.Query<VisualElement>(null, "unity-base-dropdown__item").Build())
            {
                item.style.backgroundColor = new Color(0.2f, 0.2f, 0.2f, 0.92f);
                item.style.minHeight = 28f;
                item.style.alignItems = Align.Center;

                VisualElement capturedItem = item;
                capturedItem.RegisterCallback<MouseEnterEvent>(delegate
                {
                    capturedItem.style.backgroundColor = Color.white;
                    Label itemLabel = capturedItem.Q<Label>(null, "unity-base-dropdown__label");
                    if (itemLabel != null)
                    {
                        itemLabel.style.color = Color.black;
                    }
                });
                capturedItem.RegisterCallback<MouseLeaveEvent>(delegate
                {
                    capturedItem.style.backgroundColor = new Color(0.2f, 0.2f, 0.2f, 0.92f);
                    Label itemLabel = capturedItem.Q<Label>(null, "unity-base-dropdown__label");
                    if (itemLabel != null)
                    {
                        itemLabel.style.color = Color.white;
                    }
                });

                Label label = item.Q<Label>(null, "unity-base-dropdown__label");
                if (label != null)
                {
                    label.style.color = Color.white;
                    label.style.fontSize = 14f;
                    label.style.flexGrow = 1f;
                    label.style.unityTextAlign = TextAnchor.MiddleLeft;
                }
            }
        }

    }
}
