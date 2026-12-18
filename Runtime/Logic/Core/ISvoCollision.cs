namespace SplatCollision
{
    // Only an integrated step has a previous pose to fall back to. Spawn and teleport must fail closed.
    internal interface ISvoWalkStepResolver
    {
        bool TryResolveStep(SvoVector3 center, double halfHeight, double radius, out SvoVector3 push);
    }

    /// <summary>Normalized Viewer space: Y-up, right-handed, forward -Z.</summary>
    public interface ISvoCollision
    {
        /// <summary>Voxel edge length in canonical units.</summary>
        double VoxelResolution { get; }

        /// <summary>Canonical ray-parameter query; exitSolid selects the first solid-to-empty transition.</summary>
        bool QueryRay(SvoVector3 origin, SvoVector3 direction, double maxParameter, out SvoRayHit hit, bool exitSolid = false);

        /// <summary>Canonical iterative sphere correction, using solver tolerances.</summary>
        bool QuerySphere(SvoVector3 center, double radius, out SvoVector3 push);

        /// <summary>halfHeight is half the INNER SEGMENT, not half the total height.</summary>
        bool QueryCapsule(SvoVector3 center, double halfHeight, double radius, out SvoVector3 push);

        /// <summary>Estimated canonical occupancy normal oriented against an incoming ray.</summary>
        SvoVector3 QuerySurfaceNormal(SvoVector3 point, SvoVector3 rayDirection);
    }
}
