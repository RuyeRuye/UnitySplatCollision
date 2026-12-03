using System;

namespace SplatCollision
{
    /// <summary>Immutable mapped SVO view. Additional residual/constraint measurements do not modify the upstream solver.</summary>
    public sealed class SvoProviderSnapshot : CollisionProviderSnapshot
    {
        readonly SvoVoxelCollision queries;
        readonly MotionFrameSnapshot frame;
        readonly CollisionBounds bounds;
        readonly int layer;
        readonly object owner;
        const int VisitLimit = 262144;

        public SvoProviderSnapshot(SvoCollisionData data, MotionFrameSnapshot frame, int layer = 0, object owner = null)
        {
            if (!frame.IsValid)
                throw new ArgumentException("Invalid provider frame.", nameof(frame));
            queries = new SvoVoxelCollision(data ?? throw new ArgumentNullException(nameof(data)));
            this.frame = frame;
            this.layer = layer;
            this.owner = owner;
            var m = data.Metadata;
            SvoVector3 min = new SvoVector3(double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity), max = -min;
            for (int i = 0; i < 8; i++)
            {
                var p = new SvoVector3((i & 1) == 0 ? m.GridMin.X : m.GridMax.X, (i & 2) == 0 ? m.GridMin.Y : m.GridMax.Y, (i & 4) == 0 ? m.GridMin.Z : m.GridMax.Z);
                if (m.LegacyFlipXY)
                    p = Flip(p);
                p = frame.ToWorldPoint(p);
                min = new SvoVector3(Math.Min(min.X, p.X), Math.Min(min.Y, p.Y), Math.Min(min.Z, p.Z));
                max = new SvoVector3(Math.Max(max.X, p.X), Math.Max(max.Y, p.Y), Math.Max(max.Z, p.Z));
            }
            bounds = new CollisionBounds(min, max);
        }

        public override CollisionQueryStatus Status => CollisionQueryStatus.Complete;

        public override CollisionBounds Bounds => bounds;

        public override double ContactMargin => 2e-4 * frame.Scale;

        public override int Layer => layer;

        public override object Owner => owner;

        public override CollisionCapabilities Capabilities => base.Capabilities | CollisionCapabilities.Constraints;

        public override CollisionQueryStatus Raycast(in CollisionRayRequest ray, in CollisionFilter filter, out CollisionHit hit, out bool found)
        {
            hit = default;
            found = false;
            if (!ray.IsValid)
                return CollisionQueryStatus.InvalidInput;
            var direction = frame.ToLocalVector(ray.Direction).Normalized;
            found = queries.QueryRay(frame.ToLocalPoint(ray.Origin), direction, ray.MaxDistance / frame.Scale, out var raw, ray.ExitSolid);
            hit = default;
            if (found)
                hit = new CollisionHit { Point = frame.ToWorldPoint(raw.Point), Distance = raw.Parameter * frame.Scale, Kind = raw.ExitSolid ? CollisionHitKind.Exit : raw.Parameter == 0 ? CollisionHitKind.Containing : CollisionHitKind.Surface, VoxelHit = raw, Feature = owner };
            return CollisionQueryStatus.Complete;
        }

        public override CollisionQueryStatus GetNormal(in CollisionHit hit, out SvoVector3 normal)
        {
            normal = default;
            if (hit.Kind == CollisionHitKind.Containing)
                return CollisionQueryStatus.Unsupported;
            var incoming = frame.ToLocalVector(hit.Ray.Direction).Normalized;
            if (hit.Kind == CollisionHitKind.Exit)
                incoming = -incoming;
            normal = frame.ToWorldVector(queries.QuerySurfaceNormal(hit.VoxelHit.Point, incoming)).Normalized;
            return normal.LengthSquared > .99 ? CollisionQueryStatus.Complete : CollisionQueryStatus.Unsupported;
        }

        bool Local(in CollisionShape shape, out SvoVector3 center, out double radius, out double half)
        {
            center = frame.ToLocalPoint(shape.Center);
            radius = shape.Radius / frame.Scale;
            half = shape.HalfSegment / frame.Scale;
            if (half == 0)
                return true;
            var axis = frame.ToLocalVector(shape.Axis).Normalized;
            return Math.Abs(axis.Y) >= 1 - 1e-8;
        }

        public override CollisionQueryStatus ValidateShape(in CollisionShape shape, in CollisionFilter filter, CollisionCapabilities required)
        {
            var status = base.ValidateShape(shape, filter, required);
            if (status != CollisionQueryStatus.Complete)
                return status;
            return Local(shape, out _, out _, out _) ? CollisionQueryStatus.Complete : CollisionQueryStatus.Unsupported;
        }

        public override CollisionQueryStatus QueryOverlap(in CollisionShape shape, in CollisionFilter filter, out bool overlap)
        {
            overlap = false;
            if (!shape.IsValid)
                return CollisionQueryStatus.InvalidInput;
            if (!Local(shape, out var center, out double radius, out double half))
                return CollisionQueryStatus.Unsupported;
            // Work is bounded before entering upstream unbudgeted shape loops.
            var status = Scan(shape, Span<CollisionContactConstraint>.Empty, false, out double depth, out _);
            if (status != CollisionQueryStatus.Complete)
                return status;
            overlap = depth > 0;
            return CollisionQueryStatus.Complete;
        }

        public override CollisionQueryStatus ResolveCorrection(in CollisionShape shape, in CollisionFilter filter, out SvoVector3 correction)
        {
            correction = default;
            if (!shape.IsValid)
                return CollisionQueryStatus.InvalidInput;
            if (!Local(shape, out var center, out double radius, out double half))
                return CollisionQueryStatus.Unsupported;
            var status = Scan(shape, Span<CollisionContactConstraint>.Empty, false, out _, out _);
            if (status != CollisionQueryStatus.Complete)
                return status;
            if (queries.QueryCapsule(center, half, radius, out var push))
                correction = frame.ToWorldVector(push);
            return CollisionQueryStatus.Complete;
        }

        public override CollisionQueryStatus EvaluateResidual(in CollisionShape shape, in CollisionFilter filter, out CollisionResidual residual)
        {
            residual = default;
            var status = Scan(shape, Span<CollisionContactConstraint>.Empty, false, out double depth, out _);
            if (status != CollisionQueryStatus.Complete)
                return status;
            var local = frame.ToLocalPoint(shape.Center);
            double magnitude = Math.Max(1, Math.Max(Math.Abs(local.X), Math.Max(Math.Abs(local.Y), Math.Abs(local.Z))) + shape.Radius / frame.Scale + shape.HalfSegment / frame.Scale);
            // Both upstream length thresholds are 1e-4 canonical units. Bound double arithmetic, not float inverse matrices.
            double tolerance = frame.Scale * (1e-4 + 128 * 2.2204460492503131e-16 * magnitude);
            residual = new CollisionResidual(depth > 0 ? CollisionResidualState.Overlapping : CollisionResidualState.Clear, depth, tolerance);
            return CollisionQueryStatus.Complete;
        }

        public override CollisionQueryStatus QueryConstraints(in CollisionShape shape, in CollisionFilter filter, Span<CollisionContactConstraint> contacts, out int count)
        {
            // Geometric voxel directions evaluated at an expanded contact band, not normalized solver totals.
            var band = new CollisionShape(shape.Center, shape.Radius + ContactMargin, shape.Axis, shape.HalfSegment);
            return Scan(band, contacts, true, out _, out count);
        }

        CollisionQueryStatus Scan(in CollisionShape shape, Span<CollisionContactConstraint> contacts, bool collect, out double maximumDepth, out int count)
        {
            maximumDepth = 0;
            count = 0;
            if (!shape.IsValid)
                return CollisionQueryStatus.InvalidInput;
            if (!Local(shape, out var center, out double radius, out double half))
                return CollisionQueryStatus.Unsupported;
            var m = queries.Data.Metadata;
            if (m.LegacyFlipXY)
                center = Flip(center);
            double r = m.VoxelResolution, bottom = center.Y - half, top = center.Y + half;
            int x0 = Lower(center.X - radius, m.GridMin.X, r, m.SizeX), x1 = Upper(center.X + radius, m.GridMin.X, r, m.SizeX);
            int y0 = Lower(bottom - radius, m.GridMin.Y, r, m.SizeY), y1 = Upper(top + radius, m.GridMin.Y, r, m.SizeY);
            int z0 = Lower(center.Z - radius, m.GridMin.Z, r, m.SizeZ), z1 = Upper(center.Z + radius, m.GridMin.Z, r, m.SizeZ);
            if ((double)(x1 - x0 + 1) * (y1 - y0 + 1) * (z1 - z0 + 1) > VisitLimit)
                return CollisionQueryStatus.BudgetExceeded;
            for (int z = z0; z <= z1; z++)
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        if (!queries.Data.IsRawVoxelSolid(x, y, z))
                            continue;
                        double vx = m.GridMin.X + x * r, vy = m.GridMin.Y + y * r, vz = m.GridMin.Z + z * r;
                        double sy = top < vy ? top : bottom > vy + r ? bottom : Clamp(vy + r * .5, bottom, top);
                        var delta = new SvoVector3(center.X - Clamp(center.X, vx, vx + r), sy - Clamp(sy, vy, vy + r), center.Z - Clamp(center.Z, vz, vz + r));
                        // Strict geometry is independent of the upstream solver's near-zero branch.
                        if (delta.LengthSquared >= radius * radius)
                            continue;
                        double depth;
                        SvoVector3 normal;
                        if (delta.LengthSquared > 0)
                        {
                            double distance = delta.Length;
                            depth = radius - distance;
                            normal = delta / distance;
                        }
                        else
                        {
                            double dx = center.X - vx < vx + r - center.X ? -(center.X - vx + radius) : vx + r - center.X + radius;
                            double dy = sy - vy < vy + r - sy ? -(sy - vy + radius) : vy + r - sy + radius;
                            double dz = center.Z - vz < vz + r - center.Z ? -(center.Z - vz + radius) : vz + r - center.Z + radius;
                            if (Math.Abs(dx) <= Math.Abs(dy) && Math.Abs(dx) <= Math.Abs(dz))
                            {
                                depth = Math.Abs(dx);
                                normal = new SvoVector3(Math.Sign(dx), 0, 0);
                            }
                            else if (Math.Abs(dy) <= Math.Abs(dz))
                            {
                                depth = Math.Abs(dy);
                                normal = new SvoVector3(0, Math.Sign(dy), 0);
                            }
                            else
                            {
                                depth = Math.Abs(dz);
                                normal = new SvoVector3(0, 0, Math.Sign(dz));
                            }
                        }
                        if (depth <= 0)
                            continue;
                        maximumDepth = Math.Max(maximumDepth, depth * frame.Scale);
                        if (!collect)
                            continue;
                        if (m.LegacyFlipXY)
                            normal = Flip(normal);
                        normal = frame.ToWorldVector(normal).Normalized;
                        bool duplicate = false;
                        for (int i = 0; i < count; i++)
                        if (SvoVector3.Dot(normal, contacts[i].Normal) > 1 - 1e-8)
                        {
                            duplicate = true;
                            break;
                        }
                        if (duplicate)
                            continue;
                        if (count == contacts.Length)
                            return CollisionQueryStatus.BufferTooSmall;
                        contacts[count++] = new CollisionContactConstraint(normal);
                    }
            return CollisionQueryStatus.Complete;
        }

        static double Clamp(double x, double min, double max) => Math.Max(min, Math.Min(max, x));

        static int Lower(double x, double min, double size, int count) => (int)Clamp(Math.Floor((x - min) / size), 0, count);

        static int Upper(double x, double min, double size, int count) => (int)Clamp(Math.Floor((x - min) / size), -1, count - 1);

        static SvoVector3 Flip(SvoVector3 p) => new SvoVector3(-p.X, -p.Y, p.Z);
    }
}
