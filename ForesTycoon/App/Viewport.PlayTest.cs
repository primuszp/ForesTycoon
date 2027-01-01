using System;
using System.IO;

namespace ForesTycoon;

// A play test on the real window: with FORESTYCOON_PLAY_DIR set, a file shot.txt there asks for a picture of the next frame.
sealed partial class Viewport
{
    private static readonly string playDirectory = Environment.GetEnvironmentVariable("FORESTYCOON_PLAY_DIR");

    private void TakeAskedPicture()
    {
        if (string.IsNullOrEmpty(playDirectory)) return;
        string ask = Path.Combine(playDirectory, "shot.txt");
        if (!File.Exists(ask)) return;
        string name = File.ReadAllText(ask).Trim();
        if (name.Length == 0) return;
        FramebufferCapture.SavePng(Path.Combine(playDirectory, Path.GetFileName(name) + ".png"), FramebufferWidth, FramebufferHeight);
        File.Delete(ask);
    }
}
