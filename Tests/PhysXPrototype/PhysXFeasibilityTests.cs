using NUnit.Framework;
using System.Collections;
using UnityEngine.TestTools;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SplatCollision.Tests
{
    // P1 feasibility only: no runtime assembly depends on this test assembly or PhysicsModule.
    public sealed class PhysXFeasibilityTests
    {
        Scene scene;
        PhysicsScene physics;

        [SetUp]
        public void CreateIsolatedScene()
        {
            scene = SceneManager.CreateScene("SplatCollision PhysX feasibility", new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            physics = scene.GetPhysicsScene();
            Assert.That(physics.IsValid());
            Assert.That(physics, Is.Not.EqualTo(Physics.defaultPhysicsScene));
        }

        GameObject Object(string name, Vector3 position)
        {
            var go = new GameObject(name);
            SceneManager.MoveGameObjectToScene(go, scene);
            go.transform.position = position;
            return go;
        }

        [UnityTearDown]
        public IEnumerator CloseIsolatedScene()
        {
            if (scene.IsValid()) yield return SceneManager.UnloadSceneAsync(scene);
        }

        [Test]
        public void SelectedSceneOverlapPenetrationAndExplicitSynchronization()
        {
            var wall = Object("wall", Vector3.zero).AddComponent<BoxCollider>();
            wall.size = new Vector3(1, 10, 10);
            var proxy = Object("trigger query proxy", Vector3.zero).AddComponent<SphereCollider>();
            proxy.radius = .25f;
            proxy.isTrigger = true;
            Physics.SyncTransforms();
            var buffer = new Collider[8];
            Assert.That(physics.OverlapSphere(new Vector3(.6f, 0, 0), .25f, buffer, -1, QueryTriggerInteraction.Ignore), Is.EqualTo(1));
            Assert.That(buffer[0], Is.SameAs(wall));
            Assert.That(Physics.ComputePenetration(proxy, new Vector3(.6f, 0, 0), Quaternion.identity, wall, wall.transform.position, wall.transform.rotation, out var direction, out float depth));
            Assert.That(direction.x, Is.GreaterThan(.999f));
            Assert.That(depth, Is.EqualTo(.15f).Within(2e-5f));
            var corrected = new Vector3(.6f, 0, 0) + direction * (depth + 2e-5f);
            Assert.That(Physics.ComputePenetration(proxy, corrected, Quaternion.identity, wall, wall.transform.position, wall.transform.rotation, out _, out _), Is.False);
            wall.transform.position = new Vector3(20, 0, 0);
            Physics.SyncTransforms();
            Assert.That(physics.OverlapSphere(new Vector3(.6f, 0, 0), .25f, buffer, -1, QueryTriggerInteraction.Ignore), Is.Zero);
        }

        [Test]
        public void SelfIdentityTriggersLayersAndFullBuffersNeedExplicitPolicy()
        {
            var owner = Object("owner", Vector3.zero);
            var self = owner.AddComponent<SphereCollider>(); self.radius = .25f;
            var obstacle = Object("obstacle", Vector3.zero).AddComponent<BoxCollider>();
            obstacle.gameObject.layer = 3;
            var trigger = Object("trigger", Vector3.zero).AddComponent<BoxCollider>(); trigger.isTrigger = true;
            Physics.SyncTransforms();
            var all = new Collider[8];
            int count = physics.OverlapSphere(Vector3.zero, .2f, all, -1, QueryTriggerInteraction.Ignore);
            Assert.That(count, Is.EqualTo(2));
            int external = 0;
            for (int i = 0; i < count; i++) if (all[i].gameObject != owner) external++;
            Assert.That(external, Is.EqualTo(1));
            Assert.That(physics.OverlapSphere(Vector3.zero, .2f, all, 1 << 3, QueryTriggerInteraction.Collide), Is.EqualTo(1));
            Assert.That(all[0], Is.SameAs(obstacle));
            Assert.That(physics.OverlapSphere(Vector3.zero, .2f, new Collider[1], -1, QueryTriggerInteraction.Collide), Is.EqualTo(1));
            // A full native buffer does not prove completeness, even if exclusions would remove entries.
            Assert.That(physics.OverlapSphere(Vector3.zero, .2f, all, -1, QueryTriggerInteraction.Collide), Is.EqualTo(3));
        }

        [Test]
        public void CapsuleProxyAndRayIdentityUseWorldUnits()
        {
            var floor = Object("floor", new Vector3(0, -.5f, 0)).AddComponent<BoxCollider>();
            floor.size = new Vector3(10, 1, 10);
            var capsule = Object("capsule proxy", Vector3.zero).AddComponent<CapsuleCollider>();
            capsule.radius = .2f; capsule.height = 1.5f; capsule.direction = 1; capsule.isTrigger = true;
            Physics.SyncTransforms();
            Assert.That(Physics.ComputePenetration(capsule, new Vector3(0, .7f, 0), Quaternion.identity, floor, floor.transform.position, floor.transform.rotation, out var normal, out float depth));
            Assert.That(normal.y, Is.GreaterThan(.999f)); Assert.That(depth, Is.EqualTo(.05f).Within(2e-5f));
            Assert.That(physics.Raycast(new Vector3(0, 3, 0), Vector3.down, out var hit, 4, -1, QueryTriggerInteraction.Ignore));
            Assert.That(hit.collider, Is.SameAs(floor)); Assert.That(hit.distance, Is.EqualTo(3).Within(2e-5f));
        }
    }
}
