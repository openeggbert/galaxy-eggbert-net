namespace GalaxyEggbert.Game;

/// <summary>A button of the network screens and the lists.</summary>
public struct PanelButton()
{
    public Rect Rect = new(0.0f, 0.0f, 0.0f, 0.0f);
    public string Label = "";
    /// <summary>The label's text scale.</summary>
    public float Size = 0.6f;
    public bool Held = false, Enabled = true;
    /// <summary>A list's row: the label at its left, on the panel's calm ground.</summary>
    public bool Row = false;
}

/// <summary>A line of text on a panel, in screen pixels: its left (or its centre) and its top.</summary>
public struct PanelLine()
{
    public string Text = "";
    public float X = 0.0f, Y = 0.0f, Size = 0.45f;
    public bool Centred = false, Faint = false;
}

public struct PanelInput()
{
    /// <summary>The button released over, the key of the keyboard on the screen that was pressed.</summary>
    public int Button = -1, KeyboardKey = -1;
    /// <summary>A click beside the keyboard while it is up.</summary>
    public bool OutsideClick = false;
}

/// <summary>What the demo positions show besides themselves: the name being typed (the keyboard in their place) and the arrows' choice.</summary>
public struct DemoSlotsExtras()
{
    public ScreenKeyboard? Keyboard = null;
    public string Draft = "";
    public bool PositionChoice = false, CollectionLink = false;
    public Rect? Focus = null;
}
