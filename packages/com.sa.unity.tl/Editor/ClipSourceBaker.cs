using Unity.Entities;
using UnityEngine;

namespace SA.Tl.Editor
{
    public sealed class ClipSourceBaker : Baker<RigAuthoring>
    {
        public override void Bake(RigAuthoring authoring)
        {
            var animator = GetComponentInChildren<Animator>();
            if (animator != null)
                DependsOn(animator.runtimeAnimatorController);
            foreach (var source in authoring.AnimationLibraries)
                if (source != null)
                    DependsOn(source);
            foreach (var motion in authoring.GetComponents<IMotionClips>())
                DependsOn((Object)motion);
            var sources = AddBuffer<ClipSource>(GetEntity(TransformUsageFlags.Dynamic));
            var clips = new System.Collections.Generic.List<AnimationClip>();
            foreach (var clip in SA.Editor.AnimationDiscovery.Clips(authoring))
                if (clip != null && !clips.Contains(clip))
                {
                    DependsOn(clip);
                    clips.Add(clip);
                    sources.Add(AnimationClipRefs.SourceOf(clip));
                }
        }
    }
}
