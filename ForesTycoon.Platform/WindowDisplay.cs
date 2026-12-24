using System;
using System.Diagnostics;
using System.Threading;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;
using OpenTK.Windowing.GraphicsLibraryFramework;

namespace ForesTycoon.Platform;

internal sealed class DisplayUnavailableException() : Exception(
    "A GLFW nem talál aktív kijelzőt. A grafikus ablak kijelző csatlakoztatása vagy felébresztése után nyitható meg.");

internal static class WindowDisplay
{
    internal static unsafe bool TryGetWorkArea(out int x, out int y, out int width, out int height)
    {
        x = y = width = height = 0;
        var monitor = GLFW.GetPrimaryMonitor();
        if (monitor == null) return false;
        GLFW.GetMonitorWorkarea(monitor, out x, out y, out width, out height);
        return width > 0 && height > 0;
    }

    internal static IntPtr SelectMonitor(ReadOnlySpan<IntPtr> connected, IntPtr requested)
    {
        IntPtr first = IntPtr.Zero;
        foreach (IntPtr monitor in connected) {
            if (monitor == IntPtr.Zero) continue;
            if (monitor == requested) return monitor;
            if (first == IntPtr.Zero) first = monitor;
        }
        return first;
    }

    // NativeWindow queries the selected monitor's video mode even for hidden, windowed contexts.
    // A null monitor in that native call can terminate the process on Cocoa.
    internal static unsafe NativeWindowSettings Resolve(NativeWindowSettings settings)
    {
        var timer = Stopwatch.StartNew();
        do {
            var monitors = GLFW.GetMonitorsRaw(out int count);
            var connected = monitors == null ? ReadOnlySpan<IntPtr>.Empty : new ReadOnlySpan<IntPtr>(monitors, count);
            IntPtr selected = SelectMonitor(connected, settings.CurrentMonitor.Pointer);
            if (selected != IntPtr.Zero) {
                settings.CurrentMonitor = new MonitorHandle(selected);
                return settings;
            }
            Thread.Sleep(50);
            GLFW.PollEvents();
        } while (timer.ElapsedMilliseconds < 2000);
        throw new DisplayUnavailableException();
    }
}
