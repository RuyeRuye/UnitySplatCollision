using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace SplatCollision
{
    /// <summary>World-length destination space oriented along mapped data axes, not arbitrary world XYZ.</summary>
    public readonly struct SvoWorldPlacementSpace
    {
        internal readonly SvoPlacementSpace Values;

        SvoWorldPlacementSpace(SvoPlacementSpace values) { Values = values; }

        /// <summary>Creates an upright cylinder with dimensions in world units.</summary>
        public static SvoWorldPlacementSpace Cylinder(float radius, float height) => new SvoWorldPlacementSpace(SvoPlacementSpace.Cylinder(radius, height));

        /// <summary>Creates a box above the foot with world-length dimensions along mapped data axes.</summary>
        public static SvoWorldPlacementSpace Box(Vector3 size) => new SvoWorldPlacementSpace(SvoPlacementSpace.Box(SvoMappingSnapshot.D(size)));

        /// <summary>Creates a box from foot-relative bounds; center/size axes follow the collision mapping.</summary>
        public static SvoWorldPlacementSpace Box(Bounds footRelativeBounds) => new SvoWorldPlacementSpace(SvoPlacementSpace.Box(SvoMappingSnapshot.D(footRelativeBounds.size), SvoMappingSnapshot.D(footRelativeBounds.center)));
    }

    /// <summary>World-unit placement cylinder. Vertical ranges follow the collision mapping's Up, not necessarily Unity world Y.</summary>
    public readonly struct SvoWorldPlacementRequest
    {
        internal readonly SvoPlacementRequest Values;

        /// <summary>Creates business-level constraints in world units; no traversal or queue budgets are exposed.</summary>
        public SvoWorldPlacementRequest(Vector3 target, float radius, float below, float above, SvoPlacementKind kind = SvoPlacementKind.Ground,
            Vector3 anchor = default, float height = 1.5f, float bodyRadius = .2f, float eyeHeight = 1.3f, float hover = .2f,
            float supportTolerance = .15f, float stepHeight = .25f, float maxSlopeDegrees = 45, SvoWorldPlacementSpace requiredSpace = default, SvoWorldPlacementSpace preferredSpace = default)
        {
            Values = new SvoPlacementRequest(SvoMappingSnapshot.D(target), radius, below, above, kind, SvoMappingSnapshot.D(anchor), height, bodyRadius, eyeHeight, hover, supportTolerance, stepHeight, maxSlopeDegrees, requiredSpace.Values, preferredSpace.Values);
        }

        internal SvoPlacementRequest Canonical(SvoMappingSnapshot m)
        {
            var v = Values;
            double s = m.Scale;
            return new SvoPlacementRequest(m.ToCanonicalPoint(SvoMappingSnapshot.F(v.Target)), v.Radius / s, v.Below / s, v.Above / s, v.Kind,
                m.ToCanonicalPoint(SvoMappingSnapshot.F(v.Anchor)), v.Height / s, v.BodyRadius / s, v.EyeHeight / s, v.Hover / s, v.SupportTolerance / s, v.StepHeight / s, v.MaxSlopeDegrees, v.RequiredSpace.Scale(1 / s), v.PreferredSpace.Scale(1 / s));
        }
    }

    /// <summary>Mapped placement result. No actor or POI has been moved.</summary>
    public readonly struct SvoWorldPlacementResult
    {
        /// <summary>Core completion state and canonical-space diagnostics.</summary>
        public readonly SvoPlacementResult Search;

        /// <summary>World-space contact, foot, capsule center, eye position and normal (when Search.HasCandidate).</summary>
        public readonly Vector3 SurfacePoint, FootPosition, CapsuleCenter, EyePosition, Normal;

        /// <summary>World distance to the requested target and world candidate spacing.</summary>
        public readonly float Distance, Spacing;

        internal SvoWorldPlacementResult(SvoPlacementResult result, SvoMappingSnapshot mapping)
        {
            Search = result;
            SurfacePoint = FootPosition = CapsuleCenter = EyePosition = Normal = default;
            Distance = Spacing = 0;
            if (!result.HasCandidate)
                return;
            var c = result.Candidate;
            SurfacePoint = mapping.ToWorldPoint(c.SurfacePoint);
            FootPosition = mapping.ToWorldPoint(c.FootPosition);
            CapsuleCenter = mapping.ToWorldPoint(c.CapsuleCenter);
            EyePosition = mapping.ToWorldPoint(c.EyePosition);
            Normal = mapping.ToWorldNormal(c.Normal);
            Distance = (float)c.Distance * mapping.Scale;
            Spacing = (float)result.Spacing * mapping.Scale;
        }
    }

    /// <summary>Main-thread world-space placement wrappers. Async yields between bounded Core steps; no worker is created.</summary>
    public static class SvoWorldPlacement
    {
        /// <summary>Runs an internally bounded synchronous search using a caller-reusable workspace.</summary>
        public static SvoWorldPlacementResult FindPlacement(this SvoCollisionInstance instance, SvoPlacementContext context, in SvoWorldPlacementRequest request)
        {
            if (instance == null || context == null)
                throw new ArgumentNullException();
            var mapping = instance.Mapping;
            if (!instance.IsValid)
                return new SvoWorldPlacementResult(context.Invalidate(), mapping);
            return new SvoWorldPlacementResult(context.Search(instance.Queries, request.Canonical(mapping)), mapping);
        }

        /// <summary>Queries the ready component; unavailable data returns Stale, not an empty-domain claim.</summary>
        public static SvoWorldPlacementResult FindPlacement(this SvoCollider source, SvoPlacementContext context, in SvoWorldPlacementRequest request)
        {
            if (context == null)
                throw new ArgumentNullException(nameof(context));
            return source != null && source.TryGetInstance(out var i) ? i.FindPlacement(context, request) : new SvoWorldPlacementResult(context.Invalidate(), default);
        }

        /// <summary>Incremental search. Data/root/calibration changes return Stale; cancellation returns Cancelled.</summary>
        /// <remarks>Use one workspace per live operation. A loading/disabled source invalidates the snapshot.</remarks>
        public static async Task<SvoWorldPlacementResult> FindPlacementAsync(this SvoCollider source, SvoPlacementContext context, SvoWorldPlacementRequest request, CancellationToken token = default)
        {
            if (context == null)
                throw new ArgumentNullException(nameof(context));
            if (source == null || !source.TryGetInstance(out var i))
                return new SvoWorldPlacementResult(context.Invalidate(), default);
            var mapping = i.Mapping;
            int version = source.DataVersion;
            context.Begin(i.Queries, request.Canonical(mapping));
            var timer = Stopwatch.StartNew();
            while (true)
            {
                if (token.IsCancellationRequested)
                {
                    context.Cancel();
                    break;
                }
                if (source == null || source.DataVersion != version || !source.TryGetInstance(out var current) || !ReferenceEquals(i, current) || !mapping.WorldFromCanonical.Equals(current.Mapping.WorldFromCanonical))
                {
                    context.Invalidate();
                    break;
                }
                if (context.Result.Status != SvoPlacementStatus.InProgress)
                    break;
                context.Step();
                if (timer.ElapsedMilliseconds >= 4)
                {
                    // A real player-loop yield, including single-threaded Web builds without a task scheduler thread.
                    await UnityEngine.Awaitable.NextFrameAsync();
                    timer.Restart();
                }
            }
            return new SvoWorldPlacementResult(context.Result, mapping);
        }
    }
}
