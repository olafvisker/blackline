using Blackline.Flight;
using Blackline.Net;
using Blackline.Settings;
using Godot;

namespace Blackline.UI.Menu;

/// <summary>
/// Map selection, the loadout you are about to fly and the start button (main menu only).
/// The seed row only shows for generated maps.
/// </summary>
public partial class PlayPage : MenuPage
{
    private readonly Control _seedRow;
    private readonly LineEdit _seed;
    private readonly Label _droneName = new() { ThemeTypeVariation = UiTheme.CardTitle };
    private readonly Label _droneInfo = NewMuted();
    private readonly Label _ratesName = new() { ThemeTypeVariation = UiTheme.CardTitle };
    private readonly Label _readyMap = new() { ThemeTypeVariation = UiTheme.Title };
    private readonly Label _readyInfo = new() { ThemeTypeVariation = UiTheme.Muted };

    public Button StartButton { get; }

    public override string Title => "Play";
    public override string Subtitle => "Pick a map, check your loadout and take off.";

    public PlayPage(MenuRoot root) : base(root)
    {
        AddThemeConstantOverride("separation", 10);

        AddChild(new Label { Text = "MAP", ThemeTypeVariation = UiTheme.Heading });
        var group = new ButtonGroup();
        for (int i = 0; i < GameCatalog.Maps.Length; i++)
            AddChild(MapCard(i, group));

        _seed = new LineEdit { CustomMinimumSize = new Vector2(130, 0), MaxLength = 5, Alignment = HorizontalAlignment.Center };
        _seedRow = SeedRow();
        AddChild(_seedRow);

        AddChild(new Control { CustomMinimumSize = new Vector2(0, 6) });
        AddChild(new Label { Text = "LOADOUT", ThemeTypeVariation = UiTheme.Heading });
        AddChild(LoadoutRow("DRONE", _droneName, _droneInfo, () => Root.OpenPage<DronePage>()));
        AddChild(LoadoutRow("RATES", _ratesName, null, () => Root.OpenPage<ControllerPage>()));

        AddChild(new Control { CustomMinimumSize = new Vector2(0, 6) });
        AddChild(new Label { Text = "MULTIPLAYER", ThemeTypeVariation = UiTheme.Heading });
        AddChild(MultiplayerPanel());

        StartButton = new Button { Text = "START FLIGHT", ThemeTypeVariation = UiTheme.Primary, CustomMinimumSize = new Vector2(0, 72) };
        StartButton.AddThemeFontSizeOverride("font_size", 34);
        StartButton.Pressed += Root.StartFlight;
        Aside = ReadyCard();
    }

    /// <summary>Bottom-right over the scene: what you are about to fly and the start button.</summary>
    private Control ReadyCard()
    {
        var panel = new PanelContainer { CustomMinimumSize = new Vector2(460, 0) };
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 2);
        panel.AddChild(box);
        box.AddChild(new Label { Text = "READY TO FLY", ThemeTypeVariation = UiTheme.Heading });
        box.AddChild(_readyMap);
        box.AddChild(_readyInfo);
        box.AddChild(new Control { CustomMinimumSize = new Vector2(0, 14) });
        box.AddChild(StartButton);
        return panel;
    }

    private void UpdateReady()
    {
        MapInfo map = GameCatalog.SelectedMap;
        _readyMap.Text = map.Name.ToUpperInvariant();
        string info = $"{GameCatalog.SelectedDrone.Name}   ·   {_ratesName.Text} rates";
        if (map.Seeded)
            info += $"   ·   seed {UserSettings.MapSeed}";
        _readyInfo.Text = info;
    }

    public override void OnShown()
    {
        DroneInfo drone = GameCatalog.SelectedDrone;
        _droneName.Text = drone.Name;
        _droneInfo.Text = drone.Description;
        _ratesName.Text = ControllerPage.PresetName(Profiles.Get<RateProfile>(GameCatalog.RatesPath));
        _seed.Text = UserSettings.MapSeed.ToString();
        _seedRow.Visible = GameCatalog.SelectedMap.Seeded;
        UpdateReady();
    }

    /// <summary>Tag, big name and description; the chosen map gets the red outline.</summary>
    private Button MapCard(int index, ButtonGroup group)
    {
        MapInfo map = GameCatalog.Maps[index];
        var card = new Button
        {
            ThemeTypeVariation = UiTheme.CardButton,
            ToggleMode = true,
            ButtonGroup = group,
            ButtonPressed = index == UserSettings.MapIndex,
            CustomMinimumSize = new Vector2(0, 112),
        };

        var margin = new MarginContainer { MouseFilter = MouseFilterEnum.Ignore };
        margin.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        margin.AddThemeConstantOverride("margin_left", 26);
        margin.AddThemeConstantOverride("margin_right", 22);
        margin.AddThemeConstantOverride("margin_top", 12);
        margin.AddThemeConstantOverride("margin_bottom", 12);
        var text = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore, Alignment = BoxContainer.AlignmentMode.Center };
        text.AddThemeConstantOverride("separation", 0);
        text.AddChild(new Label { Text = map.Tag, ThemeTypeVariation = UiTheme.Tag });
        text.AddChild(new Label { Text = map.Name.ToUpperInvariant(), ThemeTypeVariation = UiTheme.CardTitle });
        Label description = NewMuted();
        description.Text = map.Description;
        text.AddChild(description);
        margin.AddChild(text);
        card.AddChild(margin);

        card.Pressed += () =>
        {
            UserSettings.MapIndex = index;
            UserSettings.Notify();
            _seedRow.Visible = map.Seeded;
            UpdateReady();
        };
        return card;
    }

    /// <summary>Typeable seed plus a re-roll button, under the map cards.</summary>
    private Control SeedRow()
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 12);
        var label = new Label
        {
            Text = "District seed",
            VerticalAlignment = VerticalAlignment.Center,
            TooltipText = "Generated maps build a different district for every seed. Share a seed to fly the same layout.",
            MouseFilter = MouseFilterEnum.Pass,
        };
        row.AddChild(label);
        row.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        _seed.TextChanged += text =>
        {
            string digits = "";
            foreach (char c in text)
                if (char.IsDigit(c))
                    digits += c;
            if (digits != text)
            {
                _seed.Text = digits;
                _seed.CaretColumn = digits.Length;
            }
            if (int.TryParse(digits, out int seed) && seed > 0)
            {
                UserSettings.MapSeed = seed;
                UserSettings.Notify();
                UpdateReady();
            }
        };
        _seed.FocusExited += () => _seed.Text = UserSettings.MapSeed.ToString();
        row.AddChild(_seed);

        var reroll = new Button { Text = "NEW SEED", CustomMinimumSize = new Vector2(140, 0) };
        reroll.Pressed += () =>
        {
            UserSettings.MapSeed = (int)GD.RandRange(1, 99999);
            UserSettings.Notify();
            _seed.Text = UserSettings.MapSeed.ToString();
            UpdateReady();
        };
        row.AddChild(reroll);
        return row;
    }

    /// <summary>
    /// Direct-IP multiplayer: your name, HOST (starts the selected map for everyone who joins) or an
    /// address and JOIN (loads the host's map). Status shows what the connection is doing.
    /// </summary>
    private Control MultiplayerPanel()
    {
        var panel = new PanelContainer { ThemeTypeVariation = UiTheme.Card };
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 8);
        panel.AddChild(box);

        var name = new LineEdit { Text = UserSettings.PlayerName, MaxLength = 16, PlaceholderText = "Pilot", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        name.TextChanged += text =>
        {
            UserSettings.PlayerName = text;
            UserSettings.Notify();
        };
        box.AddChild(FieldRow("Name", name, null));

        var host = new Button { Text = "HOST", CustomMinimumSize = new Vector2(140, 0) };
        host.Pressed += () =>
        {
            if (NetSession.Host(UserSettings.PlayerName, NetSession.DefaultPort) == Error.Ok)
                Root.StartFlight();
        };
        var hostInfo = new Label
        {
            Text = $"Friends join your IP (port {NetSession.DefaultPort}, UDP).",
            ThemeTypeVariation = UiTheme.Muted,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var hostRow = new HBoxContainer();
        hostRow.AddThemeConstantOverride("separation", 12);
        hostRow.AddChild(hostInfo);
        hostRow.AddChild(host);
        box.AddChild(hostRow);

        var address = new LineEdit { Text = UserSettings.JoinAddress, PlaceholderText = "IP or IP:port", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        address.TextChanged += text =>
        {
            UserSettings.JoinAddress = text;
            UserSettings.Notify();
        };
        var join = new Button { Text = "JOIN", CustomMinimumSize = new Vector2(140, 0) };
        join.Pressed += () => NetSession.Join(UserSettings.PlayerName, UserSettings.JoinAddress);
        address.TextSubmitted += _ => NetSession.Join(UserSettings.PlayerName, UserSettings.JoinAddress);
        box.AddChild(FieldRow("Join", address, join));

        var status = new Label { ThemeTypeVariation = UiTheme.Muted, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        var leave = new Button { Text = "LEAVE", CustomMinimumSize = new Vector2(140, 0), SizeFlagsHorizontal = SizeFlags.ShrinkEnd };
        leave.Pressed += () => NetSession.Leave("Left the session");
        var statusRow = new HBoxContainer();
        statusRow.AddThemeConstantOverride("separation", 12);
        status.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        statusRow.AddChild(status);
        statusRow.AddChild(leave);
        box.AddChild(statusRow);

        void Refresh()
        {
            if (!IsInstanceValid(status))
                return;
            status.Text = NetSession.Status;
            leave.Visible = NetSession.Instance != null;
            host.Disabled = join.Disabled = NetSession.Instance != null;
        }
        NetSession.Changed += Refresh;
        TreeExiting += () => NetSession.Changed -= Refresh;
        Refresh();
        return panel;
    }

    private static Control FieldRow(string label, Control field, Control button)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 12);
        row.AddChild(new Label { Text = label, CustomMinimumSize = new Vector2(70, 0), VerticalAlignment = VerticalAlignment.Center });
        row.AddChild(field);
        if (button != null)
            row.AddChild(button);
        return row;
    }

    /// <summary>One line of the loadout: what you will fly, with a shortcut to change it.</summary>
    private static Control LoadoutRow(string tag, Label name, Label detail, System.Action change)
    {
        var panel = new PanelContainer { ThemeTypeVariation = UiTheme.Card };
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 16);
        panel.AddChild(row);

        var text = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        text.AddThemeConstantOverride("separation", 0);
        text.AddChild(new Label { Text = tag, ThemeTypeVariation = UiTheme.Tag });
        text.AddChild(name);
        if (detail != null)
            text.AddChild(detail);
        row.AddChild(text);

        var button = new Button { Text = "CHANGE", SizeFlagsVertical = SizeFlags.ShrinkCenter, CustomMinimumSize = new Vector2(120, 44) };
        button.Pressed += change;
        row.AddChild(button);
        return panel;
    }

    private static Label NewMuted() => new()
    {
        ThemeTypeVariation = UiTheme.Muted,
        AutowrapMode = TextServer.AutowrapMode.WordSmart,
        CustomMinimumSize = new Vector2(300, 0),
    };
}
