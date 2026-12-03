using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace SplatCollision.Tests
{
    public sealed class SplatBodyAssemblyTests
    {
        [Test]
        public void BodyAndMotorShareTheExistingUnityAssembly()
        {
            var assembly = typeof(SvoCharacterController).Assembly;
            Assert.That(assembly.GetName().Name, Is.EqualTo("SplatCollision.Unity"));
            Assert.That(typeof(SplatBody).Assembly, Is.SameAs(assembly));
            Assert.That(typeof(SplatBodyMotor).Assembly, Is.SameAs(assembly));
        }

        [Test]
        public void LogicAndUnityKeepTheirDependencyBoundaries()
        {
            var core = typeof(CollisionContext).Assembly.GetReferencedAssemblies().Select(a => a.Name).ToArray();
            Assert.That(typeof(CollisionContext).Assembly.GetName().Name, Is.EqualTo("SplatCollision.Core"));
            Assert.That(core, Has.None.StartsWith("UnityEngine"));
            Assert.That(core, Does.Not.Contain("SplatCollision.Unity"));
            var unity = typeof(SplatBody).Assembly.GetReferencedAssemblies().Select(a => a.Name).ToArray();
            Assert.That(unity, Does.Not.Contain("SplatCollision.Composition"));
            Assert.That(unity, Does.Not.Contain("SplatCollision.Dynamics"));
            Assert.That(unity, Does.Not.Contain("SplatCollision.SimpleBody"));
            Assert.That(unity, Does.Not.Contain("SplatCollision.UnityPhysics"));
            Assert.That(unity, Does.Not.Contain("UnityEngine.PhysicsModule"));
        }

        [Test]
        public void ManagerContextAccessStillRejectsAnotherThread()
        {
            using var manager = new SplatCollisionManager();
            Assert.That(manager.Context, Is.Not.Null);

            bool rejected = System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    var context = manager.Context;
                    return false;
                }
                catch (System.InvalidOperationException)
                {
                    return true;
                }
            }).GetAwaiter().GetResult();

            Assert.That(rejected, Is.True);
        }

        [Test]
        public void RenamedBodyScriptImportsFromTheBodiesFolder()
        {
            var actor = new GameObject("body assembly import check");
            try
            {
                actor.AddComponent<SvoSphereShape>();
                var body = actor.AddComponent<SplatBody>();
                var script = MonoScript.FromMonoBehaviour(body);
                Assert.That(script, Is.Not.Null);
                Assert.That(script.GetClass(), Is.EqualTo(typeof(SplatBody)));
                Assert.That(AssetDatabase.GetAssetPath(script), Does.EndWith("/Runtime/Unity/Bodies/SplatBody.cs"));
                Assert.That(body.Shape, Is.Not.Null);
            }
            finally { Object.DestroyImmediate(actor); }
        }
    }
}
