using System;
using System.Collections.Generic;
using Blackline.Controls;
using Blackline.Settings;
using Godot;

namespace Blackline.UI.Menu;

/// <summary>
/// The whole menu, used as the main menu (start screen) and as the pause menu in flight (Esc).
/// Three layers:
///  - Home: the logo and the big navigation over the 3D scene. Nothing else.
///  - Section: choosing an entry turns the navigation into a slim tab bar along the top; the page
///    lives in one column on the left and the right side stays open for the scene (pages can put
///    an <see cref="MenuPage.Aside"/> card there, e.g. the start card). Q / E or the shoulder
///    buttons switch tabs, Esc returns home.
///  - Dialog: confirmations (quit, main menu) open as a small centred dialog over home.
/// Fully keyboard / gamepad navigable; left/right adjusts sliders.
/// </summary>
[GlobalClass]
public partial class MenuRoot : CanvasLayer
{
    public enum MenuMode { Main, Pause }

    private sealed record Entry(string Label, MenuPage Page, Action Action);

    private const float ColumnWidth = 660f;
    private const float Slide = 40f;

    [Export] public MenuMode Mode { get; set; } = MenuMode.Main;

    public PilotInput Pilot { get; private set; }
    public bool IsPause => Mode == MenuMode.Pause;
    /// <summary>True once something was changed that only takes effect on a fresh drone (build, tune, drone choice).</summary>
    public bool BuildDirty { get; private set; }

    private readonly List<Entry> _entries = new();
    private readonly List<Button> _navButtons = new();
    private readonly List<MenuPage> _tabPages = new();
    private readonly Dictionary<MenuPage, Button> _tabs = new();
    private readonly HashSet<Resource> _pending = new();

    private Control _screens;
    private Control _home;
    private Control _section;
    private Control _column;
    private Control _panel;
    private Control _topBar;
    private VBoxContainer _pageHost;
    private Control _asideHost;
    private ScrollContainer _scroll;
    private Label _subtitle;
    private Control _dialog;
    private VBoxContainer _dialogHost;
    private Label _dialogTitle;
    private MenuShowcase _showcase;
    private Label _device;
    private CalibrationWizard _wizard;
    private MenuPage _current;
    private MenuPage _dialogPage;
    private float _saveTimer;
    private bool _wizardWasOpen;
    private Control _focusBeforeWizard;

    private bool InSection => _section.Visible;
    private bool DialogOpen => _dialog.Visible;

    public override void _Ready()
    {
        Layer = 50;
        ProcessMode = ProcessModeEnum.Always;
        UserSettings.ApplyEngineSettings(GetTree().Root);

        Pilot = new PilotInput { Name = "MenuPilot" };
        AddChild(Pilot);

        var ui = new Control { Theme = UiTheme.Create() };
        ui.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        AddChild(ui);

        _showcase = GetParent()?.GetNodeOrNull<MenuShowcase>("Showcase");
        AddBackground(ui);
        BuildEntries();

        _screens = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        _screens.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        ui.AddChild(_screens);
        BuildHome();
        BuildSection();
        BuildDialog(ui);
        BuildWizard(ui);

        if (IsPause)
        {
            Visible = false;
            return;
        }
        BrandSplash.PlayIntro(ui);
        ShowHome(false);
        Callable.From(HandleCommandLine).CallDeferred();
    }

    private static bool _commandLineHandled;

    /// <summary>Quick multiplayer from the command line: -- --host | --join=IP[:port], optionally --name=NAME.</summary>
    private void HandleCommandLine()
    {
        if (_commandLineHandled)
            return;
        _commandLineHandled = true;
        string name = UserSettings.PlayerName;
        foreach (string arg in OS.GetCmdlineUserArgs())
            if (arg.StartsWith("--name="))
                name = arg["--name=".Length..];
        foreach (string arg in OS.GetCmdlineUserArgs())
        {
            if (arg == "--host" && Net.NetSession.Host(name, Net.NetSession.DefaultPort) == Error.Ok)
                StartFlight();
            else if (arg.StartsWith("--join="))
                Net.NetSession.Join(name, arg["--join=".Length..]);
        }
    }

    public override void _Process(double delta)
    {
        if (_pending.Count > 0 && (_saveTimer -= (float)delta) <= 0f)
            FlushSaves();

        if (!Visible)
            return;

        _device.Text = Pilot.UsingKeyboard ? "Controller: keyboard" : $"Controller: {Pilot.DeviceName}";
        UpdateWizardModality();
    }

    public override void _Input(InputEvent @event)
    {
        if (!Visible || _wizard.Visible)
            return;

        if (InSection && !DialogOpen && TabStep(@event) is int step and not 0)
        {
            GetViewport().SetInputAsHandled();
            CycleTab(step);
            return;
        }

        if (!@event.IsActionPressed("ui_cancel"))
            return;

        GetViewport().SetInputAsHandled();
        if (DialogOpen)
            CloseDialog();
        else if (InSection)
            ShowHome(true);
        else if (IsPause)
            Close();
    }

    public override void _ExitTree() => FlushSaves();

    // ----- Called by the pages and the HUD -----

    /// <summary>Opens the pause menu and freezes the game.</summary>
    public void Open()
    {
        if (Visible)
            return;

        BuildDirty = false;
        Visible = true;
        GetTree().Paused = true;
        _current = null;
        ShowHome(false);
    }

    /// <summary>Closes the pause menu; a drone that was re-tuned or swapped respawns.</summary>
    public void Close()
    {
        FlushSaves();
        Visible = false;
        GetTree().Paused = false;
        if (BuildDirty)
            GetTree().ReloadCurrentScene();
    }

    public void MarkBuildDirty() => BuildDirty = true;

    /// <summary>Saves the resource shortly after the last edit (sliders fire many changes while dragging).</summary>
    public void Persist(Resource resource)
    {
        _pending.Add(resource);
        _saveTimer = 0.5f;
    }

    public void StartFlight()
    {
        FlushSaves();
        GetTree().ChangeSceneToFile(GameCatalog.SelectedMap.ScenePath);
    }

    public void ReturnToMainMenu()
    {
        FlushSaves();
        Net.NetSession.Leave();
        GetTree().Paused = false;
        GetTree().ChangeSceneToFile(GameCatalog.MainMenuScene);
    }

    public void QuitGame()
    {
        FlushSaves();
        GetTree().Quit();
    }

    public void OpenCalibration() => _wizard.Open();

    /// <summary>Switches to another section (e.g. "CHANGE" on the play page) and focuses its first control.</summary>
    public void OpenPage<T>() where T : MenuPage
    {
        if (_tabPages.Find(p => p is T) is MenuPage page)
            EnterSection(page);
    }

    public void CloseDialog()
    {
        if (!DialogOpen)
            return;
        _dialog.Visible = false;
        SetNavFocusable(true);
        FocusHomeEntry(_dialogPage);
    }

    // ----- Construction -----

    private void BuildEntries()
    {
        if (IsPause)
            _entries.Add(new Entry("RESUME", null, Close));
        else
            _entries.Add(new Entry("PLAY", new PlayPage(this), null));

        _entries.Add(new Entry("DRONE", new DronePage(this), null));
        _entries.Add(new Entry("CONTROLLER", new ControllerPage(this), null));
        _entries.Add(new Entry("SETTINGS", new SettingsPage(this), null));

        if (IsPause)
        {
            _entries.Add(new Entry("MAIN MENU", new ConfirmPage(this, "Main menu", "Leave this flight",
                "Return to the main menu? The current flight is discarded.", "BACK TO MAIN MENU", ReturnToMainMenu), null));
        }
        _entries.Add(new Entry("QUIT", new ConfirmPage(this, "Quit", "Close BLACKLINE",
            "Quit BLACKLINE and return to the desktop?", "QUIT TO DESKTOP", QuitGame), null));

        foreach (Entry entry in _entries)
        {
            if (entry.Page is { Compact: false })
                _tabPages.Add(entry.Page);
        }
    }

    /// <summary>
    /// Main menu: the 3D scene shows through, with a soft shade on the left so white text reads.
    /// Pause menu: the frozen flight dimmed.
    /// </summary>
    private void AddBackground(Control ui)
    {
        var gradient = new Gradient
        {
            Colors = new[] { new Color(0.02f, 0.03f, 0.05f, IsPause ? 0.75f : 0.38f), new Color(0.02f, 0.03f, 0.05f, IsPause ? 0.45f : 0f) },
            Offsets = new[] { 0f, 1f },
        };
        var shade = new TextureRect
        {
            Texture = new GradientTexture2D { Gradient = gradient, FillFrom = Vector2.Zero, FillTo = new Vector2(0.6f, 0f), Width = 256, Height = 4 },
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        shade.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        ui.AddChild(shade);
    }

    private static MarginContainer ScreenMargin(int top, int bottom)
    {
        var margin = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        margin.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        margin.AddThemeConstantOverride("margin_left", 56);
        margin.AddThemeConstantOverride("margin_right", 56);
        margin.AddThemeConstantOverride("margin_top", top);
        margin.AddThemeConstantOverride("margin_bottom", bottom);
        return margin;
    }

    // Home: logo + big navigation.

    private void BuildHome()
    {
        _home = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        _home.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _screens.AddChild(_home);
        MarginContainer margin = ScreenMargin(76, 40);
        _home.AddChild(margin);

        var column = new VBoxContainer { CustomMinimumSize = new Vector2(440, 0), SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin };
        column.AddThemeConstantOverride("separation", 4);
        margin.AddChild(column);

        column.AddChild(Logo(96, 120));
        if (IsPause)
            column.AddChild(BackdropLabel("PAUSED", 24));
        column.AddChild(new Control { CustomMinimumSize = new Vector2(0, IsPause ? 80 : 130) });

        foreach (Entry entry in _entries)
        {
            var button = new Button
            {
                Text = entry.Label,
                ThemeTypeVariation = UiTheme.Nav,
                Alignment = HorizontalAlignment.Left,
                CustomMinimumSize = new Vector2(0, 66),
                Icon = UiTheme.Chevron,
                IconAlignment = HorizontalAlignment.Right,
            };
            // Mouse and keyboard share one highlight: hovering moves the focus.
            button.MouseEntered += () => button.GrabFocus();
            Entry e = entry;
            button.Pressed += () =>
            {
                if (e.Page == null)
                    e.Action();
                else if (e.Page.Compact)
                    OpenDialog(e.Page);
                else
                    EnterSection(e.Page);
            };
            column.AddChild(button);
            _navButtons.Add(button);
        }

        column.AddChild(new Control { SizeFlagsVertical = Control.SizeFlags.ExpandFill });
        _device = new Label { ThemeTypeVariation = UiTheme.Muted };
        _device.AddThemeColorOverride("font_color", UiTheme.OnBackdrop);
        _device.Visible = IsPause;
        column.AddChild(_device);

        var version = BackdropLabel("v0.1.0", 24);
        version.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopRight);
        version.GrowHorizontal = Control.GrowDirection.Begin;
        version.OffsetRight = -56;
        version.OffsetTop = 22;
        // Home screen only: the section top bar uses that corner.
        _home.AddChild(version);
    }

    private static Label BackdropLabel(string text, int size)
    {
        var label = new Label { Text = text, VerticalAlignment = VerticalAlignment.Center };
        label.AddThemeFontOverride("font", UiTheme.DisplaySemi);
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", UiTheme.OnBackdrop);
        label.AddThemeColorOverride("font_shadow_color", new Color(0f, 0f, 0f, 0.3f));
        label.AddThemeConstantOverride("shadow_offset_y", 2);
        label.AddThemeConstantOverride("shadow_outline_size", 6);
        return label;
    }

    /// <summary>"BLACKLINE" in condensed bold italic followed by two solid slanted bars.</summary>
    private static Control Logo(int fontSize, float barsWidth)
    {
        var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", fontSize / 7);
        var word = new Label { Text = "BLACKLINE" };
        word.AddThemeFontOverride("font", UiTheme.Logo);
        word.AddThemeFontSizeOverride("font_size", fontSize);
        word.AddThemeColorOverride("font_color", Colors.White);
        word.AddThemeColorOverride("font_shadow_color", new Color(0f, 0f, 0f, 0.12f));
        word.AddThemeConstantOverride("shadow_offset_y", Mathf.Max(1, fontSize / 32));
        row.AddChild(word);

        var bars = new Control { CustomMinimumSize = new Vector2(barsWidth, 0), SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        bars.Draw += () =>
        {
            float h = bars.Size.Y * 0.62f, top = bars.Size.Y * 0.2f, slant = h * 0.62f, w = h * 0.45f;
            for (int i = 0; i < 2; i++)
            {
                float x = h * 0.14f + i * h * 0.72f;
                bars.DrawColoredPolygon(new[]
                {
                    new Vector2(x + slant, top), new Vector2(x + slant + w, top),
                    new Vector2(x + w, top + h), new Vector2(x, top + h),
                }, i == 0 ? Colors.White : new Color(0.88f, 0.89f, 0.91f));
            }
        };
        row.AddChild(bars);
        return row;
    }

    // Section: tab bar on top, page column on the left, open scene (and aside card) on the right.

    private void BuildSection()
    {
        _section = new Control { Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore };
        _section.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _screens.AddChild(_section);

        // Soft shade along the top so the tab bar reads over a bright sky.
        var topShade = new TextureRect
        {
            Texture = new GradientTexture2D
            {
                Gradient = new Gradient
                {
                    Colors = new[] { new Color(0.02f, 0.03f, 0.05f, 0.4f), new Color(0.02f, 0.03f, 0.05f, 0f) },
                    Offsets = new[] { 0f, 1f },
                },
                FillFrom = Vector2.Zero,
                FillTo = new Vector2(0f, 1f),
                Width = 4,
                Height = 64,
            },
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        topShade.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopWide);
        topShade.OffsetBottom = 170;
        _section.AddChild(topShade);

        MarginContainer margin = ScreenMargin(26, 40);
        _section.AddChild(margin);

        var rows = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        rows.AddThemeConstantOverride("separation", 22);
        margin.AddChild(rows);

        rows.AddChild(_topBar = BuildTopBar());

        var body = new HBoxContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };
        body.AddThemeConstantOverride("separation", 40);
        rows.AddChild(body);

        // The column is a plain Control so the panel inside can slide in.
        _column = new Control { CustomMinimumSize = new Vector2(ColumnWidth, 0), MouseFilter = Control.MouseFilterEnum.Ignore };
        body.AddChild(_column);
        var panel = new PanelContainer();
        panel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _column.AddChild(panel);
        _panel = panel;

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 8);
        panel.AddChild(box);
        _subtitle = new Label { ThemeTypeVariation = UiTheme.Muted };
        box.AddChild(_subtitle);
        box.AddChild(new HSeparator());

        _scroll = new ScrollContainer
        {
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FollowFocus = true,
        };
        var inset = new MarginContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        inset.AddThemeConstantOverride("margin_right", 14);
        _pageHost = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        inset.AddChild(_pageHost);
        _scroll.AddChild(inset);
        box.AddChild(_scroll);

        // Right side: empty so the scene shows, with page asides docked bottom-right.
        var aside = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            Alignment = BoxContainer.AlignmentMode.End,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        body.AddChild(aside);
        _asideHost = aside;

        foreach (MenuPage page in _tabPages)
        {
            page.Visible = false;
            _pageHost.AddChild(page);
            if (page.Aside != null)
            {
                page.Aside.Visible = false;
                page.Aside.SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd;
                _asideHost.AddChild(page.Aside);
            }
        }
    }

    private Control BuildTopBar()
    {
        var bar = new HBoxContainer { CustomMinimumSize = new Vector2(0, 64) };
        bar.AddThemeConstantOverride("separation", 6);
        bar.AddChild(Logo(44, 56));
        bar.AddChild(new Control { CustomMinimumSize = new Vector2(34, 0) });

        var group = new ButtonGroup();
        foreach (MenuPage page in _tabPages)
        {
            var tab = new Button
            {
                Text = page.Title.ToUpperInvariant(),
                ThemeTypeVariation = UiTheme.TabNav,
                ToggleMode = true,
                ButtonGroup = group,
                SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            };
            MenuPage p = page;
            tab.FocusEntered += () => ShowPage(p);
            tab.Pressed += () =>
            {
                ShowPage(p);
                FocusContent(p);
            };
            bar.AddChild(tab);
            _tabs[page] = tab;
        }

        bar.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
        bar.AddChild(KeyHint("Q / E", "SWITCH"));
        bar.AddChild(new Control { CustomMinimumSize = new Vector2(22, 0) });
        Control back = KeyHint("ESC", "BACK");
        back.MouseFilter = Control.MouseFilterEnum.Stop;
        back.MouseDefaultCursorShape = Control.CursorShape.PointingHand;
        back.GuiInput += e =>
        {
            if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
                ShowHome(true);
        };
        bar.AddChild(back);
        return bar;
    }

    /// <summary>Small keycap with an optional caption, drawn on the backdrop.</summary>
    private static Control KeyHint(string key, string caption)
    {
        var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", 8);
        var cap = new PanelContainer { ThemeTypeVariation = UiTheme.KeyCap, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
        cap.AddChild(new Label { Text = key, ThemeTypeVariation = UiTheme.KeyCapLabel });
        row.AddChild(cap);
        if (caption != null)
            row.AddChild(BackdropLabel(caption, 22));
        return row;
    }

    // Dialog: small centred panel over a dim layer.

    private void BuildDialog(Control ui)
    {
        _dialog = new Control { Visible = false };
        _dialog.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        ui.AddChild(_dialog);

        var dim = new ColorRect { Color = new Color(0.02f, 0.03f, 0.05f, 0.55f) };
        dim.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        dim.GuiInput += e =>
        {
            if (e is InputEventMouseButton { Pressed: true })
                CloseDialog();
        };
        _dialog.AddChild(dim);

        var center = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        center.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _dialog.AddChild(center);
        var panel = new PanelContainer { CustomMinimumSize = new Vector2(560, 0) };
        center.AddChild(panel);
        _dialogHost = new VBoxContainer();
        _dialogHost.AddThemeConstantOverride("separation", 10);
        panel.AddChild(_dialogHost);
        _dialogTitle = new Label { ThemeTypeVariation = UiTheme.Title };
        _dialogHost.AddChild(_dialogTitle);

        foreach (Entry entry in _entries)
        {
            if (entry.Page is not { Compact: true })
                continue;
            entry.Page.Visible = false;
            _dialogHost.AddChild(entry.Page);
        }
    }

    private void BuildWizard(Control ui)
    {
        var text = new Label { Name = "Text" };
        _wizard = new CalibrationWizard { Pilot = Pilot, Text = text };
        _wizard.AddChild(text);
        ui.AddChild(_wizard);
        _wizard.SetAnchorsPreset(Control.LayoutPreset.Center);
        _wizard.OffsetLeft = -280f;
        _wizard.OffsetRight = 280f;
        _wizard.OffsetTop = -260f;
        _wizard.OffsetBottom = 260f;
    }

    // ----- Navigation -----

    private void ShowHome(bool animate)
    {
        MenuPage from = _current;
        _section.Visible = false;
        _home.Visible = true;
        _showcase?.SetPanelOpen(false, animate);
        Animate(_home, animate);
        FocusHomeEntry(from);
    }

    private void EnterSection(MenuPage page)
    {
        bool wasOpen = InSection;
        _home.Visible = false;
        _section.Visible = true;
        ShowPage(page);
        _showcase?.SetPanelOpen(true, true);
        if (!wasOpen)
        {
            Animate(_panel, true, -Slide);
            Animate(_topBar, true);
        }
        FocusContent(page);
    }

    private void ShowPage(MenuPage page)
    {
        if (page == null)
            return;

        if (_current != page || !page.Visible)
        {
            if (_current != null)
            {
                _current.Visible = false;
                if (_current.Aside != null)
                    _current.Aside.Visible = false;
            }
            _current = page;
            page.Visible = true;
            if (page.Aside != null)
                page.Aside.Visible = true;
            page.OnShown();
            _subtitle.Text = page.Subtitle;
            _scroll.ScrollVertical = 0;
        }
        foreach ((MenuPage tabPage, Button tab) in _tabs)
            tab.SetPressedNoSignal(tabPage == page);
    }

    private void CycleTab(int step)
    {
        int index = _tabPages.IndexOf(_current);
        MenuPage next = _tabPages[(index + step + _tabPages.Count) % _tabPages.Count];
        ShowPage(next);
        _tabs[next].GrabFocus();
    }

    /// <summary>Q / E on the keyboard, LB / RB on a gamepad.</summary>
    private static int TabStep(InputEvent @event) => @event switch
    {
        InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.Q } => -1,
        InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.E } => 1,
        InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.LeftShoulder } => -1,
        InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.RightShoulder } => 1,
        _ => 0,
    };

    private void OpenDialog(MenuPage page)
    {
        foreach (Node child in _dialogHost.GetChildren())
        {
            if (child is MenuPage other)
                other.Visible = other == page;
        }
        _dialogPage = page;
        _dialogTitle.Text = page.Title.ToUpperInvariant();
        page.OnShown();
        _dialog.Visible = true;
        SetNavFocusable(false);
        Animate(_dialog, true);
        FocusContent(page);
    }

    /// <summary>Keeps keyboard focus inside the dialog while it is open.</summary>
    private void SetNavFocusable(bool focusable)
    {
        foreach (Button button in _navButtons)
            button.FocusMode = focusable ? Control.FocusModeEnum.All : Control.FocusModeEnum.None;
    }

    private void FocusHomeEntry(MenuPage page)
    {
        int index = page == null ? -1 : _entries.FindIndex(e => e.Page == page);
        _navButtons[Mathf.Max(index, 0)].CallDeferred(Control.MethodName.GrabFocus);
    }

    /// <summary>
    /// Focuses the page's first control and keeps the page scrolled to the top: follow-focus would
    /// otherwise scroll against a layout that is not settled yet when the section was just shown.
    /// </summary>
    private async void FocusContent(MenuPage page)
    {
        FirstFocusable(page)?.CallDeferred(Control.MethodName.GrabFocus);
        for (int i = 0; i < 2; i++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (_current == page)
                _scroll.ScrollVertical = 0;
        }
    }

    private static Control FirstFocusable(Node node)
    {
        foreach (Node child in node.GetChildren())
        {
            if (child is Control control && control.IsVisibleInTree() && control.FocusMode == Control.FocusModeEnum.All)
                return control;
            Control nested = FirstFocusable(child);
            if (nested != null)
                return nested;
        }
        return null;
    }

    /// <summary>Fade in, optionally sliding in from the left (the control must not be inside a container).</summary>
    private void Animate(Control control, bool animate, float fromX = 0f)
    {
        if (!animate)
        {
            control.Modulate = Colors.White;
            return;
        }
        control.Modulate = new Color(1f, 1f, 1f, 0f);
        Tween tween = control.CreateTween().SetParallel().SetEase(Tween.EaseType.Out).SetTrans(Tween.TransitionType.Cubic);
        tween.TweenProperty(control, "modulate:a", 1f, 0.2f);
        if (fromX != 0f && control.GetParent() is not Container)
        {
            control.OffsetLeft = control.OffsetRight = fromX;
            tween.TweenProperty(control, "offset_left", 0f, 0.28f);
            tween.TweenProperty(control, "offset_right", 0f, 0.28f);
        }
    }

    /// <summary>While the calibration wizard is open the menu behind it must not react to Enter or the mouse.</summary>
    private void UpdateWizardModality()
    {
        bool open = _wizard.Visible;
        if (open == _wizardWasOpen)
            return;

        _wizardWasOpen = open;
        _screens.ProcessMode = open ? ProcessModeEnum.Disabled : ProcessModeEnum.Inherit;
        if (open)
        {
            _focusBeforeWizard = GetViewport().GuiGetFocusOwner();
            _focusBeforeWizard?.ReleaseFocus();
        }
        else if (IsInstanceValid(_focusBeforeWizard))
        {
            _focusBeforeWizard.CallDeferred(Control.MethodName.GrabFocus);
        }
    }

    private void FlushSaves()
    {
        foreach (Resource resource in _pending)
            ResourceStore.Save(resource);
        _pending.Clear();
    }
}
