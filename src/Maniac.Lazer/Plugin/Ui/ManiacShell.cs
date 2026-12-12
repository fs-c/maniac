using Maniac;
using Maniac.Core;
using Maniac.Core.Mania;
using Maniac.Core.Osu;
using Maniac.Core.Settings;
using Maniac.Core.Status;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Input.Events;
using osu.Game.Graphics;
using osuTK;
using osuTK.Graphics;

namespace Maniac.Plugin.Ui;

public partial class ManiacShell : CompositeDrawable
{
    public const double StatusIntervalMs = 100;
    public const float AdvancedMaxHeight = 560;
    public const float OverlayWidth = 350;
    public const int GeneralPage = 0;
    public const int OsuPage = 1;
    public const int ManiaPage = 2;
    public const int SettingsPage = 3;

    readonly SettingsStore settings;
    readonly Func<AutoplayStatus> status;
    readonly Func<string> extraDiagnostic;
    readonly Drawable overlayCard;
    readonly Container modeToast;
    readonly Circle modeToastDot;
    readonly SpriteText modeToastText;
    readonly Container body;
    readonly Drawable compactBar;
    readonly StatusDot statusDot;
    readonly BarStatus barStatus;
    readonly BrandButton generalNav;
    readonly IconButton settingsButton;
    readonly IconButton panelToggle;
    readonly Container pageHost;
    readonly Drawable[] pages;
    readonly StatusLine diagLine;
    readonly StatusLine playLine;
    readonly StatusLine probeLine;
    readonly PanelButton[] nav;
    readonly ToggleRow autoRow;
    readonly ToggleRow osuRow;
    readonly ToggleRow osuHumanizeCursorRow;
    readonly ToggleRow osuDanserRow;
    readonly DisclosureRow osuAdvancedRow;
    readonly SliderRow osuSkill;
    readonly Container osuAdvanced;
    readonly FillFlowContainer osuAdvancedColumn;
    readonly OsuHumanSliderBinding[] osuHumanSliders;
    readonly Drawable osuPhysicsInset;
    readonly DisclosureRow osuPhysicsRow;
    readonly Container osuPhysics;
    readonly FillFlowContainer osuPhysicsColumn;
    readonly OsuHumanSliderBinding[] osuPhysicsSliders;
    readonly ToggleRow maniaRow;
    readonly DisclosureRow maniaAdvancedRow;
    readonly SliderRow maniaSkill;
    readonly Container maniaAdvanced;
    readonly FillFlowContainer advancedColumn;
    readonly HumanSliderBinding[] humanSliders;
    readonly SpriteText? expiryHint;
    readonly SpriteText? expiryDiagHint;
    double lastStatusAt;
    string lastPlayText = "";
    string? lastDiagText;
    bool lastAdvanced;
    bool lastOsuAdvanced;
    bool lastOsuPhysics;
    double? skillPreview;
    double? osuSkillPreview;
    int currentPage;

    public ManiacShell(SettingsStore store, Func<AutoplayStatus> statusOf, Func<string> diagnosticOf)
    {
        settings = store;
        status = statusOf;
        extraDiagnostic = diagnosticOf;
        Anchor = Anchor.BottomLeft;
        Origin = Anchor.BottomLeft;
        Margin = new MarginPadding(12);
        Width = OverlayWidth;
        AutoSizeAxes = Axes.Y;
        AlwaysPresent = true;
        Depth = float.MinValue;
        Name = "maniac-overlay";

        generalNav = new BrandButton("maniac", () => OpenPage(GeneralPage));
        nav =
        [
            new PanelButton(
                OsuIcon.RulesetOsu,
                () => OpenPage(OsuPage),
                Features.OsuStandard ? "" : "osu!std is not supported yet.",
                enabled: Features.OsuStandard)
            {
                Anchor = Anchor.CentreLeft,
                Origin = Anchor.CentreLeft,
            },
            new PanelButton(OsuIcon.RulesetMania, () => OpenPage(ManiaPage))
            {
                Anchor = Anchor.CentreLeft,
                Origin = Anchor.CentreLeft,
            },
        ];

        autoRow = new ToggleRow("Autoplay", store.Current.AutoplayEnabled && !BuildExpiry.Current.IsExpired(), v =>
        {
            if (BuildExpiry.Current.IsExpired())
                return;
            store.Update(s => s.AutoplayEnabled = v);
        }, "Master switch for sending autoplay input.");
        expiryHint = MakeExpiryHint();
        expiryDiagHint = MakeExpiryHint();
        osuRow = new ToggleRow("osu!standard driver", store.Current.Osu.Enabled, v => store.Update(s => s.Osu.Enabled = v), "When off, osu!standard charts are not autoplayed.");
        osuHumanizeCursorRow = new ToggleRow("Humanize cursor", store.Current.Osu.HumanizeCursor, v =>
        {
            store.Update(s =>
            {
                s.Osu.HumanizeCursor = v;
                if (v)
                    s.Osu.DanserMode = false;
            });
            if (v)
                ShowModeNotification(false);
        }, "Human tablet physics with Bezier arcs, overshoot, and biomechanics. Turning ON disables Danser mode.");
        osuDanserRow = new ToggleRow("Danser mode", store.Current.Osu.DanserMode, v =>
        {
            store.Update(s =>
            {
                s.Osu.DanserMode = v;
                s.Osu.HumanizeCursor = !v;
                if (v)
                    s.Osu.ShowPhysics = false;
            });
            ShowModeNotification(v);
        }, "Choreographed danser cursor movement. Automatically disables human tablet physics while active.");
        osuSkill = new SliderRow(
            "Skill",
            OsuHumanLimits.SkillMin,
            OsuHumanLimits.SkillMax,
            1,
            store.Current.Osu.Skill,
            v =>
            {
                osuSkillPreview = null;
                store.Update(s => s.Osu.Skill = v);
            },
            v => $"{v:0}",
            "Overall performance level for osu!standard aim and tapping. Advanced Auto values follow this until you customize them.",
            onPreview: v =>
            {
                osuSkillPreview = v;
                RefreshOsuHumanSliders();
            },
            onRelease: () => osuSkillPreview = null);
        osuAdvancedRow = new DisclosureRow("Advanced", store.Current.Osu.ShowAdvanced, ToggleOsuAdvanced);

        var osuResolved = OsuHumanParams.From(store.Current.Osu);
        var osuColumn = HumanSliderLayout.BuildColumn(store, osuResolved, store.Current.Osu.Human, out osuHumanSliders);
        osuAdvancedColumn = UiLayout.Column(osuColumn);
        osuAdvanced = new Container
        {
            RelativeSizeAxes = Axes.X,
            Masking = true,
            Child = new CleanScrollContainer
            {
                RelativeSizeAxes = Axes.Both,
                ScrollbarVisible = false,
                ScrollbarOverlapsContent = true,
                Child = osuAdvancedColumn,
            },
        };

        osuPhysicsRow = new DisclosureRow("Physics", store.Current.Osu.ShowPhysics, ToggleOsuPhysics);
        var physicsColumn = HumanSliderLayout.BuildPhysicsColumn(store, osuResolved, store.Current.Osu.Human, out osuPhysicsSliders);
        osuPhysicsColumn = UiLayout.Column(physicsColumn);
        osuPhysics = new Container
        {
            RelativeSizeAxes = Axes.X,
            Masking = true,
            Child = new CleanScrollContainer
            {
                RelativeSizeAxes = Axes.Both,
                ScrollbarVisible = false,
                ScrollbarOverlapsContent = true,
                Child = osuPhysicsColumn,
            },
        };
        osuPhysicsInset = AdvancedInset(osuPhysicsRow, osuPhysics);

        maniaRow = new ToggleRow("mania driver", store.Current.Mania.Enabled, v => store.Update(s => s.Mania.Enabled = v), "When off, mania charts are not autoplayed.");
        maniaSkill = new SliderRow(
            "Skill",
            ManiaHumanLimits.SkillMin,
            ManiaHumanLimits.SkillMax,
            1,
            store.Current.Mania.Skill,
            v =>
            {
                skillPreview = null;
                store.Update(s => s.Mania.Skill = v);
            },
            v => $"{v:0}",
            "Overall performance level. 100 is tighter than typical top-level play; 0 is well below mid-tier. Advanced Auto values follow this until you customize them.",
            onPreview: v =>
            {
                skillPreview = v;
                RefreshHumanSliders();
            },
            onRelease: () => skillPreview = null);
        maniaAdvancedRow = new DisclosureRow("Advanced", store.Current.Mania.ShowAdvanced, ToggleAdvanced);

        var resolved = ManiaHumanParams.From(store.Current.Mania);
        var humanColumn = HumanSliderLayout.BuildColumn(store, resolved, store.Current.Mania.Human, out humanSliders);
        advancedColumn = UiLayout.Column(humanColumn);
        maniaAdvanced = new Container
        {
            RelativeSizeAxes = Axes.X,
            Masking = true,
            Child = new CleanScrollContainer
            {
                RelativeSizeAxes = Axes.Both,
                ScrollbarVisible = false,
                ScrollbarOverlapsContent = true,
                Child = advancedColumn,
            },
        };
        playLine = new StatusLine();
        probeLine = new StatusLine { Text = ProbeHint() };
        diagLine = new StatusLine();
        statusDot = new StatusDot();
        barStatus = new BarStatus();
        settingsButton = new IconButton(
            UiTheme.Icon(OsuIcon.Settings, UiTheme.IconMedium, UiTheme.IconMuted),
            () => OpenPage(SettingsPage));
        panelToggle = new IconButton(
            UiTheme.Icon(FontAwesome.Solid.ChevronDown, UiTheme.IconSmall),
            ToggleExpanded);

        pages =
        [
            UiLayout.Column(
                UiLayout.Heading("General"),
                expiryHint,
                autoRow,
                new KeybindRow("Toggle overlay", store.Current.PanelHotkey, v => store.Update(s => s.PanelHotkey = v), "Hotkey that hides or shows the overlay."),
                new KeybindRow("Toggle autoplay", store.Current.AutoplayHotkey, v => store.Update(s => s.AutoplayHotkey = v), "Hotkey that turns autoplay on or off."),
                new KeybindRow("Toggle danser", store.Current.DanserHotkey, v => store.Update(s => s.DanserHotkey = v), "Hotkey that switches Danser mode on or off (disables physics while active)."),
                UiLayout.HintWithLink("Made by fsoc, ", "discord.gg/Wenkmg7", "https://discord.gg/Wenkmg7")),
            UiLayout.Column(
                UiLayout.Heading("osu!standard"),
                osuRow,
                osuDanserRow,
                osuHumanizeCursorRow,
                osuSkill,
                AdvancedInset(osuAdvancedRow, osuAdvanced),
                osuPhysicsInset),
            UiLayout.Column(
                UiLayout.Heading("mania"),
                maniaRow,
                maniaSkill,
                AdvancedInset(maniaAdvancedRow, maniaAdvanced)),
            UiLayout.Column(
                UiLayout.Heading("Settings"),
                UiLayout.Nav(
                    new PanelButton("Reload", Session.RequestReload, fillWidth: true),
                    new PanelButton("Unload", Session.RequestUnload, fillWidth: true)),
                new StatusLine { Text = $"{ManiacVersion.Current} · plugin {File.GetLastWriteTime(typeof(ManiacShell).Assembly.Location):HH:mm:ss}" },
                expiryDiagHint,
                playLine,
                diagLine,
                probeLine),
        ];

        pageHost = new Container
        {
            RelativeSizeAxes = Axes.X,
            AutoSizeAxes = Axes.Y,
            Children = pages,
        };

        statusDot.Anchor = Anchor.CentreLeft;
        statusDot.Origin = Anchor.CentreLeft;
        compactBar = CompactBar();
        body = new Container
        {
            RelativeSizeAxes = Axes.X,
            AutoSizeAxes = Axes.Y,
            Children = new Drawable[]
            {
                new Box { RelativeSizeAxes = Axes.Both, Colour = UiTheme.OverlayContentBackground },
                new Container
                {
                    RelativeSizeAxes = Axes.X,
                    AutoSizeAxes = Axes.Y,
                    Padding = new MarginPadding(12),
                    Child = pageHost,
                },
            },
        };

        modeToastDot = new Circle
        {
            Size = new Vector2(8),
            Anchor = Anchor.CentreLeft,
            Origin = Anchor.CentreLeft,
            Colour = new Color4(102, 224, 146, 255),
        };

        modeToastText = new SpriteText
        {
            Anchor = Anchor.CentreLeft,
            Origin = Anchor.CentreLeft,
            Font = FontUsage.Default.With(size: 14, weight: "Bold"),
            Colour = Color4.White,
        };

        modeToast = new Container
        {
            AutoSizeAxes = Axes.Both,
            Masking = true,
            CornerRadius = UiTheme.InsetRadius,
            Alpha = 0,
            Children = new Drawable[]
            {
                new Box { RelativeSizeAxes = Axes.Both, Colour = UiTheme.OverlayBackground },
                new FillFlowContainer
                {
                    AutoSizeAxes = Axes.Both,
                    Direction = FillDirection.Horizontal,
                    Spacing = new Vector2(8, 0),
                    Padding = new MarginPadding { Horizontal = 12, Vertical = 7 },
                    Children = new Drawable[]
                    {
                        modeToastDot,
                        modeToastText,
                    },
                },
            },
        };

        overlayCard = new OverlayTooltipContainer
        {
            RelativeSizeAxes = Axes.X,
            AutoSizeAxes = Axes.Y,
            Child = new Container
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Masking = true,
                CornerRadius = UiTheme.OverlayRadius,
                Children = new Drawable[]
                {
                    new BlockingBox { RelativeSizeAxes = Axes.Both, Colour = UiTheme.OverlayBackground },
                    new FillFlowContainer
                    {
                        RelativeSizeAxes = Axes.X,
                        AutoSizeAxes = Axes.Y,
                        Direction = FillDirection.Vertical,
                        Children = new Drawable[]
                        {
                            body,
                            compactBar,
                        },
                    },
                },
            },
        };

        InternalChild = new FillFlowContainer
        {
            RelativeSizeAxes = Axes.X,
            AutoSizeAxes = Axes.Y,
            Direction = FillDirection.Vertical,
            Spacing = new Vector2(0, 6),
            Children = new Drawable[]
            {
                modeToast,
                overlayCard,
            },
        };

        ApplyVisible(store.Current.General.OverlayVisible);
        ApplyExpanded(store.Current.General.PanelExpanded);
        lastOsuAdvanced = store.Current.Osu.ShowAdvanced;
        lastOsuPhysics = store.Current.Osu.ShowPhysics && !store.Current.Osu.DanserMode;
        ApplyOsuAdvanced(lastOsuAdvanced);
        ApplyOsuPhysics(lastOsuPhysics);
        ApplyDanserVisualState(store.Current.Osu.DanserMode);
        ShowPage(GeneralPage);
    }

    sealed partial class CleanScrollContainer : BasicScrollContainer
    {
        protected override ScrollbarContainer CreateScrollbar(Direction direction)
        {
            var bar = base.CreateScrollbar(direction);
            bar.Alpha = 0;
            bar.Scale = Vector2.Zero;
            return bar;
        }
    }

    static Drawable AdvancedInset(Drawable header, Drawable content) => new Container
    {
        RelativeSizeAxes = Axes.X,
        AutoSizeAxes = Axes.Y,
        Masking = true,
        CornerRadius = UiTheme.InsetRadius,
        Children = new Drawable[]
        {
            new Box { RelativeSizeAxes = Axes.Both, Colour = UiTheme.InsetBackground },
            new FillFlowContainer
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Direction = FillDirection.Vertical,
                Spacing = new Vector2(0, 4),
                Padding = new MarginPadding(6),
                Children = new[] { header, content },
            },
        },
    };

    Drawable CompactBar() => new Container
    {
        RelativeSizeAxes = Axes.X,
        Height = 36,
        Padding = new MarginPadding { Horizontal = 10 },
        Child = new GridContainer
        {
            RelativeSizeAxes = Axes.Both,
            ColumnDimensions =
            [
                new Dimension(GridSizeMode.AutoSize),
                new Dimension(),
                new Dimension(GridSizeMode.AutoSize),
            ],
            Content = new[]
            {
                new Drawable[]
                {
                    new FillFlowContainer
                    {
                        AutoSizeAxes = Axes.Both,
                        Direction = FillDirection.Horizontal,
                        Spacing = new Vector2(8, 0),
                        Anchor = Anchor.CentreLeft,
                        Origin = Anchor.CentreLeft,
                        Children = new Drawable[]
                        {
                            statusDot,
                            generalNav,
                            nav[0],
                            nav[1],
                        },
                    },
                    barStatus,
                    new FillFlowContainer
                    {
                        AutoSizeAxes = Axes.Both,
                        Direction = FillDirection.Horizontal,
                        Spacing = new Vector2(2, 0),
                        Anchor = Anchor.CentreRight,
                        Origin = Anchor.CentreRight,
                        Children = new Drawable[]
                        {
                            settingsButton,
                            panelToggle,
                        },
                    },
                },
            },
        },
    };

    public void ToggleVisible()
    {
        bool visible = !settings.Current.General.OverlayVisible;
        settings.Update(s => s.General.OverlayVisible = visible);
        ApplyVisible(visible);
    }

    public void ToggleExpanded()
    {
        bool expanded = !body.IsPresent;
        settings.Update(s => s.General.PanelExpanded = expanded);
        ApplyExpanded(expanded);
    }

    void OpenPage(int index)
    {
        if (index == OsuPage && !Features.OsuStandard)
            return;
        if (body.IsPresent && currentPage == index)
        {
            ToggleExpanded();
            return;
        }

        EnsureExpanded();
        ShowPage(index);
    }

    void EnsureExpanded()
    {
        if (body.IsPresent)
            return;
        settings.Update(s => s.General.PanelExpanded = true);
        ApplyExpanded(true);
    }

    public void ToggleAuto()
    {
        if (BuildExpiry.Current.IsExpired())
            return;
        settings.Update(s => s.AutoplayEnabled = !s.AutoplayEnabled);
    }

    public void ToggleDanser()
    {
        bool nextDanser = !settings.Current.Osu.DanserMode;
        settings.Update(s =>
        {
            s.Osu.DanserMode = nextDanser;
            s.Osu.HumanizeCursor = !nextDanser;
            if (nextDanser)
                s.Osu.ShowPhysics = false;
        });
        ShowModeNotification(nextDanser);
    }

    void ShowModeNotification(bool danserOn)
    {
        modeToastDot.Colour = danserOn
            ? new Color4(102, 224, 146, 255)
            : new Color4(102, 187, 255, 255);

        modeToastText.Text = danserOn
            ? "Danser: ON  ·  Mode Danser"
            : "Danser: OFF  ·  Mode Humanize";

        modeToast.ClearTransforms();
        modeToast.FadeTo(1f, 120, Easing.OutQuint)
                 .Delay(1800)
                 .FadeOut(350, Easing.OutQuad);
    }

    public void SetExpanded(bool expanded)
    {
        settings.Update(s => s.General.PanelExpanded = expanded);
        ApplyExpanded(expanded);
    }

    void ApplyVisible(bool visible)
    {
        if (visible)
            overlayCard.Show();
        else
            overlayCard.Hide();
    }

    void ApplyExpanded(bool expanded)
    {
        if (expanded)
            body.Show();
        else
            body.Hide();
        panelToggle.Icon.Rotation = expanded ? 0 : 180;
    }

    void ApplyDanserVisualState(bool danserActive)
    {
        osuHumanizeCursorRow.Alpha = danserActive ? 0.45f : 1f;
        osuPhysicsInset.Alpha = danserActive ? 0.45f : 1f;
    }

    void ToggleOsuAdvanced(bool show)
    {
        settings.Update(s => s.Osu.ShowAdvanced = show);
        lastOsuAdvanced = show;
        ApplyOsuAdvanced(show);
    }

    void ApplyOsuAdvanced(bool show)
    {
        if (show)
            osuAdvanced.Show();
        else
            osuAdvanced.Hide();
        FitOsuAdvanced();
    }

    void FitOsuAdvanced()
    {
        if (!lastOsuAdvanced)
        {
            osuAdvanced.Height = 0;
            return;
        }

        float maxHeight = lastOsuPhysics ? 280f : AdvancedMaxHeight;
        float needed = Math.Max(osuAdvancedColumn.Height, osuAdvancedColumn.DrawHeight);
        osuAdvanced.Height = Math.Clamp(needed, 1, maxHeight);
    }

    void ToggleOsuPhysics(bool show)
    {
        if (settings.Current.Osu.DanserMode)
        {
            osuPhysicsRow.SetOpen(false);
            return;
        }

        settings.Update(s => s.Osu.ShowPhysics = show);
        lastOsuPhysics = show;
        ApplyOsuPhysics(show);
    }

    void ApplyOsuPhysics(bool show)
    {
        if (show && !settings.Current.Osu.DanserMode)
            osuPhysics.Show();
        else
            osuPhysics.Hide();
        FitOsuPhysics();
    }

    void FitOsuPhysics()
    {
        if (!lastOsuPhysics || settings.Current.Osu.DanserMode)
        {
            osuPhysics.Height = 0;
            return;
        }

        float maxHeight = lastOsuAdvanced ? 240f : AdvancedMaxHeight;
        float needed = Math.Max(osuPhysicsColumn.Height, osuPhysicsColumn.DrawHeight);
        osuPhysics.Height = Math.Clamp(needed, 1, maxHeight);
    }

    void ToggleAdvanced(bool show)
    {
        settings.Update(s => s.Mania.ShowAdvanced = show);
        lastAdvanced = show;
        ApplyAdvanced(show);
    }

    void ApplyAdvanced(bool show)
    {
        if (show)
            maniaAdvanced.Show();
        else
            maniaAdvanced.Hide();
        FitAdvanced();
    }

    void FitAdvanced()
    {
        if (!lastAdvanced)
        {
            maniaAdvanced.Height = 0;
            return;
        }

        float needed = Math.Max(advancedColumn.Height, advancedColumn.DrawHeight);
        maniaAdvanced.Height = Math.Clamp(needed, 1, AdvancedMaxHeight);
    }

    void ShowPage(int index)
    {
        currentPage = index;
        generalNav.SetActive(index == GeneralPage);
        for (int i = 0; i < nav.Length; i++)
            nav[i].SetActive(i + 1 == index);
        for (int i = 0; i < pages.Length; i++)
        {
            if (i == index)
                pages[i].Show();
            else
                pages[i].Hide();
        }

        settingsButton.SetActive(index == SettingsPage);
    }

    protected override void Update()
    {
        base.Update();
        FitOsuAdvanced();
        FitOsuPhysics();
        FitAdvanced();
        if (Time.Current - lastStatusAt < StatusIntervalMs)
            return;
        lastStatusAt = Time.Current;

        var snap = status();
        bool expired = BuildExpiry.Current.IsExpired();
        autoRow.SetValue(settings.Current.AutoplayEnabled && !expired);
        if (expiryHint != null)
            expiryHint.Text = BuildExpiry.Current.Describe(DateTimeOffset.UtcNow);
        if (expiryDiagHint != null)
            expiryDiagHint.Text = expiryHint?.Text ?? BuildExpiry.Current.Describe(DateTimeOffset.UtcNow);

        bool danserActive = settings.Current.Osu.DanserMode;
        osuRow.SetValue(settings.Current.Osu.Enabled);
        osuDanserRow.SetValue(danserActive);
        osuHumanizeCursorRow.SetValue(settings.Current.Osu.HumanizeCursor && !danserActive);
        ApplyDanserVisualState(danserActive);

        osuSkill.SetValue(settings.Current.Osu.Skill);
        osuAdvancedRow.SetOpen(settings.Current.Osu.ShowAdvanced);
        if (settings.Current.Osu.ShowAdvanced != lastOsuAdvanced)
        {
            lastOsuAdvanced = settings.Current.Osu.ShowAdvanced;
            ApplyOsuAdvanced(lastOsuAdvanced);
        }

        bool showPhysicsNow = settings.Current.Osu.ShowPhysics && !danserActive;
        osuPhysicsRow.SetOpen(showPhysicsNow);
        if (showPhysicsNow != lastOsuPhysics)
        {
            lastOsuPhysics = showPhysicsNow;
            ApplyOsuPhysics(lastOsuPhysics);
        }

        maniaRow.SetValue(settings.Current.Mania.Enabled);
        maniaSkill.SetValue(settings.Current.Mania.Skill);
        maniaAdvancedRow.SetOpen(settings.Current.Mania.ShowAdvanced);
        if (settings.Current.Mania.ShowAdvanced != lastAdvanced)
        {
            lastAdvanced = settings.Current.Mania.ShowAdvanced;
            ApplyAdvanced(lastAdvanced);
        }

        RefreshOsuHumanSliders();
        RefreshHumanSliders();

        string play = expired ? "expired" : FormatPlay(snap);
        bool on = !expired && snap.Enabled;
        statusDot.SetState(on, on && snap.Blocked, play);
        barStatus.Set(
            OverlayStatus.ScreenLabel(snap.Screen),
            string.IsNullOrEmpty(snap.Ruleset) ? "" : OverlayStatus.FormatClock(snap.Time),
            play);
        if (play != lastPlayText)
        {
            lastPlayText = play;
            playLine.Text = play;
        }

        string? diag = snap.Diagnostic;
        if (string.IsNullOrEmpty(diag))
            diag = extraDiagnostic();
        if (!snap.ProbeOk)
            diag = string.IsNullOrEmpty(diag) ? "startup probe failed" : diag;
        if (diag != lastDiagText)
        {
            lastDiagText = diag;
            diagLine.Text = string.IsNullOrEmpty(diag) ? "ok" : diag;
        }

        probeLine.Text = ProbeHint();
    }

    void RefreshOsuHumanSliders()
    {
        var osu = settings.Current.Osu;
        var resolved = osuSkillPreview is double skill
            ? OsuHumanProfile.Resolve(new OsuSettings { Skill = skill, Human = osu.Human })
            : OsuHumanParams.From(osu);
        var h = osu.Human;
        for (int i = 0; i < osuHumanSliders.Length; i++)
            osuHumanSliders[i].Refresh(resolved, h);
        for (int i = 0; i < osuPhysicsSliders.Length; i++)
            osuPhysicsSliders[i].Refresh(resolved, h);
    }

    void RefreshHumanSliders()
    {
        var mania = settings.Current.Mania;
        var resolved = skillPreview is double skill
            ? ManiaHumanProfile.Resolve(new ManiaSettings { Skill = skill, Human = mania.Human })
            : ManiaHumanParams.From(mania);
        var h = mania.Human;
        for (int i = 0; i < humanSliders.Length; i++)
            humanSliders[i].Refresh(resolved, h);
    }

    string ProbeHint()
    {
        var startup = GameBindings.LastProbe;
        var input = GameBindings.LastInputProbe;
        var parts = new List<string>();
        parts.AddRange(startup.Ok ? startup.Resolved : startup.Failures);
        if (input.Resolved.Count > 0 || input.Failures.Count > 0)
            parts.AddRange(input.Ok ? input.Resolved : input.Failures);
        if (!string.IsNullOrEmpty(settings.LastLoadError))
            parts.Add("settings " + settings.LastLoadError);
        return parts.Count == 0 ? "probe pending" : string.Join(" · ", parts);
    }

    static string FormatPlay(in AutoplayStatus snap)
    {
        string mode = !snap.Enabled ? "off" : snap.Blocked ? "paused" : "on";
        string? ruleset = string.IsNullOrEmpty(snap.Ruleset) ? snap.Screen : snap.Ruleset;
        if (snap.Total == 0)
            return ruleset == null ? mode : $"{mode} · {ruleset}";
        string keys = snap.Columns > 0 ? $"{snap.Columns}k " : "";
        return $"{mode} · {keys}{snap.Applied}/{snap.Total} · t={snap.Time:0}";
    }

    static SpriteText? MakeExpiryHint()
    {
        var expiry = BuildExpiry.Current;
        if (!expiry.HasEndTime && !expiry.StampInvalid)
            return null;
        return UiLayout.Hint(expiry.Describe(DateTimeOffset.UtcNow));
    }

    protected override bool Handle(UIEvent e)
    {
        if (!overlayCard.IsPresent || overlayCard.Alpha <= 0)
            return false;
        if (e is MouseEvent)
        {
            base.Handle(e);
            return true;
        }

        if (e is KeyDownEvent or KeyUpEvent)
            return base.Handle(e);
        return false;
    }
}
