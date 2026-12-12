using System.Diagnostics;
using NUnit.Framework;
using SA.Animation;
using SA.IK;
using SA.Motion.Numerics;
using SA.Reactions;
using SA.Tl;
using Unity.Collections;
using Unity.Core;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using UnityEngine;
using UnityEngine.TestTools;
using Hash128 = Unity.Entities.Hash128;

namespace SA.Layers.Tests
{
    public sealed class LayersIntegrationTests
    {
        static void BuildSharedRigAndClips(
            int boneCount,
            int clipCount,
            int maskCount,
            out BlobAssetReference<RigBlob> skeleton,
            out ClipAsset[] clips,
            out MaskAsset[] masks,
            out BlobAssetReference<SkinBlob> skin)
        {
            using (var builder = new BlobBuilder(Allocator.Temp))
            {
                ref var rig = ref builder.ConstructRoot<RigBlob>();
                rig.Id = new Hash128(901u, (uint)boneCount, 1u, 1u);
                var bones = builder.Allocate(ref rig.Bones, boneCount);
                for (var b = 0; b < boneCount; b++)
                {
                    bones[b] = new Bone
                    {
                        Parent = b - 1,
                        Rest = new BonePose
                        {
                            Position = new float3(0f, b == 0 ? 0.96f : 0.1f, 0f),
                            Rotation = quaternion.identity,
                            Scale = new float3(1f)
                        },
                        NameHash = (uint)(100 + b)
                    };
                }
                skeleton = builder.CreateBlobAssetReference<RigBlob>(Allocator.Persistent);
            }

            const int frames = 4;
            clips = new ClipAsset[clipCount];
            for (var c = 0; c < clipCount; c++)
            {
                using var cb = new BlobBuilder(Allocator.Temp);
                ref var clip = ref cb.ConstructRoot<Clip>();
                clip.Id = new Hash128(902u, (uint)c, (uint)boneCount, 1u);
                clip.RigId = skeleton.Value.Id;
                clip.NameHash = (uint)(500 + c);
                clip.Duration = 1f;
                clip.FrameCount = frames;
                var samples = cb.Allocate(ref clip.Samples, frames * boneCount);
                for (var f = 0; f < frames; f++)
                {
                    for (var b = 0; b < boneCount; b++)
                    {
                        samples[f * boneCount + b] = new BonePose
                        {
                            Position = new float3(0f, b == 0 ? 0.96f + 0.01f * f : 0.1f, 0.02f * f),
                            Rotation = math.normalize(quaternion.EulerXYZ(0.02f * (c + 1), 0.01f * f, 0f)),
                            Scale = new float3(1f)
                        };
                    }
                }
                var reference = cb.Allocate(ref clip.Reference, boneCount);
                for (var b = 0; b < boneCount; b++)
                    reference[b] = samples[b];
                clips[c] = new ClipAsset { Value = cb.CreateBlobAssetReference<Clip>(Allocator.Persistent), NameHash = clip.NameHash };
            }

            masks = new MaskAsset[maskCount];
            string[] canonicalMaskNames = { "FullBody", "UpperBody", "ArmsOnly", "HeadFace", "SpineAndUp" };
            for (var m = 0; m < maskCount; m++)
            {
                using var mb = new BlobBuilder(Allocator.Temp);
                ref var mask = ref mb.ConstructRoot<BoneMask>();
                mask.Id = new Hash128(903u, (uint)m, (uint)boneCount, 1u);
                mask.RigId = skeleton.Value.Id;
                var maskName = m < canonicalMaskNames.Length ? canonicalMaskNames[m] : $"Mask_{m}";
                mask.NameHash = Names.Hash(new FixedString64Bytes(maskName));
                var w = mb.Allocate(ref mask.Weights, boneCount);
                for (var b = 0; b < boneCount; b++)
                    w[b] = m == 0 || b >= 4 ? 1f : 0f;
                masks[m] = new MaskAsset { Value = mb.CreateBlobAssetReference<BoneMask>(Allocator.Persistent) };
            }

            using (var sb = new BlobBuilder(Allocator.Temp))
            {
                ref var s = ref sb.ConstructRoot<SkinBlob>();
                s.Id = new Hash128(904u, (uint)boneCount, 1u, 1u);
                s.MeshFromRig = PoseAlgebra.Affine(new BonePose { Rotation = quaternion.identity, Scale = new float3(1f) });
                var skinBones = sb.Allocate(ref s.Bones, boneCount);
                var bindposes = sb.Allocate(ref s.Bindposes, boneCount);
                for (var b = 0; b < boneCount; b++)
                {
                    skinBones[b] = b;
                    bindposes[b] = PoseAlgebra.Affine(new BonePose { Position = new float3(0f, -0.05f * b, 0f), Rotation = quaternion.identity, Scale = new float3(1f) });
                }
                var inf = sb.Allocate(ref s.Influences, 4);
                for (var v = 0; v < 4; v++)
                    inf[v] = new uint4((uint)v, 0u, 65535u, 0u);
                skin = sb.CreateBlobAssetReference<SkinBlob>(Allocator.Persistent);
            }
        }

        static void DisposeAssets(
            BlobAssetReference<RigBlob> skeleton,
            ClipAsset[] clips,
            MaskAsset[] masks,
            BlobAssetReference<SkinBlob> skin)
        {
            if (skeleton.IsCreated) skeleton.Dispose();
            if (skin.IsCreated) skin.Dispose();
            if (clips != null)
                for (var i = 0; i < clips.Length; i++)
                    if (clips[i].Value.IsCreated)
                        clips[i].Value.Dispose();
            if (masks != null)
                for (var i = 0; i < masks.Length; i++)
                    if (masks[i].Value.IsCreated)
                        masks[i].Value.Dispose();
        }

        [Test]
        public void TrajectorySystemSmoothsVelocityAndPredictsFutureHorizon()
        {
            using var world = new World("SA.Layers.Tests.Trajectory");
            var manager = world.EntityManager;
            var sys = world.CreateSystem<TrajectorySystem>();

            var entity = manager.CreateEntity(typeof(LocalTransform), typeof(MotionBlackboard));
            manager.SetComponentData(entity, LocalTransform.Identity);
            var board = MotionBlackboard.Default;
            board.MoveInput = new float2(1f, 0f);
            board.DesiredSpeed = 4f;
            board.DesiredFacingRadians = math.PI * 0.5f;
            board.HalfLifeSeconds = 0.2f;
            manager.SetComponentData(entity, board);

            const float dt = 1f / 60f;
            for (var i = 0; i < 10; i++)
            {
                world.SetTime(new TimeData((i + 1) * dt, dt));
                sys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();
            }

            var updated = manager.GetComponentData<MotionBlackboard>(entity);
            Assert.That(updated.PlanarVelocity.x, Is.GreaterThan(0.5f));
            Assert.That(math.abs(updated.TurnAngleRadians), Is.GreaterThan(0.01f));
            Assert.That(updated.HorizonNear.TimeOffsetSeconds, Is.EqualTo(0.2f).Within(1e-4f));
            Assert.That(updated.HorizonMid.TimeOffsetSeconds, Is.EqualTo(0.4f).Within(1e-4f));
            Assert.That(updated.HorizonFar.TimeOffsetSeconds, Is.EqualTo(0.6f).Within(1e-4f));
            Assert.That(updated.HorizonFar.LocalPosition.Z + math.abs(updated.HorizonFar.LocalPosition.X), Is.GreaterThan(0.1f));
        }

        [Test]
        public void MotionMatchingSystemSelectsTagFilteredClipFromBlob()
        {
            BuildSharedRigAndClips(4, 3, 1, out var skeleton, out var clips, out var masks, out var skin);
            using var world = new World("SA.Layers.Tests.MotionMatch");
            BlobAssetReference<MotionDatabaseBlob> dbBlob = default;
            try
            {
            using (var builder = new BlobBuilder(Allocator.Temp))
            {
                ref var root = ref builder.ConstructRoot<MotionDatabaseBlob>();
                var features = builder.Allocate(ref root.Features, 4);
                features[0] = new MotionFeatureDescriptor
                {
                    TrajPosNear = new Float2(0f, 0.2f),
                    TrajPosMid = new Float2(0f, 0.4f),
                    TrajPosFar = new Float2(0f, 0.6f),
                    TrajDirFar = new Float2(0f, 1f),
                    PlanarVelocity = new Float2(0f, 0f),
                    Tags = (uint)MotionTagFlags.Grounded,
                    ClipIndex = 0,
                    ClipTimeSeconds = 0f,
                    NormalizedPhase = 0f
                };
                features[1] = new MotionFeatureDescriptor
                {
                    TrajPosNear = new Float2(0f, 0.8f),
                    TrajPosMid = new Float2(0f, 1.6f),
                    TrajPosFar = new Float2(0f, 2.4f),
                    TrajDirFar = new Float2(0f, 1f),
                    PlanarVelocity = new Float2(0f, 4f),
                    Tags = (uint)MotionTagFlags.Grounded,
                    ClipIndex = 1,
                    ClipTimeSeconds = 0.6f,
                    NormalizedPhase = 0.6f
                };
                features[2] = new MotionFeatureDescriptor
                {
                    TrajPosNear = new Float2(0f, 0.8f),
                    TrajPosMid = new Float2(0f, 1.6f),
                    TrajPosFar = new Float2(0f, 2.4f),
                    TrajDirFar = new Float2(0f, 1f),
                    PlanarVelocity = new Float2(0f, 4f),
                    Tags = (uint)(MotionTagFlags.Grounded | MotionTagFlags.Injured),
                    ClipIndex = 2,
                    ClipTimeSeconds = 0.1f,
                    NormalizedPhase = 0.1f
                };
                features[3] = new MotionFeatureDescriptor
                {
                    TrajPosNear = new Float2(0f, 0.8f),
                    TrajPosMid = new Float2(0f, 1.6f),
                    TrajPosFar = new Float2(0f, 3.8f),
                    TrajDirFar = new Float2(0f, 1f),
                    PlanarVelocity = new Float2(0f, 5f),
                    Tags = (uint)MotionTagFlags.Grounded,
                    ClipIndex = 1,
                    ClipTimeSeconds = 0.75f,
                    NormalizedPhase = 0.75f
                };
                dbBlob = builder.CreateBlobAssetReference<MotionDatabaseBlob>(Allocator.Persistent);
            }

            var manager = world.EntityManager;
            var matchSys = world.CreateSystem<MotionMatchingSystem>();
            var directorSys = world.CreateSystem<LayeredDirectorSystem>();
            var entity = manager.CreateEntity(typeof(Rig), typeof(MotionBlackboard), typeof(MotionDatabaseRef));
            manager.SetComponentData(entity, new Rig { Value = skeleton });
            var board = MotionBlackboard.Default;
            board.PlanarVelocity = new float2(0f, 4f);
            board.HorizonNear = new TrajectoryPoint { LocalPosition = new Float3(0f, 0f, 0.8f) };
            board.HorizonMid = new TrajectoryPoint { LocalPosition = new Float3(0f, 0f, 1.6f) };
            board.HorizonFar = new TrajectoryPoint { LocalPosition = new Float3(0f, 0f, 2.4f) };
            board.RequiredTags = (uint)MotionTagFlags.Grounded;
            board.ForbiddenTags = (uint)MotionTagFlags.Injured;
            manager.SetComponentData(entity, board);
            manager.SetComponentData(entity, new MotionDatabaseRef { Value = dbBlob, Weights = MotionFeatureWeights.Default, QueryIntervalSeconds = 0.05f });
            var clipBuf = manager.AddBuffer<ClipAsset>(entity);
            foreach (var c in clips)
                clipBuf.Add(c);
            manager.AddBuffer<ClipState>(entity);
            manager.AddBuffer<TransitionIntent>(entity);
            manager.AddBuffer<LayerCommand>(entity);

            const float dt = 1f / 60f;
            world.SetTime(new TimeData(dt, dt));
            matchSys.Update(world.Unmanaged);
            directorSys.Update(world.Unmanaged);
            manager.CompleteAllTrackedJobs();

            var commands = manager.GetBuffer<LayerCommand>(entity);
            Assert.That(commands.Length, Is.EqualTo(1));
            Assert.That(commands[0].Slot, Is.EqualTo(AnimationLayerSlot.Locomotion));
            Assert.That(commands[0].Clip.Index, Is.EqualTo((ushort)1));
            var states = manager.GetBuffer<ClipState>(entity);
            Assert.That(states.Length, Is.EqualTo(1));
            Assert.That(states[0].Phase, Is.EqualTo(0.6f).Within(1e-4f));

            var curState = states[0];
            curState.Phase = 0.1f;
            states[0] = curState;

            var board2 = manager.GetComponentData<MotionBlackboard>(entity);
            board2.PlanarVelocity = new float2(0f, 5f);
            board2.HorizonFar = new TrajectoryPoint { LocalPosition = new Float3(0f, 0f, 3.8f) };
            board2.SearchTimer = 0f;
            manager.SetComponentData(entity, board2);

            world.SetTime(new TimeData(dt * 2f, dt));
            matchSys.Update(world.Unmanaged);
            directorSys.Update(world.Unmanaged);
            manager.CompleteAllTrackedJobs();

            states = manager.GetBuffer<ClipState>(entity);
            Assert.That(states.Length, Is.EqualTo(1));
            Assert.That(states[0].Clip.Index, Is.EqualTo((ushort)1));
            Assert.That(states[0].Phase, Is.EqualTo(0.75f).Within(1e-4f));
            Assert.That(manager.GetBuffer<TransitionIntent>(entity).Length, Is.EqualTo(1));
            }
            finally
            {
                if (dbBlob.IsCreated) dbBlob.Dispose();
                DisposeAssets(skeleton, clips, masks, skin);
            }
        }

        [Test]
        public void LayeredDirectorArbitratesEightLayersAndRespectsCulling()
        {
            BuildSharedRigAndClips(8, 8, 5, out var skeleton, out var clips, out var masks, out var skin);
            using var world = new World("SA.Layers.Tests.Director");
            try
            {
                var manager = world.EntityManager;
                var director = world.CreateSystem<LayeredDirectorSystem>();
                var entity = manager.CreateEntity(typeof(Rig), typeof(MotionBlackboard));
                manager.SetComponentData(entity, new Rig { Value = skeleton });
                manager.SetComponentData(entity, MotionBlackboard.Default);
                var clipBuf = manager.AddBuffer<ClipAsset>(entity);
                foreach (var c in clips) clipBuf.Add(c);
                var maskBuf = manager.AddBuffer<MaskAsset>(entity);
                foreach (var m in masks) maskBuf.Add(m);
                manager.AddBuffer<ClipState>(entity);
                var commands = manager.AddBuffer<LayerCommand>(entity);
                for (var s = 0; s < 8; s++)
                {
                    commands.Add(new LayerCommand
                    {
                        Slot = (AnimationLayerSlot)s,
                        Clip = Names.ClipAt(clips, s),
                        MaskMode = LayerArbitration.DefaultMaskMode((AnimationLayerSlot)s),
                        Mode = (global::SA.ClipMode)LayerArbitration.DefaultBlendMode((AnimationLayerSlot)s),
                        Wrap = global::SA.Wrap.Loop,
                        Weight = s == 1 ? 0.2f : 1f,
                        BlendSeconds = 0f,
                        Speed = 1f,
                        Active = 1
                    });
                }

                world.SetTime(new TimeData(0.016f, 1f / 60f));
                director.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                var states = manager.GetBuffer<ClipState>(entity);
                Assert.That(states.Length, Is.EqualTo(8));
                for (var s = 0; s < 8; s++)
                    Assert.That(Playback.IsPlaying(states, (byte)s, Names.ClipAt(clips, s)), Is.True);

                var board = manager.GetComponentData<MotionBlackboard>(entity);
                board.FullBodyActionWeight = 1f;
                manager.SetComponentData(entity, board);
                director.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();
                states = manager.GetBuffer<ClipState>(entity);
                Assert.That(Playback.IsPlaying(states, (byte)AnimationLayerSlot.Locomotion, Names.ClipAt(clips, 0)), Is.False);

                RigControl.SetCulled(manager, entity, true);
                board.FullBodyActionWeight = 0f;
                manager.SetComponentData(entity, board);
                director.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();
                states = manager.GetBuffer<ClipState>(entity);
                Assert.That(Playback.IsPlaying(states, (byte)AnimationLayerSlot.Locomotion, Names.ClipAt(clips, 0)), Is.False);

                RigControl.SetCulled(manager, entity, false);
                board.RagdollOverride = 1;
                manager.SetComponentData(entity, board);
                director.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();
                states = manager.GetBuffer<ClipState>(entity);
                Assert.That(states.Length, Is.EqualTo(0));
            }
            finally
            {
                DisposeAssets(skeleton, clips, masks, skin);
            }
        }

        [Test]
        public void MotionWarpSystemConvergesTransformToTargetAcrossPhaseWindow()
        {
            BuildSharedRigAndClips(4, 1, 1, out var skeleton, out var clips, out var masks, out var skin);
            using var world = new World("SA.Layers.Tests.Warp");
            try
            {
                var manager = world.EntityManager;
                var warpSys = world.CreateSystem<MotionWarpSystem>();
                var watchClip = Names.ClipAt(clips, 0);

                var entity = manager.CreateEntity(typeof(LocalTransform), typeof(MotionWarpTarget));
                manager.SetComponentData(entity, LocalTransform.Identity);
                var targetRot = quaternion.RotateY(math.PI * 0.5f);
                manager.SetComponentData(entity, new MotionWarpTarget
                {
                    TargetPosition = new float3(3f, 0.5f, 4f),
                    TargetRotation = targetRot,
                    WatchLayer = 1,
                    WatchClip = watchClip,
                    StartPhase = 0.2f,
                    EndPhase = 0.8f,
                    WarpTranslation = 1,
                    WarpRotation = 1
                });
                var states = manager.AddBuffer<ClipState>(entity);
                states.Add(new ClipState { Clip = watchClip, Layer = 1, Wrap = global::SA.Wrap.Clamp, Phase = 0f, Weight = 1f, Fade = 1f });

                for (var step = 0; step <= 10; step++)
                {
                    var stBuf = manager.GetBuffer<ClipState>(entity);
                    var st = stBuf[0];
                    st.Phase = step * 0.1f;
                    stBuf[0] = st;
                    world.SetTime(new TimeData(step * 0.05f, 0.05f));
                    warpSys.Update(world.Unmanaged);
                    manager.CompleteAllTrackedJobs();
                }

                var xform = manager.GetComponentData<LocalTransform>(entity);
                Assert.That(xform.Position.x, Is.EqualTo(3f).Within(1e-3f));
                Assert.That(xform.Position.y, Is.EqualTo(0.5f).Within(1e-3f));
                Assert.That(xform.Position.z, Is.EqualTo(4f).Within(1e-3f));
                Assert.That(math.abs(math.dot(xform.Rotation, targetRot)), Is.GreaterThan(0.999f));
            }
            finally
            {
                DisposeAssets(skeleton, clips, masks, skin);
            }
        }

        [Test]
        public void PostAnimBridgeDrivesLookAtConstraintAndRagdollFromTimelineState()
        {
            using var world = new World("SA.Layers.Tests.Bridge");
            var manager = world.EntityManager;
            var bridge = world.CreateSystem<PostAnimBridgeSystem>();

            var entity = manager.CreateEntity(
                typeof(LocalTransform),
                typeof(MotionBlackboard),
                typeof(TimelineLookAtState),
                typeof(TimelineReactionState),
                typeof(TimelineActionMarkerState),
                typeof(Ragdoll));

            manager.SetComponentData(entity, LocalTransform.FromPosition(10f, 0f, 5f));
            manager.SetComponentData(entity, MotionBlackboard.Default);
            manager.SetComponentData(entity, new Ragdoll { Mode = RagdollMode.Tracking, MaxStrength = 100f, Strength = 100f, Spawned = 1 });
            manager.SetComponentData(entity, new TimelineLookAtState { TargetOffset = new float3(0f, 1.7f, 2f), Weight = 0.75f, MaxRadians = 1.2f, Active = true, Version = 1 });
            manager.SetComponentData(entity, new TimelineReactionState { PhysicsWeight = 0.6f, HitImpulseWeight = 0.4f, TriggerRagdoll = true, Active = true, Version = 1 });
            manager.SetComponentData(entity, new TimelineActionMarkerState { LastEventId = 9u, LastTagMask = (uint)MotionTagFlags.Aiming, LastScalar = 0.9f, FiredCount = 1 });

            var lookBuf = manager.AddBuffer<LookAtConstraint>(entity);
            lookBuf.Add(new LookAtConstraint { Forward = new float3(0f, 0f, 1f) });

            world.SetTime(new TimeData(0.016f, 1f / 60f));
            bridge.Update(world.Unmanaged);
            manager.CompleteAllTrackedJobs();

            var constraint = manager.GetBuffer<LookAtConstraint>(entity)[0];
            Assert.That(constraint.Position.x, Is.EqualTo(10f).Within(1e-4f));
            Assert.That(constraint.Position.y, Is.EqualTo(1.7f).Within(1e-4f));
            Assert.That(constraint.Position.z, Is.EqualTo(7f).Within(1e-4f));
            Assert.That(constraint.Weight, Is.EqualTo(0.75f).Within(1e-4f));

            var ragdoll = manager.GetComponentData<Ragdoll>(entity);
            Assert.That(ragdoll.Mode, Is.EqualTo(RagdollMode.Limp));
            Assert.That(ragdoll.Strength, Is.EqualTo(0f));

            var board = manager.GetComponentData<MotionBlackboard>(entity);
            Assert.That(board.RequiredTags & (uint)MotionTagFlags.Aiming, Is.Not.EqualTo(0u));
            Assert.That(board.FullBodyActionWeight, Is.EqualTo(0.9f).Within(1e-4f));
        }

        [Test]
        public void TenThousandCharactersWithEightLayersUpdateCleanly()
        {
            const int characterCount = 10000;
            BuildSharedRigAndClips(48, 8, 5, out var skeleton, out var clips, out var masks, out var skin);
            using var world = new World("SA.Layers.Tests.10k8Layers");
            var manager = world.EntityManager;
            var entities = new NativeArray<Entity>(characterCount, Allocator.Temp);
            try
            {
                var trajectory = world.CreateSystem<TrajectorySystem>();
                var director = world.CreateSystem<LayeredDirectorSystem>();
                var playback = world.CreateSystem<PlaybackSystem>();
                var skinning = SystemInfo.supportsComputeShaders ? world.CreateSystemManaged<SkinningSystem>() : null;

                var prototype = manager.CreateEntity(
                    typeof(Rig),
                    typeof(TimeScale),
                    typeof(LocalTransform),
                    typeof(LocalToWorld),
                    typeof(Skin),
                    typeof(SkinBinding),
                    typeof(MotionBlackboard));
                RigControl.EnableGpuSkinning(manager, prototype);
                manager.SetComponentData(prototype, new Rig { Value = skeleton });
                manager.SetComponentData(prototype, new TimeScale { Value = 1f });
                manager.SetComponentData(prototype, LocalTransform.Identity);
                manager.SetComponentData(prototype, new LocalToWorld { Value = float4x4.identity });

                var protoBoard = MotionBlackboard.Default;
                protoBoard.MoveInput = new float2(0.3f, 0.95f);
                protoBoard.DesiredSpeed = 4.2f;
                protoBoard.DesiredFacingRadians = 0.25f;
                manager.SetComponentData(prototype, protoBoard);

                var protoClips = manager.AddBuffer<ClipAsset>(prototype);
                foreach (var c in clips) protoClips.Add(c);
                var protoMasks = manager.AddBuffer<MaskAsset>(prototype);
                foreach (var m in masks) protoMasks.Add(m);
                manager.AddBuffer<ClipState>(prototype);
                var protoCommands = manager.AddBuffer<LayerCommand>(prototype);
                for (var s = 0; s < 8; s++)
                {
                    protoCommands.Add(new LayerCommand
                    {
                        Slot = (AnimationLayerSlot)s,
                        Clip = Names.ClipAt(clips, s),
                        MaskMode = LayerArbitration.DefaultMaskMode((AnimationLayerSlot)s),
                        Mode = (global::SA.ClipMode)LayerArbitration.DefaultBlendMode((AnimationLayerSlot)s),
                        Wrap = global::SA.Wrap.Loop,
                        Weight = s == 1 ? 0.25f : 1f,
                        BlendSeconds = 0f,
                        Speed = 1f,
                        Synced = s == 0 ? (byte)1 : (byte)0,
                        Active = 1
                    });
                }

                manager.Instantiate(prototype, entities);
                manager.DestroyEntity(prototype);
                for (var i = 0; i < characterCount; i++)
                    manager.SetComponentData(entities[i], new Skin { Value = skin, Rig = entities[i] });

                const float dt = 1f / 60f;
                var timer = new Stopwatch();
                for (var frame = 0; frame < 5; frame++)
                {
                    if (frame == 2)
                        timer.Restart();
                    world.SetTime(new TimeData((frame + 1) * dt, dt));
                    trajectory.Update(world.Unmanaged);
                    director.Update(world.Unmanaged);
                    playback.Update(world.Unmanaged);
                    skinning?.Update();
                    manager.CompleteAllTrackedJobs();
                }
                timer.Stop();

                Assert.That(manager.GetBuffer<ClipState>(entities[0]).Length, Is.EqualTo(8));
                Assert.That(manager.GetBuffer<ClipState>(entities[4999]).Length, Is.EqualTo(8));
                Assert.That(manager.GetBuffer<ClipState>(entities[9999]).Length, Is.EqualTo(8));

                if (skinning != null)
                {
                    Assert.That(manager.GetComponentData<SkinBinding>(entities[0]).MatrixBase, Is.GreaterThan(0u));
                    Assert.That(manager.GetComponentData<SkinBinding>(entities[9999]).MatrixBase, Is.GreaterThan(0u));
                }

                for (var i = 0; i < characterCount / 2; i++)
                    RigControl.SetCulled(manager, entities[i], true);

                var frozenVel = manager.GetComponentData<MotionBlackboard>(entities[0]).PlanarVelocity;
                var activeBoard = manager.GetComponentData<MotionBlackboard>(entities[5000]);
                activeBoard.MoveInput = new float2(-1f, 0f);
                activeBoard.DesiredSpeed = 6f;
                manager.SetComponentData(entities[5000], activeBoard);
                var culledBoard = manager.GetComponentData<MotionBlackboard>(entities[0]);
                culledBoard.MoveInput = new float2(-1f, 0f);
                culledBoard.DesiredSpeed = 6f;
                manager.SetComponentData(entities[0], culledBoard);

                for (var frame = 5; frame < 7; frame++)
                {
                    world.SetTime(new TimeData((frame + 1) * dt, dt));
                    trajectory.Update(world.Unmanaged);
                    director.Update(world.Unmanaged);
                    playback.Update(world.Unmanaged);
                    skinning?.Update();
                    manager.CompleteAllTrackedJobs();
                }

                Assert.That(manager.GetComponentData<MotionBlackboard>(entities[0]).PlanarVelocity.x, Is.EqualTo(frozenVel.x).Within(1e-6f));
                Assert.That(manager.GetComponentData<MotionBlackboard>(entities[5000]).PlanarVelocity.x, Is.LessThan(frozenVel.x - 0.1f));

                var perFrameMs = timer.Elapsed.TotalMilliseconds / 3.0;
                UnityEngine.Debug.Log($"[SA.Layers.Perf] 10k_8layers_ms={perFrameMs:F3}");
            }
            finally
            {
                if (entities.IsCreated) entities.Dispose();
                DisposeAssets(skeleton, clips, masks, skin);
            }
        }

        [Test]
        public void LayeredDirectorResolvesReorderedMasksByNameAndWarnsWhenMissing()
        {
            BuildSharedRigAndClips(8, 2, 5, out var skeleton, out var clips, out var masks, out var skin);
            using var world = new World("SA.Layers.Tests.Masks");
            try
            {
                var manager = world.EntityManager;
                var director = world.CreateSystem<LayeredDirectorSystem>();
                var entity = manager.CreateEntity(typeof(Rig), typeof(MotionBlackboard));
                manager.SetComponentData(entity, new Rig { Value = skeleton });
                manager.SetComponentData(entity, MotionBlackboard.Default);
                var clipBuf = manager.AddBuffer<ClipAsset>(entity);
                foreach (var c in clips) clipBuf.Add(c);
                var maskBuf = manager.AddBuffer<MaskAsset>(entity);
                maskBuf.Add(masks[3]);
                maskBuf.Add(masks[0]);
                maskBuf.Add(masks[1]);
                manager.AddBuffer<ClipState>(entity);
                var commands = manager.AddBuffer<LayerCommand>(entity);
                commands.Add(new LayerCommand
                {
                    Slot = AnimationLayerSlot.UpperBody,
                    Clip = Names.ClipAt(clips, 1),
                    MaskMode = LayerMaskMode.UpperBody,
                    Mode = global::SA.ClipMode.Override,
                    Wrap = global::SA.Wrap.Loop,
                    Weight = 1f,
                    BlendSeconds = 0f,
                    Speed = 1f,
                    Active = 1
                });

                world.SetTime(new TimeData(0.016f, 1f / 60f));
                director.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                var states = manager.GetBuffer<ClipState>(entity);
                Assert.That(states.Length, Is.EqualTo(1));
                Assert.That(states[0].Mask.Index, Is.EqualTo(2));

                commands = manager.GetBuffer<LayerCommand>(entity);
                commands.Add(new LayerCommand
                {
                    Slot = AnimationLayerSlot.CoverPosture,
                    Clip = Names.ClipAt(clips, 0),
                    MaskMode = LayerMaskMode.ArmsOnly,
                    Mode = global::SA.ClipMode.Override,
                    Wrap = global::SA.Wrap.Loop,
                    Weight = 1f,
                    BlendSeconds = 0f,
                    Speed = 1f,
                    Active = 1
                });

                LogAssert.Expect(LogType.Warning, "SA: Requested LayerMaskMode mask was not found on this character rig.");
                director.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                states = manager.GetBuffer<ClipState>(entity);
                Assert.That(states.Length, Is.EqualTo(1));
            }
            finally
            {
                DisposeAssets(skeleton, clips, masks, skin);
            }
        }

        [Test]
        public void LoopingMotionWarpCompletesOutgoingWindowBeforeNewCycle()
        {
            BuildSharedRigAndClips(4, 1, 1, out var skeleton, out var clips, out var masks, out var skin);
            using var world = new World("SA.Layers.Tests.LoopWarp");
            try
            {
                var manager = world.EntityManager;
                var warpSys = world.CreateSystem<MotionWarpSystem>();
                var watchClip = Names.ClipAt(clips, 0);

                var entity = manager.CreateEntity(typeof(LocalTransform), typeof(MotionWarpTarget));
                manager.SetComponentData(entity, LocalTransform.Identity);
                var clipBuf = manager.AddBuffer<ClipAsset>(entity);
                foreach (var c in clips) clipBuf.Add(c);
                var targetRot = quaternion.RotateY(math.PI * 0.5f);
                manager.SetComponentData(entity, new MotionWarpTarget
                {
                    TargetPosition = new float3(2f, 0f, 3f),
                    TargetRotation = targetRot,
                    WatchLayer = 0,
                    WatchClip = watchClip,
                    StartPhase = 0.2f,
                    EndPhase = 1.0f,
                    WarpTranslation = 1,
                    WarpRotation = 1
                });
                var states = manager.AddBuffer<ClipState>(entity);
                states.Add(new ClipState { Clip = watchClip, Layer = 0, Wrap = global::SA.Wrap.Loop, Phase = 0.2f, Weight = 1f, Fade = 1f, Speed = 1f });

                float[] phases = { 0.2f, 0.5f, 0.85f, 0.98f, 0.01f };
                for (var step = 0; step < phases.Length; step++)
                {
                    var stBuf = manager.GetBuffer<ClipState>(entity);
                    var st = stBuf[0];
                    st.Phase = phases[step];
                    stBuf[0] = st;
                    world.SetTime(new TimeData((step + 1) * 0.05f, 0.05f));
                    warpSys.Update(world.Unmanaged);
                    manager.CompleteAllTrackedJobs();
                }

                var xform = manager.GetComponentData<LocalTransform>(entity);
                Assert.That(xform.Position.x, Is.EqualTo(2f).Within(1e-3f));
                Assert.That(xform.Position.z, Is.EqualTo(3f).Within(1e-3f));
                Assert.That(math.abs(math.dot(xform.Rotation, targetRot)), Is.GreaterThan(0.999f));
            }
            finally
            {
                DisposeAssets(skeleton, clips, masks, skin);
            }
        }

        [Test]
        public void LoopingMotionWarpIgnoresReversePlaybackAndBackwardSeeks()
        {
            BuildSharedRigAndClips(4, 1, 1, out var skeleton, out var clips, out var masks, out var skin);
            using var world = new World("SA.Layers.Tests.LoopWarpReverse");
            try
            {
                var manager = world.EntityManager;
                var warpSys = world.CreateSystem<MotionWarpSystem>();
                var watchClip = Names.ClipAt(clips, 0);

                var entity = manager.CreateEntity(typeof(LocalTransform), typeof(MotionWarpTarget));
                manager.SetComponentData(entity, LocalTransform.Identity);
                var clipBuf = manager.AddBuffer<ClipAsset>(entity);
                foreach (var c in clips) clipBuf.Add(c);
                manager.SetComponentData(entity, new MotionWarpTarget
                {
                    TargetPosition = new float3(4f, 0f, 5f),
                    TargetRotation = quaternion.RotateY(math.PI * 0.5f),
                    WatchLayer = 0,
                    WatchClip = watchClip,
                    StartPhase = 0.8f,
                    EndPhase = 1.0f,
                    WarpTranslation = 1,
                    WarpRotation = 1
                });
                var states = manager.AddBuffer<ClipState>(entity);
                states.Add(new ClipState { Clip = watchClip, Layer = 0, Wrap = global::SA.Wrap.Loop, Phase = 0.85f, Weight = 1f, Fade = 1f, Speed = -1f });

                world.SetTime(new TimeData(1f / 60f, 1f / 60f));
                warpSys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                var reverseStates = manager.GetBuffer<ClipState>(entity);
                var rev = reverseStates[0];
                rev.Phase = 0.75f;
                reverseStates[0] = rev;
                world.SetTime(new TimeData(2f / 60f, 1f / 60f));
                warpSys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();
                Assert.That(math.length(manager.GetComponentData<LocalTransform>(entity).Position), Is.EqualTo(0f).Within(1e-5f));

                var seekStates = manager.GetBuffer<ClipState>(entity);
                var sk = seekStates[0];
                sk.Speed = 1f;
                sk.Phase = 0.85f;
                seekStates[0] = sk;
                var warpData = manager.GetComponentData<MotionWarpTarget>(entity);
                warpData.Initialized = 0;
                manager.SetComponentData(entity, warpData);
                world.SetTime(new TimeData(3f / 60f, 1f / 60f));
                warpSys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                seekStates = manager.GetBuffer<ClipState>(entity);
                sk = seekStates[0];
                sk.Phase = 0.75f;
                seekStates[0] = sk;
                world.SetTime(new TimeData(4f / 60f, 1f / 60f));
                warpSys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();
                Assert.That(math.length(manager.GetComponentData<LocalTransform>(entity).Position), Is.EqualTo(0f).Within(1e-5f));

                seekStates = manager.GetBuffer<ClipState>(entity);
                sk = seekStates[0];
                sk.Phase = 0.85f;
                seekStates[0] = sk;
                warpData = manager.GetComponentData<MotionWarpTarget>(entity);
                warpData.Initialized = 0;
                manager.SetComponentData(entity, warpData);
                world.SetTime(new TimeData(5f / 60f, 1f / 60f));
                warpSys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                seekStates = manager.GetBuffer<ClipState>(entity);
                sk = seekStates[0];
                sk.Phase = 0.05f;
                seekStates[0] = sk;
                world.SetTime(new TimeData(6f / 60f, 1f / 60f));
                warpSys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();
                Assert.That(math.length(manager.GetComponentData<LocalTransform>(entity).Position), Is.EqualTo(0f).Within(1e-5f));
            }
            finally
            {
                DisposeAssets(skeleton, clips, masks, skin);
            }
        }

        [Test]
        public void PostAnimBridgeDrivesHitImpulseWithoutOverwritingRagdollStrength()
        {
            using var world = new World("SA.Layers.Tests.HitImpulse");
            var manager = world.EntityManager;
            var bridge = world.CreateSystem<PostAnimBridgeSystem>();

            var entity = manager.CreateEntity(
                typeof(LocalTransform),
                typeof(MotionBlackboard),
                typeof(TimelineReactionState),
                typeof(Ragdoll));

            manager.SetComponentData(entity, LocalTransform.Identity);
            manager.SetComponentData(entity, MotionBlackboard.Default);
            manager.SetComponentData(entity, new Ragdoll { Mode = RagdollMode.Tracking, MaxStrength = 100f, Strength = 85f, Spawned = 1 });
            manager.SetComponentData(entity, new TimelineReactionState { PhysicsWeight = 0f, HitImpulseWeight = 0.6f, TriggerRagdoll = false, Active = true, Version = 1 });
            manager.AddBuffer<RagdollHit>(entity);

            world.SetTime(new TimeData(0.016f, 1f / 60f));
            bridge.Update(world.Unmanaged);
            manager.CompleteAllTrackedJobs();

            var ragdoll = manager.GetComponentData<Ragdoll>(entity);
            Assert.That(ragdoll.Mode, Is.EqualTo(RagdollMode.Tracking));
            Assert.That(ragdoll.Strength, Is.EqualTo(85f).Within(1e-4f));

            var board = manager.GetComponentData<MotionBlackboard>(entity);
            Assert.That(board.TimelineHitReactionWeight, Is.EqualTo(0.6f).Within(1e-4f));
            Assert.That(board.HitReactionWeight, Is.EqualTo(0f).Within(1e-4f));

            var hits = manager.GetBuffer<RagdollHit>(entity);
            Assert.That(hits.Length, Is.EqualTo(1));
            Assert.That(math.length(hits[0].Impulse), Is.EqualTo(6f).Within(1e-3f));
        }

        [Test]
        public void TimelineHitSuppressionClearsOnClipExitWhilePreservingGameplayHitWeight()
        {
            BuildSharedRigAndClips(8, 2, 5, out var skeleton, out var clips, out var masks, out var skin);
            using var world = new World("SA.Layers.Tests.HitExit");
            try
            {
                var manager = world.EntityManager;
                var bridge = world.CreateSystem<PostAnimBridgeSystem>();
                var director = world.CreateSystem<LayeredDirectorSystem>();

                var entity = manager.CreateEntity(
                    typeof(Rig),
                    typeof(LocalTransform),
                    typeof(MotionBlackboard),
                    typeof(TimelineReactionState));

                manager.SetComponentData(entity, new Rig { Value = skeleton });
                manager.SetComponentData(entity, LocalTransform.Identity);
                manager.SetComponentData(entity, MotionBlackboard.Default);
                manager.SetComponentData(entity, new TimelineReactionState { PhysicsWeight = 0f, HitImpulseWeight = 0.6f, TriggerRagdoll = false, Active = true, Version = 1 });

                var clipBuf = manager.AddBuffer<ClipAsset>(entity);
                foreach (var c in clips) clipBuf.Add(c);
                var maskBuf = manager.AddBuffer<MaskAsset>(entity);
                foreach (var m in masks) maskBuf.Add(m);
                manager.AddBuffer<ClipState>(entity);
                var cmds = manager.AddBuffer<LayerCommand>(entity);
                cmds.Add(new LayerCommand
                {
                    Slot = AnimationLayerSlot.AimLookAt,
                    Clip = Names.ClipAt(clips, 1),
                    MaskMode = LayerMaskMode.UpperBody,
                    Mode = global::SA.ClipMode.Override,
                    Wrap = global::SA.Wrap.Loop,
                    Weight = 1f,
                    BlendSeconds = 0f,
                    Speed = 1f,
                    Active = 1
                });

                world.SetTime(new TimeData(0.016f, 1f / 60f));
                bridge.Update(world.Unmanaged);
                director.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                Assert.That(manager.GetComponentData<MotionBlackboard>(entity).TimelineHitReactionWeight, Is.EqualTo(0.6f).Within(1e-4f));
                Assert.That(manager.GetBuffer<ClipState>(entity)[0].Weight, Is.EqualTo(0.58f).Within(1e-4f));

                var rsExit = manager.GetComponentData<TimelineReactionState>(entity);
                rsExit.HitImpulseWeight = 0f;
                rsExit.Active = false;
                rsExit.Version++;
                manager.SetComponentData(entity, rsExit);

                world.SetTime(new TimeData(0.032f, 1f / 60f));
                bridge.Update(world.Unmanaged);
                director.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                var clearedBoard = manager.GetComponentData<MotionBlackboard>(entity);
                Assert.That(clearedBoard.TimelineHitReactionWeight, Is.EqualTo(0f).Within(1e-5f));
                Assert.That(manager.GetBuffer<ClipState>(entity)[0].Weight, Is.EqualTo(1f).Within(1e-4f));

                clearedBoard.HitReactionWeight = 0.5f;
                manager.SetComponentData(entity, clearedBoard);
                var rsAgain = manager.GetComponentData<TimelineReactionState>(entity);
                rsAgain.Active = false;
                rsAgain.Version++;
                manager.SetComponentData(entity, rsAgain);

                world.SetTime(new TimeData(0.048f, 1f / 60f));
                bridge.Update(world.Unmanaged);
                director.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                var finalBoard = manager.GetComponentData<MotionBlackboard>(entity);
                Assert.That(finalBoard.TimelineHitReactionWeight, Is.EqualTo(0f).Within(1e-5f));
                Assert.That(finalBoard.HitReactionWeight, Is.EqualTo(0.5f).Within(1e-5f));
                Assert.That(manager.GetBuffer<ClipState>(entity)[0].Weight, Is.EqualTo(0.65f).Within(1e-4f));
            }
            finally
            {
                DisposeAssets(skeleton, clips, masks, skin);
            }
        }
    }
}
