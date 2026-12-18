using PoFootball.Models;
using PoFootball.Systems;
using UnityEngine;
using UnityEngine.UIElements;

namespace PoFootball.Views
{
    /// <summary>
    /// Persistent top-bar settings gear button and 3-tab bottom sheet
    /// (SOUND / GAME SEED / BROADCAST), extracted from the main menu so the menu
    /// stays focused on SIMULATION and QB CHALLENGE while settings stay one tap
    /// away on every screen.
    /// </summary>
    public sealed partial class Systems_StatusHudView
    {
        private const int SETTINGS_PANE_HEIGHT = 336;
        private const int SWITCH_HEIGHT = 60;

        private Button _settingsGearButton;
        private Systems_UiOverlay _settingsSheet;

        private Button BuildSettingsGearButton()
        {
            Button button = Systems_UiTheme.Button(
                string.Empty, Systems_UiTheme.SurfaceRaised, ToggleSettingsSheet);
            button.name = "SettingsGearButton";
            button.tooltip = "Settings";
            button.style.width = Systems_UiTheme.STATUS_CHIP_HEIGHT;
            button.style.minWidth = Systems_UiTheme.STATUS_CHIP_HEIGHT;
            button.style.height = Systems_UiTheme.STATUS_CHIP_HEIGHT;
            button.style.minHeight = Systems_UiTheme.STATUS_CHIP_HEIGHT;
            Systems_UiTheme.SetPadding(button, 0, 0);
            button.style.alignItems = Align.Center;
            button.style.justifyContent = Justify.Center;
            button.AddToClassList(Systems_UiTheme.REACH_EXEMPT_CLASS);

            VisualElement icon = new VisualElement();
            icon.style.width = 28;
            icon.style.height = 28;
            icon.pickingMode = PickingMode.Ignore;
            icon.generateVisualContent += DrawGearIcon;
            button.Add(icon);

            return button;
        }

        private void ToggleSettingsSheet()
        {
            if (_settingsSheet == null)
            {
                return;
            }

            if (_settingsSheet.IsVisible)
            {
                _settingsSheet.Hide();
            }
            else
            {
                _settingsSheet.Show();
            }
        }

        /// <summary>Vector 8-tooth gear drawn with Painter2D so no font glyph is required.</summary>
        private static void DrawGearIcon(MeshGenerationContext ctx)
        {
            Rect r = ctx.visualElement.contentRect;
            if (r.width <= 0f || r.height <= 0f)
            {
                return;
            }

            Painter2D painter = ctx.painter2D;
            Vector2 center = r.center;
            float outer = Mathf.Min(r.width, r.height) * 0.44f;
            float root = outer * 0.72f;
            float hole = outer * 0.30f;

            painter.strokeColor = Systems_UiTheme.TextPrimary;
            painter.lineWidth = 2.4f;
            painter.lineJoin = LineJoin.Round;
            painter.lineCap = LineCap.Round;

            // Outer toothed ring
            const int TEETH = 8;
            painter.BeginPath();
            for (int i = 0; i < TEETH; i++)
            {
                float step = (Mathf.PI * 2f) / TEETH;
                float baseAngle = i * step;
                float a0 = baseAngle - step * 0.24f;
                float a1 = baseAngle - step * 0.14f;
                float a2 = baseAngle + step * 0.14f;
                float a3 = baseAngle + step * 0.24f;

                Vector2 p0 = center + new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)) * root;
                Vector2 p1 = center + new Vector2(Mathf.Cos(a1), Mathf.Sin(a1)) * outer;
                Vector2 p2 = center + new Vector2(Mathf.Cos(a2), Mathf.Sin(a2)) * outer;
                Vector2 p3 = center + new Vector2(Mathf.Cos(a3), Mathf.Sin(a3)) * root;

                if (i == 0)
                {
                    painter.MoveTo(p0);
                }
                else
                {
                    painter.LineTo(p0);
                }

                painter.LineTo(p1);
                painter.LineTo(p2);
                painter.LineTo(p3);
            }

            painter.ClosePath();
            painter.Stroke();

            // Center spindle hole
            painter.BeginPath();
            painter.Arc(center, hole, 0f, 360f);
            painter.Stroke();
        }

        private static Systems_UiOverlay BuildSettingsSheet()
        {
            Systems_UiOverlay overlay = new Systems_UiOverlay(
                "SettingsSheet", blocksInput: true, scrim: Systems_UiTheme.SurfaceScrim)
                .DismissOnScrimTap();

            overlay.Content.style.justifyContent = Justify.FlexEnd;
            overlay.Content.style.paddingBottom = Systems_UiTheme.STATUS_FOOTER_HEIGHT;

            VisualElement sheet = Systems_UiTheme.BottomSheet();
            sheet.style.maxWidth = 960;
            sheet.style.width = Length.Percent(100f);
            sheet.style.alignSelf = Align.Center;
            Systems_UiMotion.EnableCompositedTransitions(sheet);

            VisualElement[] panes =
            {
                BuildSoundPane(),
                BuildSeedPane(),
                BuildBroadcastPane()
            };

            VisualElement paneBox = Systems_UiTheme.Column();
            paneBox.style.height = SETTINGS_PANE_HEIGHT;

            for (int index = 0; index < panes.Length; index++)
            {
                paneBox.Add(panes[index]);
            }

            string[] titles = { "SOUND", "GAME SEED", "BROADCAST" };
            Button[] tabButtons = new Button[titles.Length];

            VisualElement tabs = Systems_UiTheme.Row();
            tabs.name = "SettingsTabs";
            tabs.style.marginBottom = Systems_UiTheme.SPACE_M;

            VisualElement tabIndicatorTrack = new VisualElement();
            tabIndicatorTrack.style.height = 3;
            tabIndicatorTrack.style.marginBottom = Systems_UiTheme.SPACE_S;
            tabIndicatorTrack.pickingMode = PickingMode.Ignore;

            VisualElement tabIndicator = new VisualElement();
            tabIndicator.style.width = Length.Percent(33.333f);
            tabIndicator.style.height = 3;
            tabIndicator.style.backgroundColor = Systems_UiTheme.Accent;
            tabIndicator.pickingMode = PickingMode.Ignore;
            Systems_UiTheme.SetRadius(tabIndicator, 2);
            Systems_UiMotion.EnableCompositedTransitions(tabIndicator, fast: true);
            tabIndicatorTrack.Add(tabIndicator);

            for (int index = 0; index < titles.Length; index++)
            {
                int selected = index;
                tabButtons[index] = Systems_UiTheme.Tab(
                    titles[index], () => SelectSettingsTab(selected, tabButtons, panes, tabIndicator));

                if (index > 0)
                {
                    tabButtons[index].style.marginLeft = Systems_UiTheme.SPACE_S;
                }

                tabs.Add(tabButtons[index]);
            }

            SelectSettingsTab(0, tabButtons, panes, tabIndicator);

            Button done = Systems_UiTheme.Button("DONE", Systems_UiTheme.Action, overlay.Hide);
            done.style.marginTop = Systems_UiTheme.SPACE_M;
            done.style.alignSelf = Align.Center;
            Systems_UiTheme.ApplySecondaryActionSize(done);

            sheet.Add(tabs);
            sheet.Add(tabIndicatorTrack);
            sheet.Add(paneBox);
            sheet.Add(done);

            overlay.Content.Add(sheet);
            return overlay;
        }

        private static void SelectSettingsTab(
            int selected, Button[] tabs, VisualElement[] panes, VisualElement tabIndicator)
        {
            for (int index = 0; index < tabs.Length; index++)
            {
                bool isSelected = index == selected;

                Systems_UiTheme.PaintTab(tabs[index], isSelected);
                panes[index].style.display = isSelected ? DisplayStyle.Flex : DisplayStyle.None;
            }

            if (tabIndicator != null)
            {
                tabIndicator.style.translate = new Translate(Length.Percent(selected * 100f), 0f);
            }
        }

        private static VisualElement BuildBroadcastPane()
        {
            VisualElement pane = Systems_UiTheme.Column();
            pane.name = "BroadcastPane";

            Label presetCaption = Systems_UiTheme.Caption("OVERLAY DENSITY");
            presetCaption.style.marginBottom = Systems_UiTheme.SPACE_XS;
            pane.Add(presetCaption);

            VisualElement presetRow = Systems_UiTheme.Row();
            presetRow.style.marginBottom = Systems_UiTheme.SPACE_M;

            Button[] presetButtons = new Button[3];
            string[] presetLabels = { "CLEAN", "BROADCAST", "ANALYTICS" };

            System.Action<Systems_BroadcastPreset> selectPreset = preset =>
            {
                Systems_BroadcastSettings.ApplyPreset(preset);
                for (int idx = 0; idx < presetButtons.Length; idx++)
                {
                    StyleSettingsSegment(presetButtons[idx], idx == (int)preset);
                    presetButtons[idx].style.fontSize = Systems_UiTheme.TEXT_CAPTION;
                }
            };

            Systems_BroadcastPreset initialPreset = Systems_BroadcastSettings.ActivePreset;
            for (int index = 0; index < presetLabels.Length; index++)
            {
                Systems_BroadcastPreset captured = (Systems_BroadcastPreset)index;
                Button btn = Systems_UiTheme.Button(
                    presetLabels[index],
                    Systems_UiTheme.SurfaceOverField,
                    () => selectPreset(captured));
                btn.style.flexGrow = 1f;
                btn.style.flexBasis = 0f;
                btn.style.minHeight = SWITCH_HEIGHT;
                btn.style.height = SWITCH_HEIGHT;
                if (index > 0)
                {
                    btn.style.marginLeft = Systems_UiTheme.SPACE_XS;
                }

                StyleSettingsSegment(btn, captured == initialPreset);
                btn.style.fontSize = Systems_UiTheme.TEXT_CAPTION;
                presetButtons[index] = btn;
                presetRow.Add(btn);
            }

            pane.Add(presetRow);

            VisualElement grid = Systems_UiTheme.Row();
            grid.style.flexWrap = Wrap.Wrap;
            grid.style.alignItems = Align.FlexStart;
            grid.style.justifyContent = Justify.SpaceBetween;

            grid.Add(SettingsSwitch("VOICE", () => Systems_BroadcastSettings.Speech,
                value => Systems_BroadcastSettings.Speech = value));
            grid.Add(SettingsSwitch("AUTO CAM", () => Systems_BroadcastSettings.AutoDirector,
                value => Systems_BroadcastSettings.AutoDirector = value));
            grid.Add(SettingsSwitch("HAPTICS", () => Systems_BroadcastSettings.Haptics,
                value => Systems_BroadcastSettings.Haptics = value));
            grid.Add(SettingsSwitch("WEATHER", () => Systems_BroadcastSettings.LiveWeather,
                value => Systems_BroadcastSettings.LiveWeather = value));

            Label hint = Systems_UiTheme.Text(
                "Weather fetches open-meteo.com at kickoff. Everything else runs 100% locally.",
                Systems_UiTheme.TEXT_CAPTION - 2,
                Systems_UiTheme.TextMuted);
            hint.style.whiteSpace = WhiteSpace.Normal;
            hint.style.marginTop = Systems_UiTheme.SPACE_XS;

            pane.Add(grid);
            pane.Add(hint);
            return pane;
        }

        private static Button SettingsSwitch(string label, System.Func<bool> read, System.Action<bool> write)
        {
            Button button = null;
            button = Systems_UiTheme.Button(label, Systems_UiTheme.SurfaceOverField, () =>
            {
                write(!read());
                StyleSettingsSegment(button, read());
                button.style.fontSize = Systems_UiTheme.TEXT_CAPTION;
            });

            button.style.width = Length.Percent(49f);
            button.style.minHeight = SWITCH_HEIGHT;
            button.style.height = SWITCH_HEIGHT;
            button.style.marginBottom = Systems_UiTheme.SPACE_S;
            Systems_UiTheme.SetPadding(button, Systems_UiTheme.SPACE_XS, Systems_UiTheme.SPACE_S);
            StyleSettingsSegment(button, read());
            button.style.fontSize = Systems_UiTheme.TEXT_CAPTION;
            return button;
        }

        private static VisualElement BuildSoundPane()
        {
            VisualElement pane = Systems_UiTheme.Column();
            pane.name = "SoundPane";

            pane.Add(SettingsLevelRow("MASTER", Systems_AudioSettings.Master,
                value => Systems_AudioSettings.Master = value));
            pane.Add(SettingsLevelRow("EFFECTS", Systems_AudioSettings.Effects,
                value => Systems_AudioSettings.Effects = value));
            pane.Add(SettingsLevelRow("CROWD", Systems_AudioSettings.Crowd,
                value => Systems_AudioSettings.Crowd = value));

            VisualElement modeRow = Systems_UiTheme.Row();
            modeRow.style.marginTop = Systems_UiTheme.SPACE_S;

            Button profileBtn = null;
            profileBtn = Systems_UiTheme.Button(
                "PROFILE: " + Systems_AudioSettings.MixPreset.ToString().ToUpperInvariant(),
                Systems_UiTheme.SurfaceOverField,
                () =>
                {
                    int next = ((int)Systems_AudioSettings.MixPreset + 1) % 3;
                    Systems_AudioSettings.MixPreset = (Systems_AudioMixPreset)next;
                    Systems_AudioSettings.MicPerspective = (Systems_MicPerspective)next;
                    profileBtn.text = "PROFILE: " + Systems_AudioSettings.MixPreset.ToString().ToUpperInvariant();
                });
            profileBtn.style.flexGrow = 1f;
            profileBtn.style.flexBasis = 0f;
            profileBtn.style.marginRight = Systems_UiTheme.SPACE_S;
            profileBtn.style.color = Systems_UiTheme.TextPrimary;
            profileBtn.style.fontSize = Systems_UiTheme.TEXT_CAPTION;
            profileBtn.style.minHeight = SWITCH_HEIGHT;
            profileBtn.style.height = SWITCH_HEIGHT;

            Button animalBtn = null;
            animalBtn = Systems_UiTheme.Button(
                Systems_AudioSettings.AnimalVoices ? "ANIMALS: ON" : "ANIMALS: OFF",
                Systems_UiTheme.SurfaceOverField,
                () =>
                {
                    Systems_AudioSettings.AnimalVoices = !Systems_AudioSettings.AnimalVoices;
                    animalBtn.text = Systems_AudioSettings.AnimalVoices ? "ANIMALS: ON" : "ANIMALS: OFF";
                    StyleSettingsSegment(animalBtn, Systems_AudioSettings.AnimalVoices);
                    animalBtn.style.fontSize = Systems_UiTheme.TEXT_CAPTION;
                });
            animalBtn.style.flexGrow = 1f;
            animalBtn.style.flexBasis = 0f;
            animalBtn.style.minHeight = SWITCH_HEIGHT;
            animalBtn.style.height = SWITCH_HEIGHT;
            StyleSettingsSegment(animalBtn, Systems_AudioSettings.AnimalVoices);
            animalBtn.style.fontSize = Systems_UiTheme.TEXT_CAPTION;

            modeRow.Add(profileBtn);
            modeRow.Add(animalBtn);
            pane.Add(modeRow);

            return pane;
        }

        private static VisualElement BuildSeedPane()
        {
            VisualElement pane = Systems_UiTheme.Column();
            pane.name = "SeedPane";

            Label explanation = Systems_UiTheme.Text(
                "A seed decides the whole game. The same seed plays the same game, "
                + "on any phone, every time.",
                Systems_UiTheme.TEXT_CAPTION,
                Systems_UiTheme.TextMuted);
            explanation.style.whiteSpace = WhiteSpace.Normal;
            explanation.style.marginBottom = Systems_UiTheme.SPACE_M;
            pane.Add(explanation);

            UnsignedIntegerField seedField = new UnsignedIntegerField("SEED")
            {
                value = Systems_GameSettings.Seed,
                isDelayed = true
            };
            seedField.style.fontSize = Systems_UiTheme.TEXT_BODY;
            seedField.style.color = Systems_UiTheme.TextPrimary;
            seedField.style.minHeight = Systems_UiTheme.TAP_TARGET;
            seedField.labelElement.style.color = Systems_UiTheme.TextMuted;
            seedField.labelElement.style.minWidth = 180;

            Systems_UiTheme.ApplyFont(seedField.labelElement, Systems_UiTheme.Typeface.Body, Systems_UiTheme.TEXT_BODY);
            VisualElement input = UQueryExtensions.Q(seedField, className: TextInputBaseField<uint>.inputUssClassName);

            if (input != null)
            {
                Systems_UiTheme.ApplyFont(input, Systems_UiTheme.Typeface.Body, Systems_UiTheme.TEXT_BODY);
                input.style.backgroundColor = Systems_UiTheme.SurfaceOverField;
                input.style.color = Systems_UiTheme.TextPrimary;
                input.style.unityTextAlign = TextAnchor.MiddleLeft;
                Systems_UiTheme.SetBorder(input, 0, Color.clear);
                Systems_UiTheme.SetRadius(input, Systems_UiTheme.RADIUS);
                Systems_UiTheme.SetPadding(input, Systems_UiTheme.SPACE_XS, Systems_UiTheme.SPACE_M);
            }

            seedField.SetEnabled(Systems_GameSettings.SeedFixed);
            seedField.RegisterValueChangedCallback(change =>
            {
                Systems_GameSettings.Seed = change.newValue;

                if (Systems_GameSettings.Seed != change.newValue)
                {
                    seedField.SetValueWithoutNotify(Systems_GameSettings.Seed);
                }
            });

            VisualElement modeRow = Systems_UiTheme.Row();
            modeRow.style.marginBottom = Systems_UiTheme.SPACE_M;

            Button newGame = null;
            Button sameGame = null;

            System.Action<bool> select = isFixed =>
            {
                Systems_GameSettings.SeedFixed = isFixed;
                StyleSettingsSegment(newGame, !isFixed);
                StyleSettingsSegment(sameGame, isFixed);
                seedField.SetEnabled(isFixed);
            };

            newGame = Systems_UiTheme.Button("NEW GAME", Systems_UiTheme.SurfaceOverField, () => select(false));
            sameGame = Systems_UiTheme.Button("SAME GAME", Systems_UiTheme.SurfaceOverField, () => select(true));

            newGame.style.flexGrow = 1f;
            newGame.style.flexBasis = 0f;
            newGame.style.marginRight = Systems_UiTheme.SPACE_XS;
            sameGame.style.flexGrow = 1f;
            sameGame.style.flexBasis = 0f;

            StyleSettingsSegment(newGame, !Systems_GameSettings.SeedFixed);
            StyleSettingsSegment(sameGame, Systems_GameSettings.SeedFixed);

            modeRow.Add(newGame);
            modeRow.Add(sameGame);

            pane.Add(modeRow);
            pane.Add(seedField);

            VisualElement leagueRow = Systems_UiTheme.Row();
            leagueRow.style.marginTop = Systems_UiTheme.SPACE_S;
            leagueRow.style.alignItems = Align.Center;

            Button tierBtn = null;
            tierBtn = Systems_UiTheme.Button(
                "AI: " + Systems_GameSettings.AiTier.ToString().ToUpperInvariant(),
                Systems_UiTheme.SurfaceOverField,
                () =>
                {
                    int next = ((int)Systems_GameSettings.AiTier + 1) % 4;
                    Systems_GameSettings.AiTier = (Systems_AiDifficultyTier)next;
                    tierBtn.text = "AI: " + Systems_GameSettings.AiTier.ToString().ToUpperInvariant();
                });
            tierBtn.style.flexGrow = 1f;
            tierBtn.style.color = Systems_UiTheme.TextPrimary;
            tierBtn.style.fontSize = Systems_UiTheme.TEXT_CAPTION + 2;
            tierBtn.style.minHeight = SWITCH_HEIGHT;
            tierBtn.style.height = SWITCH_HEIGHT;

            Systems_SeasonPersistence season = new Systems_SeasonPersistence();
            Label seasonLabel = Systems_UiTheme.Text(
                season.FormatRecordBadge(),
                Systems_UiTheme.TEXT_CAPTION,
                Systems_UiTheme.TextMuted);
            seasonLabel.style.marginLeft = Systems_UiTheme.SPACE_M;

            leagueRow.Add(tierBtn);
            leagueRow.Add(seasonLabel);
            pane.Add(leagueRow);
            return pane;
        }

        private static void StyleSettingsSegment(Button segment, bool selected)
        {
            segment.style.backgroundColor = selected
                ? Systems_UiTheme.Accent
                : Systems_UiTheme.SurfaceOverField;
            segment.style.color = selected
                ? Systems_UiTheme.Surface
                : Systems_UiTheme.TextMuted;
            segment.style.fontSize = Systems_UiTheme.TEXT_BODY;
        }

        private static string SettingsLevelText(float level)
        {
            int percent = Mathf.RoundToInt(level * 100f);
            return percent == 0 ? "OFF" : percent + "%";
        }

        private static VisualElement SettingsLevelRow(string name, float level, System.Action<float> write)
        {
            VisualElement row = Systems_UiTheme.Row();
            row.style.height = Systems_UiTheme.TAP_TARGET;

            Label label = Systems_UiTheme.Text(name, Systems_UiTheme.TEXT_BODY, Systems_UiTheme.TextMuted);
            label.style.width = 180;

            Slider slider = new Slider(0f, 1f) { value = level };
            slider.style.flexGrow = 1f;
            slider.style.height = Systems_UiTheme.STATUS_CHIP_HEIGHT;
            Systems_UiTheme.StyleSlider(slider);

            Label value = Systems_UiTheme.Text(
                SettingsLevelText(level), Systems_UiTheme.TEXT_CAPTION, Systems_UiTheme.TextMuted);
            value.style.width = 110;
            value.style.unityTextAlign = TextAnchor.MiddleRight;

            slider.RegisterValueChangedCallback(change =>
            {
                write(change.newValue);
                value.text = SettingsLevelText(change.newValue);
            });

            row.Add(label);
            row.Add(slider);
            row.Add(value);
            return row;
        }
    }
}
