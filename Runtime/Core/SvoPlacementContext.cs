using System;
using System.Collections.Generic;

namespace SplatCollision
{
    /// <summary>Reusable, single-operation placement workspace. Not shared with queries and not thread-safe.</summary>
    /// <remarks>Package extension, not an upstream motor step. Samples exposed voxel-face centers.
    /// Completed searches prove nearest only in that finite discrete domain.
    /// Connectivity uses four cardinal neighbors, floor identities and conservative swept bounding volumes; it may reject valid narrow/stepped routes.</remarks>
    public sealed partial class SvoPlacementContext
    {
        const int MaxVisits = 262144, MaxCandidates = 32768, MaxEdges = 262144, WorkPerStep = 16;
        readonly List<SvoPlacementCandidate> candidates = new List<SvoPlacementCandidate>();
        readonly Dictionary<(int, int, int), int> nodes = new Dictionary<(int, int, int), int>();
        readonly Queue<int> queue = new Queue<int>();
        readonly HashSet<int> reached = new HashSet<int>();
        SvoVoxelCollision queries;
        SvoMetadata metadata;
        SvoPlacementRequest request;
        SvoVector3 min;
        SvoPlacementStatus status;
        SvoPlacementCandidate best;
        bool hasBest, connecting, bestPreferred;
        int spaceChecks;
        int x, y, z, x0, y0, z0, x1, y1, z1, visits, edges, edgeAttempts, scanNode, neighbor;
        double resolution;

        /// <summary>Current result. InProgress/SearchLimit candidates do not prove nearest.</summary>
        public SvoPlacementResult Result => new SvoPlacementResult(status, hasBest, best, visits, candidates.Count, edges, resolution, bestPreferred, spaceChecks);

        /// <summary>Read-only access to enumerated candidates; cleared by Begin. Do not retain an index across operations.</summary>
        public int CandidateCount => candidates.Count;

        /// <summary>Returns an enumerated candidate (all floors retained).</summary>
        public SvoPlacementCandidate GetCandidate(int index) => candidates[index];

        /// <summary>Begins a search, invalidating the previous operation. Call Step until completion or use Search.</summary>
        public SvoPlacementResult Begin(SvoVoxelCollision collision, in SvoPlacementRequest search)
        {
            candidates.Clear();
            nodes.Clear();
            queue.Clear();
            reached.Clear();
            queries = collision;
            request = search;
            resolution = 0;
            hasBest = connecting = bestPreferred = false;
            spaceChecks = 0;
            best = default;
            visits = edges = edgeAttempts = neighbor = 0;
            scanNode = -1;
            status = SvoPlacementStatus.InProgress;
            if (collision == null || !search.Valid)
            {
                status = SvoPlacementStatus.InvalidInput;
                return Result;
            }
            metadata = collision.Data.Metadata;
            resolution = metadata.VoxelResolution;
            min = metadata.LegacyFlipXY ? new SvoVector3(-metadata.GridMax.X, -metadata.GridMax.Y, metadata.GridMin.Z) : metadata.GridMin;
            x0 = Low(search.Target.X - search.Radius, min.X, metadata.SizeX);
            x1 = High(search.Target.X + search.Radius, min.X, metadata.SizeX);
            y0 = Low(search.Target.Y - search.Below - resolution, min.Y, metadata.SizeY);
            y1 = High(search.Target.Y + search.Above, min.Y, metadata.SizeY);
            z0 = Low(search.Target.Z - search.Radius, min.Z, metadata.SizeZ);
            z1 = High(search.Target.Z + search.Radius, min.Z, metadata.SizeZ);
            x = x0;
            y = y0;
            z = z0;
            // A single candidate/edge must also fit a bounded step; pathological body-to-voxel ratios are not scanned blindly.
            double width = 2 * search.BodyRadius / resolution + 3;
            if (search.Kind >= SvoPlacementKind.Standable && (width * width * (2 * search.SupportTolerance / resolution + 3) > 16384 ||
                (width + 2) * (width + 2) * ((search.Height + search.StepHeight) / resolution + 3) > 65536))
            {
                status = SvoPlacementStatus.SearchLimit;
                return Result;
            }
            if (!SpaceFitsBudget(search.RequiredSpace) || !SpaceFitsBudget(search.PreferredSpace))
            {
                status = SvoPlacementStatus.SearchLimit;
                return Result;
            }
            if (search.Kind == SvoPlacementKind.LocallyReachable && !InsideDomain(search.Anchor - new SvoVector3(0, search.Hover, 0)))
                status = SvoPlacementStatus.InvalidAnchor;

            else if (x0 > x1 || y0 > y1 || z0 > z1)
                status = search.Kind == SvoPlacementKind.LocallyReachable ? SvoPlacementStatus.InvalidAnchor : SvoPlacementStatus.NotFoundInDomain;
            return Result;
        }

        /// <summary>Advances a bounded batch of face enumeration or, for local reachability, connectivity work without moving an actor.</summary>
        /// <remarks>Search state persists in this context; one local reader is passed by ref through occupancy/support/transition checks.
        /// Its region cache lasts only for this call. Work units are not individual voxel reads or a hard time deadline.</remarks>
        public SvoPlacementResult Step()
        {
            if (status != SvoPlacementStatus.InProgress)
                return Result;
            var reader = queries.Data.CaptureReader();
            for (int work = 0; work < WorkPerStep && status == SvoPlacementStatus.InProgress; work++)
            {
                if (connecting)
                {
                    ConnectOne(ref reader);
                    continue;
                }
                if (visits >= MaxVisits)
                {
                    status = SvoPlacementStatus.SearchLimit;
                    break;
                }
                visits++;
                if (Solid(ref reader, x, y, z))
                {
                    int first = request.Kind == SvoPlacementKind.Surface ? 0 : 3, last = request.Kind == SvoPlacementKind.Surface ? 5 : 3;
                    for (int face = first; face <= last; face++)
                    {
                        int axis = face / 2, sign = (face & 1) == 0 ? -1 : 1;
                        int dx = axis == 0 ? sign : 0, dy = axis == 1 ? sign : 0, dz = axis == 2 ? sign : 0;
                        if (Solid(ref reader, x + dx, y + dy, z + dz))
                            continue;
                        var p = new SvoVector3(min.X + (x + .5 + dx * .5) * resolution, min.Y + (y + .5 + dy * .5) * resolution, min.Z + (z + .5 + dz * .5) * resolution);
                        if (!InsideDomain(p))
                            continue;
                        var normal = request.Kind == SvoPlacementKind.Surface ? new SvoVector3(dx, dy, dz) : queries.QuerySurfaceNormal(p, new SvoVector3(0, -1, 0));
                        if (request.Kind >= SvoPlacementKind.Standable && !Standable(ref reader, p, normal))
                            continue;
                        int rx = metadata.LegacyFlipXY ? metadata.SizeX - 1 - x : x, ry = metadata.LegacyFlipXY ? metadata.SizeY - 1 - y : y;
                        var candidate = new SvoPlacementCandidate(p, normal, request, rx, ry, z);
                        if (candidates.Count >= MaxCandidates)
                        {
                            status = SvoPlacementStatus.SearchLimit;
                            break;
                        }
                        if (request.Kind == SvoPlacementKind.LocallyReachable)
                            nodes[(x, y, z)] = candidates.Count;
                        candidates.Add(candidate);
                        if (request.Kind != SvoPlacementKind.LocallyReachable)
                            Consider(candidate);
                    }
                }
                if (++x > x1)
                {
                    x = x0;
                    if (++y > y1)
                    {
                        y = y0;
                        if (++z > z1)
                            FinishEnumeration(ref reader);
                    }
                }
            }
            return Result;
        }

        /// <summary>Runs a complete internally bounded synchronous search; use Begin/Step for frame-budgeted execution.</summary>
        public SvoPlacementResult Search(SvoVoxelCollision collision, in SvoPlacementRequest search)
        {
            Begin(collision, search);
            while (status == SvoPlacementStatus.InProgress)
                Step();
            return Result;
        }

        /// <summary>Stops the current operation without converting a partial candidate into a proven nearest result.</summary>
        public SvoPlacementResult Cancel()
        {
            if (status == SvoPlacementStatus.InProgress)
                status = SvoPlacementStatus.Cancelled;
            return Result;
        }

        /// <summary>Marks data/mapping replacement during an operation.</summary>
        public SvoPlacementResult Invalidate()
        {
            status = SvoPlacementStatus.Stale;
            hasBest = bestPreferred = false;
            best = default;
            return Result;
        }

        int Low(double p, double origin, int size) => (int)SvoMath.Clamp(Math.Floor((p - origin) / resolution), 0, size);

        int High(double p, double origin, int size) => (int)SvoMath.Clamp(Math.Floor((p - origin) / resolution), -1, size - 1);

        bool Solid(ref SvoTreeReader reader, int cx, int cy, int cz) => reader.IsSolid(metadata.LegacyFlipXY ? metadata.SizeX - 1 - cx : cx, metadata.LegacyFlipXY ? metadata.SizeY - 1 - cy : cy, cz);

        bool InsideDomain(SvoVector3 p)
        {
            double dx = p.X - request.Target.X, dz = p.Z - request.Target.Z;
            return dx * dx + dz * dz <= request.Radius * request.Radius && p.Y >= request.Target.Y - request.Below && p.Y <= request.Target.Y + request.Above;
        }

        void Consider(in SvoPlacementCandidate c)
        {
            // Extra clearance filters destinations only. Narrow intermediate graph nodes are retained.
            if (!Clearance(c, request.RequiredSpace)) return;
            bool preferred = request.PreferredSpace.IsEnabled && Clearance(c, request.PreferredSpace);
            if (status != SvoPlacementStatus.InProgress) return;
            if (!hasBest || preferred && !bestPreferred || preferred == bestPreferred && c.Distance < best.Distance)
            {
                hasBest = true;
                best = c;
                bestPreferred = preferred;
            }
        }

        bool Standable(ref SvoTreeReader reader, SvoVector3 ground, SvoVector3 normal)
        {
            if (normal.Y < Math.Cos(request.MaxSlopeDegrees * Math.PI / 180) || !SupportsDisk(ref reader, ground))
                return false;
            var foot = ground + new SvoVector3(0, request.Hover, 0);
            double skin = resolution * .0001;
            if (!InsideGrid(foot, request.BodyRadius, request.Height + skin))
                return false;
            return !queries.OverlapsCapsule(foot + new SvoVector3(0, request.Height * .5 + skin, 0), request.Height * .5 - request.BodyRadius, request.BodyRadius);
        }

        bool InsideGrid(SvoVector3 foot, double radius, double height) => foot.X - radius >= min.X && foot.Z - radius >= min.Z && foot.Y >= min.Y &&
            foot.X + radius <= min.X + metadata.SizeX * resolution && foot.Z + radius <= min.Z + metadata.SizeZ * resolution && foot.Y + height <= min.Y + metadata.SizeY * resolution;

        bool SupportsDisk(ref SvoTreeReader reader, SvoVector3 ground)
        {
            double radius = request.BodyRadius;
            int ax = Low(ground.X - radius, min.X, metadata.SizeX), bx = High(ground.X + radius, min.X, metadata.SizeX);
            int az = Low(ground.Z - radius, min.Z, metadata.SizeZ), bz = High(ground.Z + radius, min.Z, metadata.SizeZ);
            int ay = Low(ground.Y - request.SupportTolerance - resolution, min.Y, metadata.SizeY), by = High(ground.Y + request.SupportTolerance, min.Y, metadata.SizeY);
            // Every voxel column intersecting the disk must offer exposed support, not just five sample rays.
            for (int cz = az; cz <= bz; cz++)
                for (int cx = ax; cx <= bx; cx++)
                {
                    double px = min.X + cx * resolution, pz = min.Z + cz * resolution;
                    double dx = ground.X - SvoMath.Clamp(ground.X, px, px + resolution), dz = ground.Z - SvoMath.Clamp(ground.Z, pz, pz + resolution);
                    if (dx * dx + dz * dz >= radius * radius)
                        continue;
                    bool supported = false;
                    for (int cy = ay; cy <= by; cy++)
                    {
                        double top = min.Y + (cy + 1) * resolution;
                        if (Math.Abs(top - ground.Y) <= request.SupportTolerance && Solid(ref reader, cx, cy, cz) && !Solid(ref reader, cx, cy + 1, cz))
                        {
                            supported = true;
                            break;
                        }
                    }
                    if (!supported)
                        return false;
                }
            return ax <= bx && az <= bz;
        }

        void FinishEnumeration(ref SvoTreeReader reader)
        {
            if (status != SvoPlacementStatus.InProgress)
                return;
            if (request.Kind != SvoPlacementKind.LocallyReachable)
            {
                status = hasBest ? SvoPlacementStatus.Found : SvoPlacementStatus.NotFoundInDomain;
                return;
            }
            var ground = request.Anchor - new SvoVector3(0, request.Hover, 0);
            if (!Standable(ref reader, ground, queries.QuerySurfaceNormal(ground, new SvoVector3(0, -1, 0))))
            {
                status = SvoPlacementStatus.InvalidAnchor;
                return;
            }
            int initial = -1;
            double distance = double.PositiveInfinity;
            for (int i = 0; i < candidates.Count; i++)
            {
                var c = candidates[i];
                double d = (c.FootPosition - request.Anchor).LengthSquared;
                if (d < distance && Math.Abs(c.FootPosition.Y - request.Anchor.Y) <= request.StepHeight && d <= 2 * resolution * resolution)
                {
                    edgeAttempts++;
                    if (CanTransition(ref reader, request.Anchor, c.FootPosition))
                    {
                        distance = d;
                        initial = i;
                    }
                }
                if (edgeAttempts >= MaxEdges)
                {
                    status = SvoPlacementStatus.SearchLimit;
                    return;
                }
            }
            if (initial < 0)
            {
                status = SvoPlacementStatus.InvalidAnchor;
                return;
            }
            reached.Add(initial);
            queue.Enqueue(initial);
            Consider(candidates[initial]);
            if (status == SvoPlacementStatus.InProgress) connecting = true;
        }

        void ConnectOne(ref SvoTreeReader reader)
        {
            if (edgeAttempts >= MaxEdges)
            {
                status = SvoPlacementStatus.SearchLimit;
                return;
            }
            if (scanNode < 0)
            {
                if (queue.Count == 0)
                {
                    status = hasBest ? SvoPlacementStatus.Found : SvoPlacementStatus.NotFoundInDomain;
                    return;
                }
                scanNode = queue.Dequeue();
                neighbor = 0;
            }
            var a = candidates[scanNode];
            int cx = metadata.LegacyFlipXY ? metadata.SizeX - 1 - a.VoxelX : a.VoxelX, cy = metadata.LegacyFlipXY ? metadata.SizeY - 1 - a.VoxelY : a.VoxelY;
            int levels = Math.Min(metadata.SizeY, (int)Math.Min(Math.Floor(request.StepHeight / resolution), metadata.SizeY));
            int side = neighbor / (2 * levels + 1), offset = neighbor % (2 * levels + 1) - levels;
            int nx = cx + (side == 0 ? -1 : side == 1 ? 1 : 0), nz = a.VoxelZ + (side == 2 ? -1 : side == 3 ? 1 : 0);
            edgeAttempts++;
            if (nodes.TryGetValue((nx, cy + offset, nz), out int next) && !reached.Contains(next) && CanTransition(ref reader, a.FootPosition, candidates[next].FootPosition))
            {
                reached.Add(next);
                queue.Enqueue(next);
                Consider(candidates[next]);
            }
            if (++neighbor >= 4 * (2 * levels + 1))
                scanNode = -1;
        }

        bool CanTransition(ref SvoTreeReader reader, SvoVector3 a, SvoVector3 b)
        {
            edges++;
            if (Math.Abs(a.Y - b.Y) > request.StepHeight)
                return false;
            double skin = resolution * .0001;
            double bottom = Math.Min(a.Y, b.Y) + skin, top = Math.Max(a.Y, b.Y) + request.Height + skin, radius = request.BodyRadius;
            int ax = Low(Math.Min(a.X, b.X) - radius, min.X, metadata.SizeX), bx = High(Math.Max(a.X, b.X) + radius, min.X, metadata.SizeX);
            int ay = Low(bottom, min.Y, metadata.SizeY), by = High(top, min.Y, metadata.SizeY);
            int az = Low(Math.Min(a.Z, b.Z) - radius, min.Z, metadata.SizeZ), bz = High(Math.Max(a.Z, b.Z) + radius, min.Z, metadata.SizeZ);
            // Full swept AABB is a conservative superset of the moving capsule. Never claim sparse samples prove clearance.
            for (int zz = az; zz <= bz; zz++)
                for (int yy = ay; yy <= by; yy++)
                    for (int xx = ax; xx <= bx; xx++)
                        if (Solid(ref reader, xx, yy, zz))
                            return false;
            // Require support over the entire swept footprint rectangle, not discrete samples that could skip a hole.
            double lowSupport = Math.Max(a.Y, b.Y) - request.Hover - request.SupportTolerance;
            double highSupport = Math.Min(a.Y, b.Y) - request.Hover + request.SupportTolerance;
            if (lowSupport > highSupport)
                return false;
            int sy0 = Low(lowSupport - resolution, min.Y, metadata.SizeY), sy1 = High(highSupport, min.Y, metadata.SizeY);
            for (int zz = az; zz <= bz; zz++)
                for (int xx = ax; xx <= bx; xx++)
                {
                    bool supported = false;
                    for (int yy = sy0; yy <= sy1; yy++)
                    {
                        double surface = min.Y + (yy + 1) * resolution;
                        if (surface >= lowSupport && surface <= highSupport && Solid(ref reader, xx, yy, zz) && !Solid(ref reader, xx, yy + 1, zz))
                        {
                            supported = true;
                            break;
                        }
                    }
                    if (!supported)
                        return false;
                }
            return true;
        }
    }
}
