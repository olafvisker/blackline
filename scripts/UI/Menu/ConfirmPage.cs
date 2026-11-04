using System;
using Godot;

namespace Blackline.UI.Menu;

/// <summary>A question with Cancel and one action, shown as a centred dialog (quit / back to main menu).</summary>
public partial class ConfirmPage : MenuPage
{
    private readonly string _title;
    private readonly string _subtitle;

    public override string Title => _title;
    public override string Subtitle => _subtitle;
    public override bool Compact => true;

    public ConfirmPage(MenuRoot root, string title, string subtitle, string message, string buttonText, Action action, bool danger = true)
        : base(root)
    {
        _title = title;
        _subtitle = subtitle;
        AddChild(new Label { Text = message, AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(420, 0) });
        AddChild(new Control { CustomMinimumSize = new Vector2(0, 18) });

        var buttons = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
        buttons.AddThemeConstantOverride("separation", 12);
        // Cancel first so a stray Enter never quits.
        var cancel = new Button { Text = "CANCEL", CustomMinimumSize = new Vector2(150, 56) };
        cancel.Pressed += Root.CloseDialog;
        buttons.AddChild(cancel);
        var confirm = new Button { Text = buttonText, ThemeTypeVariation = danger ? UiTheme.Danger : UiTheme.Primary, CustomMinimumSize = new Vector2(0, 56) };
        confirm.Pressed += action;
        buttons.AddChild(confirm);
        AddChild(buttons);
    }
}
