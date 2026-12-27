using System;
using System.Threading.Tasks;

namespace GalaxyEggbert.Game;

/// <summary>Work beside the main thread. The web page has only the one: there it is done at once.</summary>
public static class Work
{
    /// <summary>f(0) .. f(count - 1), at the same time where the platform can.</summary>
    public static void Each(int count, Action<int> f)
    {
        if (OperatingSystem.IsBrowser())
            for (int i = 0; i < count; ++i) f(i);
        else Parallel.For(0, count, f);
    }

    public static Task<T> Start<T>(Func<T> f) => OperatingSystem.IsBrowser() ? Task.FromResult(f()) : Task.Run(f);
}
