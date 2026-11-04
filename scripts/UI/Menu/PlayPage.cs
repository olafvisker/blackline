using Blackline.Flight;
using Blackline.Net;
using Blackline.Settings;
using Godot;

namespace Blackline.UI.Menu;

/// <summary>
/// Choose how to fly (solo, host or join), the map, and go: one big button does the right thing
/// for the chosen mode. Joining hides the map picker - the host decides. The drone and rates are
/// changed on their own pages; the ready card just names them.
/// </summary>
public partial class PlayPage : MenuPage
{
    public enum SessionMode
    {
        Solo,
        Host,
        Join,
    }

    /// <summary>Remembered while the game runs, so coming back to the menu keeps your choice.</summary>
    private static SessionMode _mode = SessionMode.Solo;

    private readonly Control _seedRow;
    private readonly LineEdit _seed;
    private readonly VBoxContainer _mapSection = new();
    private readonly Control _nameRow;
    private readonly Control _joinRow;
    private readonly Label _hostNote = NewMuted();
    private readonly Label _joinNote = NewMuted();
    private readonly Label _readyHeading = new() { ThemeTypeVariation = UiTheme.Heading };
    private readonly Label _readyMap = new() { ThemeTypeVariation = UiTheme.Title };
    private readonly Label _readyInfo = new() { ThemeTypeVariation = UiTheme.Muted };
    private readonly Label _readyStatus = new() { ThemeTypeVariation = UiTheme.Muted, AutowrapMode = TextServer.AutowrapMode.WordSmart };

    public Button StartButton { get; }

    public override string Title => "Play";
    public override string Subtitle => "Fly alone or with friends: pick a mode and a map, then take off.";

    public PlayPage(MenuRoot root) : base(root)
    {
        AddThemeConstantOverride("separation", 10);

        // Session mode: one segmented choice instead of separate host/join buttons.
        AddChild(new Label { Text = "MODE", ThemeTypeVariation = UiTheme.Heading });
        var modes = new HBoxContainer();
        modes.AddThemeConstantOverride("separation", 8);
        var group = new ButtonGroup();
        foreach (SessionMode mode in new[] { SessionMode.Solo, SessionMode.Host, SessionMode.Join })
        {
            var button = new Button
            {
                Text = mode.ToString().ToUpperInvariant(),
                ToggleMode = true,
                ButtonGroup = group,
                ButtonPressed = mode == _mode,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                CustomMinimumSize = new Vector2(0, 52),
            };
            button.Pressed += () => SetMode(mode);
            modes.AddChild(button);
        }
        AddChild(modes);

        var name = new LineEdit { Text = UserSettings.PlayerName, MaxLength = 16, PlaceholderText = "Pilot", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        name.TextChanged += text =>
        {
            UserSettings.PlayerName = text;
            UserSettings.Notify();
        };
        _nameRow = FieldRow("Your name", name);
        AddChild(_nameRow);

        var address = new LineEdit { Text = UserSettings.JoinAddress, PlaceholderText = "IP or IP:port", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        address.TextChanged += text =>
        {
            UserSettings.JoinAddress = text;
            UserSettings.Notify();
            UpdateReady();
        };
        address.TextSubmitted += _ => Go();
        _joinRow = FieldRow("Host IP", address);
        AddChild(_joinRow);

        _hostNote.Text = $"Friends pick JOIN and enter your IP. UDP port {NetSession.DefaultPort} must be reachable: forward it on your router, or all join the same Tailscale / ZeroTier network.";
        _joinNote.Text = "The host picks the map; it loads as soon as you are connected.";
        AddChild(_hostNote);
        AddChild(_joinNote);

        // Map picker (solo and host).
        _mapSection.AddThemeConstantOverride("separation", 10);
        _mapSection.AddChild(new Control { CustomMinimumSize = new Vector2(0, 4) });
        _mapSection.AddChild(new Label { Text = "MAP", ThemeTypeVariation = UiTheme.Heading });
        var maps = new ButtonGroup();
        for (int i = 0; i < GameCatalog.Maps.Length; i++)
            _mapSection.AddChild(MapCard(i, maps));
        _seed = new LineEdit { CustomMinimumSize = new Vector2(130, 0), MaxLength = 5, Alignment = HorizontalAlignment.Center };
        _seedRow = SeedRow();
        _mapSection.AddChild(_seedRow);
        AddChild(_mapSection);

        StartButton = new Button { ThemeTypeVariation = UiTheme.Primary, CustomMinimumSize = new Vector2(0, 72) };
        StartButton.AddThemeFontSizeOverride("font_size", 34);
        StartButton.Pressed += Go;
        Aside = ReadyCard();

        NetSession.Changed += UpdateReady;
        TreeExiting += () => NetSession.Changed -= UpdateReady;
        SetMode(_mode);
    }

    private void SetMode(SessionMode mode)
    {
        _mode = mode;
        bool online = mode != SessionMode.Solo;
        _nameRow.Visible = online;
        _joinRow.Visible = mode == SessionMode.Join;
        _hostNote.Visible = mode == SessionMode.Host;
        _joinNote.Visible = mode == SessionMode.Join;
        _mapSection.Visible = mode != SessionMode.Join;
        UpdateReady();
    }

    /// <summary>The one action: fly solo, host and fly, or join (pressing again while connecting cancels).</summary>
    private void Go()
    {
        switch (_mode)
        {
            case SessionMode.Solo:
                NetSession.Leave();
                Root.StartFlight();
                break;
            case SessionMode.Host:
                if (NetSession.Host(UserSettings.PlayerName, NetSession.DefaultPort) == Error.Ok)
                    Root.StartFlight();
                break;
            case SessionMode.Join:
                if (NetSession.Instance != null)
                    NetSession.Leave("Cancelled");
                else
                    NetSession.Join(UserSettings.PlayerName, UserSettings.JoinAddress);
                break;
        }
        UpdateReady();
    }

    /// <summary>Bottom-right over the scene: what you are about to do and the button that does it.</summary>
    private Control ReadyCard()
    {
        var panel = new PanelContainer { CustomMinimumSize = new Vector2(460, 0) };
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 2);
        panel.AddChild(box);
        box.AddChild(_readyHeading);
        box.AddChild(_readyMap);
        box.AddChild(_readyInfo);
        box.AddChild(_readyStatus);
        box.AddChild(new Control { CustomMinimumSize = new Vector2(0, 14) });
        box.AddChild(StartButton);
        return panel;
    }

    private void UpdateReady()
    {
        if (!IsInstanceValid(StartButton))
            return;
        MapInfo map = GameCatalog.SelectedMap;
        string rates = ControllerPage.PresetName(Profiles.Get<RateProfile>(GameCatalog.RatesPath));
        string loadout = $"{GameCatalog.SelectedDrone.Name}   ·   {rates} rates";

        switch (_mode)
        {
            case SessionMode.Join:
                bool connecting = NetSession.Instance != null;
                _readyHeading.Text = "JOIN A SESSION";
                _readyMap.Text = string.IsNullOrWhiteSpace(UserSettings.JoinAddress) ? "ENTER AN IP" : UserSettings.JoinAddress.Trim().ToUpperInvariant();
                _readyInfo.Text = loadout;
                StartButton.Text = connecting ? "CANCEL" : "JOIN";
                break;
            default:
                _readyHeading.Text = _mode == SessionMode.Host ? "HOST A SESSION" : "READY TO FLY";
                _readyMap.Text = map.Name.ToUpperInvariant();
                _readyInfo.Text = map.Seeded ? $"{loadout}   ·   seed {UserSettings.MapSeed}" : loadout;
                StartButton.Text = _mode == SessionMode.Host ? "HOST FLIGHT" : "START FLIGHT";
                break;
        }
        _readyStatus.Text = _mode == SessionMode.Solo ? "" : NetSession.Status;
        _readyStatus.Visible = _readyStatus.Text != "";
    }

    public override void OnShown()
    {
        _seed.Text = UserSettings.MapSeed.ToString();
        _seedRow.Visible = GameCatalog.SelectedMap.Seeded;
        UpdateReady();
    }

    private static Control FieldRow(string label, Control field)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 12);
        row.AddChild(new Label { Text = label, CustomMinimumSize = new Vector2(110, 0), VerticalAlignment = VerticalAlignment.Center });
        row.AddChild(field);
        return row;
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

    private static Label NewMuted() => new()
    {
        ThemeTypeVariation = UiTheme.Muted,
        AutowrapMode = TextServer.AutowrapMode.WordSmart,
        CustomMinimumSize = new Vector2(300, 0),
    };
}
