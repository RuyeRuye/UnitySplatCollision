namespace SplatCollision
{
    /// <summary>Shape of an optional destination clearance volume.</summary>
    public enum SvoPlacementSpaceKind
    {
        /// <summary>No additional requirement.</summary>
        None,

        /// <summary>Upright cylinder starting at the candidate foot.</summary>
        Cylinder,

        /// <summary>Canonical-axis-aligned box relative to the candidate foot.</summary>
        Box,
    }

    /// <summary>Extra destination space, separate from the actor capsule and search domain. All lengths are canonical units.</summary>
    public readonly struct SvoPlacementSpace
    {
        /// <summary>Volume shape; default disables the requirement.</summary>
        public readonly SvoPlacementSpaceKind Kind;

        /// <summary>Cylinder radius and height, measured from the foot.</summary>
        public readonly double Radius, Height;

        /// <summary>Box dimensions and center relative to the foot, along canonical axes.</summary>
        public readonly SvoVector3 Size, CenterOffset;

        /// <summary>Whether an additional space was requested.</summary>
        public bool IsEnabled => Kind != SvoPlacementSpaceKind.None;

        SvoPlacementSpace(SvoPlacementSpaceKind kind, double radius, double height, SvoVector3 size, SvoVector3 center)
        {
            Kind = kind;
            Radius = radius;
            Height = height;
            Size = size;
            CenterOffset = center;
        }

        /// <summary>Creates an upright cylinder above the candidate foot; its entire footprint must be supported.</summary>
        public static SvoPlacementSpace Cylinder(double radius, double height) => new SvoPlacementSpace(SvoPlacementSpaceKind.Cylinder, radius, height, default, default);

        /// <summary>Creates a centered horizontal box whose bottom starts at the foot.</summary>
        public static SvoPlacementSpace Box(SvoVector3 size) => Box(size, new SvoVector3(0, size.Y * .5, 0));

        /// <summary>Creates a box with explicit center offset from the foot. Its horizontal projection must be supported.</summary>
        public static SvoPlacementSpace Box(SvoVector3 size, SvoVector3 centerOffset) => new SvoPlacementSpace(SvoPlacementSpaceKind.Box, 0, 0, size, centerOffset);

        internal bool Valid => Kind == SvoPlacementSpaceKind.None || Kind == SvoPlacementSpaceKind.Cylinder && SvoMath.Finite(Radius) && Radius > 0 && SvoMath.Finite(Height) && Height > 0 ||
            Kind == SvoPlacementSpaceKind.Box && Size.IsFinite && CenterOffset.IsFinite && Size.X > 0 && Size.Y > 0 && Size.Z > 0;

        internal SvoPlacementSpace Scale(double scale) => new SvoPlacementSpace(Kind, Radius * scale, Height * scale, Size * scale, CenterOffset * scale);
    }
}
