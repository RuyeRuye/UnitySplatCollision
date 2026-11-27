using System;

namespace SplatCollision
{
    public sealed partial class SvoVoxelCollision
    {
        const double PenetrationEpsilon = 1e-4;
        const double MinTotalPushSquared = 1e-8;
        const int MaxResolveIterations = 4;
        const int MaxConstraintNormals = 3;

        /// <summary>Computes iterative sphere correction in the API space; false includes corrections below solver tolerance.</summary>
        public bool QuerySphere(SvoVector3 center, double radius, out SvoVector3 push) => QueryCapsule(center, 0, radius, out push);

        /// <summary>Computes capsule correction; Core halfHeight is INNER SEGMENT half-height, excluding the spherical caps.</summary>
        public bool QueryCapsule(SvoVector3 center, double halfHeight, double radius, out SvoVector3 push)
        {
            push = default;
            if (!center.IsFinite || !SvoMath.Finite(radius) || !SvoMath.Finite(halfHeight) || radius <= 0 || halfHeight < 0)
                return false;
            if (!ResolveIterative(ApplyLegacyCorrection(center), halfHeight, radius, out var rawPush))
                return false;
            push = ApplyLegacyCorrection(rawPush);
            return true;
        }

        bool ResolveIterative(SvoVector3 center, double halfHeight, double radius, out SvoVector3 push)
        {
            push = default;
            SvoVector3 resolvedPosition = center;
            SvoVector3 totalPush = default;
            SvoVector3 constraintNormal0 = default;
            SvoVector3 constraintNormal1 = default;
            SvoVector3 constraintNormal2 = default;
            int normalCount = 0;
            for (int iteration = 0; iteration < MaxResolveIterations; iteration++)
            {
                if (!ResolveDeepestPenetrationCapsule(resolvedPosition, halfHeight, radius, out var penetrationPush))
                    break;
                var projectedPush = penetrationPush;
                for (int i = 0; i < normalCount; i++)
                {
                    var normal = i == 0 ? constraintNormal0 : i == 1 ? constraintNormal1 : constraintNormal2;
                    double dot = SvoVector3.Dot(projectedPush, normal);
                    if (dot < 0)
                        projectedPush -= normal * dot;
                }
                double length = penetrationPush.Length;
                if (length > PenetrationEpsilon && normalCount < MaxConstraintNormals)
                {
                    var normal = penetrationPush / length;
                    if (normalCount == 0)
                        constraintNormal0 = normal;
                    else if (normalCount == 1)
                        constraintNormal1 = normal;
                    else
                        constraintNormal2 = normal;
                    normalCount++;
                }
                resolvedPosition += projectedPush;
                totalPush += projectedPush;
            }
            if (totalPush.LengthSquared <= MinTotalPushSquared)
                return false;
            push = totalPush;
            return true;
        }

        bool ResolveDeepestPenetrationCapsule(SvoVector3 center, double halfHeight, double radius, out SvoVector3 push)
        {
            push = default;
            var metadata = Data.Metadata;
            if (metadata.NodeCount == 0)
                return false;
            var reader = Data.CaptureReader();
            double resolution = metadata.VoxelResolution, segmentBottomY = center.Y - halfHeight, segmentTopY = center.Y + halfHeight;
            int ixMin = Lower(center.X - radius, metadata.GridMin.X, resolution);
            int iyMin = Lower(segmentBottomY - radius, metadata.GridMin.Y, resolution);
            int izMin = Lower(center.Z - radius, metadata.GridMin.Z, resolution);
            int ixMax = Upper(center.X + radius, metadata.GridMin.X, resolution, metadata.SizeX);
            int iyMax = Upper(segmentTopY + radius, metadata.GridMin.Y, resolution, metadata.SizeY);
            int izMax = Upper(center.Z + radius, metadata.GridMin.Z, resolution, metadata.SizeZ);
            double bestPenetration = PenetrationEpsilon;
            bool found = false;
            for (int z = izMin; z <= izMax; z++)
                for (int y = iyMin; y <= iyMax; y++)
                    for (int x = ixMin; x <= ixMax; x++)
                    {
                        if (!reader.IsSolid(x, y, z))
                        {
                            if (reader.Kind == 0)
                                x = Math.Min(ixMax, reader.MaxX - 1);
                            continue;
                        }
                        double voxelMinX = metadata.GridMin.X + x * resolution;
                        double voxelMinY = metadata.GridMin.Y + y * resolution;
                        double voxelMinZ = metadata.GridMin.Z + z * resolution;
                        double segmentY = segmentTopY < voxelMinY ? segmentTopY : segmentBottomY > voxelMinY + resolution ? segmentBottomY : SvoMath.Clamp(voxelMinY + resolution * .5, segmentBottomY, segmentTopY);
                        var delta = new SvoVector3(center.X - SvoMath.Clamp(center.X, voxelMinX, voxelMinX + resolution), segmentY - SvoMath.Clamp(segmentY, voxelMinY, voxelMinY + resolution), center.Z - SvoMath.Clamp(center.Z, voxelMinZ, voxelMinZ + resolution));
                        double distanceSquared = delta.LengthSquared;
                        if (distanceSquared >= radius * radius)
                            continue;
                        double penetration;
                        SvoVector3 candidatePush;
                        if (distanceSquared > 1e-12)
                        {
                            double distance = Math.Sqrt(distanceSquared);
                            penetration = radius - distance;
                            double inverse = 1 / distance;
                            candidatePush = new SvoVector3(delta.X * inverse * penetration, delta.Y * inverse * penetration, delta.Z * inverse * penetration);
                        }
                        else
                        {
                            double escapeX = center.X - voxelMinX < voxelMinX + resolution - center.X ? -(center.X - voxelMinX + radius) : voxelMinX + resolution - center.X + radius;
                            double escapeY = segmentY - voxelMinY < voxelMinY + resolution - segmentY ? -(segmentY - voxelMinY + radius) : voxelMinY + resolution - segmentY + radius;
                            double escapeZ = center.Z - voxelMinZ < voxelMinZ + resolution - center.Z ? -(center.Z - voxelMinZ + radius) : voxelMinZ + resolution - center.Z + radius;
                            double absX = Math.Abs(escapeX), absY = Math.Abs(escapeY), absZ = Math.Abs(escapeZ);
                            if (absX <= absY && absX <= absZ)
                            {
                                penetration = absX;
                                candidatePush = new SvoVector3(escapeX, 0, 0);
                            }
                            else if (absY <= absZ)
                            {
                                penetration = absY;
                                candidatePush = new SvoVector3(0, escapeY, 0);
                            }
                            else
                            {
                                penetration = absZ;
                                candidatePush = new SvoVector3(0, 0, escapeZ);
                            }
                        }
                        if (penetration > bestPenetration)
                        {
                            bestPenetration = penetration;
                            push = candidatePush;
                            found = true;
                        }
                    }
            return found;
        }

        static int Lower(double p, double min, double r) => (int)SvoMath.Clamp(Math.Floor((p - min) / r), 0, int.MaxValue - 1);

        static int Upper(double p, double min, double r, int size) => (int)SvoMath.Clamp(Math.Floor((p - min) / r), -1, size - 1);
    }
}
