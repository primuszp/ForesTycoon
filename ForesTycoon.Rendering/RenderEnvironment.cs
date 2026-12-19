using System;
using System.Collections.Generic;

namespace ForesTycoon.Rendering
{
    /// <summary>One thread-owned graphics device, its frame state and render services.</summary>
    internal sealed class RenderEnvironment : IDisposable
    {
        private readonly int threadId = Environment.CurrentManagedThreadId;
        private readonly Action validateNativeContext;
        private readonly Dictionary<Type, object> services = new();
        private bool disposed;
        internal IGraphicsBackend Backend;
        internal bool BackendLocked, Initialized, BackendReleased;
        internal readonly RenderTransformState Transforms = new();
        private OpenTK.Mathematics.Matrix4 visibilityCamera = OpenTK.Mathematics.Matrix4.Identity;
        private RenderVisibility visibility = new(OpenTK.Mathematics.Matrix4.Identity);
        internal ref readonly RenderVisibility Visibility
        {
            get
            {
                if (visibilityCamera != Transforms.ViewProjection)
                {
                    visibilityCamera = Transforms.ViewProjection;
                    visibility = new RenderVisibility(visibilityCamera);
                }
                return ref visibility;
            }
        }
        internal float[] ForestSpringTints = System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Repeat(1f, 18 * 3));
        internal OpenTK.Mathematics.Vector3 ForestWind;
        internal float ForestFallYears = .004f;
        internal OpenTK.Mathematics.Vector2 LodRange = new(0, 1);
        // Ambient linework defaults to a one-device-pixel hairline.
        internal float PixelScale = 1, StrokeWidthPixels = 1;
        // Round segment ends join the short pieces of a curved ground line without notches. Opaque strokes only: overlaps double alpha.
        internal bool RoundStrokeCaps;
        internal ISurfaceVisuals Visuals;
        internal Action Disposing;

        internal RenderEnvironment(IGraphicsBackend backend, Action validateNativeContext = null)
        {
            Backend = backend ?? throw new ArgumentNullException(nameof(backend));
            this.validateNativeContext = validateNativeContext;
        }

        internal IDisposable Activate()
        {
            VerifyThreadAccess();
            validateNativeContext?.Invoke();
            return RenderDevice.Activate(this);
        }

        internal void VerifyAccess()
        {
            VerifyThread();
            ObjectDisposedException.ThrowIf(disposed, this);
            if (!ReferenceEquals(RenderDevice.Environment, this))
                throw new InvalidOperationException("The resource's render environment must be active.");
            validateNativeContext?.Invoke();
        }
        internal void VerifyThreadAccess() { VerifyThread(); ObjectDisposedException.ThrowIf(disposed, this); }

        internal T GetState<T>(Func<T> create) where T : class
        {
            VerifyThreadAccess();
            if (!services.TryGetValue(typeof(T), out var state)) services.Add(typeof(T), state = create());
            return (T)state;
        }

        internal void SetState<T>(T value) where T : class
        {
            VerifyThreadAccess();
            services[typeof(T)] = value ?? throw new ArgumentNullException(nameof(value));
        }

        internal void ReleaseResources()
        {
            VerifyAccess();
            // Cleanup callbacks run with the owning native context still current.
            Disposing?.Invoke();
            if (!BackendReleased) Backend.Dispose();
            BackendReleased = true;
            Disposing = null; Initialized = BackendLocked = false;
            Transforms.Reset(); Visuals = null; LodRange = new(0, 1); services.Clear();
        }

        public void Dispose()
        {
            VerifyThread();
            if (disposed) return;
            ReleaseResources(); disposed = true;
        }

        private void VerifyThread()
        {
            if (Environment.CurrentManagedThreadId != threadId)
                throw new InvalidOperationException("Render environments cannot move between threads.");
        }
    }
}
