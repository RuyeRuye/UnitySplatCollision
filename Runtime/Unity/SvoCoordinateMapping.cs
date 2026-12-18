using System;
using UnityEngine;

namespace SplatCollision
{
    /// <summary>Explicit axis/handedness mapping, separate from legacy correction.</summary>
    public enum SvoAxisPreset
    {
        /// <summary>Flip source Z to map Viewer handedness to Unity.</summary>
        SuperSplatYUpToUnity,

        /// <summary>Use the canonical basis without additional axis reflection.</summary>
        RawUnity,

        /// <summary>Reflect source X explicitly.</summary>
        FlipX,

        /// <summary>Use the three signed custom axes.</summary>
        Custom,
    }

    /// <summary>Signed destination axis for a custom source basis vector.</summary>
    public enum SvoSignedAxis
    {
        /// <summary>Positive X destination basis.</summary>
        PositiveX = 1,

        /// <summary>Negative X destination basis.</summary>
        NegativeX = -1,

        /// <summary>Positive Y destination basis.</summary>
        PositiveY = 2,

        /// <summary>Negative Y destination basis.</summary>
        NegativeY = -2,

        /// <summary>Positive Z destination basis.</summary>
        PositiveZ = 3,

        /// <summary>Negative Z destination basis.</summary>
        NegativeZ = -3,
    }

    /// <summary>Mutable calibration. Root requires positive uniform nonsheared scaling.</summary>
    [Serializable]
    public sealed class SvoCoordinateMapping
    {
        /// <summary>Axis preset applied before calibration and Root.</summary>
        public SvoAxisPreset preset = SvoAxisPreset.SuperSplatYUpToUnity;

        /// <summary>Calibration translation in Root-local units.</summary>
        public Vector3 offset;

        /// <summary>Calibration Euler degrees.</summary>
        public Vector3 rotation;

        /// <summary>Positive uniform calibration scale.</summary>
        [Min(0.000001f)] public float unitsPerSourceUnit = 1;

        /// <summary>Custom mapping of source X.</summary>
        public SvoSignedAxis sourceX = SvoSignedAxis.PositiveX;

        /// <summary>Custom mapping of source Y.</summary>
        public SvoSignedAxis sourceY = SvoSignedAxis.PositiveY;

        /// <summary>Custom mapping of source Z.</summary>
        public SvoSignedAxis sourceZ = SvoSignedAxis.NegativeZ;

        /// <summary>Validates Root and all calibration fields, returning a value snapshot or diagnostic.</summary>
        public bool TryCapture(Transform root, out SvoMappingSnapshot snapshot, out string error)
        {
            snapshot = default;
            Matrix4x4 rootMatrix = root == null ? Matrix4x4.identity : root.localToWorldMatrix;
            if (!SvoMappingSnapshot.TryValidate(rootMatrix, false, out _, out _, out error))
                return false;
            if (!Finite(offset) || !Finite(rotation) || !Finite(unitsPerSourceUnit) || unitsPerSourceUnit <= 0)
            {
                error = "Calibration values must be finite; unit scale must be positive.";
                return false;
            }
            Matrix4x4 axis = Matrix4x4.identity;
            if (preset == SvoAxisPreset.SuperSplatYUpToUnity)
                axis.m22 = -1;

            else if (preset == SvoAxisPreset.FlipX)
                axis.m00 = -1;

            else if (preset == SvoAxisPreset.Custom)
            {
                int x = (int)sourceX, y = (int)sourceY, z = (int)sourceZ;
                if (Math.Abs(x) < 1 || Math.Abs(x) > 3 || Math.Abs(y) < 1 || Math.Abs(y) > 3 || Math.Abs(z) < 1 || Math.Abs(z) > 3 || Math.Abs(x) == Math.Abs(y) || Math.Abs(y) == Math.Abs(z) || Math.Abs(x) == Math.Abs(z))
                {
                    error = "Custom axes must use each output axis exactly once.";
                    return false;
                }
                axis.SetColumn(0, Axis(x));
                axis.SetColumn(1, Axis(y));
                axis.SetColumn(2, Axis(z));
            }
            return SvoMappingSnapshot.TryCreate(rootMatrix * Matrix4x4.TRS(offset, Quaternion.Euler(rotation), Vector3.one * unitsPerSourceUnit) * axis, true, out snapshot, out error);
        }

        static Vector4 Axis(int a)
        {
            var v = Vector4.zero;
            v[Math.Abs(a) - 1] = Math.Sign(a);
            return v;
        }

        internal static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        internal static bool Finite(Vector3 v) => Finite(v.x) && Finite(v.y) && Finite(v.z);
    }

    /// <summary>Value-only transform snapshot. Canonical is normalized Y-up Viewer space.</summary>
    public readonly struct SvoMappingSnapshot
    {
        /// <summary>Forward and inverse canonical/world matrices; raw correction is separate.</summary>
        public readonly Matrix4x4 WorldFromCanonical, CanonicalFromWorld;

        /// <summary>World units per canonical unit, and the axis determinant sign.</summary>
        public readonly float Scale, Handedness;

        /// <summary>Mapped and normalized canonical Up in world space.</summary>
        public Vector3 WorldUp => WorldFromCanonical.MultiplyVector(Vector3.up).normalized;

        SvoMappingSnapshot(Matrix4x4 m, float scale, float handedness)
        {
            WorldFromCanonical = m;
            CanonicalFromWorld = m.inverse;
            Scale = scale;
            Handedness = handedness;
        }

        /// <summary>Validates uniform orthogonal affine mapping; reflection requires explicit permission.</summary>
        public static bool TryCreate(Matrix4x4 m, bool allowReflection, out SvoMappingSnapshot snapshot, out string error)
        {
            snapshot = default;
            if (!TryValidate(m, allowReflection, out float scale, out float handedness, out error))
                return false;
            snapshot = new SvoMappingSnapshot(m, scale, handedness);
            return true;
        }

        internal static bool TryValidate(Matrix4x4 m, bool allowReflection, out float scale, out float handedness, out string error)
        {
            scale = handedness = 0;
            error = null;
            for (int i = 0; i < 16; i++)
                if (!SvoCoordinateMapping.Finite(m[i]))
                {
                    error = "Mapping contains non-finite values.";
                    return false;
                }
            var x = (Vector3)m.GetColumn(0);
            var y = (Vector3)m.GetColumn(1);
            var z = (Vector3)m.GetColumn(2);
            float sx = x.magnitude, sy = y.magnitude, sz = z.magnitude, s = (sx + sy + sz) / 3;
            if (s <= 1e-8f || Mathf.Max(Mathf.Abs(sx - s), Mathf.Abs(sy - s), Mathf.Abs(sz - s)) / s > 1e-4f)
            {
                error = "Root and all ancestors must compose to positive uniform scale (no nonuniform scale).";
                return false;
            }
            x /= sx;
            y /= sy;
            z /= sz;
            float det = Vector3.Dot(Vector3.Cross(x, y), z);
            if (Mathf.Abs(Vector3.Dot(x, y)) > 1e-5f || Mathf.Abs(Vector3.Dot(y, z)) > 1e-5f || Mathf.Abs(Vector3.Dot(z, x)) > 1e-5f || Mathf.Abs(det) < .9999f || (!allowReflection && det < 0) || Mathf.Abs(m.m30) > 1e-6f || Mathf.Abs(m.m31) > 1e-6f || Mathf.Abs(m.m32) > 1e-6f || Mathf.Abs(m.m33 - 1) > 1e-6f)
            {
                error = "Mapping must be affine and orthogonal; Root cannot contain shear or reflection.";
                return false;
            }
            scale = s;
            handedness = det < 0 ? -1 : 1;
            return true;
        }

        /// <summary>Maps a world point to canonical Viewer space.</summary>
        public SvoVector3 ToCanonicalPoint(Vector3 world) => D(CanonicalFromWorld.MultiplyPoint3x4(world));

        /// <summary>Maps a world vector without normalization.</summary>
        public SvoVector3 ToCanonicalDirection(Vector3 world) => D(CanonicalFromWorld.MultiplyVector(world));

        /// <summary>Maps a canonical point to world space.</summary>
        public Vector3 ToWorldPoint(SvoVector3 p) => WorldFromCanonical.MultiplyPoint3x4(F(p));

        /// <summary>Maps a canonical vector, including uniform scale.</summary>
        public Vector3 ToWorldVector(SvoVector3 p) => WorldFromCanonical.MultiplyVector(F(p));

        /// <summary>Inverse-transpose maps and normalizes a canonical normal.</summary>
        public Vector3 ToWorldNormal(SvoVector3 p) => CanonicalFromWorld.transpose.MultiplyVector(F(p)).normalized;

        /// <summary>Adds exactly one legacy raw FlipXY correction.</summary>
        public Matrix4x4 WorldFromRaw(SvoMetadata metadata) => metadata.LegacyFlipXY ? WorldFromCanonical * Matrix4x4.Scale(new Vector3(-1, -1, 1)) : WorldFromCanonical;

        /// <summary>Builds a world eye rotation from yaw/pitch, handling reflection semantically.</summary>
        public Quaternion ToWorldRotation(double yaw, double pitch)
        {
            double y = yaw * Math.PI / 180, p = pitch * Math.PI / 180;
            var f = new SvoVector3(-Math.Sin(y) * Math.Cos(p), Math.Sin(p), -Math.Cos(y) * Math.Cos(p));
            // LookRotation cannot consume a reflection. Rebuild from semantic forward/up instead.
            var forward = ToWorldVector(f).normalized;
            var up = ToWorldVector(new SvoVector3(Math.Sin(y) * Math.Sin(p), Math.Cos(p), Math.Cos(y) * Math.Sin(p))).normalized;
            return Quaternion.LookRotation(forward, up);
        }

        /// <summary>Recovers canonical yaw/pitch degrees from a valid world eye rotation.</summary>
        public void ToCanonicalAngles(Quaternion world, out double yaw, out double pitch)
        {
            var f = ToCanonicalDirection(world * Vector3.forward).Normalized;
            // At a pitch of ±90°, float quaternion roundoff dominates the horizontal forward vector.
            // Camera up still carries heading, including after pausing and rebuilding the motor.
            if (f.X * f.X + f.Z * f.Z < 1e-12)
            {
                var up = ToCanonicalDirection(world * Vector3.up);
                yaw = Math.Atan2(up.X * f.Y, up.Z * f.Y) * 180 / Math.PI;
            }
            else
                yaw = Math.Atan2(-f.X, -f.Z) * 180 / Math.PI;
            pitch = Math.Asin(Math.Max(-1, Math.Min(1, f.Y))) * 180 / Math.PI;
        }

        /// <summary>Converts double components to Unity floats; does not transform coordinates.</summary>
        public static Vector3 F(SvoVector3 p) => new Vector3((float)p.X, (float)p.Y, (float)p.Z);

        /// <summary>Converts Unity floats to doubles; does not transform coordinates.</summary>
        public static SvoVector3 D(Vector3 p) => new SvoVector3(p.x, p.y, p.z);
    }
}
