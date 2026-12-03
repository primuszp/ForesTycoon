namespace ForesTycoon
{
    // Verification probes driven from the command line (Program.cs). Each closes the window when its check completes.
    partial class Viewport
    {
        internal PaperFreightProbe PaperProbe { get; set; }
        internal IWildlifeObservation WildlifeProbe { get; init; }
        internal FencePassageProbe FenceProbe { get; init; }
        internal ProcessorPickupProbe PickupProbe { get; set; }
        internal OakHaulCycleProbe HaulCycle { get; set; }

        private void CheckProbes()
        {
            if (WildlifeProbe?.Check(world, simulationClock, FramebufferWidth, FramebufferHeight, p => {
                ProcessorPickupProbe.SetInspectionAngle(camera);
                FocusOn(p, 60 / DpiScale);
                SetupViewport();
            }) == true) Close();
            if (FenceProbe != null && FenceProbe.Check(world, FramebufferWidth, FramebufferHeight, p => {
                ProcessorPickupProbe.SetInspectionAngle(camera);
                FocusOn(p, FencePassageProbe.PixelsPerWorldUnit / DpiScale);
                SetupViewport();
            })) Close();
            if (PickupProbe != null) {
                if (PickupProbe.Check(world, presenter.Frame, FramebufferWidth, FramebufferHeight, simulationClock, p => {
                    ProcessorPickupProbe.SetInspectionAngle(camera);
                    FocusOn(p, 75);
                })) Close();
            }
            if (PaperProbe?.Check(world, presenter.Frame, FramebufferWidth, FramebufferHeight, simulationClock) == true) Close();
            if (HaulCycle != null) {
                if (HaulCycle.Check(world, presenter.Frame, FramebufferWidth, FramebufferHeight, simulationClock, p => {
                    ProcessorPickupProbe.SetInspectionAngle(camera);
                    FocusOn(p, OakHaulCycleProbe.InspectionScale / DpiScale);
                    SetupViewport();
                })) Close();
            }
        }
    }
}
