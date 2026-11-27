using System;

namespace SplatCollision
{
    /// <summary>Nine-ray approximate sphere sweep with three slide planes, overlap correction and last-clear fallback. Not exact CCD.</summary>
    public sealed class SvoSphereMover
    {
        const int MaxSlideIterations = 3;
        const double MinMoveSquared = 1e-10;
        /// <summary>Immutable tangent/bitangent offsets for one sweep ray; named fields replace numeric table columns.</summary>
        readonly struct SweepRayOffset
        {
            internal readonly double Tangent, Bitangent;

            internal SweepRayOffset(double tangent, double bitangent)
            {
                Tangent = tangent;
                Bitangent = bitangent;
            }
        }

        // Inline value records avoid rectangular-array indexing while retaining the upstream nine-ray order and constants.
        static readonly SweepRayOffset[] SweepRayOffsets =
        {
            new SweepRayOffset(0, 0),
            new SweepRayOffset(1, 0),
            new SweepRayOffset(-1, 0),
            new SweepRayOffset(0, 1),
            new SweepRayOffset(0, -1),
            new SweepRayOffset(.7071067811865475, .7071067811865475),
            new SweepRayOffset(-.7071067811865475, .7071067811865475),
            new SweepRayOffset(-.7071067811865475, -.7071067811865475),
            new SweepRayOffset(.7071067811865475, -.7071067811865475),
        };
        SvoVector3 lastClearPosition;
        bool hasLastClearPosition;
        ISvoCollision collision;
        readonly double skin;

        /// <summary>Attached canonical-space collision. A different reference invalidates the previous clear-position fallback.</summary>
        public ISvoCollision Collision
        {
            get => collision;
            set
            {
                if (ReferenceEquals(collision, value))
                    return;
                collision = value;
                hasLastClearPosition = false;
            }
        }

        /// <summary>Sphere radius in canonical units.</summary>
        public double Radius { get; }

        /// <summary>Creates a mover with a data-unit radius and meter conversion for the fixed upstream clearance.</summary>
        public SvoSphereMover(double radius = .2, double unitsPerMeter = 1)
        {
            if (!SvoMath.Finite(radius) || radius <= 0 || !SvoMath.Finite(unitsPerMeter) || unitsPerMeter <= 0)
                throw new ArgumentException("Invalid sphere dimensions.");
            Radius = radius;
            skin = .001 * unitsPerMeter;
        }

        /// <summary>Forgets the previous fallback; retains this pose only when clear.</summary>
        public void Reset(SvoVector3 position)
        {
            if (!position.IsFinite)
                throw new ArgumentException("Invalid sphere pose.");

            SetLastClearPosition(position);
        }

        /// <summary>Moves in canonical space. Zero displacement still resolves overlap.</summary>
        public SvoVector3 Move(SvoVector3 position, SvoVector3 displacement)
        {
            if (!position.IsFinite || !displacement.IsFinite)
                throw new ArgumentException("Invalid sphere movement.");
            if (Collision == null)
            {
                position += displacement;
                SetLastClearPosition(position);
                return position;
            }
            var remaining = displacement;
            if (IsMoveComplete(remaining))
                return Resolve(position);
            for (int iteration = 0; iteration < MaxSlideIterations; iteration++)
            {
                if (IsMoveComplete(remaining))
                    break;
                if (!MoveAndSlide(ref position, ref remaining))
                    break;
            }
            return position;
        }

        /// <summary>Resolves one iterative sphere query, falling back only to a previously verified clear position.</summary>
        public SvoVector3 Resolve(SvoVector3 position)
        {
            if (!position.IsFinite)
                throw new ArgumentException("Invalid sphere pose.");
            if (Collision == null)
            {
                SetLastClearPosition(position);
                return position;
            }
            ResolveSphere(ref position);
            if (!IsSphereClear(position) && hasLastClearPosition)
                position = lastClearPosition;
            if (IsSphereClear(position))
                SetLastClearPosition(position);
            return position;
        }

        bool IsSphereClear(SvoVector3 position) => Collision == null || !Collision.QuerySphere(position, Radius, out _);

        void SetLastClearPosition(SvoVector3 position)
        {
            lastClearPosition = position;
            hasLastClearPosition = IsSphereClear(position);
        }

        static bool IsMoveComplete(SvoVector3 move) => move.LengthSquared <= MinMoveSquared;

        bool MoveAndSlide(ref SvoVector3 position, ref SvoVector3 move)
        {
            double distance = move.Length;
            var direction = move * (1 / distance);
            if (!QuerySweep(position, direction, distance, out var normal, out double travel))
            {
                position = Resolve(position + move);
                return false;
            }
            position = Resolve(position + direction * travel);
            move += direction * (-travel);
            ClipMove(ref move, normal);
            return true;
        }

        void ResolveSphere(ref SvoVector3 position)
        {
            if (Collision.QuerySphere(position, Radius, out var push))
                position += push;
        }

        static void ClipMove(ref SvoVector3 move, SvoVector3 normal)
        {
            double normalSquared = normal.LengthSquared;
            if (normalSquared > MinMoveSquared)
            {
                var unitNormal = normal * (1 / Math.Sqrt(normalSquared));
                double dot = SvoVector3.Dot(move, unitNormal);
                if (dot < 0)
                    move -= unitNormal * dot;
            }
        }

        bool QuerySweep(SvoVector3 position, SvoVector3 direction, double distance, out SvoVector3 normal, out double travel)
        {
            var tangent = SvoVector3.Cross(direction, Math.Abs(direction.Y) < .99 ? new SvoVector3(0, 1, 0) : new SvoVector3(1, 0, 0)).Normalized;
            var bitangent = SvoVector3.Cross(direction, tangent).Normalized;
            bool found = false;
            normal = default;
            travel = double.PositiveInfinity;
            for (int i = 0; i < 9; i++)
            {
                bool center = i == 0;
                var origin = position;
                if (!center)
                {
                    origin += tangent * (SweepRayOffsets[i].Tangent * Radius);
                    origin += bitangent * (SweepRayOffsets[i].Bitangent * Radius);
                }
                if (!Collision.QueryRay(origin, direction, distance + (center ? Radius : 0) + skin, out var hit))
                    continue;
                var delta = hit.Point - origin;
                double hitDistance = Math.Max(0, SvoVector3.Dot(delta, direction));
                double t = SvoMath.Clamp(hitDistance - (center ? Radius : 0) - skin, 0, distance);
                if (t >= travel)
                    continue;
                normal = Collision.QuerySurfaceNormal(hit.Point, direction);
                travel = t;
                found = true;
            }
            return found;
        }
    }
}
