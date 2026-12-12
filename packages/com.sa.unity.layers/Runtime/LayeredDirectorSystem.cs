using System;
using SA.Animation;
using SA.Reactions;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SA.Layers
{
    [BurstCompile]
    [UpdateInGroup(typeof(LayersSystemGroup))]
    [UpdateAfter(typeof(MotionMatchingSystem))]
    public partial struct LayeredDirectorSystem : ISystem
    {
        ComponentLookup<Ragdoll> ragdollLookup;
        BufferLookup<MaskAsset> maskLookup;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            ragdollLookup = state.GetComponentLookup<Ragdoll>(true);
            maskLookup = state.GetBufferLookup<MaskAsset>(true);
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            ragdollLookup.Update(ref state);
            maskLookup.Update(ref state);

            var handle = new InertializedLayerJob
            {
                RagdollLookup = ragdollLookup,
                MaskLookup = maskLookup
            }.ScheduleParallel(state.Dependency);

            state.Dependency = new CrossFadeLayerJob
            {
                RagdollLookup = ragdollLookup,
                MaskLookup = maskLookup
            }.ScheduleParallel(handle);
        }

        [BurstCompile]
        [WithNone(typeof(RigCulled))]
        partial struct InertializedLayerJob : IJobEntity
        {
            [ReadOnly] public ComponentLookup<Ragdoll> RagdollLookup;
            [ReadOnly] public BufferLookup<MaskAsset> MaskLookup;

            void Execute(
                Entity entity,
                in Rig rig,
                ref MotionBlackboard board,
                in DynamicBuffer<ClipAsset> clips,
                in DynamicBuffer<LayerCommand> commands,
                ref DynamicBuffer<ClipState> states,
                ref DynamicBuffer<TransitionIntent> intents)
            {
                if (!rig.Value.IsCreated)
                    return;
                var ragdollActive = IsRagdollActive(entity, board, RagdollLookup);
                MaskLookup.TryGetBuffer(entity, out var masks);
                ApplyCommands(ref board, clips, commands, masks, ragdollActive, ref states, ref intents, true);
            }
        }

        [BurstCompile]
        [WithNone(typeof(RigCulled), typeof(TransitionIntent))]
        partial struct CrossFadeLayerJob : IJobEntity
        {
            [ReadOnly] public ComponentLookup<Ragdoll> RagdollLookup;
            [ReadOnly] public BufferLookup<MaskAsset> MaskLookup;

            void Execute(
                Entity entity,
                in Rig rig,
                ref MotionBlackboard board,
                in DynamicBuffer<ClipAsset> clips,
                in DynamicBuffer<LayerCommand> commands,
                ref DynamicBuffer<ClipState> states)
            {
                if (!rig.Value.IsCreated)
                    return;
                var ragdollActive = IsRagdollActive(entity, board, RagdollLookup);
                MaskLookup.TryGetBuffer(entity, out var masks);
                DynamicBuffer<TransitionIntent> empty = default;
                ApplyCommands(ref board, clips, commands, masks, ragdollActive, ref states, ref empty, false);
            }
        }

        static bool IsRagdollActive(Entity entity, in MotionBlackboard board, in ComponentLookup<Ragdoll> ragdolls)
        {
            if (board.RagdollOverride != 0)
                return true;
            if (!ragdolls.HasComponent(entity))
                return false;
            var r = ragdolls[entity];
            return r.Spawned != 0 && r.Mode == RagdollMode.Limp;
        }

        static void ApplyCommands(
            ref MotionBlackboard board,
            in DynamicBuffer<ClipAsset> clips,
            in DynamicBuffer<LayerCommand> commands,
            in DynamicBuffer<MaskAsset> masks,
            bool ragdollActive,
            ref DynamicBuffer<ClipState> states,
            ref DynamicBuffer<TransitionIntent> intents,
            bool hasInertial)
        {
            if (commands.Length == 0)
                return;

            var count = math.min(commands.Length, 32);
            Span<LayerRequest> requests = stackalloc LayerRequest[count];
            for (var i = 0; i < count; i++)
            {
                var cmd = commands[i];
                requests[i] = new LayerRequest
                {
                    Slot = cmd.Slot,
                    Clip = new ClipIndex(cmd.Clip.Index),
                    MaskMode = cmd.MaskMode,
                    Wrap = (SA.Animation.Wrap)cmd.Wrap,
                    BlendMode = (SA.Animation.ClipMode)cmd.Mode,
                    Weight = cmd.Weight,
                    FadeSeconds = cmd.BlendSeconds,
                    Speed = cmd.Speed,
                    Synced = cmd.Synced,
                    Mirror = cmd.Mirror,
                    Active = (byte)(cmd.Active != 0 && cmd.Clear == 0 && !cmd.Clip.IsNone ? 1 : 0)
                };
            }

            var resolved = LayerArbitration.ResolveWeights(requests, ragdollActive, board.HitReactionWeight, board.FullBodyActionWeight);

            for (var i = 0; i < count; i++)
            {
                var cmd = commands[i];
                var layer = (byte)cmd.Slot;
                if (layer >= LayerArbitration.LayerCount)
                    continue;

                var resolvedWeight = resolved.Get(cmd.Slot);
                if (cmd.Clear != 0 || cmd.Active == 0 || cmd.Clip.IsNone || resolvedWeight <= 1e-4f)
                {
                    var stopFade = cmd.BlendSeconds >= 0f ? cmd.BlendSeconds : 0.12f;
                    Playback.Stop(ref states, layer, stopFade);
                    continue;
                }

                if (cmd.Clip.Index >= clips.Length || !clips[cmd.Clip.Index].Value.IsCreated)
                    continue;

                var existingIdx = Playback.Find(states, layer, cmd.Clip);
                if (existingIdx >= 0 && Playback.IsPlaying(states, layer, cmd.Clip))
                {
                    var existing = states[existingIdx];
                    existing.Weight = math.saturate(resolvedWeight);
                    existing.Speed = cmd.Speed != 0f ? cmd.Speed : 1f;
                    states[existingIdx] = existing;
                    continue;
                }

                var mask = ResolveMask(masks, cmd.MaskMode);
                var options = PlayOptions.Default
                    .WithLayer(layer)
                    .WithMode(cmd.Mode)
                    .WithMask(mask)
                    .WithWrap(cmd.Wrap)
                    .WithSpeed(cmd.Speed != 0f ? cmd.Speed : 1f)
                    .WithMirror(cmd.Mirror != 0);

                var blend = cmd.BlendSeconds >= 0f ? cmd.BlendSeconds : 0.15f;
                if (hasInertial && layer == 0)
                {
                    var seq = ++board.TransitionKey;
                    TransitionPlayback.PlaySynced(ref states, ref intents, seq, cmd.Clip, blend, options);
                }
                else if (cmd.Synced != 0)
                {
                    Span<ClipId> singleClip = stackalloc ClipId[1];
                    Span<float> singleWeight = stackalloc float[1];
                    singleClip[0] = cmd.Clip;
                    singleWeight[0] = resolvedWeight;
                    Playback.Blend(ref states, singleClip, singleWeight, blend, options);
                }
                else
                {
                    Playback.CrossFade(ref states, cmd.Clip, blend, options);
                }

                var idx = Playback.Find(states, layer, cmd.Clip);
                if (idx >= 0)
                {
                    var st = states[idx];
                    st.Weight = math.saturate(resolvedWeight);
                    states[idx] = st;
                }
            }
        }

        static MaskId ResolveMask(in DynamicBuffer<MaskAsset> masks, LayerMaskMode mode)
        {
            if (mode == LayerMaskMode.FullBody || !masks.IsCreated || masks.Length == 0)
                return MaskId.Full;
            var index = (int)mode;
            if (index >= 0 && index < masks.Length && masks[index].Value.IsCreated)
                return Names.MaskAt(masks.AsNativeArray().AsReadOnlySpan(), index);
            return MaskId.Full;
        }
    }
}
