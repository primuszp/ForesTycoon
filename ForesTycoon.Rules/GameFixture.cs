namespace ForesTycoon.Rules;

/// <summary>What the estate puts up for its game: seats to watch it from, and places that feed it. Append only: saves store the number.</summary>
public enum GameFixture { HighSeatOpen, HighSeatClosed, HighSeatMobile, DeerFeeder, SaltLick }

/// <summary><c>Front</c>: the side it looks to, 1 to 4.</summary>
public sealed record GameFixtureSite(GameFixture Kind, int Front = 1)
{
    public bool Valid => System.Enum.IsDefined(Kind) && Front is >= 1 and <= 4;
}

public static class GameFixtures
{
    public static string Label(this GameFixture kind) => kind switch {
        GameFixture.HighSeatOpen => "Nyitott magasles", GameFixture.HighSeatClosed => "Zárt magasles", GameFixture.HighSeatMobile => "Mobil magasles",
        GameFixture.DeerFeeder => "Vadetető", _ => "Sózó"
    };
    public static string Model(this GameFixture kind) => kind switch {
        GameFixture.HighSeatOpen => "high-seat-open", GameFixture.HighSeatClosed => "high-seat-closed", GameFixture.HighSeatMobile => "high-seat-mobile",
        GameFixture.DeerFeeder => "deer-feeder", _ => "salt-lick"
    };
    /// <summary>Thousand forints.</summary>
    // shortcut: fixed prices, move them to the tuning table when they need balancing.
    public static double Price(this GameFixture kind) => kind switch {
        GameFixture.HighSeatOpen => 120, GameFixture.HighSeatClosed => 450, GameFixture.HighSeatMobile => 650, GameFixture.DeerFeeder => 90, _ => 8
    };
    public static bool Feeds(this GameFixture kind) => kind is GameFixture.DeerFeeder or GameFixture.SaltLick;
}
