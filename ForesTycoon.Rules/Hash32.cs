namespace ForesTycoon.Rules;

/// <summary>The one integer hash finalizer (lowbias32) behind every seeded noise and random stream. Callers keep their own
/// seed mixing constants: changing those would change existing worlds.</summary>
public static class Hash32
{
    public static uint Mix(uint h)
    {
        unchecked {
            h ^= h >> 16; h *= 0x7feb352du;
            h ^= h >> 15; h *= 0x846ca68bu;
            return h ^ (h >> 16);
        }
    }
}
