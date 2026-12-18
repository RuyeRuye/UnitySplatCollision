using System;

namespace SplatCollision
{
    /// <summary>Query completeness, not hit presence. Only Complete permits interpreting output values as final evidence.</summary>
    public enum CollisionQueryStatus
    {
        /// <summary>Required source or operation is not ready. Not a miss.</summary>
        Unavailable,
        /// <summary>Every relevant candidate completed; outputs may be interpreted.</summary>
        Complete,
        /// <summary>Request values or required geometry are invalid.</summary>
        InvalidInput,
        /// <summary>A candidate backend cannot perform this operation/shape combination.</summary>
        Unsupported,
        /// <summary>Scope, source revision or deferred-hit provenance is no longer valid.</summary>
        Stale,
        /// <summary>Bounded work or convergence limit was reached. Not a proof of clearance.</summary>
        BudgetExceeded,
        /// <summary>Caller/backend storage is insufficient. Partial output is not a complete result.</summary>
        BufferTooSmall
    }

    /// <summary>Strict geometric overlap evidence. Unknown cannot establish clearance.</summary>
    public enum CollisionResidualState
    {
        Unknown, Clear, Overlapping
    }

    /// <summary>Whether penetration is within the backend tolerance, separately from strict overlap.</summary>
    public enum CollisionToleranceState
    {
        Unknown, Within, Exceeds
    }

    /// <summary>Distinguishes a surface, an origin contained in solid, and a requested solid exit.</summary>
    public enum CollisionHitKind
    {
        Surface, Containing, Exit
    }

    /// <summary>Backend operation support. Shape-specific validation may still return Unsupported.</summary>
    [Flags]
    public enum CollisionCapabilities
    {
        None = 0, Raycast = 1, StrictOverlap = 2, Correction = 4, Constraints = 8
    }

    /// <summary>Double precision uniform orthogonal frame; no engine objects or mutable matrices.</summary>
    public readonly struct MotionFrameSnapshot
    {
        public readonly SvoVector3 Origin, X, Y, Z;
        public readonly double Scale, Handedness;

        public static MotionFrameSnapshot World => new MotionFrameSnapshot(default, new SvoVector3(1, 0, 0), new SvoVector3(0, 1, 0), new SvoVector3(0, 0, -1), 1);

        public MotionFrameSnapshot(SvoVector3 origin, SvoVector3 x, SvoVector3 y, SvoVector3 z, double scale)
        {
            if (!origin.IsFinite || !x.IsFinite || !y.IsFinite || !z.IsFinite || !Finite(scale) || scale <= 0 || Math.Abs(x.LengthSquared - 1) > 1e-4 || Math.Abs(y.LengthSquared - 1) > 1e-4 || Math.Abs(z.LengthSquared - 1) > 1e-4 || Math.Abs(SvoVector3.Dot(x, y)) > 1e-5 || Math.Abs(SvoVector3.Dot(y, z)) > 1e-5 || Math.Abs(SvoVector3.Dot(z, x)) > 1e-5)
                throw new ArgumentException("A motion frame requires finite orthonormal axes and positive uniform scale.");
            Handedness = SvoVector3.Dot(SvoVector3.Cross(x, y), z) < 0 ? -1 : 1;
            X = x.Normalized;
            Y = (y - X * SvoVector3.Dot(X, y)).Normalized;
            Z = SvoVector3.Cross(X, Y).Normalized * Handedness;
            Origin = origin;
            Scale = scale;
        }

        public bool IsValid => Origin.IsFinite && Scale > 0 && Finite(Scale) && X.IsFinite && Y.IsFinite && Z.IsFinite && X.LengthSquared > .999 && Y.LengthSquared > .999 && Z.LengthSquared > .999;

        public SvoVector3 ToWorldPoint(SvoVector3 p) => Origin + ToWorldVector(p);

        public SvoVector3 ToWorldVector(SvoVector3 p) => (X * p.X + Y * p.Y + Z * p.Z) * Scale;

        public SvoVector3 ToLocalPoint(SvoVector3 p) => ToLocalVector(p - Origin);

        public SvoVector3 ToLocalVector(SvoVector3 p) => new SvoVector3(SvoVector3.Dot(p, X) / Scale, SvoVector3.Dot(p, Y) / Scale, SvoVector3.Dot(p, Z) / Scale);

        public static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
    }

    /// <summary>World-space double-precision AABB. Unknown bounds conservatively include candidates, rather than proving exclusion.</summary>
    public readonly struct CollisionBounds
    {
        public readonly SvoVector3 Min, Max;
        public readonly bool Known;

        /// <summary>Creates the numerical value; use its validation/status contract before querying.</summary>
        /// <param name="min">World-space minimum corner.</param>
        /// <param name="max">World-space maximum corner. Invalid extents produce unknown bounds, not an exclusion proof.</param>
        public CollisionBounds(SvoVector3 min, SvoVector3 max)
        {
            Min = min;
            Max = max;
            Known = min.IsFinite && max.IsFinite && min.X <= max.X && min.Y <= max.Y && min.Z <= max.Z;
        }

        public bool Intersects(in CollisionBounds b) => !Known || !b.Known || Min.X <= b.Max.X && Max.X >= b.Min.X && Min.Y <= b.Max.Y && Max.Y >= b.Min.Y && Min.Z <= b.Max.Z && Max.Z >= b.Min.Z;

        public bool IntersectsRay(SvoVector3 origin, SvoVector3 direction, double maxDistance)
        {
            if (!Known)
                return true;
            double near = 0, far = maxDistance;
            return Slab(origin.X, direction.X, Min.X, Max.X, ref near, ref far) && Slab(origin.Y, direction.Y, Min.Y, Max.Y, ref near, ref far) && Slab(origin.Z, direction.Z, Min.Z, Max.Z, ref near, ref far);
        }

        static bool Slab(double o, double d, double min, double max, ref double near, ref double far)
        {
            if (Math.Abs(d) < 1e-15)
                return o >= min && o <= max;
            double a = (min - o) / d, b = (max - o) / d;
            near = Math.Max(near, Math.Min(a, b));
            far = Math.Min(far, Math.Max(a, b));
            return far >= near;
        }
    }

    /// <summary>World-space sphere or capsule, not arbitrary geometry. HalfSegment=0 denotes a sphere; dimensions ignore Transform scale.</summary>
    public readonly struct CollisionShape
    {
        /// <summary>World center and normalized capsule axis; axis is irrelevant when HalfSegment is zero.</summary>
        public readonly SvoVector3 Center, Axis;
        /// <summary>World radius and inner-segment half-length, excluding hemispherical caps.</summary>
        public readonly double Radius, HalfSegment;

        /// <summary>Creates the numerical value; use its validation/status contract before querying.</summary>
        /// <param name="center">World-space center of the sphere or inner capsule segment.</param>
        /// <param name="radius">Positive finite world radius.</param>
        /// <param name="axis">World capsule axis; normalized internally. Ignored for a sphere.</param>
        /// <param name="halfSegment">Nonnegative half-length of the inner segment, excluding caps. Total height = 2*(radius+halfSegment).</param>
        public CollisionShape(SvoVector3 center, double radius, SvoVector3 axis = default, double halfSegment = 0)
        {
            Center = center;
            Radius = radius;
            HalfSegment = halfSegment;
            Axis = halfSegment == 0 ? new SvoVector3(0, 1, 0) : axis.Normalized;
        }

        public bool IsValid => Center.IsFinite && Axis.IsFinite && MotionFrameSnapshot.Finite(Radius) && Radius > 0 && MotionFrameSnapshot.Finite(HalfSegment) && HalfSegment >= 0 && Axis.LengthSquared > .999;

        public CollisionBounds Bounds
        {
            get
            {
                var e = new SvoVector3(Math.Abs(Axis.X) * HalfSegment + Radius, Math.Abs(Axis.Y) * HalfSegment + Radius, Math.Abs(Axis.Z) * HalfSegment + Radius);
                return new CollisionBounds(Center - e, Center + e);
            }
        }

        public CollisionShape At(SvoVector3 center) => new CollisionShape(center, Radius, Axis, HalfSegment);
    }

    /// <summary>Layer, trigger and owner policy. All excludes triggers. Zero-initialized/default filters select no ordinary layers; they are not All.</summary>
    public readonly struct CollisionFilter
    {
        /// <summary>Included layer bits; zero excludes ordinary layers.</summary>
        public readonly int LayerMask;
        /// <summary>Optional backend-specific owner identity to exclude.</summary>
        public readonly object IgnoreOwner;
        /// <summary>Whether trigger candidates participate.</summary>
        public readonly bool IncludeTriggers;

        /// <summary>Creates the numerical value; use its validation/status contract before querying.</summary>
        /// <param name="layerMask">Bit mask for included layers. -1 includes all; 0 includes none.</param>
        /// <param name="ignoreOwner">Optional provider/backend-specific owner exclusion. Unity Physics also excludes owned children.</param>
        /// <param name="includeTriggers">Whether trigger environment candidates participate.</param>
        public CollisionFilter(int layerMask = -1, object ignoreOwner = null, bool includeTriggers = false)
        {
            LayerMask = layerMask;
            IgnoreOwner = ignoreOwner;
            IncludeTriggers = includeTriggers;
        }

        /// <summary>All layers, excluding triggers and without an owner exclusion.</summary>
        public static CollisionFilter All => new CollisionFilter(-1);
    }

    /// <summary>World-space ray query. Direction is normalized; MaxDistance is world length, independent of input direction magnitude.</summary>
    public readonly struct CollisionRayRequest
    {
        /// <summary>World origin and normalized world direction.</summary>
        public readonly SvoVector3 Origin, Direction;
        /// <summary>Nonnegative world distance; infinity is allowed.</summary>
        public readonly double MaxDistance;
        /// <summary>Solid-exit request and eager-normal request, respectively.</summary>
        public readonly bool ExitSolid, NeedNormal;

        /// <summary>Creates the numerical value; use its validation/status contract before querying.</summary>
        /// <param name="origin">Finite world-space origin.</param>
        /// <param name="direction">Finite nonzero world direction, normalized internally; its length does not scale MaxDistance.</param>
        /// <param name="maxDistance">Nonnegative world distance; positive infinity is permitted.</param>
        /// <param name="exitSolid">Request a solid exit. General multi-provider solid-union exits are unsupported.</param>
        /// <param name="needNormal">Resolve the winning surface normal within the same scope. Otherwise inspect HasNormal or call scope.GetNormal.</param>
        public CollisionRayRequest(SvoVector3 origin, SvoVector3 direction, double maxDistance = double.PositiveInfinity, bool exitSolid = false, bool needNormal = false)
        {
            Origin = origin;
            Direction = direction.Normalized;
            MaxDistance = maxDistance;
            ExitSolid = exitSolid;
            NeedNormal = needNormal;
        }

        /// <summary>Whether origin/direction and world-distance range form a valid request. Does not validate backend readiness.</summary>
        public bool IsValid => Origin.IsFinite && Direction.IsFinite && Direction.LengthSquared > .999 && !double.IsNaN(MaxDistance) && MaxDistance >= 0;
    }

    /// <summary>Numerical winning hit and provider identity. Outputs require Complete/found; deferred normals retain original scope provenance.</summary>
    public struct CollisionHit
    {
        /// <summary>World point and world normal. Normal is valid only when HasNormal is true.</summary>
        public SvoVector3 Point, Normal;
        /// <summary>World distance along the normalized request ray.</summary>
        public double Distance;
        /// <summary>Surface, contained-origin, or solid-exit semantics.</summary>
        public CollisionHitKind Kind;
        /// <summary>Whether Normal is populated; otherwise use the original live scope to resolve it.</summary>
        public bool HasNormal;
        /// <summary>Context-local registration identity, not a scene object identifier.</summary>
        public long ProviderId;
        internal object Context;
        internal long ScopeId;
        internal int Entry;
        public CollisionRayRequest Ray
        {
            get; internal set;
        }

        /// <summary>Provider-owned identity. The context validates the enclosing hit before returning it to its provider.</summary>
        public object Feature
        {
            get; set;
        }
        internal SvoRayHit VoxelHit;
    }

    /// <summary>Backend overlap/depth evidence. A shallow strict overlap may still be within tolerance.</summary>
    public readonly struct CollisionResidual
    {
        public readonly CollisionResidualState Overlap;
        public readonly CollisionToleranceState Tolerance;
        public readonly double MaximumDepth, AllowedDepth;

        /// <summary>Creates the numerical value; use its validation/status contract before querying.</summary>
        /// <param name="overlap">Strict overlap evidence, or Unknown when incomplete.</param>
        /// <param name="depth">Measured maximum world penetration depth.</param>
        /// <param name="tolerance">Allowed world penetration depth, independent of strict overlap.</param>
        public CollisionResidual(CollisionResidualState overlap, double depth, double tolerance)
        {
            Overlap = overlap;
            MaximumDepth = depth;
            AllowedDepth = tolerance;
            Tolerance = overlap == CollisionResidualState.Unknown ? CollisionToleranceState.Unknown : depth <= tolerance ? CollisionToleranceState.Within : CollisionToleranceState.Exceeds;
        }
    }

    /// <summary>A geometric velocity constraint, never a normalized accumulated position correction.</summary>
    public readonly struct CollisionContactConstraint
    {
        public readonly SvoVector3 Normal;

        /// <summary>Creates the numerical value; use its validation/status contract before querying.</summary>
        /// <param name="normal">Finite geometric outward world normal, normalized internally. Not an accumulated correction vector.</param>
        public CollisionContactConstraint(SvoVector3 normal)
        {
            Normal = normal.Normalized;
        }
    }

    /// <summary>World-space position-correction result. Status, convergence and residual evidence are separate; do not treat a partial correction as success.</summary>
    public struct CollisionResolveResult
    {
        // Provider budgets also report BudgetExceeded. Only the outer iteration limit proves a local solver stall.
        internal bool IterationLimitReached;
        /// <summary>Completeness of the operation; inspect before other output fields.</summary>
        public CollisionQueryStatus Status;
        /// <summary>World displacement; may be partial when the operation failed.</summary>
        public SvoVector3 Correction;
        /// <summary>Final strict overlap evidence; Unknown cannot prove clearance.</summary>
        public CollisionResidualState ResidualOverlap;
        /// <summary>Final tolerance evidence, separate from strict overlap.</summary>
        public CollisionToleranceState ResidualWithinTolerance;
        /// <summary>True only after complete residual evidence establishes tolerance compliance.</summary>
        public bool Converged;
    }

    /// <summary>Captures one operation view. Registration/lifetime belongs to the context, not to the numerical query caller.</summary>
    public interface ICollisionProvider
    {
        CollisionProviderSnapshot Capture();
    }

    /// <summary>Immutable source view captured for one operation. Return Stale if its live backing changes.</summary>
    public abstract class CollisionProviderSnapshot
    {
        /// <summary>Live backing generation; changing it invalidates every scope captured against the old value.</summary>
        public virtual long Revision => 0;

        public abstract CollisionQueryStatus Status
        {
            get;
        }

        public abstract CollisionBounds Bounds
        {
            get;
        }

        /// <summary>World-space contact band used only for velocity-constraint candidate bounds.</summary>
        public virtual double ContactMargin => 0;

        public virtual int Layer => 0;

        public virtual bool IsTrigger => false;

        public virtual object Owner => null;

        public virtual CollisionCapabilities Capabilities => CollisionCapabilities.Raycast | CollisionCapabilities.StrictOverlap | CollisionCapabilities.Correction;

        public virtual CollisionQueryStatus ValidateShape(in CollisionShape shape, in CollisionFilter filter, CollisionCapabilities required)
        {
            if (!shape.IsValid)
                return CollisionQueryStatus.InvalidInput;
            if (Status != CollisionQueryStatus.Complete)
                return Status;
            return (Capabilities & required) == required ? CollisionQueryStatus.Complete : CollisionQueryStatus.Unsupported;
        }

        public abstract CollisionQueryStatus Raycast(in CollisionRayRequest ray, in CollisionFilter filter, out CollisionHit hit, out bool found);

        public abstract CollisionQueryStatus GetNormal(in CollisionHit hit, out SvoVector3 normal);

        public abstract CollisionQueryStatus QueryOverlap(in CollisionShape shape, in CollisionFilter filter, out bool overlap);

        public abstract CollisionQueryStatus ResolveCorrection(in CollisionShape shape, in CollisionFilter filter, out SvoVector3 correction);

        public abstract CollisionQueryStatus EvaluateResidual(in CollisionShape shape, in CollisionFilter filter, out CollisionResidual residual);

        public virtual CollisionQueryStatus QueryConstraints(in CollisionShape shape, in CollisionFilter filter, Span<CollisionContactConstraint> contacts, out int count)
        {
            count = 0;
            return CollisionQueryStatus.Unsupported;
        }
    }
}
