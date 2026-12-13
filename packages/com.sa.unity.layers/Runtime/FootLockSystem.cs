using SA.Animation;
using SA.IK;
using SA.Motion.Numerics;
using Unity.Burst;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace SA.Layers
{
    [BurstCompile]
    [UpdateInGroup(typeof(LayersSystemGroup))]
    [UpdateAfter(typeof(LayeredDirectorSystem))]
    public partial struct FootLockSystem : ISystem
    {
        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var dt = math.clamp(SystemAPI.Time.DeltaTime, 0f, 0.1f);
            state.Dependency = new FootLockJob { DeltaTime = dt }.ScheduleParallel(state.Dependency);
        }

        [BurstCompile]
        [WithNone(typeof(RigCulled))]
        partial struct FootLockJob : IJobEntity
        {
            public float DeltaTime;

            void Execute(
                in Rig rig,
                in LocalTransform transform,
                in MotionBlackboard board,
                in MotionRigBones bones,
                in FootLockConfig cfg,
                in DynamicBuffer<ClipAsset> clips,
                in DynamicBuffer<MaskAsset> masks,
                in DynamicBuffer<ClipState> states,
                ref FootLockState lockState,
                ref DynamicBuffer<TwoBoneConstraint> constraints)
            {
                if (cfg.Enabled == 0 || !rig.Value.IsCreated || !bones.HasFeet)
                    return;

                ref var rigBlob = ref rig.Value.Value;
                var clipSpan = clips.AsNativeArray().AsReadOnlySpan();
                var maskSpan = masks.AsNativeArray().AsReadOnlySpan();
                var stateSpan = states.AsNativeArray().AsReadOnlySpan();

                var leftMat = MotionPoseSampler.SampleLiveObjectPose(ref rigBlob, clipSpan, maskSpan, stateSpan, bones.LeftFootBone);
                var rightMat = MotionPoseSampler.SampleLiveObjectPose(ref rigBlob, clipSpan, maskSpan, stateSpan, bones.RightFootBone);
                var leftWorld = transform.TransformPoint(leftMat.c3);
                var rightWorld = transform.TransformPoint(rightMat.c3);

                var leftPlanted = board.LeftContactWeight >= 0.5f ? (byte)1 : (byte)0;
                var rightPlanted = board.RightContactWeight >= 0.5f ? (byte)1 : (byte)0;

                var leftTarget = FootLockMath.UpdateAnchor(
                    new Float3(leftWorld.x, leftWorld.y, leftWorld.z),
                    leftPlanted,
                    DeltaTime,
                    cfg.Params,
                    ref lockState.LeftAnchor);

                var rightTarget = FootLockMath.UpdateAnchor(
                    new Float3(rightWorld.x, rightWorld.y, rightWorld.z),
                    rightPlanted,
                    DeltaTime,
                    cfg.Params,
                    ref lockState.RightAnchor);

                var leftKneeBone = rigBlob.Bones[bones.LeftFootBone].Parent;
                var rightKneeBone = rigBlob.Bones[bones.RightFootBone].Parent;
                var forwardPole = math.mul(transform.Rotation, new float3(0f, 0f, 0.5f));
                var leftPoleWorld = (uint)leftKneeBone < (uint)rigBlob.Bones.Length
                    ? transform.TransformPoint(MotionPoseSampler.SampleLiveObjectPose(ref rigBlob, clipSpan, maskSpan, stateSpan, leftKneeBone).c3) + forwardPole
                    : leftWorld + math.mul(transform.Rotation, new float3(0f, 0.35f, 0.5f));
                var rightPoleWorld = (uint)rightKneeBone < (uint)rigBlob.Bones.Length
                    ? transform.TransformPoint(MotionPoseSampler.SampleLiveObjectPose(ref rigBlob, clipSpan, maskSpan, stateSpan, rightKneeBone).c3) + forwardPole
                    : rightWorld + math.mul(transform.Rotation, new float3(0f, 0.35f, 0.5f));

                ApplyConstraint(ref constraints, cfg.LeftFootConstraintIndex, leftTarget, leftPoleWorld, lockState.LeftAnchor.LockWeight);
                ApplyConstraint(ref constraints, cfg.RightFootConstraintIndex, rightTarget, rightPoleWorld, lockState.RightAnchor.LockWeight);
            }

            static void ApplyConstraint(ref DynamicBuffer<TwoBoneConstraint> constraints, int idx, in Float3 target, in float3 poleWorld, float weight)
            {
                if ((uint)idx >= (uint)constraints.Length)
                    return;
                var c = constraints[idx];
                c.Target = Entity.Null;
                c.Pole = Entity.Null;
                c.Position = new float3(target.X, target.Y, target.Z);
                c.PolePosition = poleWorld;
                c.Weight = math.saturate(weight);
                constraints[idx] = c;
            }
        }
    }
}
