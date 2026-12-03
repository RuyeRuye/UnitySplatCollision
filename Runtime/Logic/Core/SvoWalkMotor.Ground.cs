namespace SplatCollision
{
    public sealed partial class SvoWalkMotor
    {
        bool CapsuleClear(ISvoCollision collision, SvoVector3 eyePosition) => !collision.QueryCapsule(new SvoVector3(eyePosition.X, eyePosition.Y - eyeHeight + capsuleHeight * .5, eyePosition.Z), capsuleHeight * .5 - capsuleRadius, capsuleRadius, out _);

        bool FloorBelow(ISvoCollision collision, SvoVector3 eyePosition) => collision.QueryRay(eyePosition - new SvoVector3(0, eyeHeight, 0), new SvoVector3(0, -1, 0), 10 * unitsPerMeter, out _);

        bool CanEngage(ISvoCollision collision, SvoVector3 eyePosition) => CapsuleClear(collision, eyePosition) && FloorBelow(collision, eyePosition);

        void Hold(ISvoCollision collision)
        {
            pendingCollision = collision;
            activeCollision = null;
            heldFloorY = position.Y - eyeHeight - HoverHeight;
            velocity = new SvoVector3(velocity.X, 0, velocity.Z);
            jumping = false;
        }

        bool Fit(ISvoCollision collision, ref SvoVector3 eyePosition)
        {
            if (!collision.QueryCapsule(new SvoVector3(eyePosition.X, eyePosition.Y - eyeHeight + capsuleHeight * .5, eyePosition.Z), capsuleHeight * .5 - capsuleRadius, capsuleRadius, out var push))
                return true;
            if (push.LengthSquared > capsuleRadius * capsuleRadius * 9)
                return false;
            var nudged = eyePosition + push;
            if (!CapsuleClear(collision, nudged))
                return false;
            eyePosition = nudged;
            return true;
        }

        bool StandOnFloor(ISvoCollision collision)
        {
            if (TryStandFrom(collision, position.Y, 1000 * unitsPerMeter))
                return true;
            for (int i = 1; i <= 8; i++)
            {
                double rise = i * .25 * unitsPerMeter;
                if (TryStandFrom(collision, position.Y + rise, rise))
                    return true;
            }
            return false;
        }

        bool TryStandFrom(ISvoCollision collision, double fromY, double maxDistance)
        {
            if (!collision.QueryRay(new SvoVector3(position.X, fromY, position.Z), new SvoVector3(0, -1, 0), maxDistance, out var hit) || hit.Point.Y >= fromY)
                return false;
            var candidate = new SvoVector3(position.X, hit.Point.Y + HoverHeight + eyeHeight, position.Z);
            if (!Fit(collision, ref candidate))
                return false;
            position = candidate;
            return true;
        }

        double? ProbeGround(SvoVector3 eyePosition)
        {
            if (heldFloorY.HasValue)
                return heldFloorY;
            if (activeCollision == null)
                return null;
            double totalY = 0;
            int hitCount = 0;
            for (int i = 0; i < 5; i++)
            {
                double x = eyePosition.X + (i == 1 ? -capsuleRadius : i == 2 ? capsuleRadius : 0);
                double z = eyePosition.Z + (i == 3 ? -capsuleRadius : i == 4 ? capsuleRadius : 0);
                if (activeCollision.QueryRay(new SvoVector3(x, eyePosition.Y - eyeHeight, z), new SvoVector3(0, -1, 0), unitsPerMeter, out var hit))
                {
                    totalY += hit.Point.Y;
                    hitCount++;
                }
            }
            return hitCount > 0 ? (double?)(totalY / hitCount) : null;
        }
    }
}
