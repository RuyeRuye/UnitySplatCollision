using System;
using System.Threading;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Profiling;

namespace SplatCollision.Validation
{
    /// <summary>Player-only validation harness. Not imported by the production package.</summary>
    public sealed class SvoPlayerSmoke : MonoBehaviour
    {
        public static bool Completed,Passed;
        [SerializeField] SvoCollisionAsset embedded;
        long peakMono;
        void Update() { peakMono=Math.Max(peakMono,Profiler.GetMonoUsedSizeLong()); }
        static void Require(bool value,string message) { if(!value)throw new Exception(message); }
        async void Start()
        {
            var source=gameObject.AddComponent<SvoCollider>();
            try
            {
                long before=Profiler.GetMonoUsedSizeLong(); double start=Time.realtimeSinceStartupAsDouble;
                Require(embedded!=null&&source.Load(embedded),"Self-contained asset did not load");
                bool embeddedOnly=Array.IndexOf(Environment.GetCommandLineArgs(),"--svo-embedded-only")>=0||Application.absoluteURL.Contains("embedded-only=1");
                double embeddedSeconds=Time.realtimeSinceStartupAsDouble-start;
                if (!embeddedOnly)
                {
                    source.ConfigureSource(SvoSourceKind.StreamingAssets, "SplatCollisionSmoke/scene.voxel.json");
                    await source.LoadAsync();
                }
                double loadSeconds=Time.realtimeSinceStartupAsDouble-start;
                Require(source.TryGetInstance(out var active), "No committed collision instance");
                SvoRuntimeBenchmark.Run(active.Data);
                Debug.Log("SVO_LOAD_PHASE embeddedOnly="+embeddedOnly+" embeddedSeconds="+embeddedSeconds.ToString("F4")+" totalLoadSeconds="+loadSeconds.ToString("F4"));
                Require(source.IsReady,"Runtime data not ready");
                Require(source.Raycast(new Ray(new Vector3(2,80,0),Vector3.down),out var hit,200),"Real-data ground ray missed");
                Require(Math.Abs(hit.Point.y+1.2f)<.001,"Unexpected world mapping or ground height");
                Require(source.CheckSphere(hit.Point+Vector3.up*.05f,.1f),"Sphere overlap missed");
                Require(source.CheckCapsule(hit.Point+Vector3.up*.7f,1.5f,.2f),"Total-height capsule overlap missed");
                var actor=new GameObject("Smoke eye"); var controller=actor.AddComponent<SvoCharacterController>(); controller.UpdateAutomatically=false;
                actor.transform.position=new Vector3(2,4,0); controller.Configure(); Require(controller.Tick(0),"Character initialization failed");
                for(int i=0;i<120;i++)controller.Tick(1f/60);
                Require(controller.Motor.Engagement==SvoCollisionEngagement.Engaged&&controller.Motor.Grounded,"Real-data character did not engage");
                controller.SetJumpHeld(true); controller.Tick(1f/60); Require(controller.Motor.Velocity.Y>0,"Jump did not launch"); controller.SetJumpHeld(false);
                for(int i=0;i<180;i++) { controller.SetMoveInput(new Vector2(.1f,1)); controller.Tick(1f/60); }
                Require(controller.Motor.Position.IsFinite,"Non-finite walking state");
                var flight=actor.AddComponent<SvoFlyController>();flight.UpdateAutomatically=false;flight.AdjustSpawn=false;controller.enabled=false;
                flight.Configure();Require(flight.Tick(0),"Fly initialization failed");
                var beforeFlight=actor.transform.position;flight.SetMoveInput(Vector3.up);flight.Tick(.1f);
                Require(actor.transform.position.y>beforeFlight.y,"Three-dimensional flight did not move up");flight.SetPaused(true);
                var workspace=new SvoPlacementContext();
                var placement=await source.FindPlacementAsync(workspace,new SvoWorldPlacementRequest(hit.Point,1,.5f,.5f));
                Require(placement.Search.Status==SvoPlacementStatus.Found,"Ground placement failed");
                int version=source.DataVersion;
                using(var cancel=new CancellationTokenSource())
                {
                    cancel.Cancel(); bool cancelled=false;
                    try { await source.LoadAsync(Application.streamingAssetsPath+"/SplatCollisionSmoke/scene.voxel.json",cancellationToken:cancel.Token); }
                    catch(OperationCanceledException) { cancelled=true; }
                    Require(cancelled&&source.DataVersion==version&&source.IsReady,"Cancellation replaced ready data");
                }
                if(!embeddedOnly)await CheckTransfers(source);
                peakMono=Math.Max(peakMono,Profiler.GetMonoUsedSizeLong());
                Debug.Log("SPLAT_COLLISION_SMOKE_PASS platform="+Application.platform+" loadAndChecksSeconds="+(Time.realtimeSinceStartupAsDouble-start).ToString("F3")+" monoBefore="+before+" monoObservedMax="+peakMono+" allocated="+Profiler.GetTotalAllocatedMemoryLong()+" ground="+hit.Point+" eye="+controller.EyePosition);
                source.Unload(); Require(!source.IsReady,"Unload did not invalidate queries"); Passed=true;
                if(Camera.main!=null)Camera.main.backgroundColor=Color.green;
            }
            catch(Exception e) { Debug.LogError("SPLAT_COLLISION_SMOKE_FAIL "+e); if(Camera.main!=null)Camera.main.backgroundColor=Color.red; }
            Completed=true;
#if !UNITY_EDITOR && !UNITY_WEBGL
            Application.Quit(Passed?0:1);
#endif
        }

        static async Task CheckTransfers(SvoCollider source)
        {
            string root=null;
#if UNITY_WEBGL && !UNITY_EDITOR
            root=new Uri(Application.absoluteURL).GetLeftPart(UriPartial.Authority)+"/svo-test/";
#else
            var args=Environment.GetCommandLineArgs();
            int index=Array.IndexOf(args,"--svo-test-root");
            if(index>=0&&index+1<args.Length)root=args[index+1];
#endif
            if(root==null)throw new Exception("Dynamic validation requires the supplied localhost smoke runner.");
            int version=source.DataVersion;
            var small=await SvoCollisionLoader.LoadAsync(root+"scene.voxel.json?token=pair#test");
            Require(small.ByteCount==12,"Single-JSON HTTP inference failed");
            foreach(string fault in new[]{"short","trailing"})
            {
                bool rejected=false;
                try { await source.LoadAsync(root+"scene.voxel.json",root+"scene.voxel.bin?case="+fault); }
                catch(EndOfStreamException) { rejected=fault=="short"; }
                catch(InvalidDataException) { rejected=fault=="trailing"; }
                Require(rejected&&source.DataVersion==version&&source.IsReady,"Malformed HTTP response committed: "+fault);
            }
            bool limited=false;
            try { await source.LoadAsync(root+"oversize.voxel.json"); }
            catch(InvalidDataException e) { limited=e.Message.Contains("1 MiB"); }
            Require(limited&&source.DataVersion==version&&source.IsReady,"Metadata response limit failed");
            using(var cancel=new CancellationTokenSource())
            {
                var operation=source.LoadAsync(root+"scene.voxel.json",root+"scene.voxel.bin?case=slow",cancel.Token);
                await UnityEngine.Awaitable.WaitForSecondsAsync(.1f);
                cancel.Cancel();
                bool cancelled=false;
                try { await operation; } catch(OperationCanceledException) { cancelled=true; }
                Require(cancelled&&source.DataVersion==version&&source.IsReady,"Active HTTP cancellation committed data");
            }
            Debug.Log("SVO_HTTP_CHECKS_PASS inferredPair explicitOverride short trailing metadataLimit activeCancel readyDataRetained");
        }
    }
}
