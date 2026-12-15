namespace ForesTycoon
{
    /// <summary>Command-line frame profiling (--profile-frames and its companions).</summary>
    sealed record FrameProfileOptions(string Path, bool Pan, bool HaulPan, bool FrameOnly, int? Speed, bool Pipelined, bool CpuPasses, bool Network);
}
