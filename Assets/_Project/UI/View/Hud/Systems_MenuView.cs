using PoFootball.Models;
using PoFootball.Systems;
using UnityEngine;
using UnityEngine.UIElements;

namespace PoFootball.Views
{
    /// <summary>
    /// The front end. One screen, one obvious button.
    ///
    /// The whole point of this screen is that a person who has just opened the app
    /// can be watching football one tap later, so PLAY is the largest thing on it
    /// and nothing stands between it and the game.
    ///
    /// THREE ZONES, PROPORTIONALLY WEIGHTED. The first version stacked title,
    /// Filler, PLAY, hint, card, Filler inside a container that was also set to
    /// justifyContent: Center. Those two mechanisms fight — the fillers try to push
    /// content apart while the centring tries to pull it together — and on a tall
    /// handset the result was the title pinned to the very top, everything else
    /// bunched around the middle, and roughly forty-five percent of the screen
    /// empty. The zones below carry explicit weights instead, so the layout fills
    /// whatever height it is given without anyone having to know that height.
    /// </summary>
    public sealed class Systems_MenuView : Systems_ScreenView
    {
        private Systems_UiOverlay _settingsSheet;

        /// <summary>Android Back with the settings sheet up closes it, as DONE does.</summary>
        internal override bool HandleBack()
        {
            if (_settingsSheet == null || !_settingsSheet.IsVisible)
            {
                return false;
            }

            _settingsSheet.Hide();
            return true;
        }

        protected override void BuildUi()
        {
            // INSERT AT 0, NOT Add — the difference is the whole screen. Systems_
            // ScreenView puts the safe-area root into UnsafeRoot before it calls
            // BuildUi, so appending here lands the backdrop AFTER the content in the
            // child order, and UI Toolkit paints later siblings on top. The first
            // version used Add: the field rendered perfectly and its scrim covered
            // the wordmark, the PLAY button and the version stamp completely, so the
            // menu came up as an empty field with nothing on it and no way to start
            // a game. Full-bleed chrome that is meant to sit BEHIND has to be
            // inserted at the front of the child list.
            UnsafeRoot.Insert(0, BuildFieldBackdrop());

            VisualElement screen = Systems_UiTheme.Screen();
            screen.style.justifyContent = Justify.Center;

            // Transparent, so the backdrop shows through. Systems_UiTheme.Screen()
            // paints the surface colour by default, which is what would keep this
            // screen a flat black rectangle no matter what was placed behind it.
            screen.style.backgroundColor = Color.clear;

            // The content block is capped at roughly the height of the 9:16 panel
            // this design was drawn for, and centred inside whatever it is actually
            // given. Without the cap, a 0.36-aspect foldable stretches three zones
            // across 2658 px and the screen reads as four separate things floating
            // in the dark; with it, the composition stays proportional and the
            // extra height becomes deliberate margin instead of accidental gaps.
            VisualElement content = Systems_UiTheme.Column();
            content.style.width = Length.Percent(100f);
            content.style.maxWidth = 1080;
            content.style.alignSelf = Align.Center;
            content.style.height = Length.Percent(100f);
            content.style.maxHeight = 1800;
            Systems_UiTheme.SetPadding(
                content, Systems_UiTheme.SPACE_XL, Systems_UiTheme.SPACE_L);

            // The two strips Systems_StatusHudView reserves. Margins rather than
            // padding, because the padding above is the composition's own breathing
            // room and folding the two together makes it impossible to tell later
            // which number was protecting what.
            content.style.marginTop = Systems_UiTheme.STATUS_BAR_HEIGHT;
            content.style.marginBottom = Systems_UiTheme.STATUS_FOOTER_HEIGHT;
            screen.Add(content);

            // ONE COMPOSITION, NOT TWO ISLANDS. The weights used to be 0.6 above the
            // title, 1.4 between the title and PLAY, and 1.35 below — which on a tall
            // handset put a third of the screen between the wordmark and the only
            // button, and left both of them floating in their own pool of black. The
            // eye read them as two unrelated things rather than one title card.
            //
            // Now the title and the action are a single centred block separated by a
            // FIXED gap, with equal flexible space above and below it. The gap no
            // longer grows with the screen, so the composition holds its proportions
            // from a small phone to a foldable instead of stretching apart.
            VisualElement upper = Systems_UiTheme.Filler(1f);
            upper.style.flexBasis = 0f;
            content.Add(upper);
            content.Add(BuildTitle());

            VisualElement action = Systems_UiTheme.Column();
            action.style.marginTop = Systems_UiTheme.SPACE_XL * 2;

            // WITHOUT THIS THE PRIMARY BUTTON SITS AGAINST THE LEFT EDGE. A column
            // aligns its children to the cross-axis start unless told otherwise, and
            // ApplyPrimaryActionSize gives PLAY an explicit 78% width — so it has no
            // reason to stretch and every reason to sit at x = 0. The hint below it
            // has no width, so it stretches the full span and its centred TEXT reads
            // as correct, which is exactly what made this hard to spot: one element
            // looked centred, the other was not, and nothing looked obviously broken
            // in isolation. It was only visible on a device screenshot.
            //
            // The title block sets the same property for the same reason, and the
            // final overlay gets it from Systems_UiOverlay.Centered().
            action.style.alignItems = Align.Center;

            Button play = Systems_UiTheme.Button(
                "PLAY", Systems_UiTheme.Action, Systems_SceneRouter.LoadGame);

            // Sized by the shared helper, so PLAY and the buttons on the final
            // overlay are the same object at the same size on both screens.
            Systems_UiTheme.ApplyPrimaryActionSize(play);
            action.Add(play);

            // "Watch two learned teams play a full game" was two problems in one
            // line. It was not true — no brain is promoted, so every player is
            // running the built-in heuristic and nothing on that field has learned
            // anything — and it explained the product where it should have described
            // the button. A caption under a primary action says what the tap does.
            Label hint = Systems_UiTheme.Text(
                "A full game, start to finish.",
                Systems_UiTheme.TEXT_CAPTION,
                Systems_UiTheme.TextMuted);
            hint.style.unityTextAlign = TextAnchor.MiddleCenter;
            action.Add(hint);

            // The same game at an NFL game's length: about a hundred and
            // twenty-five snaps instead of seventy-five (Systems_GameLength.Full).
            Button fullLength = Systems_UiTheme.Button(
                "FULL-LENGTH GAME", Systems_UiTheme.Accent,
                () => Systems_SceneRouter.LoadGame(Systems_GameVariant.FullLength));
            fullLength.style.marginTop = Systems_UiTheme.SPACE_L;
            Systems_UiTheme.ApplySecondaryActionSize(fullLength);
            action.Add(fullLength);

            // The one-player mode: two minutes of offense-only practice as the
            // quarterback, for an arcade score (Systems_QbChallengeSystem,
            // Systems_ChallengeScoreModel). A secondary action, because PLAY
            // is still what the screen points at.
            Button qbChallenge = Systems_UiTheme.Button(
                "QB CHALLENGE", Systems_UiTheme.Accent,
                () => Systems_SceneRouter.LoadGame(Systems_GameVariant.QbChallenge));
            qbChallenge.style.marginTop = Systems_UiTheme.SPACE_L;
            Systems_UiTheme.ApplySecondaryActionSize(qbChallenge);
            action.Add(qbChallenge);

            int best = Systems_GameSettings.QbChallengeBest;
            Label qbHint = Systems_UiTheme.Text(
                best > 0
                    ? $"2-minute offense drill. Yards, first downs, streaks. Best: {best}."
                    : "2-minute offense drill. Yards, first downs, streaks.",
                Systems_UiTheme.TEXT_CAPTION,
                Systems_UiTheme.TextMuted);
            qbHint.style.unityTextAlign = TextAnchor.MiddleCenter;
            action.Add(qbHint);

            // ONE WAY IN TO EVERYTHING THAT IS NOT PLAY. SOUND and GAME SEED were
            // two full-width buttons opening two separate sheets, so the screen
            // whose job is to point at one button had three of the same size, and
            // every setting added later would have been a fourth. They are two
            // tabs of one sheet now.
            Systems_UiOverlay settingsSheet = BuildSettingsSheet();
            _settingsSheet = settingsSheet;

            Button settings = Systems_UiTheme.Button(
                "SETTINGS", Systems_UiTheme.SurfaceRaised, settingsSheet.Show);
            settings.style.color = Systems_UiTheme.TextPrimary;
            settings.style.marginTop = Systems_UiTheme.SPACE_L;
            Systems_UiTheme.ApplySecondaryActionSize(settings);
            action.Add(settings);

            content.Add(action);

            // Trailing space, or the game that just finished.
            //
            // TWO ZONES OF EQUAL WEIGHT AND ZERO BASIS, AND THE CARD LIVES INSIDE THE
            // LOWER ONE. That is what keeps PLAY where it was. The previous version
            // said the same thing in its comment and did not do it: the card was a
            // sibling of the fillers, so its 526 units came out of the space the
            // fillers were sharing and the whole title card rode up to make room.
            // Measured on a 1080x1920 panel, PLAY sat at y = 1015 on first launch
            // and y = 752 after a game — a button that moves between visits is a
            // button the hand has to look for, and this one moved a quarter of the
            // screen.
            //
            // A zone with a zero basis is sized by its weight alone, never by what
            // is in it, so the card now takes its room from the bottom half and
            // nothing above it can tell whether it is there.
            //
            // Consumed, not read: arriving here from anywhere but a finished game
            // leaves the zone empty exactly as before.
            VisualElement lower = Systems_UiTheme.Filler(1f);
            lower.style.flexBasis = 0f;
            lower.style.justifyContent = Justify.Center;

            Systems_GameSummary summary = Systems_SceneRouter.TakeSummary();

            if (summary != null)
            {
                string heading = summary.IsTie
                    ? "LAST GAME — TIE"
                    : $"LAST GAME — {Systems_DisplayText.TeamName(summary.Winner)} WON";

                lower.Add(Systems_BoxScoreCard.Build(heading, summary));
            }

            content.Add(lower);

            Root.Add(screen);

            // Last child, so it paints over the whole menu when shown.
            Root.Add(settingsSheet.Root);
        }

        /// <summary>
        /// Height the tab panes are held to, so switching tabs changes what is in
        /// the sheet and never how tall it is. Three TAP_TARGET rows of sliders is
        /// 288; the seed pane's caption, mode button and field come to about the
        /// same. A sheet that resized under the thumb would move DONE.
        /// </summary>
        private const int SETTINGS_PANE_HEIGHT = 336;

        /// <summary>
        /// Everything a player can change, on one sheet docked to the bottom of the
        /// screen, one tab per subject.
        ///
        /// WHY THE SETTINGS EXIST AT ALL. Systems_AudioSettings has persisted three
        /// player-owned levels since the mix moved out of SCN_GAME's serialized
        /// fields, and for a long time nothing on any screen let a player change
        /// them — the effects default is 0.18 and the crowd 0.06, so on a quiet
        /// phone the game was close to silent with no way to turn it up. A seed is
        /// a whole game (Systems_GameSettings), and the final sheet shows the one
        /// just played; this is where a seed someone wrote down becomes a game on
        /// this phone.
        ///
        /// A BOTTOM SHEET, NOT A SCREEN. A handful of controls does not justify a
        /// scene or a navigation stack, the bottom of a portrait phone is where the
        /// thumb already is, and an overlay over the menu cannot move PLAY (see the
        /// zone note in BuildUi).
        ///
        /// TABS, NOT ONE SHEET PER SUBJECT. It was two sheets behind two buttons.
        /// The tabs are the sheet's title, they sit at its top edge, and a third
        /// subject is a third tab rather than a fourth button on the menu.
        ///
        /// Every control writes through on change and the settings classes save
        /// immediately, so DONE — or a tap on the dimmed menu above — only closes
        /// it, and killing the app keeps the level.
        /// </summary>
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
                    titles[index], () => SelectTab(selected, tabButtons, panes, tabIndicator));

                if (index > 0)
                {
                    tabButtons[index].style.marginLeft = Systems_UiTheme.SPACE_S;
                }

                tabs.Add(tabButtons[index]);
            }

            SelectTab(0, tabButtons, panes, tabIndicator);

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

        /// <summary>
        /// Display rather than a fade between the panes: they all occupy the same
        /// box, and a cross-fade would put two sets of controls under the thumb for
        /// a fifth of a second.
        /// </summary>
        private static void SelectTab(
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
                // GPU-composited horizontal glide across the 3 equal-width tabs (#5).
                tabIndicator.style.translate = new Translate(Length.Percent(selected * 100f), 0f);
            }
        }

        /// <summary>
        /// Simplified Broadcast pane: 3 cohesive visual density presets (CLEAN /
        /// BROADCAST / ANALYTICS) plus 4 high-value core switches (VOICE, AUTO CAM,
        /// HAPTICS, WEATHER) with comfortable 60+ px touch targets.
        /// </summary>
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
                    StyleSegment(presetButtons[idx], idx == (int)preset);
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

                StyleSegment(btn, captured == initialPreset);
                btn.style.fontSize = Systems_UiTheme.TEXT_CAPTION;
                presetButtons[index] = btn;
                presetRow.Add(btn);
            }

            pane.Add(presetRow);

            VisualElement grid = Systems_UiTheme.Row();
            grid.style.flexWrap = Wrap.Wrap;
            grid.style.alignItems = Align.FlexStart;
            grid.style.justifyContent = Justify.SpaceBetween;

            grid.Add(Switch("VOICE", () => Systems_BroadcastSettings.Speech,
                value => Systems_BroadcastSettings.Speech = value));
            grid.Add(Switch("AUTO CAM", () => Systems_BroadcastSettings.AutoDirector,
                value => Systems_BroadcastSettings.AutoDirector = value));
            grid.Add(Switch("HAPTICS", () => Systems_BroadcastSettings.Haptics,
                value => Systems_BroadcastSettings.Haptics = value));
            grid.Add(Switch("WEATHER", () => Systems_BroadcastSettings.LiveWeather,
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

        /// <summary>Comfortable touch-target height for the 3-preset + 2x2 core broadcast grid.</summary>
        private const int SWITCH_HEIGHT = 60;

        private static Button Switch(string label, System.Func<bool> read, System.Action<bool> write)
        {
            Button button = null;
            button = Systems_UiTheme.Button(label, Systems_UiTheme.SurfaceOverField, () =>
            {
                write(!read());
                StyleSegment(button, read());
                button.style.fontSize = Systems_UiTheme.TEXT_CAPTION;
            });

            button.style.width = Length.Percent(49f);
            button.style.minHeight = SWITCH_HEIGHT;
            button.style.height = SWITCH_HEIGHT;
            button.style.marginBottom = Systems_UiTheme.SPACE_S;
            Systems_UiTheme.SetPadding(button, Systems_UiTheme.SPACE_XS, Systems_UiTheme.SPACE_S);
            StyleSegment(button, read());
            button.style.fontSize = Systems_UiTheme.TEXT_CAPTION;
            return button;
        }

        /// <summary>Master, effects, crowd, unified audio profile, and animal voice synth switch.</summary>
        private static VisualElement BuildSoundPane()
        {
            VisualElement pane = Systems_UiTheme.Column();
            pane.name = "SoundPane";

            pane.Add(LevelRow("MASTER", Systems_AudioSettings.Master,
                value => Systems_AudioSettings.Master = value));
            pane.Add(LevelRow("EFFECTS", Systems_AudioSettings.Effects,
                value => Systems_AudioSettings.Effects = value));
            pane.Add(LevelRow("CROWD", Systems_AudioSettings.Crowd,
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
                    StyleSegment(animalBtn, Systems_AudioSettings.AnimalVoices);
                    animalBtn.style.fontSize = Systems_UiTheme.TEXT_CAPTION;
                });
            animalBtn.style.flexGrow = 1f;
            animalBtn.style.flexBasis = 0f;
            animalBtn.style.minHeight = SWITCH_HEIGHT;
            animalBtn.style.height = SWITCH_HEIGHT;
            StyleSegment(animalBtn, Systems_AudioSettings.AnimalVoices);
            animalBtn.style.fontSize = Systems_UiTheme.TEXT_CAPTION;

            modeRow.Add(profileBtn);
            modeRow.Add(animalBtn);
            pane.Add(modeRow);

            return pane;
        }

        /// <summary>A new game every time, or the same one — and which one.</summary>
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

                // Committed on Enter or on leaving the field, not per keystroke:
                // every write is a PlayerPrefs.Save, and a half-typed "12" on the
                // way to "123" is not a seed anybody chose.
                isDelayed = true
            };
            seedField.style.fontSize = Systems_UiTheme.TEXT_BODY;
            seedField.style.color = Systems_UiTheme.TextPrimary;
            seedField.style.minHeight = Systems_UiTheme.TAP_TARGET;
            seedField.labelElement.style.color = Systems_UiTheme.TextMuted;
            seedField.labelElement.style.minWidth = 180;

            // The game's faces, not the runtime theme's default: the field was the
            // one control on the screen still set in the system font.
            Systems_UiTheme.ApplyFont(seedField.labelElement, Systems_UiTheme.Typeface.Body, Systems_UiTheme.TEXT_BODY);
            VisualElement input = UQueryExtensions.Q(seedField, className: TextInputBaseField<uint>.inputUssClassName);

            if (input != null)
            {
                Systems_UiTheme.ApplyFont(input, Systems_UiTheme.Typeface.Body, Systems_UiTheme.TEXT_BODY);

                // The runtime theme's input is a pale box; with the game's light
                // text on it the seed was all but invisible. The same dark well as
                // the segments above it, and the same corners.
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

                // Zero is not a seed (it means "draw one"), so the setting stores
                // the default instead — and the field has to say so, or it shows a
                // 0 that the next game will not be played on.
                if (Systems_GameSettings.Seed != change.newValue)
                {
                    seedField.SetValueWithoutNotify(Systems_GameSettings.Seed);
                }
            });

            // TWO SEGMENTS, ONE LIT, rather than one button whose label flipped. A
            // label that changes when pressed reads as an instruction ("press for
            // NEW GAME") as easily as a state, and nothing about it said which.
            VisualElement modeRow = Systems_UiTheme.Row();
            modeRow.style.marginBottom = Systems_UiTheme.SPACE_M;

            Button newGame = null;
            Button sameGame = null;

            System.Action<bool> select = isFixed =>
            {
                Systems_GameSettings.SeedFixed = isFixed;
                StyleSegment(newGame, !isFixed);
                StyleSegment(sameGame, isFixed);
                seedField.SetEnabled(isFixed);
            };

            newGame = Systems_UiTheme.Button("NEW GAME", Systems_UiTheme.SurfaceOverField, () => select(false));
            sameGame = Systems_UiTheme.Button("SAME GAME", Systems_UiTheme.SurfaceOverField, () => select(true));

            newGame.style.flexGrow = 1f;
            newGame.style.flexBasis = 0f;
            newGame.style.marginRight = Systems_UiTheme.SPACE_XS;
            sameGame.style.flexGrow = 1f;
            sameGame.style.flexBasis = 0f;

            StyleSegment(newGame, !Systems_GameSettings.SeedFixed);
            StyleSegment(sameGame, Systems_GameSettings.SeedFixed);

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

        /// <summary>The lit segment in the accent, the other one quiet.</summary>
        private static void StyleSegment(Button segment, bool selected)
        {
            segment.style.backgroundColor = selected
                ? Systems_UiTheme.Accent
                : Systems_UiTheme.SurfaceOverField;
            segment.style.color = selected
                ? Systems_UiTheme.Surface
                : Systems_UiTheme.TextMuted;
            segment.style.fontSize = Systems_UiTheme.TEXT_BODY;
        }

        private static string LevelText(float level)
        {
            int percent = Mathf.RoundToInt(level * 100f);
            return percent == 0 ? "OFF" : percent + "%";
        }

        private static VisualElement LevelRow(string name, float level, System.Action<float> write)
        {
            VisualElement row = Systems_UiTheme.Row();
            row.style.height = Systems_UiTheme.TAP_TARGET;

            Label label = Systems_UiTheme.Text(name, Systems_UiTheme.TEXT_BODY, Systems_UiTheme.TextMuted);
            label.style.width = 180;

            Slider slider = new Slider(0f, 1f) { value = level };
            slider.style.flexGrow = 1f;

            // The same track and 40-unit dragger as the highlight scrubber. The
            // stock knob is about ten units across — a target for a mouse.
            slider.style.height = Systems_UiTheme.STATUS_CHIP_HEIGHT;
            Systems_UiTheme.StyleSlider(slider);

            // The level as a number, so "off" and "nearly off" are not the same
            // knob position to a viewer, and two devices can be set alike.
            Label value = Systems_UiTheme.Text(
                LevelText(level), Systems_UiTheme.TEXT_CAPTION, Systems_UiTheme.TextMuted);
            value.style.width = 110;
            value.style.unityTextAlign = TextAnchor.MiddleRight;

            slider.RegisterValueChangedCallback(change =>
            {
                write(change.newValue);
                value.text = LevelText(change.newValue);
            });

            row.Add(label);
            row.Add(slider);
            row.Add(value);
            return row;
        }

        /// <summary>
        /// The wordmark: name, a two-colour rule, and the line under it.
        ///
        /// THE RULE IS THE ONE PIECE OF ORNAMENT ON THIS SCREEN, and it is carrying
        /// meaning rather than decorating. Its two halves are the home and away
        /// colours — the same two the shapes on the field are tinted with and the
        /// same two the box score columns use — so the front of the app is quietly
        /// stating what the game is about before a single play has been drawn. A
        /// neutral grey line would have looked equally tidy and said nothing.
        ///
        /// Letter spacing came down from 6 to 4. At 6 the wordmark ran to within a
        /// few units of the padding on the reference panel, and since the panel
        /// matches on width that margin is the same on every device — there was no
        /// screen on which it looked comfortable, only screens where it happened not
        /// to clip.
        /// </summary>
        private static VisualElement BuildTitle()
        {
            VisualElement block = Systems_UiTheme.Column();
            block.style.alignItems = Align.Center;

            Label title = Systems_UiTheme.Text(
                "PO FOOTBALL", Systems_UiTheme.TEXT_DISPLAY,
                Systems_UiTheme.TextPrimary, FontStyle.Bold);
            title.style.letterSpacing = 4f;

            // SELF-PLAYING, NOT SELF-TAUGHT. True of what is on the field whether
            // the players are trained brains or the built-in heuristic — and until
            // a brain table matches the contract they are the heuristic, which
            // "self-taught" promised otherwise. The DEBUG sheet says which.
            Label subtitle = Systems_UiTheme.Caption("SELF-PLAYING 2D FOOTBALL");
            subtitle.style.marginTop = Systems_UiTheme.SPACE_M;

            block.Add(title);
            block.Add(BuildTeamRule());
            block.Add(subtitle);
            return block;
        }

        /// <summary>
        /// A short horizontal rule in two segments, home colour then away colour.
        /// </summary>
        private static VisualElement BuildTeamRule()
        {
            const int SEGMENT_WIDTH = 44;
            const int THICKNESS = 4;

            VisualElement rule = Systems_UiTheme.Row();
            rule.style.marginTop = Systems_UiTheme.SPACE_M;

            rule.Add(Segment(Systems_TeamId.Home, SEGMENT_WIDTH, THICKNESS));
            rule.Add(Segment(Systems_TeamId.Away, SEGMENT_WIDTH, THICKNESS));

            return rule;
        }

        private static VisualElement Segment(Systems_TeamId team, int width, int thickness)
        {
            VisualElement segment = new VisualElement();
            segment.style.width = width;
            segment.style.height = thickness;
            segment.style.backgroundColor = Systems_UiTheme.ColorOf(team);
            segment.pickingMode = PickingMode.Ignore;
            return segment;
        }

        /// <summary>
        /// A field, seen from the same overhead angle the game is played at, dimmed
        /// most of the way down to the surface colour.
        ///
        /// WHY THIS EXISTS. The front end was a flat black rectangle with a title
        /// and a button in the middle of it and roughly two thirds of the display
        /// carrying nothing at all. Every element on it was correctly placed — the
        /// composition notes above are all still true — and it still read as an
        /// unfinished screen, because a correct layout of three items cannot fill a
        /// 9:16 handset on its own. There was also nothing anywhere on the opening
        /// screen to say what the game was; "PO FOOTBALL" was doing that job alone.
        ///
        /// A backdrop is the cheapest honest answer: it says football before a word
        /// is read, it uses the same yard lines and the same two team colours the
        /// game itself does, and it costs no art. Everything here is a plain
        /// VisualElement with a background colour.
        ///
        /// FULL-BLEED, SO IT GOES ON UnsafeRoot. Systems_ScreenView keeps that root
        /// specifically for chrome that should reach the physical edge of the
        /// display — a wash like this one looks wrong inset from a punch-hole, and
        /// no text lives here to be clipped by one.
        ///
        /// KEPT WELL DOWN IN CONTRAST ON PURPOSE. This is behind a title and a
        /// primary action, and a backdrop that competes with them has taken over the
        /// screen rather than furnished it.
        /// </summary>
        private static VisualElement BuildFieldBackdrop()
        {
            const int YARD_LINE_COUNT = 11;
            const float TURF_GREEN_R = 0.055f;
            const float TURF_GREEN_G = 0.12f;
            const float TURF_GREEN_B = 0.075f;

            VisualElement backdrop = new VisualElement { name = "FieldBackdrop" };
            Systems_UiTheme.FillParent(backdrop);
            backdrop.style.backgroundColor =
                new Color(TURF_GREEN_R, TURF_GREEN_G, TURF_GREEN_B, 1f);

            // Non-pickable throughout: this is scenery, and a tap that lands on it
            // must still reach whatever is underneath the pointer.
            backdrop.pickingMode = PickingMode.Ignore;

            // Yard lines, evenly spaced down the screen. Percent positions rather
            // than pixels so the spacing holds from a small phone to a foldable
            // without anyone having to know the height.
            for (int index = 0; index < YARD_LINE_COUNT; index++)
            {
                float percent = (index + 0.5f) * (100f / YARD_LINE_COUNT);

                VisualElement line = new VisualElement();
                line.style.position = Position.Absolute;
                line.style.left = 0;
                line.style.right = 0;
                line.style.top = Length.Percent(percent);
                line.style.height = 2;

                // The centre line is the halfway line, and it is the one line on a
                // real field that is drawn differently.
                bool isHalfway = index == YARD_LINE_COUNT / 2;

                line.style.backgroundColor = new Color(
                    0.85f, 0.95f, 0.88f, isHalfway ? 0.16f : 0.07f);

                line.pickingMode = PickingMode.Ignore;
                backdrop.Add(line);
            }

            // The two end zones, in the team colours the rest of the app already
            // uses — the same pairing the wordmark's rule makes, at the two ends of
            // the field where a real one puts them.
            backdrop.Add(EndZone(Systems_TeamId.Home, true));
            backdrop.Add(EndZone(Systems_TeamId.Away, false));

            // A scrim over the whole thing. Without it the yard lines run straight
            // under the title and the caption text loses its contrast; with it the
            // field is present but clearly behind everything.
            VisualElement scrim = new VisualElement();
            Systems_UiTheme.FillParent(scrim);
            scrim.style.backgroundColor = new Color(0.02f, 0.03f, 0.025f, 0.72f);
            scrim.pickingMode = PickingMode.Ignore;
            backdrop.Add(scrim);

            return backdrop;
        }

        /// <summary>
        /// A tinted band at one end of the backdrop field.
        /// </summary>
        private static VisualElement EndZone(Systems_TeamId team, bool atTop)
        {
            const float END_ZONE_PERCENT = 7f;

            VisualElement zone = new VisualElement();
            zone.style.position = Position.Absolute;
            zone.style.left = 0;
            zone.style.right = 0;
            zone.style.height = Length.Percent(END_ZONE_PERCENT);

            if (atTop)
            {
                zone.style.top = 0;
            }
            else
            {
                zone.style.bottom = 0;
            }

            // KEPT WELL DOWN. At 0.22 the two bands read as a flag rather than a
            // field — strong enough to be the first thing the eye went to, on a
            // screen whose whole job is to point at one button. This is scenery.
            Color teamColor = Systems_UiTheme.ColorOf(team);
            zone.style.backgroundColor =
                new Color(teamColor.r, teamColor.g, teamColor.b, 0.10f);

            zone.pickingMode = PickingMode.Ignore;
            return zone;
        }
    }
}
