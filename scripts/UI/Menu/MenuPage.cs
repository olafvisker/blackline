using System;
using System.Collections.Generic;
using Godot;

namespace Blackline.UI.Menu;

/// <summary>
/// One section of the menu, shown in the left column under the tab bar (or, when
/// <see cref="Compact"/>, as a small centred dialog). Built entirely in code.
/// </summary>
public abstract partial class MenuPage : VBoxContainer
{
    protected readonly MenuRoot Root;
    protected readonly List<SettingRow> Rows = new();

    protected MenuPage(MenuRoot root)
    {
        Root = root;
        AddThemeConstantOverride("separation", 6);
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
    }

    public abstract string Title { get; }
    public virtual string Subtitle => "";
    /// <summary>Confirmations: opened as a centred dialog from the home navigation instead of as a tab.</summary>
    public virtual bool Compact => false;
    /// <summary>Optional control placed bottom-right over the 3D scene while this page is open (e.g. the start card).</summary>
    public Control Aside { get; protected set; }

    public virtual void OnShown() => RefreshRows();

    protected void RefreshRows()
    {
        foreach (SettingRow row in Rows)
            row.Refresh();
    }

    protected T Add<T>(Node parent, T child) where T : Node
    {
        parent.AddChild(child);
        return child;
    }

    protected void Heading(Container parent, string text)
    {
        parent.AddChild(new Control { CustomMinimumSize = new Vector2(0, 10) });
        parent.AddChild(new Label { Text = text.ToUpperInvariant(), ThemeTypeVariation = UiTheme.Heading });
        parent.AddChild(new HSeparator());
    }

    protected void Note(Container parent, string text)
    {
        parent.AddChild(new Label
        {
            Text = text,
            ThemeTypeVariation = UiTheme.Muted,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            CustomMinimumSize = new Vector2(400, 0),
        });
    }

    protected NumberRow Number(Container parent, string label, float min, float max, float step,
        Func<float> get, Action<float> set, Action changed, string suffix = "", string tip = "")
    {
        var row = new NumberRow(label, min, max, step, get, set, changed, suffix, tip);
        parent.AddChild(row);
        Rows.Add(row);
        return row;
    }

    protected ToggleRow Toggle(Container parent, string label, Func<bool> get, Action<bool> set, Action changed, string tip = "")
    {
        var row = new ToggleRow(label, get, set, changed, tip);
        parent.AddChild(row);
        Rows.Add(row);
        return row;
    }

    protected ChoiceRow Choice(Container parent, string label, string[] choices, Func<int> get, Action<int> set, Action changed, string tip = "")
    {
        var row = new ChoiceRow(label, choices, get, set, changed, tip);
        parent.AddChild(row);
        Rows.Add(row);
        return row;
    }

    protected VBoxContainer Tab(TabContainer tabs, string name)
    {
        var box = new VBoxContainer { Name = name };
        box.AddThemeConstantOverride("separation", 6);
        tabs.AddChild(box);
        return box;
    }

    protected static TabContainer NewTabs() => new() { SizeFlagsHorizontal = SizeFlags.ExpandFill };

    protected Button ActionButton(Container parent, string text, Action pressed, string variation = "")
    {
        var button = new Button { Text = text, ThemeTypeVariation = variation, SizeFlagsHorizontal = SizeFlags.ShrinkBegin };
        button.Pressed += pressed;
        parent.AddChild(button);
        return button;
    }
}
