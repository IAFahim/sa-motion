using System;
using System.Collections;
using NUnit.Framework;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace SA.Reactions.Samples.Tests
{
    [DisableAutoCreation]
    public partial struct ReactionsDemoScopeSentinel : ISystem
    {
        public void OnUpdate(ref SystemState state) { }
    }

    public class ReactionsDemoScopePlayModeTests
    {
        World previousWorld;
        World owningWorld;
        World foreignWorld;
        Scene scene;
        bool ownsSettings;
        int previousFrameRate;
        int previousVSync;

        [UnityTest]
        public IEnumerator AdditiveUnloadRestoresAnExistingStepAndGlobals() => Exercise(true);

        [UnityTest]
        public IEnumerator AdditiveUnloadRemovesOnlyTheDemoOwnedPhysicsStep() => Exercise(false);

        IEnumerator Exercise(bool borrowed)
        {
            previousWorld = World.DefaultGameObjectInjectionWorld;
            previousFrameRate = Application.targetFrameRate;
            previousVSync = QualitySettings.vSyncCount;
            ownsSettings = true;
            owningWorld = new World("SA.Reactions.DemoScope.Owner");
            foreignWorld = new World("SA.Reactions.DemoScope.Foreign");
            World.DefaultGameObjectInjectionWorld = owningWorld;
            var manager = owningWorld.EntityManager;
            var original = PhysicsStep.Default;
            original.Gravity = new float3(0.13f, -6.25f, 0.27f);
            original.SubstepCount = 2;
            original.SolverIterationCount = 7;
            var originalEntity = borrowed ? manager.CreateSingleton(original) : Entity.Null;
            var foreign = original;
            foreign.Gravity = new float3(0f, -3f, 0f);
            var foreignEntity = foreignWorld.EntityManager.CreateSingleton(foreign);
            var group = owningWorld.GetOrCreateSystemManaged<FixedStepSimulationSystemGroup>();
            group.Timestep = 1f / 83f;
            var timestep = group.Timestep;
            var sentinel = owningWorld.GetOrCreateSystem<ReactionsDemoScopeSentinel>();
            Assert.IsTrue(IsEnabled(owningWorld, sentinel));
            Application.targetFrameRate = 47;
            QualitySettings.vSyncCount = 1;
            Assert.AreEqual(47, Application.targetFrameRate);
            Assert.AreEqual(1, QualitySettings.vSyncCount);

            scene = SceneManager.CreateScene("SA.Reactions.DemoScope." + (borrowed ? "Borrowed" : "Owned"));
            var item = new GameObject("SA.Reactions.ScopeFixture");
            item.SetActive(false);
            SceneManager.MoveGameObjectToScene(item, scene);
            var demo = item.AddComponent<ReactionsDemo>();
            demo.Scripted = false;
            demo.WriteTelemetry = false;
            demo.HighRatePhysics = true;
            demo.DisabledSystems = new[] { typeof(ReactionsDemoScopeSentinel).FullName };
            demo.Floor = item.transform;
            item.SetActive(true);
            for (var i = 0; i < 5 && Application.targetFrameRate != 60; i++)
                yield return null;

            Assert.AreEqual(60, Application.targetFrameRate);
            Assert.AreEqual(0, QualitySettings.vSyncCount);
            Assert.AreEqual(1f / 480f, group.Timestep);
            Assert.IsFalse(IsEnabled(owningWorld, sentinel));
            using var query = manager.CreateEntityQuery(typeof(PhysicsStep));
            Assert.AreEqual(1, query.CalculateEntityCount());
            var usedEntity = query.GetSingletonEntity();
            if (borrowed)
                Assert.AreEqual(originalEntity, usedEntity);
            var used = manager.GetComponentData<PhysicsStep>(usedEntity);
            Assert.AreEqual(1, used.SubstepCount);
            Assert.AreEqual(8, used.SolverIterationCount);
            Assert.AreNotEqual(original, used);

            World.DefaultGameObjectInjectionWorld = foreignWorld;
            yield return SceneManager.UnloadSceneAsync(scene);
            Assert.IsFalse(scene.isLoaded);
            Assert.AreEqual(47, Application.targetFrameRate);
            Assert.AreEqual(1, QualitySettings.vSyncCount);
            Assert.AreEqual(timestep, group.Timestep);
            Assert.IsTrue(IsEnabled(owningWorld, sentinel));
            Assert.AreEqual(foreign, foreignWorld.EntityManager.GetComponentData<PhysicsStep>(foreignEntity));

            if (borrowed)
            {
                Assert.AreEqual(1, query.CalculateEntityCount());
                Assert.AreEqual(originalEntity, query.GetSingletonEntity());
                Assert.AreEqual(original, manager.GetComponentData<PhysicsStep>(originalEntity));
            }
            else
            {
                Assert.IsFalse(manager.Exists(usedEntity));
                Assert.AreEqual(0, query.CalculateEntityCount());
            }
        }

        static bool IsEnabled(World world, SystemHandle handle) => world.Unmanaged.ResolveSystemStateRef(handle).Enabled;

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (!ownsSettings)
                yield break;
            if (scene.IsValid() && scene.isLoaded)
                yield return SceneManager.UnloadSceneAsync(scene);
            World.DefaultGameObjectInjectionWorld = previousWorld;
            if (owningWorld != null && owningWorld.IsCreated)
                owningWorld.Dispose();
            if (foreignWorld != null && foreignWorld.IsCreated)
                foreignWorld.Dispose();
            Application.targetFrameRate = previousFrameRate;
            QualitySettings.vSyncCount = previousVSync;
            ownsSettings = false;
        }
    }
}
