using System;
using System.IO;
using System.Text.Json;

namespace ForesTycoon;

/// <summary>What the game keeps about an estate beside its save: the row in the load list, the stakes and the first-steps card.</summary>
internal sealed record EstateSession(string Scene = null, string Name = null, long Year = 0, int Month = 0, double Balance = 0,
    DateTime SavedUtc = default, bool FreePlay = true, bool Warned = false, bool CompletedShown = false,
    int FirstStepsDone = 0, bool FirstStepsClosed = false, long StakesYear = 0, int FirstStepsSeen = 0, int FirstStepsStart = -1)
{
    private static string Beside(string saveFile) => saveFile + ".session.json";

    /// <summary>A save without its session file, or with a damaged one, is a free-play estate: it can never go bankrupt.</summary>
    internal static EstateSession Read(string saveFile)
    {
        try { return JsonSerializer.Deserialize<EstateSession>(File.ReadAllText(Beside(saveFile))) ?? new(); }
        catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    internal void Write(string saveFile)
    {
        string temporary = Beside(saveFile) + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(this));
        File.Move(temporary, Beside(saveFile), overwrite: true);
    }
}
