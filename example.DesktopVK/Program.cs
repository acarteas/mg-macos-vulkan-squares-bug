#nullable enable

using System;
using System.IO;

namespace Example.DesktopVK;

internal static class Program
{
    private static void Main()
    {
        Directory.SetCurrentDirectory(AppContext.BaseDirectory);

        using var game = new SmokePocGame();
        game.Run();
    }
}