using Godot;

namespace Blackline.UI.Menu;

/// <summary>
/// Clean light theme with a red accent and condensed display type (in the spirit of THE FINALS),
/// built in code so the menu needs no theme file. Navigation sits directly on the 3D backdrop in
/// big condensed capitals; pages live on a frosted white panel.
/// </summary>
public static class UiTheme
{
    public static readonly Color Bg = new(0.93f, 0.94f, 0.95f);
    public static readonly Color Panel = new(0.97f, 0.975f, 0.98f, 0.93f);
    public static readonly Color Raised = new(0.88f, 0.895f, 0.91f);
    public static readonly Color RaisedHover = new(0.82f, 0.84f, 0.865f);
    public static readonly Color Accent = new(0.89f, 0.15f, 0.12f);
    public static readonly Color Text = new(0.08f, 0.09f, 0.11f);
    public static readonly Color Dim = new(0.42f, 0.45f, 0.5f);
    /// <summary>Text drawn straight on the 3D backdrop.</summary>
    public static readonly Color OnBackdrop = new(0.97f, 0.97f, 0.98f, 0.82f);

    public static readonly Font Body = GD.Load<Font>("res://assets/fonts/Barlow-Medium.ttf");
    public static readonly Font BodyStrong = GD.Load<Font>("res://assets/fonts/Barlow-SemiBold.ttf");
    public static readonly Font Display = GD.Load<Font>("res://assets/fonts/BarlowCondensed-Bold.ttf");
    public static readonly Font DisplaySemi = GD.Load<Font>("res://assets/fonts/BarlowCondensed-SemiBold.ttf");
    public static readonly Font Logo = GD.Load<Font>("res://assets/fonts/BarlowCondensed-BoldItalic.ttf");
    public static readonly Texture2D Chevron = GD.Load<Texture2D>("res://assets/ui/chevron.svg");

    public const string Nav = "NavButton";
    public const string Primary = "PrimaryButton";
    public const string Danger = "DangerButton";
    public const string Title = "TitleLabel";
    public const string Heading = "HeadingLabel";
    public const string Muted = "MutedLabel";
    public const string Card = "CardPanel";
    public const string CardButton = "CardButton";
    public const string CardTitle = "CardTitleLabel";
    public const string Tag = "TagLabel";
    public const string TabNav = "TabNavButton";
    public const string KeyCap = "KeyCapPanel";
    public const string KeyCapLabel = "KeyCapLabel";

    public static StyleBoxFlat Box(Color bg, int radius = 3, Color? border = null, int borderWidth = 0, float marginH = 14, float marginV = 8)
    {
        var box = new StyleBoxFlat { BgColor = bg };
        box.SetCornerRadiusAll(radius);
        if (border is Color color)
        {
            box.BorderColor = color;
            box.SetBorderWidthAll(borderWidth);
        }
        box.ContentMarginLeft = box.ContentMarginRight = marginH;
        box.ContentMarginTop = box.ContentMarginBottom = marginV;
        return box;
    }

    private static StyleBoxFlat FocusRing(int radius = 3)
    {
        StyleBoxFlat ring = Box(Colors.Transparent, radius, Accent, 2);
        ring.DrawCenter = false;
        return ring;
    }

    public static Theme Create()
    {
        var theme = new Theme { DefaultFont = Body, DefaultFontSize = 18 };
        theme.SetColor("font_color", "Label", Text);

        StyleButtons(theme);
        StyleNavButton(theme);
        StyleTabNav(theme);
        StyleVariantButton(theme, Primary, Accent, Accent.Lightened(0.12f), Colors.White);
        StyleVariantButton(theme, Danger, Text, Text.Lightened(0.2f), Colors.White);
        StyleLabels(theme);
        StyleSlider(theme);
        StyleTextFields(theme);
        StylePopups(theme);
        StyleTabs(theme);

        StyleCardButton(theme);
        StyleSpinBox(theme);

        theme.SetStylebox("panel", "PanelContainer", Box(Panel, 4, null, 0, 32, 26));
        theme.SetTypeVariation(Card, "PanelContainer");
        theme.SetStylebox("panel", Card, Box(new Color(1f, 1f, 1f, 0.7f), 3, Raised, 1, 16, 12));
        theme.SetStylebox("separator", "HSeparator", new StyleBoxLine { Color = Raised, Thickness = 2 });
        return theme;
    }

    private static void StyleButtons(Theme theme)
    {
        foreach (string type in new[] { "Button", "OptionButton", "CheckButton" })
        {
            theme.SetStylebox("normal", type, Box(Raised));
            theme.SetStylebox("hover", type, Box(RaisedHover));
            theme.SetStylebox("pressed", type, Box(Text));
            theme.SetStylebox("hover_pressed", type, Box(Text.Lightened(0.15f)));
            theme.SetStylebox("focus", type, FocusRing());
            theme.SetStylebox("disabled", type, Box(Bg));
            theme.SetColor("font_color", type, Text);
            theme.SetColor("font_hover_color", type, Text);
            theme.SetColor("font_pressed_color", type, Colors.White);
            theme.SetColor("font_hover_pressed_color", type, Colors.White);
            theme.SetColor("font_focus_color", type, Text);
            theme.SetColor("font_disabled_color", type, Dim);
            theme.SetFont("font", type, BodyStrong);
        }

        // Toggles are drawn on the row background, not as a button.
        foreach (string state in new[] { "normal", "hover", "pressed", "hover_pressed" })
            theme.SetStylebox(state, "CheckButton", Box(Colors.Transparent, 3, null, 0, 4, 4));
        theme.SetColor("font_pressed_color", "CheckButton", Text);
        theme.SetColor("font_hover_pressed_color", "CheckButton", Text);
    }

    /// <summary>
    /// Big condensed capitals on the backdrop; the highlighted one (keyboard focus, and the mouse
    /// moves the focus) becomes a white bar with a chevron.
    /// </summary>
    private static void StyleNavButton(Theme theme)
    {
        theme.SetTypeVariation(Nav, "Button");
        StyleBoxFlat normal = Box(Colors.Transparent, 3, null, 0, 26, 2);
        StyleBoxFlat selected = Box(new Color(0.97f, 0.97f, 0.97f, 0.97f), 3, null, 0, 26, 2);
        theme.SetStylebox("normal", Nav, normal);
        theme.SetStylebox("hover", Nav, selected);
        theme.SetStylebox("pressed", Nav, selected);
        theme.SetStylebox("hover_pressed", Nav, selected);
        theme.SetStylebox("focus", Nav, selected);
        theme.SetColor("font_color", Nav, OnBackdrop);
        theme.SetColor("font_shadow_color", Nav, new Color(0f, 0f, 0f, 0.18f));
        theme.SetConstant("shadow_offset_y", Nav, 2);
        theme.SetColor("icon_normal_color", Nav, Colors.Transparent);
        foreach (string state in new[] { "hover", "focus", "pressed", "hover_pressed" })
        {
            theme.SetColor($"font_{state}_color", Nav, Text);
            theme.SetColor($"icon_{state}_color", Nav, Text);
        }
        theme.SetFont("font", Nav, Display);
        theme.SetFontSize("font_size", Nav, 46);
    }

    /// <summary>Section tabs in the top bar: white capitals on the backdrop, the open one underlined in red.</summary>
    private static void StyleTabNav(Theme theme)
    {
        theme.SetTypeVariation(TabNav, "Button");
        StyleBoxFlat Tab(Color bg, int underline)
        {
            StyleBoxFlat box = Box(bg, 0, Accent, 0, 16, 4);
            box.BorderWidthBottom = underline;
            return box;
        }
        theme.SetStylebox("normal", TabNav, Tab(Colors.Transparent, 0));
        theme.SetStylebox("hover", TabNav, Tab(new Color(1f, 1f, 1f, 0.16f), 0));
        theme.SetStylebox("pressed", TabNav, Tab(Colors.Transparent, 4));
        theme.SetStylebox("hover_pressed", TabNav, Tab(new Color(1f, 1f, 1f, 0.16f), 4));
        theme.SetStylebox("focus", TabNav, Box(Colors.Transparent, 2, Colors.White, 2, 16, 4));
        theme.SetColor("font_color", TabNav, new Color(1f, 1f, 1f, 0.72f));
        foreach (string state in new[] { "hover", "focus", "pressed", "hover_pressed" })
            theme.SetColor($"font_{state}_color", TabNav, Colors.White);
        theme.SetColor("font_shadow_color", TabNav, new Color(0f, 0f, 0f, 0.2f));
        theme.SetConstant("shadow_offset_y", TabNav, 2);
        theme.SetFont("font", TabNav, Display);
        theme.SetFontSize("font_size", TabNav, 32);

        theme.SetTypeVariation(KeyCap, "PanelContainer");
        theme.SetStylebox("panel", KeyCap, Box(new Color(1f, 1f, 1f, 0.9f), 3, null, 0, 8, 1));
        theme.SetTypeVariation(KeyCapLabel, "Label");
        theme.SetFont("font", KeyCapLabel, DisplaySemi);
        theme.SetFontSize("font_size", KeyCapLabel, 18);
        theme.SetColor("font_color", KeyCapLabel, Text);
    }

    private static void StyleVariantButton(Theme theme, string name, Color fill, Color hover, Color text)
    {
        theme.SetTypeVariation(name, "Button");
        theme.SetStylebox("normal", name, Box(fill, 3, null, 0, 28, 10));
        theme.SetStylebox("hover", name, Box(hover, 3, null, 0, 28, 10));
        theme.SetStylebox("pressed", name, Box(fill.Darkened(0.2f), 3, null, 0, 28, 10));
        theme.SetStylebox("focus", name, Ring(Box(Colors.Transparent, 3, Text, 3, 28, 10)));
        foreach (string color in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_focus_color" })
            theme.SetColor(color, name, text);
        theme.SetFont("font", name, Display);
        theme.SetFontSize("font_size", name, 28);
    }

    /// <summary>
    /// Selectable card (maps), in the style of THE FINALS: a flat, square white tile with a hairline
    /// border; the chosen one gets a crisp, even red outline and a red underline - no fat side bar,
    /// and the text stays readable.
    /// </summary>
    private static void StyleCardButton(Theme theme)
    {
        theme.SetTypeVariation(CardButton, "Button");
        StyleBoxFlat Tile(Color bg, Color border, int width, int underline)
        {
            StyleBoxFlat box = Box(bg, 0, border, width, 22, 14);
            box.BorderWidthBottom = underline;
            return box;
        }
        var white = new Color(1f, 1f, 1f, 0.72f);
        theme.SetStylebox("normal", CardButton, Tile(white, Raised, 1, 1));
        theme.SetStylebox("hover", CardButton, Tile(Colors.White, RaisedHover, 1, 1));
        theme.SetStylebox("pressed", CardButton, Tile(Colors.White, Accent, 2, 5));
        theme.SetStylebox("hover_pressed", CardButton, Tile(Colors.White, Accent, 2, 5));
        // Dark ring so keyboard focus is never confused with the red "selected" outline.
        theme.SetStylebox("focus", CardButton, Ring(Box(Colors.Transparent, 0, Text, 2)));
    }

    /// <summary>The number box next to sliders: no spinner arrows, the slider and arrow keys do that job.</summary>
    private static void StyleSpinBox(Theme theme)
    {
        var none = new ImageTexture();
        foreach (string icon in new[] { "updown", "up", "up_hover", "up_pressed", "up_disabled", "down", "down_hover", "down_pressed", "down_disabled" })
            theme.SetIcon(icon, "SpinBox", none);
        theme.SetConstant("buttons_width", "SpinBox", 0);
        theme.SetConstant("field_and_buttons_separation", "SpinBox", 0);
    }

    private static StyleBoxFlat Ring(StyleBoxFlat box)
    {
        box.DrawCenter = false;
        return box;
    }

    private static void StyleLabels(Theme theme)
    {
        theme.SetTypeVariation(Title, "Label");
        theme.SetFont("font", Title, Display);
        theme.SetFontSize("font_size", Title, 48);
        theme.SetColor("font_color", Title, Text);

        theme.SetTypeVariation(Heading, "Label");
        theme.SetFont("font", Heading, DisplaySemi);
        theme.SetFontSize("font_size", Heading, 24);
        theme.SetColor("font_color", Heading, Accent);

        theme.SetTypeVariation(CardTitle, "Label");
        theme.SetFont("font", CardTitle, Display);
        theme.SetFontSize("font_size", CardTitle, 30);
        theme.SetColor("font_color", CardTitle, Text);

        theme.SetTypeVariation(Tag, "Label");
        theme.SetFont("font", Tag, DisplaySemi);
        theme.SetFontSize("font_size", Tag, 16);
        theme.SetColor("font_color", Tag, Dim);

        theme.SetTypeVariation(Muted, "Label");
        theme.SetFontSize("font_size", Muted, 15);
        theme.SetColor("font_color", Muted, Dim);
    }

    private static void StyleSlider(Theme theme)
    {
        theme.SetStylebox("slider", "HSlider", Box(Raised, 2, null, 0, 0, 3));
        theme.SetStylebox("grabber_area", "HSlider", Box(Accent, 2, null, 0, 0, 3));
        theme.SetStylebox("grabber_area_highlight", "HSlider", Box(Accent.Lightened(0.1f), 2, null, 0, 0, 3));
        theme.SetIcon("grabber", "HSlider", Circle(20, Text));
        theme.SetIcon("grabber_highlight", "HSlider", Circle(20, Accent));
        theme.SetIcon("grabber_disabled", "HSlider", Circle(20, Dim));
    }

    private static void StyleTextFields(Theme theme)
    {
        theme.SetStylebox("normal", "LineEdit", Box(Raised, 3, null, 0, 10, 6));
        theme.SetStylebox("focus", "LineEdit", Box(Raised, 3, Accent, 2, 10, 6));
        theme.SetStylebox("read_only", "LineEdit", Box(Bg, 3, null, 0, 10, 6));
        theme.SetColor("font_color", "LineEdit", Text);
        theme.SetColor("caret_color", "LineEdit", Accent);
        theme.SetColor("selection_color", "LineEdit", new Color(Accent, 0.3f));
    }

    private static void StylePopups(Theme theme)
    {
        theme.SetStylebox("panel", "PopupMenu", Box(new Color(0.98f, 0.98f, 0.99f), 3, Raised, 1, 6, 6));
        theme.SetStylebox("hover", "PopupMenu", Box(Raised, 2, null, 0, 8, 6));
        theme.SetColor("font_color", "PopupMenu", Text);
        theme.SetColor("font_hover_color", "PopupMenu", Text);
        theme.SetConstant("v_separation", "PopupMenu", 8);
    }

    private static void StyleTabs(Theme theme)
    {
        StyleBoxFlat selected = Box(Colors.Transparent, 0, Accent, 0, 22, 10);
        selected.BorderWidthBottom = 3;
        theme.SetStylebox("tab_selected", "TabContainer", selected);
        theme.SetStylebox("tab_unselected", "TabContainer", Box(Colors.Transparent, 0, null, 0, 22, 10));
        theme.SetStylebox("tab_hovered", "TabContainer", Box(Raised, 0, null, 0, 22, 10));
        theme.SetStylebox("tab_focus", "TabContainer", FocusRing(2));
        theme.SetStylebox("panel", "TabContainer", Box(Colors.Transparent, 0, null, 0, 0, 14));
        theme.SetColor("font_selected_color", "TabContainer", Text);
        theme.SetColor("font_unselected_color", "TabContainer", Dim);
        theme.SetColor("font_hovered_color", "TabContainer", Text);
        theme.SetFont("font", "TabContainer", Display);
        theme.SetFontSize("font_size", "TabContainer", 24);
    }

    private static ImageTexture Circle(int diameter, Color color)
    {
        var image = Image.CreateEmpty(diameter, diameter, false, Image.Format.Rgba8);
        float radius = diameter / 2f;
        for (int y = 0; y < diameter; y++)
        {
            for (int x = 0; x < diameter; x++)
            {
                float distance = new Vector2(x + 0.5f - radius, y + 0.5f - radius).Length();
                image.SetPixel(x, y, new Color(color, Mathf.Clamp(radius - distance, 0f, 1f)));
            }
        }
        return ImageTexture.CreateFromImage(image);
    }
}
