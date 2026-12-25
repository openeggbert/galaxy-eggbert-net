using System.Collections.Generic;
using XnaKeys = Microsoft.Xna.Framework.Input.Keys;

namespace GalaxyEggbert.Game;

/// <summary>A keyboard on the screen for names and addresses.</summary>
public sealed class ScreenKeyboard
{
    public enum Kind : byte { Char, Shift, Backspace, Space, Cancel, Done }
    public enum Result : byte { None, Edited, Done, Cancel }
    public record struct Key(Kind Kind, char C, Rect Rect = default);

    private readonly List<Key> keys_ = [];
    private string doneLabel_ = "", cancelLabel_ = "";

    public IReadOnlyList<Key> Keys => keys_;
    public bool Shifted { get; private set; }

    public void Layout(Rect area, bool address = false)
    {
        keys_.Clear();
        const float kGap = 4.0f;
        float rowH = (area.Y1 - area.Y0 - kGap * 4.0f) / 5.0f;
        float unit = (area.X1 - area.X0 + kGap) / 10.0f;
        void Row(int index, params (Key Key, float Units)[] line)
        {
            float y0 = area.Y0 + index * (rowH + kGap);
            float x = area.X0;
            foreach (var (key, units) in line)
            {
                keys_.Add(key with { Rect = new Rect(x, y0, x + units * unit - kGap, y0 + rowH) });
                x += units * unit;
            }
        }
        (Key, float)[] Letters(string text) => text.Select(c => (new Key(Kind.Char, c), 1.0f)).ToArray();
        Row(0, Letters("1234567890"));
        Row(1, Letters("qwertyuiop"));
        Row(2, Letters("asdfghjkl-"));
        Row(3, [(new Key(Kind.Shift, '\0'), 1.5f), .. Letters("zxcvbnm"), (new Key(Kind.Backspace, '\0'), 1.5f)]);
        var cancel = new Key(Kind.Cancel, '\0');
        var done = new Key(Kind.Done, '\0');
        if (address) Row(4, (cancel, 2.5f), (new Key(Kind.Char, '.'), 2.5f), (new Key(Kind.Char, ':'), 2.5f), (done, 2.5f));
        else Row(4, (cancel, 2.5f), (new Key(Kind.Space, ' '), 5.0f), (done, 2.5f));
    }

    public void Begin(string text, bool capital = true) => Shifted = capital && text.Length == 0;
    public List<Rect> Rects() => keys_.ConvertAll(key => key.Rect);
    public int KeyAt(float x, float y) => keys_.FindIndex(key => InRect(x, y, key.Rect));

    /// <summary>Over the keyboard, on a key or between them.</summary>
    public bool Holds(float x, float y) =>
        keys_.Count != 0 && x >= keys_[0].Rect.X0 && x < keys_[^1].Rect.X1 && y >= keys_[0].Rect.Y0 && y < keys_[^1].Rect.Y1;

    public void SetActionLabels(string done, string cancel) => (doneLabel_, cancelLabel_) = (done, cancel);

    private char Shift(char c) => Shifted ? char.ToUpperInvariant(c) : c;

    public string Label(in Key key) => key.Kind switch
    {
        Kind.Char => Shift(key.C).ToString(),
        Kind.Shift => Localization.Tr("Shift"),
        Kind.Backspace => Localization.Tr("Del"),
        Kind.Space => Localization.Tr("Space"),
        Kind.Cancel => cancelLabel_.Length == 0 ? Localization.Tr("Cancel") : cancelLabel_,
        _ => doneLabel_.Length == 0 ? "OK" : doneLabel_,
    };

    public Result Press(int index, ref string text, int maxLength)
    {
        if (index < 0 || index >= keys_.Count) return Result.None;
        var key = keys_[index];
        switch (key.Kind)
        {
            case Kind.Shift:
                Shifted = !Shifted;
                return Result.Edited;
            case Kind.Backspace:
                if (text.Length != 0) text = text[..^1];
                if (text.Length == 0) Shifted = true;
                return Result.Edited;
            case Kind.Cancel: return Result.Cancel;
            case Kind.Done: return Result.Done;
            default:
                char c = Shift(key.C);
                if (text.Length < maxLength) text += c;
                if (key.Kind == Kind.Char && c != '-' && !char.IsAsciiDigit(c)) Shifted = false;
                return Result.Edited;
        }
    }

    /// <summary>A key of the real keyboard while the one on the screen is open.</summary>
    public static Result TypeKey(XnaKeys key, bool shift, ref string text, int maxLength, bool address = false)
    {
        if (key == XnaKeys.Enter) return Result.Done;
        if (key == XnaKeys.Back)
        {
            if (text.Length != 0) text = text[..^1];
            return Result.Edited;
        }
        char c = key switch
        {
            >= XnaKeys.A and <= XnaKeys.Z =>
                (char)((shift ? 'A' : 'a') + (key - XnaKeys.A)),
            >= XnaKeys.D0 and <= XnaKeys.D9 =>
                (char)('0' + (key - XnaKeys.D0)),
            >= XnaKeys.NumPad0 and <= XnaKeys.NumPad9 =>
                (char)('0' + (key - XnaKeys.NumPad0)),
            XnaKeys.Space when !address => ' ',
            XnaKeys.OemPeriod or XnaKeys.Decimal when address => '.',
            XnaKeys.OemSemicolon when address && shift => ':',
            XnaKeys.OemMinus or XnaKeys.Subtract => '-',
            _ => '\0',
        };
        if (c == '\0') return Result.None;
        if (text.Length < maxLength) text += c;
        return Result.Edited;
    }
}
