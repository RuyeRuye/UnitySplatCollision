using System;
using System.IO;
using System.Text.Json;
using SplatCollision;
class Program
{
    static SvoVector3 V(JsonElement a)=>new SvoVector3(a[0].GetDouble(),a[1].GetDouble(),a[2].GetDouble());
    static void Near(double a,double b,string label) { if(!double.IsFinite(a)||!double.IsFinite(b)||Math.Abs(a-b)>1e-8)throw new Exception(label+": expected "+a+", actual "+b); }
    static void Vec(JsonElement a,SvoVector3 b,string label) { Near(a[0].GetDouble(),b.X,label+" X");Near(a[1].GetDouble(),b.Y,label+" Y");Near(a[2].GetDouble(),b.Z,label+" Z"); }
    static void Main(string[] args)
    {
        if(args.Length==0)throw new ArgumentException("Pass Tests/Fixtures/upstream-1.43.3.json");
        using var document=JsonDocument.Parse(File.ReadAllText(args[0])); var fixture=document.RootElement;
        using var metadata=JsonDocument.Parse(fixture.GetProperty("metadataJson").GetString()); var m=metadata.RootElement;
        var bounds=m.GetProperty("gridBounds");
        var descriptor=new SvoMetadata("1.1",V(bounds.GetProperty("min")),V(bounds.GetProperty("max")),m.GetProperty("voxelResolution").GetDouble(),4,m.GetProperty("treeDepth").GetInt32(),m.GetProperty("nodeCount").GetInt32(),m.GetProperty("leafDataCount").GetInt32());
        if(fixture.GetProperty("revision").GetString()!="453059cefd395e51444188a9909df0b617e3b819")throw new Exception("Fixture revision mismatch");
        if(fixture.GetProperty("rays").GetArrayLength()!=200||fixture.GetProperty("shapes").GetArrayLength()!=100||fixture.GetProperty("frames").GetArrayLength()!=360||fixture.GetProperty("navigation").GetArrayLength()!=40)throw new Exception("Fixture case counts changed");
        var q=new SvoVoxelCollision(SvoCollisionData.FromBytes(descriptor,Convert.FromBase64String(fixture.GetProperty("binaryBase64").GetString())));
        int capture = Array.IndexOf(args, "--capture");
        if (capture >= 0) Characterization.Write(q, args[capture + 1]);
        if(Array.IndexOf(args,"--bench")>=0) Benchmarks.Run(q,Array.Find(args,a=>a.EndsWith(".voxel.json",StringComparison.OrdinalIgnoreCase)));
        foreach(var r in fixture.GetProperty("rays").EnumerateArray())
        {
            bool hit=q.QueryRay(V(r.GetProperty("origin")),V(r.GetProperty("direction")),10,out var h,r.GetProperty("exit").GetBoolean());
            if(hit!=r.GetProperty("hit").GetBoolean())throw new Exception("Ray hit mismatch");
            if(hit) { Vec(r.GetProperty("point"),h.Point,"ray");if(h.ExitSolid!=r.GetProperty("exitHit").GetBoolean())throw new Exception("Exit mismatch"); }
        }
        foreach(var s in fixture.GetProperty("shapes").EnumerateArray())
        {
            bool hit=q.QueryCapsule(V(s.GetProperty("center")),s.GetProperty("half").GetDouble(),s.GetProperty("radius").GetDouble(),out var push);
            if(hit!=s.GetProperty("hit").GetBoolean())throw new Exception("Overlap hit mismatch");Vec(s.GetProperty("push"),push,"push");
        }
        var motor=new SvoWalkMotor();motor.Attach(q);motor.Enter(new SvoVector3(2,2,2));int frame=0;
        foreach(var f in fixture.GetProperty("frames").EnumerateArray())
        {
            var i=f.GetProperty("input");motor.Update(f.GetProperty("dt").GetDouble(),new SvoWalkInput{MoveRight=i[0].GetDouble(),MoveForward=i[1].GetDouble(),JumpHeld=i[2].GetInt32()!=0,YawDelta=i[3].GetDouble(),PitchDelta=i[4].GetDouble()});
            Vec(f.GetProperty("eye"),motor.Position,"eye frame "+frame);Vec(f.GetProperty("display"),motor.DisplayPosition,"display frame "+frame);Vec(f.GetProperty("velocity"),motor.Velocity,"velocity frame "+frame);
            Near(f.GetProperty("yaw").GetDouble(),motor.Yaw,"yaw");Near(f.GetProperty("pitch").GetDouble(),motor.Pitch,"pitch");
            if(motor.Grounded!=f.GetProperty("grounded").GetBoolean()||(motor.Engagement==SvoCollisionEngagement.Held)!=f.GetProperty("held").GetBoolean())throw new Exception("Motor state frame "+frame);frame++;
        }
        var target=new SvoWalkSource();target.NavigateTo(new SvoVector3(3,2,3));
        foreach(var f in fixture.GetProperty("navigation").EnumerateArray())
        {
            var input=target.Update(f.GetProperty("dt").GetDouble(),V(f.GetProperty("eye")),f.GetProperty("yaw").GetDouble());Near(f.GetProperty("move").GetDouble(),input.MoveForward,"navigation movement");Near(f.GetProperty("yawDelta").GetDouble(),input.YawDelta,"navigation yaw");
            if(target.IsActive!=f.GetProperty("active").GetBoolean())throw new Exception("Navigation state");
        }
        if (Array.IndexOf(args, "--placement-bench") >= 0) PlacementBenchmarks.Run();
        SvoDifferentialCases.Run();
        if(Array.IndexOf(args,"--extra-bench")>=0)AdditionalBenchmarks.Run();
        Console.WriteLine("PASS: upstream 1.43.3 parity: 200 rays, 100 sphere/capsule queries, 360 mixed-rate walk frames, 40 navigation frames. Tolerance 1e-8.");
    }
}
