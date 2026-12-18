using System;
using System.Globalization;

namespace ForesTycoon.Rules;

/// <summary>The project's one colour text form, <c>#RRGGBB</c>.</summary>
public static class RgbHex
{
    public static bool TryParse(string hex, out uint rgb)
    {
        rgb = 0;
        return hex is { Length: 7 } && hex[0] == '#' && uint.TryParse(hex.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out rgb);
    }
    public static bool IsValid(string hex) => TryParse(hex, out _);
    /// <summary>From the packed 0xAABBGGRR form the soil catalog stores.</summary>
    public static string FromPackedAbgr(uint packed) => $"#{packed & 255:X2}{(packed >> 8) & 255:X2}{(packed >> 16) & 255:X2}";
}
