using System.Collections.Generic;
using Microsoft.Xna.Framework.Input;

namespace GalaxyEggbert.Editor;

/// <summary>The editor's single commands (V, O, Delete, Back), each seen for one tick and released for one, however short the
/// press was.</summary>
public sealed class EditorCommandKeys
{
    private readonly Queue<Keys> pending_ = new();
    private bool releaseNext_;

    private static bool IsCommand(Keys key) => key is Keys.V or Keys.O or Keys.Delete or Keys.Back;

    public void Record(Keys key)
    {
        if (IsCommand(key) && pending_.Count < 256) pending_.Enqueue(key);
    }

    public void Reset()
    {
        pending_.Clear();
        releaseNext_ = true;
    }

    public KeyboardState Next(KeyboardState physical)
    {
        List<Keys> keys = [.. physical.GetPressedKeys().Where(key => !IsCommand(key))];
        if (releaseNext_) releaseNext_ = false;
        else if (pending_.TryDequeue(out var key))
        {
            keys.Add(key);
            releaseNext_ = true;
        }
        return new KeyboardState([.. keys]);
    }
}
