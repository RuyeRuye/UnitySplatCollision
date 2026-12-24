using System;
using System.Threading.Tasks;
using SplatCollision;
using UnityEngine;

public static class SplatRefactorSmoke
{
    public static async Task<string> Run()
    {
        int firstFrame = Time.frameCount;
        var environment = new GameObject("temporary refactor smoke source");
        var eye = new GameObject("temporary refactor smoke eye");
        var bodyObject = new GameObject("temporary refactor smoke body");
        try
        {
            environment.transform.position = new Vector3(1000, 100, 1000);
            var source = environment.AddComponent<SvoCollider>(); source.ConfigureRoot(environment.transform);
            var metadata = new SvoMetadata("1.1", default, new SvoVector3(4, 4, 4), 1, 4, 0, 1, 2);
            var data = SvoCollisionData.FromBytes(metadata, new byte[] { 0, 0, 0, 0, 15, 0, 15, 0, 15, 0, 15, 0 });
            if (!source.Load(data))
                throw new InvalidOperationException(source.LastError);
            var rayStatus = SplatCollisionManager.Default.Context.Raycast(
                new Ray(new Vector3(1001.5f, 103, 998.5f), Vector3.down), out var realHit, out bool found, maxDistance: 10);
            if (rayStatus != CollisionQueryStatus.Complete || !found || !realHit.HasNormal || !ReferenceEquals(realHit.Feature, source))
                throw new Exception("Unity one-shot ray convenience failed.");
            var frame = environment.AddComponent<SvoMotionFrame>(); frame.Configure(environment.transform);
            eye.transform.position = new Vector3(1001.5f, 103, 998.5f);
            var walk = eye.AddComponent<SvoCharacterController>(); walk.UpdateAutomatically = false; walk.Configure(frame);
            if (!walk.Tick(0) || walk.Motor.Engagement != SvoCollisionEngagement.Engaged) throw new Exception("Walk: " + walk.LastError);
            var navigation = eye.AddComponent<SvoClickNavigation>();
            navigation.MarkerStyle.visible = false;
            navigation.Configure(walk);
            if (!navigation.TryNavigate(new Ray(new Vector3(1003, 103, 997), Vector3.down), 10)) throw new Exception("Shared navigation pick failed.");
            navigation.SendMessage("Update");
            if (!walk.Tick(.016f)) throw new Exception("Navigation-injected Walk failed.");
            if (!walk.TryCaptureMotionShape(out var geometry, out bool engaged) || !engaged || Math.Abs(geometry.Radius - .2) > 1e-5) throw new Exception("Actual query shape capture failed.");
            walk.enabled = false;
            var fly = eye.AddComponent<SvoFlyController>(); fly.UpdateAutomatically = false; fly.Configure(frame);
            if (!fly.Tick(0)) throw new Exception("Fly entry: " + fly.LastError);
            navigation.SetController(fly);
            if (navigation.IsNavigating || !ReferenceEquals(navigation.Controller, fly)) throw new Exception("Navigator did not rebind cleanly.");
            if (!navigation.TryNavigateTo(new Vector3(1003, 103, 997), Vector3.up)) throw new Exception("Shared flight target failed.");
            if (!fly.TryTeleport(new Pose(eye.transform.position, eye.transform.rotation), false) || navigation.IsNavigating) throw new Exception("Teleport did not cancel shared navigation.");
            var beforeClear = eye.transform.position;
            var serialized = new UnityEditor.SerializedObject(fly);
            serialized.FindProperty("motionFrame").objectReferenceValue = null;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            if (!fly.Tick(0) || Vector3.Distance(beforeClear, eye.transform.position) > .0001f || fly.MotionFrame != null)
                throw new Exception("Inspector clearing did not restore world motion without a pose jump.");
            fly.Configure(frame);
            if (!fly.Tick(0) || Vector3.Distance(beforeClear, eye.transform.position) > .0001f)
                throw new Exception("Explicit frame rebinding changed the world pose.");
            float before = eye.transform.position.y; fly.SetMoveInput(Vector3.up);
            if (!fly.Tick(.05f) || eye.transform.position.y <= before) throw new Exception("Fly motion: " + fly.LastError);
            fly.SetPaused(true);
            bodyObject.transform.position = new Vector3(1001.5f, 103, 998.5f);
            bodyObject.AddComponent<SvoSphereShape>();
            var body = bodyObject.AddComponent<SplatBody>();
            for (int i = 0; i < 120; i++) if (!body.Tick(.02f)) throw new Exception("Body: " + body.LastQueryStatus);
            float y = bodyObject.transform.position.y;
            if (Math.Abs(y - 101.2f) > .001f || !body.Motor.Grounded) throw new Exception("Body did not land on real geometry.");
            body.enabled = false;
            await Awaitable.NextFrameAsync(); await Awaitable.NextFrameAsync();
            if (Time.frameCount <= firstFrame) throw new Exception("Editor Play Mode did not advance frames.");
            return "PASS walk=Engaged fly=up bodyFloorY=" + y + " frames=" + (Time.frameCount - firstFrame) + " navigation=shared shape=actual unityQuery=oneShot frame=clear/rebind managerObject=false";
        }
        finally
        {
            UnityEngine.Object.Destroy(eye); UnityEngine.Object.Destroy(bodyObject); UnityEngine.Object.Destroy(environment);
        }
    }
}
