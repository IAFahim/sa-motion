using System.Globalization;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Transforms;
using UnityEngine;
using UnityEngine.TestTools;

namespace SA.Reactions.Tests
{
    public class RagdollScaleTests
    {
        [TestCase(0.5f)]
        [TestCase(2f)]
        [TestCase(1f)]
        public void RecoveryAndWriteBackDoNotMoveAnUnsupportedScaledRig(float scale)
        {
            using var builder = new BlobBuilder(Allocator.Temp);
            ref var skeleton = ref builder.ConstructRoot<RigBlob>();
            var bones = builder.Allocate(ref skeleton.Bones, 1);
            var rest = new float3(0f, 1f, 0f);
            bones[0] = new Bone { Parent = -1, Rest = new BonePose { Position = rest, Rotation = quaternion.identity, Scale = new float3(1f) } };
            using var blob = builder.CreateBlobAssetReference<RigBlob>(Allocator.Persistent);
            using var world = new World("SA.RagdollScale");
            var manager = world.EntityManager;
            var origin = new float3(3f, 2f, 4f);
            var beforeBody = new float3(13f, 9f, 7f);
            var beforeVelocity = new float3(2f, 3f, 4f);
            var beforeTarget = new float3(-7f, -8f, -9f);
            var rig = manager.CreateEntity(typeof(Ragdoll), typeof(RagdollGetUp), typeof(Rig), typeof(LocalTransform), typeof(LocalToWorld), typeof(ExternalPoseControl));
            manager.SetComponentData(rig, new Rig { Value = blob });
            manager.SetComponentData(rig, LocalTransform.FromPositionRotationScale(origin, quaternion.identity, scale));
            manager.SetComponentData(rig, new LocalToWorld { Value = float4x4.TRS(origin, quaternion.identity, new float3(scale)) });
            manager.SetComponentEnabled<ExternalPoseControl>(rig, false);
            var fallen = new Ragdoll { Spawned = 1, Mode = RagdollMode.Limp, Timer = 1f, Strength = 0.25f, MaxStrength = 1f };
            manager.SetComponentData(rig, fallen);
            var bone = manager.CreateEntity(typeof(LocalTransform));
            manager.SetComponentData(bone, LocalTransform.FromPosition(rest));
            var body = manager.CreateEntity(typeof(LocalTransform), typeof(PhysicsVelocity), typeof(PoseTrack));
            manager.SetComponentData(body, LocalTransform.FromPosition(beforeBody));
            manager.SetComponentData(body, new PhysicsVelocity { Linear = beforeVelocity });
            manager.SetComponentData(body, new PoseTrack { Position = beforeTarget, Rotation = quaternion.identity, Gain = 2f });
            manager.AddBuffer<BoneEntity>(rig).Add(new BoneEntity { Value = bone });
            manager.AddBuffer<RagdollBody>(rig).Add(new RagdollBody { Body = body, BoneIndex = 0, ParentRole = -1 });
            manager.AddBuffer<RagdollRoleSpec>(rig).Add(new RagdollRoleSpec { Role = 0, ParentRole = -1, Bone = bone, TrackGain = 1f });
            manager.AddBuffer<RagdollHit>(rig);
            manager.AddBuffer<ClipAsset>(rig);
            manager.AddBuffer<MaskAsset>(rig);
            manager.AddBuffer<ClipState>(rig);

            var unit = scale == 1f;
            LogAssert.Expect(LogType.Warning, new Regex(unit
                ? "cannot play its get-up clip"
                : "cannot control its bodies without a unit-scale rig root"));
            var control = world.GetOrCreateSystem<RagdollControlSystem>();
            control.Update(world.Unmanaged);
            var afterControl = manager.GetComponentData<Ragdoll>(rig);
            var decision = manager.GetComponentData<RagdollGetUp>(rig).Decision;
            Assert.AreEqual(unit ? GetUpDecision.Unsupported : GetUpDecision.NonUnitScale, decision);
            Assert.AreEqual(unit ? RagdollMode.Tracking : RagdollMode.Limp, afterControl.Mode);
            Assert.AreEqual(unit ? 0f : fallen.Timer, afterControl.Timer);
            Assert.AreEqual(unit ? 0.8f : fallen.Strength, afterControl.Strength);
            Assert.AreEqual(origin, manager.GetComponentData<LocalTransform>(rig).Position);
            Assert.AreEqual(scale, manager.GetComponentData<LocalTransform>(rig).Scale);
            Assert.AreEqual(unit ? origin + rest : beforeBody, manager.GetComponentData<LocalTransform>(body).Position);
            Assert.AreEqual(unit ? float3.zero : beforeVelocity, manager.GetComponentData<PhysicsVelocity>(body).Linear);
            Assert.AreEqual(unit ? origin + rest : beforeTarget, manager.GetComponentData<PoseTrack>(body).Position);
            Assert.AreEqual(unit ? 0.8f : 2f, manager.GetComponentData<PoseTrack>(body).Gain);

            manager.SetComponentData(rig, fallen);
            manager.SetComponentData(body, LocalTransform.FromPosition(beforeBody));
            world.GetOrCreateSystem<RagdollWriteBackSystem>().Update(world.Unmanaged);
            var afterWriteBack = manager.GetComponentData<LocalTransform>(bone).Position;
            Assert.AreEqual(unit ? beforeBody - origin : rest, afterWriteBack);
            Assert.AreEqual(unit, manager.IsComponentEnabled<ExternalPoseControl>(rig));
            Assert.AreEqual(fallen.Mode, manager.GetComponentData<Ragdoll>(rig).Mode);
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "SA_GETUP_SCALE_RECEIPT| scale={0:R} decision={1} recoveryMode={2} writeBackChanged={3}",
                scale, decision, afterControl.Mode, math.any(afterWriteBack != rest)));
        }
    }
}
