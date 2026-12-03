using System;

namespace SplatCollision
{
    /// <summary>Guarantee required of a discrete candidate; reachability is local graph connectivity, not navigation.</summary>
    public enum SvoPlacementKind
    {
        /// <summary>Any exposed voxel face center.</summary>
        Surface,

        /// <summary>Exposed faces along canonical Up, retaining every floor.</summary>
        Ground,

        /// <summary>Ground with footprint support, slope and capsule clearance.</summary>
        Standable,

        /// <summary>Standable nodes connected to a legal anchor in the bounded graph.</summary>
        LocallyReachable,
    }

    /// <summary>Search completion. SearchLimit never proves the best-so-far candidate is nearest.</summary>
    public enum SvoPlacementStatus
    {
        /// <summary>Incremental search has not completed.</summary>
        InProgress,

        /// <summary>Nearest candidate proven within the completed sampled domain.</summary>
        Found,

        /// <summary>Completed domain contains no eligible candidate.</summary>
        NotFoundInDomain,

        /// <summary>Internal work/storage limit reached; partial candidates are unproven.</summary>
        SearchLimit,

        /// <summary>Request or collision input is invalid.</summary>
        InvalidInput,

        /// <summary>The reachable search anchor is outside the domain or not safely connectable.</summary>
        InvalidAnchor,

        /// <summary>Data, source or mapping is no longer current.</summary>
        Stale,

        /// <summary>The caller or lifecycle cancelled this operation.</summary>
        Cancelled,
    }

    /// <summary>Finite canonical-space search cylinder and optional character/support constraints. All lengths use data units.</summary>
    public readonly struct SvoPlacementRequest
    {
        /// <summary>Reference point used for Euclidean nearest-candidate ranking.</summary>
        public readonly SvoVector3 Target;

        /// <summary>Legal foot position from which local connectivity is established.</summary>
        public readonly SvoVector3 Anchor;

        /// <summary>Search guarantee level.</summary>
        public readonly SvoPlacementKind Kind;

        /// <summary>Horizontal radius and vertical distances below/above Target.</summary>
        public readonly double Radius, Below, Above;

        /// <summary>Total capsule height, radius, and eye offset measured from the feet.</summary>
        public readonly double Height, BodyRadius, EyeHeight;

        /// <summary>Hover above the support, allowed footprint height spread, step height, and estimated maximum slope in degrees.</summary>
        public readonly double Hover, SupportTolerance, StepHeight, MaxSlopeDegrees;

        /// <summary>Hard destination clearance and optional preferred clearance, independent of the actor body.</summary>
        public readonly SvoPlacementSpace RequiredSpace, PreferredSpace;

        /// <summary>Creates a finite search. Defaults match the walking body's dimensions, not a global navigation model.</summary>
        public SvoPlacementRequest(SvoVector3 target, double radius, double below, double above, SvoPlacementKind kind = SvoPlacementKind.Ground,
            SvoVector3 anchor = default, double height = 1.5, double bodyRadius = .2, double eyeHeight = 1.3, double hover = .2,
            double supportTolerance = .15, double stepHeight = .25, double maxSlopeDegrees = 45, SvoPlacementSpace requiredSpace = default, SvoPlacementSpace preferredSpace = default)
        {
            RequiredSpace = requiredSpace;
            PreferredSpace = preferredSpace;
            Target = target;
            Radius = radius;
            Below = below;
            Above = above;
            Kind = kind;
            Anchor = anchor;
            Height = height;
            BodyRadius = bodyRadius;
            EyeHeight = eyeHeight;
            Hover = hover;
            SupportTolerance = supportTolerance;
            StepHeight = stepHeight;
            MaxSlopeDegrees = maxSlopeDegrees;
        }

        internal bool Valid => RequiredSpace.Valid && PreferredSpace.Valid && (!(RequiredSpace.IsEnabled || PreferredSpace.IsEnabled) || Kind >= SvoPlacementKind.Standable) && Target.IsFinite && Anchor.IsFinite && Kind >= SvoPlacementKind.Surface && Kind <= SvoPlacementKind.LocallyReachable &&
            SvoMath.Finite(Radius) && Radius >= 0 && SvoMath.Finite(Below) && Below >= 0 && SvoMath.Finite(Above) && Above >= 0 &&
            SvoMath.Finite(Height) && SvoMath.Finite(BodyRadius) && BodyRadius > 0 && Height >= 2 * BodyRadius &&
            SvoMath.Finite(EyeHeight) && EyeHeight >= 0 && EyeHeight <= Height && SvoMath.Finite(Hover) && Hover >= 0 &&
            SvoMath.Finite(SupportTolerance) && SupportTolerance >= 0 && SvoMath.Finite(StepHeight) && StepHeight >= 0 &&
            SvoMath.Finite(MaxSlopeDegrees) && MaxSlopeDegrees >= 0 && MaxSlopeDegrees < 90;
    }

    /// <summary>One sampled exposed voxel face, with separate contact/feet/body/eye positions.</summary>
    public readonly struct SvoPlacementCandidate
    {
        /// <summary>Contact point at an exposed voxel face center; normal is occupancy-estimated for ground candidates.</summary>
        public readonly SvoVector3 SurfacePoint, Normal;

        /// <summary>Feet above contact by Hover, capsule center, and eye pose position.</summary>
        public readonly SvoVector3 FootPosition, CapsuleCenter, EyePosition;

        /// <summary>Euclidean distance from the requested Target to SurfacePoint.</summary>
        public readonly double Distance;

        /// <summary>Raw supporting voxel identity, including floor identity in multi-level columns.</summary>
        public readonly int VoxelX, VoxelY, VoxelZ;

        internal SvoPlacementCandidate(SvoVector3 point, SvoVector3 normal, in SvoPlacementRequest request, int x, int y, int z)
        {
            SurfacePoint = point;
            Normal = normal;
            FootPosition = point + new SvoVector3(0, request.Hover, 0);
            CapsuleCenter = FootPosition + new SvoVector3(0, request.Height * .5, 0);
            EyePosition = FootPosition + new SvoVector3(0, request.EyeHeight, 0);
            Distance = (point - request.Target).Length;
            VoxelX = x;
            VoxelY = y;
            VoxelZ = z;
        }
    }

    /// <summary>Search result and bounded-work diagnostics. A candidate with SearchLimit is explicitly unproven.</summary>
    public readonly struct SvoPlacementResult
    {
        /// <summary>Completion or failure state.</summary>
        public readonly SvoPlacementStatus Status;

        /// <summary>Whether Candidate is populated; only Found proves nearest in the completed sampled domain.</summary>
        public readonly bool HasCandidate;

        /// <summary>Best candidate, if present.</summary>
        public readonly SvoPlacementCandidate Candidate;

        /// <summary>Raw voxels visited, candidates retained, and tested connectivity edges.</summary>
        public readonly int VisitedVoxels, CandidateCount, TestedEdges;

        /// <summary>Candidate horizontal spacing; surfaces are face centers, not continuous global minima.</summary>
        public readonly double Spacing;

        /// <summary>Whether the selected candidate satisfies an enabled preferred space; only Found proves the completed preference ranking.</summary>
        public readonly bool MeetsPreferredSpace;

        /// <summary>Additional volume/support voxel checks, independently bounded from enumeration.</summary>
        public readonly int SpaceChecks;

        internal SvoPlacementResult(SvoPlacementStatus status, bool has, SvoPlacementCandidate candidate, int visits, int count, int edges, double spacing, bool preferred = false, int spaceChecks = 0)
        {
            MeetsPreferredSpace = preferred;
            SpaceChecks = spaceChecks;
            Status = status;
            HasCandidate = has;
            Candidate = candidate;
            VisitedVoxels = visits;
            CandidateCount = count;
            TestedEdges = edges;
            Spacing = spacing;
        }
    }
}
