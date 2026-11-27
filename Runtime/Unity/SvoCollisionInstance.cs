using System;
using UnityEngine;

namespace SplatCollision
{
    /// <summary>World hit retaining raw voxel identity; solid exits identify the first empty/outside voxel.</summary>
    public readonly struct SvoRaycastHit
    {
        /// <summary>Intersection point in the enclosing API space.</summary>
        public readonly Vector3 Point;

        /// <summary>World distance, regardless of input direction magnitude.</summary>
        public readonly float Distance;

        /// <summary>Whether this ray reports leaving occupied space.</summary>
        public readonly bool ExitSolid;

        /// <summary>Raw voxel identity, possibly out-of-grid for a solid exit.</summary>
        public readonly Vector3Int RawVoxel;

        /// <summary>World hit retaining raw voxel identity; solid exits identify the first empty/outside voxel.</summary>
        public SvoRaycastHit(Vector3 p, float d, bool exit, Vector3Int voxel)
        {
            Point = p;
            Distance = d;
            ExitSolid = exit;
            RawVoxel = voxel;
        }
    }

    /// <summary>Unity value API without a GameObject; matrix mutations belong to the owner's thread.</summary>
    public sealed class SvoCollisionInstance
    {
        /// <summary>Shared validated packed data; no per-instance payload copy.</summary>
        public SvoCollisionData Data { get; }

        /// <summary>Reentrant canonical numerical queries over shared data.</summary>
        public SvoVoxelCollision Queries { get; }

        /// <summary>Current coordinate calibration/snapshot; capture changes before using it.</summary>
        public SvoMappingSnapshot Mapping { get; private set; }

        /// <summary>Whether the current mapping is finite, affine, orthogonal and uniform.</summary>
        public bool IsValid { get; private set; }

        /// <summary>Latest mapping validation failure, otherwise null.</summary>
        public string Error { get; private set; }

        bool boundsValid;
        Bounds cachedBounds;

        /// <summary>Cached raw-file-to-world matrix, including legacy correction.</summary>
        public Matrix4x4 WorldFromRaw { get; private set; }

        /// <summary>Cached world-to-raw matrix, without another inverse per query/preview.</summary>
        public Matrix4x4 RawFromWorld { get; private set; }

        void CacheRawMatrices()
        {
            WorldFromRaw = Mapping.WorldFromRaw(Data.Metadata);
            RawFromWorld = Data.Metadata.LegacyFlipXY ? Matrix4x4.Scale(new Vector3(-1, -1, 1)) * Mapping.CanonicalFromWorld : Mapping.CanonicalFromWorld;
        }

        /// <summary>Mutable world mapping around reentrant queries; no GameObject required.</summary>
        public SvoCollisionInstance(SvoCollisionData data, Matrix4x4 worldFromCanonical)
        {
            Data = data ?? throw new ArgumentNullException(nameof(data));
            Queries = new SvoVoxelCollision(data);
            if (!TrySetMapping(worldFromCanonical, out var error))
                throw new ArgumentException(error);
        }

        /// <summary>Validates a world-from-CANONICAL matrix. Failure disables wrapper queries until recovery.</summary>
        public bool TrySetMapping(Matrix4x4 matrix, out string error)
        {
            if (IsValid && Mapping.WorldFromCanonical.Equals(matrix))
            {
                error = null;
                return true;
            }
            boundsValid = false;
            IsValid = SvoMappingSnapshot.TryCreate(matrix, true, out var m, out error);
            Error = error;
            if (IsValid)
            {
                Mapping = m;
                CacheRawMatrices();
            }
            return IsValid;
        }

        internal void SetCapturedMapping(SvoMappingSnapshot snapshot)
        {
            bool changed = !IsValid || !Mapping.WorldFromCanonical.Equals(snapshot.WorldFromCanonical);
            Mapping = snapshot;
            IsValid = true;
            Error = null;
            if (changed)
            {
                boundsValid = false;
                CacheRawMatrices();
            }
        }

        internal void Invalidate(string error)
        {
            IsValid = false;
            Error = error;
        }

        /// <summary>World-unit ray query; direction is normalized. Inside-solid defaults to t=0 unless exitSolid is requested.</summary>
        public bool Raycast(Ray ray, out SvoRaycastHit hit, float maxDistance = float.PositiveInfinity, bool exitSolid = false)
        {
            hit = default;
            if (!IsValid || !SvoCoordinateMapping.Finite(ray.origin) || !SvoCoordinateMapping.Finite(ray.direction) || ray.direction.sqrMagnitude < 1e-20f || float.IsNaN(maxDistance) || maxDistance < 0)
                return false;
            var m = Mapping;
            var direction = m.ToCanonicalDirection(ray.direction.normalized).Normalized;
            if (!Queries.QueryRay(m.ToCanonicalPoint(ray.origin), direction, maxDistance / m.Scale, out var h, exitSolid))
                return false;
            hit = new SvoRaycastHit(m.ToWorldPoint(h.Point), (float)(h.Parameter * m.Scale), h.ExitSolid, new Vector3Int(h.VoxelX, h.VoxelY, h.VoxelZ));
            return true;
        }

        /// <summary>Computes iterative sphere correction in the API space; false includes corrections below solver tolerance.</summary>
        public bool ResolveSphere(Vector3 center, float radius, out Vector3 push)
        {
            push = default;
            if (!IsValid || !SvoCoordinateMapping.Finite(center) || !SvoCoordinateMapping.Finite(radius) || radius <= 0)
                return false;
            var m = Mapping;
            if (!Queries.QuerySphere(m.ToCanonicalPoint(center), radius / m.Scale, out var p))
                return false;
            push = m.ToWorldVector(p);
            return true;
        }

        /// <summary>Compatibility solver predicate, not strict geometric overlap. Use OverlapsSphere for any positive penetration.</summary>
        public bool CheckSphere(Vector3 center, float radius) => ResolveSphere(center, radius, out _);

        /// <summary>Strict sphere overlap in world units; exact tangency is clear.</summary>
        public bool OverlapsSphere(Vector3 center, float radius) => IsValid && SvoCoordinateMapping.Finite(center) && SvoCoordinateMapping.Finite(radius) && radius > 0 && Queries.OverlapsSphere(Mapping.ToCanonicalPoint(center), radius / Mapping.Scale);

        /// <summary>A capsule aligned with Mapping.WorldUp; height is TOTAL world-space height.</summary>
        public bool ResolveCapsule(Vector3 center, float height, float radius, out Vector3 push)
        {
            push = default;
            if (!IsValid || !SvoCoordinateMapping.Finite(center) || !SvoCoordinateMapping.Finite(height) || !SvoCoordinateMapping.Finite(radius) || radius <= 0 || height < 2 * radius)
                return false;
            var m = Mapping;
            if (!Queries.QueryCapsule(m.ToCanonicalPoint(center), (height * .5 - radius) / m.Scale, radius / m.Scale, out var p))
                return false;
            push = m.ToWorldVector(p);
            return true;
        }

        /// <summary>Compatibility solver predicate; use OverlapsCapsule for strict geometric overlap.</summary>
        public bool CheckCapsule(Vector3 center, float height, float radius) => ResolveCapsule(center, height, radius, out _);

        /// <summary>Strict data-Up capsule overlap; height is TOTAL world height, not inner segment length.</summary>
        public bool OverlapsCapsule(Vector3 center, float height, float radius) => IsValid && SvoCoordinateMapping.Finite(center) && SvoCoordinateMapping.Finite(height) && SvoCoordinateMapping.Finite(radius) && radius > 0 && height >= 2 * radius && Queries.OverlapsCapsule(Mapping.ToCanonicalPoint(center), (height * .5 - radius) / Mapping.Scale, radius / Mapping.Scale);

        /// <summary>Occupancy-based estimated normal, not a stored triangle normal; use a finite incoming direction.</summary>
        public Vector3 EstimateSurfaceNormal(Vector3 point, Vector3 incomingDirection)
        {
            if (!IsValid || !SvoCoordinateMapping.Finite(point) || !SvoCoordinateMapping.Finite(incomingDirection))
                return default;
            var m = Mapping;
            return m.ToWorldNormal(Queries.QuerySurfaceNormal(m.ToCanonicalPoint(point), m.ToCanonicalDirection(incomingDirection).Normalized));
        }

        /// <summary>Cached world AABB of the mapped raw grid, not a tight occupancy hull.</summary>
        public Bounds WorldBounds
        {
            get
            {
                if (!IsValid)
                    return default;
                if (boundsValid)
                    return cachedBounds;
                var meta = Data.Metadata;
                var matrix = WorldFromRaw;
                Bounds b = default;
                for (int i = 0; i < 8; i++)
                {
                    var p = new Vector3((float)((i & 1) == 0 ? meta.GridMin.X : meta.GridMax.X), (float)((i & 2) == 0 ? meta.GridMin.Y : meta.GridMax.Y), (float)((i & 4) == 0 ? meta.GridMin.Z : meta.GridMax.Z));
                    p = matrix.MultiplyPoint3x4(p);
                    if (i == 0)
                        b = new Bounds(p, Vector3.zero);
                    else
                        b.Encapsulate(p);
                }
                cachedBounds = b;
                boundsValid = true;
                return b;
            }
        }
    }
}
