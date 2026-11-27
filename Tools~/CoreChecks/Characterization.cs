using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using SplatCollision;

// Deterministic C# before/after characterization, independent of upstream golden generation.
internal static class Characterization
{
    static readonly List<string> Trace = new List<string>();

    static string Bits(double value) => BitConverter.DoubleToInt64Bits(value).ToString("X16", CultureInfo.InvariantCulture);

    static string Vector(SvoVector3 value) => Bits(value.X) + "," + Bits(value.Y) + "," + Bits(value.Z);

    static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception("Characterization: " + message);
    }

    internal static void Write(SvoVoxelCollision collision, string prefix)
    {
        Trace.Clear();
        Targets();
        Spheres();
        Motors(collision);
        File.WriteAllLines(prefix + ".trace", Trace);
        var api = new List<string>();
        foreach (var type in typeof(SvoVector3).Assembly.GetExportedTypes().Where(t => t.Namespace == "SplatCollision"))
        {
            api.Add(type.FullName + " TYPE " + type.Attributes + " " + type.BaseType);
            foreach (var member in type.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                string line = type.FullName + " " + member.MemberType + " " + member;
                if (member is MethodBase method)
                    foreach (var parameter in method.GetParameters())
                        line += " | " + parameter.ParameterType + " " + parameter.Name + " optional=" + parameter.IsOptional + " default=" + Convert.ToString(parameter.DefaultValue, CultureInfo.InvariantCulture);
                if (member is FieldInfo field)
                    line += " attributes=" + field.Attributes + (field.IsLiteral ? " value=" + field.GetRawConstantValue() : "");
                api.Add(line);
            }
            foreach (var attribute in type.GetCustomAttributesData()) api.Add(type.FullName + " ATTRIBUTE " + attribute);
        }
        api.Sort(StringComparer.Ordinal);
        File.WriteAllLines(prefix + ".api", api);
        Console.WriteLine("CHARACTERIZATION_PASS traceLines=" + Trace.Count + " apiLines=" + api.Count);
    }

    static void Targets()
    {
        foreach (double scale in new[] { 1.0, .0001, .25, 4.0 })
        {
            var walk = new SvoWalkSource();
            var fly = new SvoFlySource();
            walk.NavigateTo(new SvoVector3(0, 0, -20));
            fly.NavigateTo(new SvoVector3(0, 0, -20));
            for (int frame = 0; frame < 160; frame++)
            {
                if (frame == 17 || frame == 81)
                {
                    walk.NavigateTo(new SvoVector3(4, 2, -18), .7);
                    fly.NavigateTo(new SvoVector3(4, 2, -18), .7);
                }
                if (frame == 65) { walk.Cancel(); fly.Cancel(); walk.Cancel(); fly.Cancel(); }
                if (frame == 67) { walk.NavigateTo(new SvoVector3(0, 0, -20)); fly.NavigateTo(new SvoVector3(0, 0, -20)); }
                double dt = frame % 19 == 0 ? 0 : frame % 2 == 0 ? .04 : 1.0 / 90;
                double live = frame < 70 ? scale : frame < 100 ? 1 : scale;
                var position = new SvoVector3(0, 0, frame < 110 ? 0 : -(frame - 110) * .00001);
                double yaw = frame < 50 ? 0 : frame < 90 ? 150 : 0;
                var wi = walk.Update(dt, position, yaw, 1, live);
                var fi = fly.Update(dt, position, yaw, 0, frame % 2 == 0 ? 90 : 55, 1, live);
                Trace.Add("target " + Bits(scale) + " " + frame + " " + Bits(wi.MoveForward) + " " + Bits(wi.YawDelta) + " " + walk.IsActive + " " + walk.LastResult + " " + Bits(fi.MoveForward) + " " + Bits(fi.YawDelta) + " " + Bits(fi.PitchDelta) + " " + fly.IsActive + " " + fly.LastResult);
            }
        }
        var blockedWalk = new SvoWalkSource();
        blockedWalk.NavigateTo(new SvoVector3(0, 0, -10));
        SvoWalkInput lastWalk = default;
        for (int i = 0; i < 20 && blockedWalk.IsActive; i++) lastWalk = blockedWalk.Update(.1, default, 0);
        Check(blockedWalk.LastResult == SvoNavigationResult.Blocked && lastWalk.MoveForward == 0, "walk cancels before producing blocked frame");
        var blockedFly = new SvoFlySource();
        blockedFly.NavigateTo(new SvoVector3(0, 0, -10));
        SvoFlyInput lastFly = default;
        for (int i = 0; i < 30 && blockedFly.IsActive; i++) lastFly = blockedFly.Update(.1, default, 0, 0);
        Check(blockedFly.LastResult == SvoNavigationResult.Blocked && lastFly.MoveForward > 0, "fly returns computed blocked frame");
        Trace.Add("blocked " + Bits(lastFly.MoveForward));
        Check(blockedFly.Update(.1, default, 0, 0).MoveForward == 0, "fly remains cancelled");
    }

    static void Spheres()
    {
        for (int mode = 0; mode < 3; mode++)
        {
            var collision = new ScriptedCollision();
            var mover = new SvoSphereMover { Collision = collision };
            mover.Reset(new SvoVector3(2, 3, 4));
            collision.Mode = mode;
            for (int frame = 0; frame < 15; frame++)
            {
                var position = new SvoVector3(2 + frame * .01, 3, 4);
                var displacement = frame % 4 == 0 ? default : new SvoVector3(.3, .1, -.2);
                Trace.Add("sphere " + mode + " " + frame + " " + Vector(mover.Move(position, displacement)));
                Trace.Add("resolve " + Vector(mover.Resolve(position)));
            }
        }
        var ties = new ScriptedCollision { Mode = 1 };
        var tieMover = new SvoSphereMover { Collision = ties };
        tieMover.Move(default, new SvoVector3(1, 0, 0));
        Check(ties.NormalCalls == 3, "equal sweep travel retains first winner on each of three slides");
    }

    static void Motors(SvoVoxelCollision collision)
    {
        var walk = new SvoWalkMotor();
        var fly = new SvoFlyMotor();
        walk.Attach(collision);
        fly.Attach(collision);
        walk.Enter(new SvoVector3(2, 2, 2));
        fly.Enter(new SvoVector3(2, 2, 2));
        for (int frame = 0; frame < 200; frame++)
        {
            if (frame == 30) { walk.Attach(null); fly.Attach(null); }
            if (frame == 50) { walk.Attach(collision); fly.Attach(collision); }
            if (frame == 90) { walk.Enter(new SvoVector3(1, 1, 1), 30, 15, false); fly.Enter(new SvoVector3(1, 1, 1), 30, 15, false); }
            if (frame == 120) { walk.ResetMotion(); fly.ResetMotion(); }
            double dt = frame % 13 == 0 ? 0 : frame % 3 == 0 ? .1 : 1.0 / 120;
            walk.Update(dt, new SvoWalkInput { MoveForward = dt * .4, MoveRight = dt * .1, YawDelta = .3, JumpHeld = frame > 10 && frame < 40 });
            fly.Update(dt, new SvoFlyInput { MoveForward = dt * 3, MoveUp = dt * .1, YawDelta = .3, PitchDelta = -.1 });
            Trace.Add("motor " + frame + " " + Vector(walk.Position) + " " + Vector(walk.DisplayPosition) + " " + Vector(walk.Velocity) + " " + Bits(walk.Yaw) + " " + Bits(walk.Pitch) + " " + walk.Grounded + " " + walk.Engagement + " " + Vector(fly.Position) + " " + Bits(fly.Yaw) + " " + Bits(fly.Pitch) + " " + fly.Engagement);
        }
    }

    sealed class ScriptedCollision : ISvoCollision
    {
        internal int Mode, NormalCalls;
        int sphereCalls;

        public double VoxelResolution => .15;

        public bool QueryRay(SvoVector3 origin, SvoVector3 direction, double maxParameter, out SvoRayHit hit, bool exitSolid = false)
        {
            // All nine rays produce identical clamped travel in mode 1, exposing strict tie ordering.
            bool found = Mode == 1;
            hit = new SvoRayHit(origin, 0, false, 0, 0, 0);
            Trace.Add("ray " + Vector(origin) + " " + Vector(direction) + " " + Bits(maxParameter) + " " + exitSolid + " " + found);
            return found;
        }

        public bool QuerySphere(SvoVector3 center, double radius, out SvoVector3 push)
        {
            sphereCalls++;
            bool found = Mode == 2 && sphereCalls % 4 != 0;
            push = found ? new SvoVector3(.01, .02, -.01) : default;
            Trace.Add("sphere-query " + Vector(center) + " " + Bits(radius) + " " + found + " " + Vector(push));
            return found;
        }

        public bool QueryCapsule(SvoVector3 center, double halfHeight, double radius, out SvoVector3 push)
        {
            push = default;
            return false;
        }

        public SvoVector3 QuerySurfaceNormal(SvoVector3 point, SvoVector3 rayDirection)
        {
            NormalCalls++;
            Trace.Add("normal " + Vector(point) + " " + Vector(rayDirection));
            return new SvoVector3(0, 1, 0);
        }
    }
}
