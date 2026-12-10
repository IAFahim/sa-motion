using System;
using System.Collections;
using NUnit.Framework;
using SA;
using SA.Humanoid;
using SA.Reactions;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Scenes;
using Unity.Transforms;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
#endif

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
        Scene alienScene;
        bool ownsSettings;
        bool ownerOnStack;
        bool foreignOnStack;
        BlobAssetReference<Unity.Physics.Collider> hostCollider;
        int previousFrameRate;
        int previousVSync;

        [UnityTest]
        public IEnumerator AdditiveSceneDoesNotOverrideABorrowedStepOrGlobals() => Exercise(true);

        [UnityTest]
        public IEnumerator AdditiveSceneWithoutAHostStepDoesNotCreateOne() => Exercise(false);

        IEnumerator Exercise(bool borrowed)
        {
            previousWorld = World.DefaultGameObjectInjectionWorld;
            previousFrameRate = Application.targetFrameRate;
            previousVSync = QualitySettings.vSyncCount;
            ownsSettings = true;
            owningWorld = new World("SA.Reactions.DemoScope.Owner");
            foreignWorld = new World("SA.Reactions.DemoScope.Foreign");
            World.PushWorldStack(owningWorld);
            ownerOnStack = true;
            Assert.AreSame(owningWorld, World.DefaultGameObjectInjectionWorld);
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

            var foreignRig = HostRig.Create(manager, out var foreignBody);
            var hostTransform = manager.GetComponentData<LocalTransform>(foreignRig);
            hostCollider = HostRig.MakeDynamicCollider();
            var dynamicBody = HostRig.MakeDynamicBody(manager, hostCollider);
            var dynamicTransform = manager.GetComponentData<LocalTransform>(dynamicBody);
            alienScene = SceneManager.CreateScene("SA.Reactions.DemoScope.AlienFloor");
            var alienFloor = new GameObject("Floor");
            SceneManager.MoveGameObjectToScene(alienFloor, alienScene);
            alienFloor.transform.position = new Vector3(0f, 97f, 0f);
            scene = SceneManager.CreateScene("SA.Reactions.DemoScope." + (borrowed ? "Borrowed" : "Owned"));
            var item = new GameObject("SA.Reactions.ScopeFixture");
            item.SetActive(false);
            SceneManager.MoveGameObjectToScene(item, scene);
            var demo = item.AddComponent<ReactionsDemo>();
            demo.Scripted = false;
            demo.WriteTelemetry = false;
            demo.HighRatePhysics = true;
            demo.DisabledSystems = new[] { typeof(ReactionsDemoScopeSentinel).FullName };
            if (borrowed)
            {
                var localFloor = new GameObject("Floor");
                SceneManager.MoveGameObjectToScene(localFloor, scene);
                localFloor.transform.position = new Vector3(0f, 3f, 0f);
                demo.Floor = alienFloor.transform;
            }
            item.SetActive(true);
            for (var i = 0; i < 3; i++)
                yield return null;

            Assert.AreEqual(47, Application.targetFrameRate);
            Assert.AreEqual(1, QualitySettings.vSyncCount);
            Assert.AreEqual(timestep, group.Timestep);
            Assert.IsTrue(IsEnabled(owningWorld, sentinel));
            using var query = manager.CreateEntityQuery(typeof(PhysicsStep));
            Assert.AreEqual(borrowed ? 1 : 0, query.CalculateEntityCount());
            if (borrowed)
            {
                Assert.AreEqual(originalEntity, query.GetSingletonEntity());
                Assert.AreEqual(original, manager.GetComponentData<PhysicsStep>(originalEntity));
            }
            using var colliders = manager.CreateEntityQuery(typeof(PhysicsCollider));
            Assert.AreEqual(1, colliders.CalculateEntityCount(), "A shared demo must not add its own collider.");
            Assert.AreEqual(dynamicBody, colliders.GetSingletonEntity());
            Assert.AreEqual(dynamicTransform, manager.GetComponentData<LocalTransform>(dynamicBody));
            Assert.AreEqual(hostTransform, manager.GetComponentData<LocalTransform>(foreignRig));
            Assert.IsTrue(manager.Exists(foreignBody));

            World.PushWorldStack(foreignWorld);
            foreignOnStack = true;
            Assert.AreSame(foreignWorld, World.DefaultGameObjectInjectionWorld);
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
                Assert.AreEqual(0, query.CalculateEntityCount());
            }
        }

        static bool IsEnabled(World world, SystemHandle handle) => world.Unmanaged.ResolveSystemStateRef(handle).Enabled;

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (!ownsSettings)
                yield break;
            try
            {
                if (scene.IsValid() && scene.isLoaded)
                    yield return SceneManager.UnloadSceneAsync(scene);
                if (alienScene.IsValid() && alienScene.isLoaded)
                    yield return SceneManager.UnloadSceneAsync(alienScene);
            }
            finally
            {
                if (foreignOnStack)
                {
                    World.PopWorldStack(foreignWorld);
                    foreignOnStack = false;
                }
                if (ownerOnStack)
                {
                    World.PopWorldStack(owningWorld);
                    ownerOnStack = false;
                }
                if (owningWorld != null && owningWorld.IsCreated)
                    owningWorld.Dispose();
                if (hostCollider.IsCreated)
                    hostCollider.Dispose();
                if (foreignWorld != null && foreignWorld.IsCreated)
                    foreignWorld.Dispose();
                Application.targetFrameRate = previousFrameRate;
                QualitySettings.vSyncCount = previousVSync;
                ownsSettings = false;
                Assert.AreSame(previousWorld, World.DefaultGameObjectInjectionWorld);
            }
        }
    }


    sealed class DemoTestHost : IDisposable
    {
        readonly World world;
        readonly EntityManager manager;
        readonly int frameRate;
        readonly int vSync;
        readonly System.Collections.Generic.List<(Type Type, SystemHandle Handle)> disabled = new System.Collections.Generic.List<(Type, SystemHandle)>();
        Entity floor;
        Entity ownedStep;
        Entity borrowedStep;
        PhysicsStep previousStep;
        BlobAssetReference<Unity.Physics.Collider> collider;
        bool disposed;

        public DemoTestHost(World world)
        {
            this.world = world;
            manager = world.EntityManager;
            frameRate = Application.targetFrameRate;
            vSync = QualitySettings.vSyncCount;
            try
            {
                Application.targetFrameRate = 60;
                QualitySettings.vSyncCount = 0;
                foreach (var name in new[] { "ShowcaseSystem", "HeadLookSystem" })
                    foreach (var assembly in UnityEngine.Assemblies.CurrentAssemblies.GetLoadedAssemblies())
                    {
                        var type = assembly.GetType(name);
                        if (type == null)
                            continue;
                        var handle = world.Unmanaged.GetExistingUnmanagedSystem(type);
                        if (handle == SystemHandle.Null || !world.Unmanaged.ResolveSystemStateRef(handle).Enabled)
                            continue;
                        disabled.Add((type, handle));
                        world.Unmanaged.ResolveSystemStateRef(handle).Enabled = false;
                    }
                var step = PhysicsStep.Default;
                step.SubstepCount = 4;
                step.SolverIterationCount = 16;
                using var query = manager.CreateEntityQuery(typeof(PhysicsStep));
                if (query.IsEmptyIgnoreFilter)
                    ownedStep = manager.CreateSingleton(step);
                else
                {
                    borrowedStep = query.GetSingletonEntity();
                    previousStep = manager.GetComponentData<PhysicsStep>(borrowedStep);
                    manager.SetComponentData(borrowedStep, step);
                }
                collider = Unity.Physics.BoxCollider.Create(new BoxGeometry
                {
                    Center = new float3(0f, -0.5f, 0f),
                    Size = new float3(20f, 1f, 20f),
                    Orientation = quaternion.identity,
                }, CollisionFilter.Default, new Unity.Physics.Material
                { Friction = 0.9f, Restitution = 0f, CollisionResponse = CollisionResponsePolicy.Collide });
                floor = manager.CreateEntity(typeof(LocalTransform), typeof(PhysicsCollider), typeof(PhysicsWorldIndex));
                manager.SetComponentData(floor, LocalTransform.FromPosition(float3.zero));
                manager.SetComponentData(floor, new PhysicsCollider { Value = collider });
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            if (disposed)
                return;
            disposed = true;
            try
            {
                if (!world.IsCreated)
                    return;
                manager.CompleteAllTrackedJobs();
                if (borrowedStep != Entity.Null && manager.Exists(borrowedStep) && manager.HasComponent<PhysicsStep>(borrowedStep))
                    manager.SetComponentData(borrowedStep, previousStep);
                if (ownedStep != Entity.Null && manager.Exists(ownedStep))
                    manager.DestroyEntity(ownedStep);
                if (floor != Entity.Null && manager.Exists(floor))
                    manager.DestroyEntity(floor);
                foreach (var entry in disabled)
                    if (world.Unmanaged.GetExistingUnmanagedSystem(entry.Type) == entry.Handle)
                        world.Unmanaged.ResolveSystemStateRef(entry.Handle).Enabled = true;
            }
            finally
            {
                Application.targetFrameRate = frameRate;
                QualitySettings.vSyncCount = vSync;
                if (collider.IsCreated)
                    collider.Dispose();
            }
        }
    }

    static class HostRig
    {
        public static BlobAssetReference<Unity.Physics.Collider> MakeDynamicCollider() => Unity.Physics.BoxCollider.Create(
            new BoxGeometry { Center = float3.zero, Size = new float3(0.4f), Orientation = quaternion.identity },
            CollisionFilter.Default, Unity.Physics.Material.Default);

        public static Entity MakeDynamicBody(EntityManager manager, BlobAssetReference<Unity.Physics.Collider> collider)
        {
            var body = manager.CreateEntity(typeof(LocalTransform), typeof(PhysicsCollider), typeof(PhysicsVelocity),
                typeof(PhysicsMass), typeof(PhysicsWorldIndex));
            manager.SetComponentData(body, LocalTransform.FromPosition(new float3(7.25f, 2f, 7.5f)));
            manager.SetComponentData(body, new PhysicsCollider { Value = collider });
            manager.SetComponentData(body, PhysicsMass.CreateDynamic(collider.Value.MassProperties, 1f));
            return body;
        }

        public static Entity Create(EntityManager manager, out Entity body, Entity otherScene = default)
        {
            var rig = manager.CreateEntity(typeof(Ragdoll), typeof(LocalTransform), typeof(Rig));
            manager.SetComponentData(rig, new Ragdoll { Mode = RagdollMode.Tracking, Spawned = 1 });
            manager.SetComponentData(rig, LocalTransform.FromPosition(new float3(2f, 5f, 7f)));
            body = manager.CreateEntity(typeof(LocalTransform));
            manager.SetComponentData(body, LocalTransform.FromPosition(new float3(3f, 6f, 8f)));
            var bodies = manager.AddBuffer<RagdollBody>(rig);
            bodies.ResizeUninitialized(Roles.Count);
            for (var i = 0; i < bodies.Length; i++)
                bodies[i] = new RagdollBody { BoneIndex = -1, ParentRole = -1 };
            bodies[(int)Role.Torso] = new RagdollBody { Body = body, BoneIndex = -1, ParentRole = -1 };
            manager.AddBuffer<RagdollRoleSpec>(rig);
            manager.AddBuffer<RagdollHit>(rig);
            manager.AddBuffer<BoneEntity>(rig);
            manager.AddBuffer<ClipAsset>(rig);
            manager.AddBuffer<MaskAsset>(rig);
            manager.AddBuffer<ClipState>(rig);
            if (otherScene != Entity.Null)
                manager.AddSharedComponent(rig, new SceneTag { SceneEntity = otherScene });
            return rig;
        }
    }

    [PrebuildSetup("SA.Reactions.Samples.Tests.Editor.ReactionsDemoUalTestSetup")]
    [PostBuildCleanup("SA.Reactions.Samples.Tests.Editor.ReactionsDemoUalTestSetup")]
    public class ReactionsDemoRigIsolationPlayModeTests
    {
        Scene scene;

        [UnityTest]
        public IEnumerator AuthoredAdditiveDemoPreservesForeignRigAndDynamicBody()
        {
#if !UNITY_EDITOR
            Assert.Ignore("Requires Editor scene loading.");
            yield break;
#else
            var guid = SessionState.GetString("SA.Reactions.Samples.GetUp.ScratchFolder", "");
            Assert.IsNotEmpty(guid);
            var path = AssetDatabase.GUIDToAssetPath(guid) + "/ReactionsDemoUAL.unity";
            var world = World.DefaultGameObjectInjectionWorld;
            Assert.IsNotNull(world);
            var manager = world.EntityManager;
            using var dropShape = HostRig.MakeDynamicCollider();
            var controlBody = HostRig.MakeDynamicBody(manager, dropShape);
            try { yield return FallsThroughDemoPlane(manager, controlBody, "Control without demo"); }
            finally { manager.DestroyEntity(controlBody); }
            var load = EditorSceneManager.LoadSceneAsyncInPlayMode(path, new LoadSceneParameters(LoadSceneMode.Additive));
            Assert.IsNotNull(load);
            yield return load;
            scene = SceneManager.GetSceneByPath(path);
            ReactionsDemo demo = null;
            SubScene sub = null;
            foreach (var parent in scene.GetRootGameObjects())
            {
                if (demo == null)
                    demo = parent.GetComponentInChildren<ReactionsDemo>();
                if (sub == null)
                    sub = parent.GetComponentInChildren<SubScene>();
            }
            Assert.IsNotNull(demo);
            Assert.IsNotNull(sub);
            demo.Scripted = false;
            demo.WriteTelemetry = false;
            Assert.AreSame(world, World.DefaultGameObjectInjectionWorld);
            var owned = Entity.Null;
            using var candidates = manager.CreateEntityQuery(typeof(Ragdoll), typeof(SceneTag), typeof(RagdollHit));
            for (var frame = 0; frame < 600 && owned == Entity.Null; frame++)
            {
                var room = SceneSystem.GetSceneEntity(world.Unmanaged, sub.SceneGUID);
                if (room != Entity.Null && manager.HasBuffer<ResolvedSectionEntity>(room))
                {
                    var sections = manager.GetBuffer<ResolvedSectionEntity>(room, true);
                    using var rigs = candidates.ToEntityArray(Allocator.Temp);
                    foreach (var rig in rigs)
                    {
                        var tagged = manager.GetSharedComponent<SceneTag>(rig).SceneEntity;
                        var belongs = tagged == room;
                        foreach (var section in sections)
                            belongs |= section.SectionEntity == tagged;
                        if (!belongs || manager.GetComponentData<Ragdoll>(rig).Spawned != 1)
                            continue;
                        Assert.AreEqual(Entity.Null, owned, "Expected one spawned demo ragdoll.");
                        owned = rig;
                    }
                }
                if (owned == Entity.Null)
                    yield return null;
            }
            Assert.AreNotEqual(Entity.Null, owned);
            var foreignSection = manager.CreateEntity();
            var foreign = HostRig.Create(manager, out var foreignBody, foreignSection);
            var marker = SetForeignPlayback(manager, owned, foreign, demo.IdleName);
            var drop = HostRig.MakeDynamicBody(manager, dropShape);
            try
            {
                var before = manager.GetBuffer<RagdollHit>(owned).Length;
                demo.Hit(Role.Torso, new float3(1f, 0f, 0f), 15f, "ownership fixture");
                Assert.AreEqual(before + 1, manager.GetBuffer<RagdollHit>(owned).Length, "The streamed sample did not receive the hit.");
                Assert.AreEqual(0, manager.GetBuffer<RagdollHit>(foreign).Length, "The demo wrote into a foreign rig in the same ECS world.");
                yield return null;
                Assert.AreEqual(1, manager.GetBuffer<ClipState>(foreign).Length);
                Assert.IsTrue(manager.GetBuffer<ClipState>(foreign)[0].Clip.Is(marker), "Demo.Update replaced foreign playback.");
                yield return FallsThroughDemoPlane(manager, drop, "Foreign body with an additive demo");
            }
            finally
            {
                manager.DestroyEntity(drop);
                manager.DestroyEntity(foreign);
                manager.DestroyEntity(foreignBody);
                manager.DestroyEntity(foreignSection);
            }
#endif
        }


        static ClipId SetForeignPlayback(EntityManager manager, Entity owned, Entity foreign, string idle)
        {
            using var source = manager.GetBuffer<ClipAsset>(owned, true).ToNativeArray(Allocator.Temp);
            var target = manager.GetBuffer<ClipAsset>(foreign);
            foreach (var clip in source)
                target.Add(clip);
            var idleClip = Names.Clip(target, idle);
            Assert.IsFalse(idleClip.IsNone);
            for (var i = 0; i < target.Length; i++)
            {
                var marker = Names.ClipAt(target.AsNativeArray().AsReadOnlySpan(), i);
                if (marker.IsNone || marker.Is(idleClip))
                    continue;
                manager.GetBuffer<ClipState>(foreign).Add(new ClipState { Clip = marker, Phase = .23f, Weight = 1f, Fade = 1f });
                return marker;
            }
            Assert.Fail("The authored sample needs a distinct non-idle clip for the Update witness.");
            return ClipId.None;
        }

        static IEnumerator FallsThroughDemoPlane(EntityManager manager, Entity body, string label)
        {
            var step = new WaitForFixedUpdate();
            for (var i = 0; i < 120; i++)
            {
                if (manager.GetComponentData<LocalTransform>(body).Position.y < -0.5f)
                    yield break;
                yield return step;
            }
            Assert.Less(manager.GetComponentData<LocalTransform>(body).Position.y, -0.5f, label + " did not fall through y=0.");
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (scene.IsValid() && scene.isLoaded)
                yield return SceneManager.UnloadSceneAsync(scene);
        }
    }


    [PrebuildSetup("SA.Reactions.Samples.Tests.Editor.ReactionsDemoUalTestSetup")]
    [PostBuildCleanup("SA.Reactions.Samples.Tests.Editor.ReactionsDemoUalTestSetup")]
    public class ReactionsDemoStandalonePlayModeTests
    {
        enum StepCase { Borrowed, Owned, Adopted }
        enum EndCase { Additive, DisabledSubScene, ManualSubScene }

        World previousWorld;
        World world;
        Scene additive;
        GameObject holder;
        int previousFrameRate;
        int previousVSync;
        bool captured;
        bool worldOnStack;

        [UnityTest]
        public IEnumerator StandaloneAddsFloorThenYieldsToAdditiveHostChanges() => Exercise(StepCase.Borrowed);

        [UnityTest]
        public IEnumerator StandaloneRemovesItsUnchangedOwnedStepDuringAdditiveLoad() => Exercise(StepCase.Owned);

        [UnityTest]
        public IEnumerator StandaloneRetainsHostAdoptedStepAndRestoresOnlyItsOwnFields() => Exercise(StepCase.Adopted);

        [UnityTest]
        public IEnumerator StandaloneReleasesSupportWhenItsSubSceneIsDisabled() => Exercise(StepCase.Owned, EndCase.DisabledSubScene);

        [UnityTest]
        public IEnumerator StandaloneReleasesSupportWhenItsSubSceneStopsAutoLoading() => Exercise(StepCase.Owned, EndCase.ManualSubScene);

        IEnumerator Exercise(StepCase stepCase, EndCase endCase = EndCase.Additive)
        {
#if !UNITY_EDITOR
            Assert.Ignore("Uses the generated UAL SubScene asset.");
            yield break;
#else
            if (SceneManager.sceneCount != 1)
                Assert.Ignore("This standalone witness requires an isolated native Editor with one bootstrap scene. Open scenes were not changed.");
            var borrowed = stepCase == StepCase.Borrowed;
            var adopted = stepCase == StepCase.Adopted;
            var guid = SessionState.GetString("SA.Reactions.Samples.GetUp.ScratchFolder", "");
            Assert.IsNotEmpty(guid);
            var asset = AssetDatabase.LoadAssetAtPath<SceneAsset>(AssetDatabase.GUIDToAssetPath(guid) + "/ReactionsDemoUALSub.unity");
            Assert.IsNotNull(asset);

            previousWorld = World.DefaultGameObjectInjectionWorld;
            previousFrameRate = Application.targetFrameRate;
            previousVSync = QualitySettings.vSyncCount;
            captured = true;
            world = new World("SA.Reactions.DemoStandalone");
            World.PushWorldStack(world);
            worldOnStack = true;
            Assert.AreSame(world, World.DefaultGameObjectInjectionWorld);
            world.GetOrCreateSystem<SceneSystem>();
            var group = world.GetOrCreateSystemManaged<FixedStepSimulationSystemGroup>();
            group.Timestep = 1f / 83f;
            var originalTimestep = group.Timestep;
            Application.targetFrameRate = 46;
            QualitySettings.vSyncCount = 1;

            var manager = world.EntityManager;
            var defaults = PhysicsStep.Default;
            var original = defaults;
            original.Gravity = new float3(.11f, -7f, 0f);
            original.SubstepCount = 3;
            original.SolverIterationCount = 11;
            var borrowedStep = borrowed ? manager.CreateSingleton(original) : Entity.Null;

            holder = new GameObject("SA.Reactions.StandaloneWitness");
            holder.SetActive(false);
            var sub = holder.AddComponent<SubScene>();
            sub.SceneAsset = asset;
            sub.AutoLoadScene = true;
            var demo = holder.AddComponent<ReactionsDemo>();
            demo.Scripted = false;
            demo.WriteTelemetry = false;
            demo.HighRatePhysics = !adopted;
            demo.DisabledSystems = Array.Empty<string>();
            demo.Floor = holder.transform;
            holder.SetActive(true);
            using var colliders = manager.CreateEntityQuery(typeof(PhysicsCollider));
            using var steps = manager.CreateEntityQuery(typeof(PhysicsStep));
            for (var i = 0; i < 5 && colliders.IsEmptyIgnoreFilter; i++)
                yield return null;

            Assert.AreEqual(1, colliders.CalculateEntityCount(), "The standalone sample did not create its support.");
            Assert.AreEqual(1, steps.CalculateEntityCount(), "The standalone sample did not configure its step.");
            Assert.AreEqual(60, Application.targetFrameRate);
            Assert.AreEqual(0, QualitySettings.vSyncCount);
            Assert.AreEqual(adopted ? originalTimestep : 1f / 480f, group.Timestep);
            var stepEntity = steps.GetSingletonEntity();
            var floorEntity = colliders.GetSingletonEntity();
            var laterTimestep = originalTimestep;
            var laterStep = manager.GetComponentData<PhysicsStep>(stepEntity);
            Assert.AreEqual(adopted ? 4 : 1, laterStep.SubstepCount);
            Assert.AreEqual(adopted ? 16 : 8, laterStep.SolverIterationCount);

            if (borrowed)
            {
                Assert.AreEqual(borrowedStep, stepEntity);
                Assert.AreEqual(original.Gravity, laterStep.Gravity);
                Application.targetFrameRate = 31;
                group.Timestep = 1f / 71f;
                laterTimestep = group.Timestep;
                laterStep.Gravity = new float3(.4f, -5f, .2f);
                laterStep.SubstepCount = 2;
                manager.SetComponentData(stepEntity, laterStep);
            }
            if (adopted)
            {
                Assert.IsTrue(defaults.SubstepCount != laterStep.SubstepCount || defaults.SolverIterationCount != laterStep.SolverIterationCount,
                    "At least one temporary demo field must differ from the unconfigured PhysicsStep.");
                laterStep.Gravity = new float3(.4f, -5f, .2f);
                manager.SetComponentData(stepEntity, laterStep);
            }

            if (endCase == EndCase.Additive)
            {
                additive = SceneManager.CreateScene("SA.Reactions.StandaloneWitness.Host");
                demo.StopAfterSeconds = 0.001f;
            }
            else if (endCase == EndCase.DisabledSubScene)
                sub.enabled = false;
            else
                sub.AutoLoadScene = false;
            yield return null;
            yield return null;

            Assert.IsFalse(manager.Exists(floorEntity), "The demo collider must be released when the standalone lifetime ends.");
            Assert.AreEqual(0, colliders.CalculateEntityCount());
            Assert.AreEqual(borrowed ? 31 : 46, Application.targetFrameRate);
            Assert.AreEqual(1, QualitySettings.vSyncCount);
            Assert.AreEqual(laterTimestep, group.Timestep);
            if (borrowed)
            {
                Assert.AreEqual(stepEntity, steps.GetSingletonEntity());
                laterStep.SolverIterationCount = original.SolverIterationCount;
                Assert.AreEqual(laterStep, manager.GetComponentData<PhysicsStep>(stepEntity));
            }
            else if (adopted)
            {
                Assert.AreEqual(stepEntity, steps.GetSingletonEntity(), "The host-adopted component must survive.");
                laterStep.SubstepCount = defaults.SubstepCount;
                laterStep.SolverIterationCount = defaults.SolverIterationCount;
                Assert.AreEqual(laterStep, manager.GetComponentData<PhysicsStep>(stepEntity), "Only the demo tuning should revert; the host's Gravity must survive.");
            }
            else
            {
                Assert.IsFalse(manager.Exists(stepEntity));
                Assert.AreEqual(0, steps.CalculateEntityCount());
            }
#endif
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (!captured)
                yield break;
            try
            {
                if (holder != null)
                {
                    UnityEngine.Object.Destroy(holder);
                    yield return null;
                }
                if (additive.IsValid() && additive.isLoaded)
                    yield return SceneManager.UnloadSceneAsync(additive);
            }
            finally
            {
                if (worldOnStack)
                {
                    World.PopWorldStack(world);
                    worldOnStack = false;
                }
                if (world != null && world.IsCreated)
                    world.Dispose();
                Application.targetFrameRate = previousFrameRate;
                QualitySettings.vSyncCount = previousVSync;
                captured = false;
                Assert.AreSame(previousWorld, World.DefaultGameObjectInjectionWorld);
            }
        }
    }

}
