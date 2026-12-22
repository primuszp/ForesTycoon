using OpenTK.Mathematics;
namespace ForesTycoon.Tests;

public sealed class TimberSwayTests
{
    // A tip that swings four metres sideways between lifting and lowering, like the crane does.
    private static Vector3 Tip(float phase) => new(4 * TimberHandlingPose.Ease((phase - .44f) / .14f), 0, 4);

    [Fact]
    public void TheLogLagsBehindTheTipSettlesAndIsStillWhenTheJawsMove()
    {
        Assert.Equal(default, TimberSway.Lean(Tip, .32f, 1, .8f));
        Assert.Equal(default, TimberSway.Lean(Tip, .71f, 1, .8f));
        float starting = TimberSway.Lean(Tip, .475f, 1, .8f).X;
        Assert.InRange(starting, -.4f, -.02f);
        // Leaning back means the log itself hangs behind the tip, a little higher than straight below it.
        var still = new TimberHandlingPose(Vector3.Zero, Vector3.UnitY, 0); var hung = TimberSway.Hang(still, new(starting, 0));
        Assert.True(hung.Contact.X < -.001f && hung.Contact.Z > 0, hung.ToString());
    }

    [Fact]
    public void StrengthScalesAndDampingCalmsTheSwing()
    {
        float Largest(float strength, float damping) => Enumerable.Range(0, 80).Max(i => TimberSway.Lean(Tip, .32f + i * .005f, strength, damping).Length);
        Assert.Equal(0, Largest(0, .8f));
        Assert.True(Largest(1, .1f) > Largest(1, 4));
        Assert.True(Largest(.5f, .8f) < Largest(1, .8f));
        Assert.True(Largest(3, .05f) <= .401f);
    }
}
