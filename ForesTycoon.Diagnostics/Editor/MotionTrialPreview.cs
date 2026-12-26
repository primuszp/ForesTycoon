using System;
using System.Collections.Generic;
using System.IO;
using ForesTycoon.Rules;
using OpenTK.Graphics.OpenGL;
using OpenTK.Mathematics;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;

namespace ForesTycoon.Editor;

/// <summary>Pictures of a motion trial at chosen moments: --motion-trial kind motion output [seconds…] [half-height] [yaw°] [forester-car.glb].</summary>
internal static class MotionTrialPreview
{
    internal static void Run(string[] args)
    {
        int kind = int.Parse(args[0]); var motion = Enum.Parse<TrialMotion>(args[1]); Directory.CreateDirectory(args[2]);
        float half = args.Length > 4 ? float.Parse(args[4], System.Globalization.CultureInfo.InvariantCulture) : 5;
        float yaw = args.Length > 5 ? float.Parse(args[5], System.Globalization.CultureInfo.InvariantCulture) : -45;
        using var window = new NativeWindow(new NativeWindowSettings { StartVisible = false, ClientSize = new(900, 600),
            API = ContextAPI.OpenGL, APIVersion = new(3, 3), Profile = ContextProfile.Core });
        window.Context.MakeCurrent(); RenderDevice.Initialize();
        try {
            var project = RuleProject.CreateDefault();
            if (kind == MotionTrial.Car && args.Length > 6)
                project.Presentation.SceneModels[SceneModels.ForesterCar] = new() { File = args[6] };
            using var rules = new MotionRules(project);
            using var trial = new MotionTrial(kind, motion, rules);
            using var renderer = new MotionTrialRenderer();
            Console.WriteLine($"{MotionTrial.Name(motion)}: {trial.Duration:0.0} s; {string.Join(" | ", trial.Warnings)}");
            var times = new List<double>();
            foreach (string part in args.Length > 3 ? args[3].Split(',') : ["0"])
                times.Add(part.EndsWith('%') ? double.Parse(part[..^1]) / 100 * trial.Duration : double.Parse(part, System.Globalization.CultureInfo.InvariantCulture));
            int index = 0, copy = GL.GenFramebuffer();
            foreach (double time in times) {
                trial.Seek(time);
                renderer.Render(trial, new(900, 600), trial.Focus, MathHelper.DegreesToRadians(yaw), 1.05f, half);
                GL.Finish();
                if (GL.GetError() != ErrorCode.NoError) throw new InvalidOperationException("OpenGL error in the motion trial.");
                GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, copy);
                GL.FramebufferTexture2D(FramebufferTarget.ReadFramebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, renderer.Texture, 0);
                FramebufferCapture.SavePng(Path.Combine(args[2], $"{kind}-{motion}-{index++:00}.png"), 900, 600);
            }
        } finally { RenderDevice.Dispose(); }
    }
}
