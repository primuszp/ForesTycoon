using System;

namespace ForesTycoon.Rendering
{
    /// <summary>Lazy GPU attachment: CPU construction is portable; first GPU use fixes ownership.</summary>
    public sealed class RenderResourceOwner
    {
        private RenderEnvironment environment;
        public void Check()
        {
            var candidate = environment ?? RenderDevice.Environment;
            candidate.VerifyAccess();
            environment = candidate;
        }
        public void CheckIfBound() => environment?.VerifyAccess();
    }
}
