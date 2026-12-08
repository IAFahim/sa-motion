using System;
using System.Collections;
using System.Globalization;
using NUnit.Framework;
using SA;
using SA.Humanoid;
using SA.Reactions;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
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
    [PrebuildSetup("SA.Reactions.Samples.Tests.Editor.ReactionsDemoUalTestSetup")]
    [PostBuildCleanup("SA.Reactions.Samples.Tests.Editor.ReactionsDemoUalTestSetup")]
    public class ReactionsDemoGetUpPlayModeTests
    {
        const string ScratchFolder = "Assets/_Scratch/ReactionsDemoUAL";
        const string ScenePath = ScratchFolder + "/ReactionsDemoUAL.unity";
        const string SubScenePath = ScratchFolder + "/ReactionsDemoUALSub.unity";
        const string PrefabPath = ScratchFolder + "/UAL Ragdoll.prefab";
        const string Ual1Path = "Packages/com.humanoid.clips/Models/UAL1_Standard.fbx";
        const string Ual2Path = "Packages/com.humanoid.clips/Models/UAL2_Standard.fbx";

        static readonly Role[] LandmarkRoles =
        {
            Role.Pelvis, Role.Head, Role.HandLeft, Role.HandRight, Role.FootLeft, Role.FootRight
        };

        sealed class Session
        {
            public Scene Scene;
            public ReactionsDemo Demo;
            public EntityManager Manager;
            public Entity Rig;
        }

        Scene loadedScene;
        float previousCaptureDelta;
        bool hasCaptureDelta;

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (hasCaptureDelta)
            {
                Time.captureDeltaTime = previousCaptureDelta;
                hasCaptureDelta = false;
            }
            if (loadedScene.IsValid() && loadedScene.isLoaded)
            {
                var unload = SceneManager.UnloadSceneAsync(loadedScene);
                if (unload != null)
                    while (!unload.isDone)
                        yield return null;
                loadedScene = default;
            }
            for (var i = 0; i < 4; i++)
                yield return null;
        }

        IEnumerator OpenDemo(Action<Session> onReady)
        {
#if !UNITY_EDITOR
            Assert.Ignore("Requires Editor scene loading.");
            yield break;
#else
            previousCaptureDelta = Time.captureDeltaTime;
            hasCaptureDelta = true;
            Time.captureDeltaTime = 1f / 60f;
            var load = EditorSceneManager.LoadSceneAsyncInPlayMode(ScenePath, new LoadSceneParameters(LoadSceneMode.Additive));
            while (!load.isDone)
                yield return null;
            loadedScene = SceneManager.GetSceneByPath(ScenePath);
            var world = World.DefaultGameObjectInjectionWorld;
            var manager = world.EntityManager;
            using var query = manager.CreateEntityQuery(
                ComponentType.ReadOnly<Ragdoll>(),
                ComponentType.ReadOnly<RagdollGetUp>(),
                ComponentType.ReadOnly<Rig>(),
                ComponentType.ReadOnly<BoneEntity>(),
                ComponentType.ReadOnly<RagdollBody>());
            ReactionsDemo demo = null;
            var rig = Entity.Null;
            for (var frame = 0; frame < 600; frame++)
            {
                if (demo == null)
                {
                    demo = UnityEngine.Object.FindFirstObjectByType<ReactionsDemo>();
                    if (demo != null)
                    {
                        demo.Scripted = false;
                        demo.WriteTelemetry = false;
                    }
                }
                if (demo != null && query.CalculateEntityCount() == 1)
                {
                    using var entities = query.ToEntityArray(Allocator.Temp);
                    var candidate = entities[0];
                    if (manager.GetComponentData<Ragdoll>(candidate).Spawned == 1
                        && manager.GetBuffer<RagdollBody>(candidate, true).Length == Roles.Count)
                    {
                        rig = candidate;
                        break;
                    }
                }
                yield return null;
            }
            Assert.IsNotNull(demo, "ReactionsDemo component spawned.");
            Assert.AreNotEqual(Entity.Null, rig, "UAL ragdoll entity streamed and spawned.");
            for (var i = 0; i < 30; i++)
                yield return null;
            onReady(new Session { Scene = loadedScene, Demo = demo, Manager = manager, Rig = rig });
#endif
        }

        static float3[] SampleLandmarks(EntityManager manager, Entity rig)
        {
            var bodies = manager.GetBuffer<RagdollBody>(rig, true);
            var bones = manager.GetBuffer<BoneEntity>(rig, true);
            var positions = new float3[LandmarkRoles.Length];
            for (var i = 0; i < LandmarkRoles.Length; i++)
            {
                var boneIndex = bodies[(int)LandmarkRoles[i]].BoneIndex;
                positions[i] = manager.GetComponentData<LocalToWorld>(bones[boneIndex].Value).Position;
            }
            return positions;
        }

        static float[] StepDeltas(float3[] previous, float3[] current, out float maxStep)
        {
            var deltas = new float[LandmarkRoles.Length];
            maxStep = 0f;
            for (var i = 0; i < LandmarkRoles.Length; i++)
            {
                deltas[i] = math.distance(previous[i], current[i]);
                maxStep = math.max(maxStep, deltas[i]);
            }
            return deltas;
        }

        static string FormatVec(float3 v) =>
            string.Format(CultureInfo.InvariantCulture, "({0:F4},{1:F4},{2:F4})", v.x, v.y, v.z);

        static string FormatSteps(float[] d, float maxStep) =>
            string.Format(CultureInfo.InvariantCulture,
                "max={0:F4} pelvis={1:F4} head={2:F4} handL={3:F4} handR={4:F4} footL={5:F4} footR={6:F4}",
                maxStep, d[0], d[1], d[2], d[3], d[4], d[5]);

#if UNITY_EDITOR
        static string AssetId(UnityEngine.Object asset) =>
            asset != null && AssetDatabase.TryGetGUIDAndLocalFileIdentifier(asset, out string guid, out long localId)
                ? guid + ":" + localId.ToString(CultureInfo.InvariantCulture)
                : "missing";

        static AnimationClip LoadClip(string modelPath, string clipName)
        {
            foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(modelPath))
                if (asset is AnimationClip clip && clip.name == clipName)
                    return clip;
            return null;
        }
#endif

        [UnityTest]
        public IEnumerator BackDownKnockdownCompletesGetUpWithContinuousWorldHandoffAndNoIdleInterruption()
        {
            Session session = null;
            yield return OpenDemo(s => session = s);
            if (session == null)
                yield break;

            var manager = session.Manager;
            var rig = session.Rig;
            var demo = session.Demo;

            var getUp = manager.GetComponentData<RagdollGetUp>(rig);
            var clipAssets = manager.GetBuffer<ClipAsset>(rig, true).AsNativeArray().AsReadOnlySpan();
            var layHash = Names.Hash(new FixedString64Bytes("LayToIdle"));
            var idleHash = Names.Hash(new FixedString64Bytes("Idle_Loop"));
            Assert.AreEqual(layHash, getUp.Clip, "Baked RagdollGetUp.Clip hash matches LayToIdle.");
            Assert.AreEqual(idleHash, getUp.Stand, "Baked RagdollGetUp.Stand hash matches Idle_Loop.");
            var layId = Names.Clip(clipAssets, getUp.Clip);
            var idleId = Names.Clip(clipAssets, getUp.Stand);
            Assert.IsFalse(layId.IsNone, "Baked rig contains LayToIdle.");
            Assert.IsFalse(idleId.IsNone, "Baked rig contains Idle_Loop.");
            ref var bakedLay = ref clipAssets[layId.Index].Value.Value;
            Assert.AreEqual(layHash, bakedLay.NameHash);
            Assert.Greater(bakedLay.Duration, 0.8f);
            Assert.GreaterOrEqual(bakedLay.FrameCount, 2);

#if UNITY_EDITOR
            var layToIdle = LoadClip(Ual2Path, "LayToIdle");
            var idleLoop = LoadClip(Ual1Path, "Idle_Loop");
            Assert.IsNotNull(layToIdle, "LayToIdle source clip exists in UAL2_Standard.");
            Assert.IsNotNull(idleLoop, "Idle_Loop source clip exists in UAL1_Standard.");
            Assert.IsFalse(layToIdle.isLooping, "Source LayToIdle must be non-looping.");
            Assert.IsTrue(idleLoop.isLooping, "Source Idle_Loop must be looping.");
            Assert.LessOrEqual(math.abs(bakedLay.Duration - layToIdle.length), 0.05f);

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            var authoredRagdoll = prefab.GetComponent<RagdollAuthoring>();
            Assert.AreEqual(layToIdle, authoredRagdoll.GetUpFromBack, "Prefab GetUpFromBack is LayToIdle.");
            Assert.AreEqual(idleLoop, authoredRagdoll.StandAfterGetUp, "Prefab StandAfterGetUp is Idle_Loop.");

            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "SA_GETUP_RECEIPT| PINS ual1={0} ual2={1} layToIdle={2} idleLoop={3} prefab={4} scene={5} subscene={6} layDuration={7:F4}s layFps={8:F1} layLoop={9}",
                AssetDatabase.AssetPathToGUID(Ual1Path),
                AssetDatabase.AssetPathToGUID(Ual2Path),
                AssetId(layToIdle),
                AssetId(idleLoop),
                AssetDatabase.AssetPathToGUID(PrefabPath),
                AssetDatabase.AssetPathToGUID(ScenePath),
                AssetDatabase.AssetPathToGUID(SubScenePath),
                layToIdle.length,
                layToIdle.frameRate,
                layToIdle.isLooping));
#endif

            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "SA_GETUP_RECEIPT| BAKED_CLIP id={0} rigId={1} nameHash={2} duration={3:F4}s frames={4}",
                bakedLay.Id, bakedLay.RigId, bakedLay.NameHash, bakedLay.Duration, bakedLay.FrameCount));

            demo.Hit(Role.Torso, new float3(-0.25f, 0.2f, -1f), 330f, "knockdown back");
            var sawLimp = false;
            var enteredGetUp = false;
            var finishedGetUp = false;
            var getUpFrames = 0;
            var idleInterruptions = 0;
            var maxPhase = 0f;
            var maxStepDuringGetUp = 0f;
            var blendFramesLogged = 0;
            var rootBefore = manager.GetComponentData<LocalTransform>(rig);
            var prevLandmarks = SampleLandmarks(manager, rig);

            for (var frame = 0; frame < 600; frame++)
            {
                yield return null;
                var ragdoll = manager.GetComponentData<Ragdoll>(rig);
                getUp = manager.GetComponentData<RagdollGetUp>(rig);
                var currentRoot = manager.GetComponentData<LocalTransform>(rig);
                var landmarks = SampleLandmarks(manager, rig);
                var deltas = StepDeltas(prevLandmarks, landmarks, out var maxStep);
                var states = manager.GetBuffer<ClipState>(rig, true);

                if (!enteredGetUp)
                {
                    if (ragdoll.Mode == RagdollMode.Limp)
                        sawLimp = true;
                    if (ragdoll.Mode == RagdollMode.GetUp)
                    {
                        enteredGetUp = true;
                        getUpFrames = 1;
                        Assert.IsTrue(sawLimp, "Character entered Limp before GetUp.");
                        Assert.AreEqual(GetUpDecision.GettingUp, getUp.Decision);
                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "SA_GETUP_RECEIPT| HANDOFF rootMove={0:F4}m turn={1:F2}deg pelvisErr={2:F4}m upAgree={3:F4} rootBefore={4} rootAfter={5}",
                            getUp.RootMove, getUp.Turn, getUp.PelvisHeightError, getUp.UpAgreement,
                            FormatVec(rootBefore.Position), FormatVec(currentRoot.Position)));
                        Debug.Log("SA_GETUP_RECEIPT| HANDOFF_TICK " + FormatSteps(deltas, maxStep));
                        for (var i = 0; i < deltas.Length; i++)
                            Assert.Less(deltas[i], 0.05f, "Handoff tick discontinuity on " + LandmarkRoles[i]);
                    }
                }
                else if (ragdoll.Mode == RagdollMode.GetUp)
                {
                    getUpFrames++;
                    maxStepDuringGetUp = math.max(maxStepDuringGetUp, maxStep);
                    if (blendFramesLogged < 5)
                    {
                        blendFramesLogged++;
                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "SA_GETUP_RECEIPT| BLEND_FRAME n={0} phase={1:F4} {2}",
                            blendFramesLogged, Playback.NormalizedTime(states, 0, layId), FormatSteps(deltas, maxStep)));
                        Assert.Less(maxStep, 0.08f, "Blended frame step exceeded 8 cm.");
                    }
                    var layer0Count = 0;
                    for (var s = 0; s < states.Length; s++)
                    {
                        if (states[s].Layer != 0)
                            continue;
                        layer0Count++;
                        if (!states[s].Clip.Is(layId) || states[s].Mode != ClipMode.Override || states[s].Wrap != Wrap.Clamp)
                            idleInterruptions++;
                    }
                    if (layer0Count != 1)
                        idleInterruptions++;
                    maxPhase = math.max(maxPhase, Playback.NormalizedTime(states, 0, layId));
                }
                else
                {
                    finishedGetUp = true;
                    Assert.AreEqual(RagdollMode.Tracking, ragdoll.Mode);
                    Assert.AreEqual(GetUpDecision.Finished, getUp.Decision);
                    break;
                }

                rootBefore = currentRoot;
                prevLandmarks = landmarks;
            }

            Assert.IsTrue(enteredGetUp, "Character entered RagdollMode.GetUp from back-down knockdown.");
            Assert.IsTrue(finishedGetUp, "Character completed LayToIdle and returned to Tracking.");
            Assert.AreEqual(0, idleInterruptions, "Idle never interrupted LayToIdle during GetUp.");
            Assert.Greater(getUpFrames / 60f, 0.9f, "GetUp held sole base-layer ownership past the 0.7 s blend.");
            Assert.GreaterOrEqual(maxPhase, 0.95f, "LayToIdle ran to completion.");

            for (var frame = 0; frame < 150; frame++)
            {
                yield return null;
                var ragdoll = manager.GetComponentData<Ragdoll>(rig);
                if (ragdoll.BlendLeft <= 0f && frame >= 60)
                    break;
            }

            var finalStates = manager.GetBuffer<ClipState>(rig, true);
            Assert.IsTrue(Playback.IsPlaying(finalStates, 0, idleId), "Idle_Loop plays on layer 0 after stand handoff.");
            var finalLandmarks = SampleLandmarks(manager, rig);
            var finalRoot = manager.GetComponentData<LocalTransform>(rig);
            Assert.Greater(finalLandmarks[0].y, 0.65f, "Pelvis stands upright after recovery.");
            Assert.Greater(finalLandmarks[1].y, 1.25f, "Head stands upright after recovery.");

            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "SA_GETUP_RECEIPT| COMPLETED getUpFrames={0} getUpSeconds={1:F3}s maxPhase={2:F4} maxStepDuringGetUp={3:F4}m idleInterruptions={4} standRoot={5} pelvisY={6:F4}m headY={7:F4}m",
                getUpFrames, getUpFrames / 60f, maxPhase, maxStepDuringGetUp, idleInterruptions,
                FormatVec(finalRoot.Position), finalLandmarks[0].y, finalLandmarks[1].y));
        }

        [UnityTest]
        public IEnumerator FaceDownKnockdownIsRejectedWithoutEnteringGetUpOrMutatingRoot()
        {
            Session session = null;
            yield return OpenDemo(s => session = s);
            if (session == null)
                yield break;

            var manager = session.Manager;
            var rig = session.Rig;
            var demo = session.Demo;

            var ragdoll = manager.GetComponentData<Ragdoll>(rig);
            var getUp = manager.GetComponentData<RagdollGetUp>(rig);
            var clipAssets = manager.GetBuffer<ClipAsset>(rig, true).AsNativeArray().AsReadOnlySpan();
            var layId = Names.Clip(clipAssets, getUp.Clip);
            Assert.IsFalse(layId.IsNone);

            demo.Hit(Role.Torso, new float3(0f, 0.1f, 1f), 330f, "knockdown face-down");
            for (var i = 0; i < 10; i++)
            {
                yield return null;
                if (manager.GetComponentData<Ragdoll>(rig).Mode == RagdollMode.Limp)
                    break;
            }
            ragdoll = manager.GetComponentData<Ragdoll>(rig);
            Assert.AreEqual(RagdollMode.Limp, ragdoll.Mode, "Forward hit knocked character limp.");

            var initialRoot = manager.GetComponentData<LocalTransform>(rig);
            var totalFrames = Mathf.CeilToInt((ragdoll.LimpSeconds + 1.5f) * 60f);
            for (var frame = 0; frame < totalFrames; frame++)
            {
                yield return null;
                ragdoll = manager.GetComponentData<Ragdoll>(rig);
                Assert.AreEqual(RagdollMode.Limp, ragdoll.Mode, "Face-down ragdoll never leaves Limp.");
                var currentRoot = manager.GetComponentData<LocalTransform>(rig);
                Assert.IsTrue(math.all(currentRoot.Position == initialRoot.Position), "Root position was not mutated.");
                Assert.IsTrue(math.all(currentRoot.Rotation.value == initialRoot.Rotation.value), "Root rotation was not mutated.");
                var states = manager.GetBuffer<ClipState>(rig, true);
                Assert.Less(Playback.Find(states, 0, layId), 0, "LayToIdle was never started.");
            }

            getUp = manager.GetComponentData<RagdollGetUp>(rig);
            var tiltDeg = math.degrees(math.acos(math.clamp(getUp.UpAgreement, -1f, 1f)));
            Assert.AreEqual(GetUpDecision.FaceDown, getUp.Decision);
            Assert.Less(getUp.UpAgreement, 0f);
            Assert.AreEqual((byte)1, getUp.Warned);

            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "SA_GETUP_RECEIPT| FACEDOWN_CONTROL decision={0} upAgreement={1:F4} tiltDeg={2:F1} warned={3} rootMutated=false framesObserved={4}",
                getUp.Decision, getUp.UpAgreement, tiltDeg, getUp.Warned, totalFrames));
        }
    }
}
