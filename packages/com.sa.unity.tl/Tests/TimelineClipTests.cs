using NUnit.Framework;
using SA.Tl.Editor;
using Unity.Collections;
using Unity.Entities;
using UnityEditor;
using UnityEngine;

namespace SA.Tl.Tests
{
    public sealed class TimelineClipTests
    {
        const string Folder = "Assets/SA.Tl.Tests.Temp";

        World world;
        BlobAssetReference<Clip> idle;
        BlobAssetReference<Clip> walk;

        static BlobAssetReference<Clip> MakeClip(uint nameHash)
        {
            var builder = new BlobBuilder(Allocator.Temp);
            ref var clip = ref builder.ConstructRoot<Clip>();
            clip.NameHash = nameHash;
            clip.Duration = 1f;
            clip.FrameCount = 2;
            var result = builder.CreateBlobAssetReference<Clip>(Allocator.Persistent);
            builder.Dispose();
            return result;
        }

        static AnimationClipRef Ref(long localId, bool loops = false) =>
            new AnimationClipRef { AssetX = 7, AssetY = 8, AssetZ = 9, AssetW = 10, LocalId = localId, Loops = loops };

        static ClipSource Source(long localId) =>
            new ClipSource { AssetX = 7, AssetY = 8, AssetZ = 9, AssetW = 10, LocalId = localId };

        Entity Character(bool inertialized, uint requests, AnimationClipRef clip)
        {
            var manager = world.EntityManager;
            var entity = manager.CreateEntity();
            manager.AddComponentData(entity, new TimelineClip { Clip = clip, BlendSeconds = 0.25f, Loop = true, Requests = requests });
            manager.AddBuffer<ClipState>(entity);
            if (inertialized)
                manager.AddBuffer<TransitionIntent>(entity);
            var clips = manager.AddBuffer<ClipAsset>(entity);
            clips.Add(new ClipAsset { Value = idle });
            clips.Add(new ClipAsset { Value = walk });
            var sources = manager.AddBuffer<ClipSource>(entity);
            sources.Add(Source(101));
            sources.Add(Source(102));
            return entity;
        }

        bool Plays(Entity entity, int index) =>
            Playback.IsPlaying(world.EntityManager.GetBuffer<ClipState>(entity), 0, Names.ClipAt(world.EntityManager.GetBuffer<ClipAsset>(entity).AsNativeArray().AsReadOnlySpan(), index));

        void Tick()
        {
            world.GetExistingSystem<TimelineClipSystem>().Update(world.Unmanaged);
            world.EntityManager.CompleteAllTrackedJobs();
        }

        [SetUp]
        public void SetUp()
        {
            world = new World("SA.Tl.Tests");
            world.CreateSystem<TimelineClipSystem>();
            idle = MakeClip(11u);
            walk = MakeClip(22u);
        }

        [TearDown]
        public void TearDown()
        {
            world.Dispose();
            idle.Dispose();
            walk.Dispose();
            if (AssetDatabase.IsValidFolder(Folder))
                AssetDatabase.DeleteAsset(Folder);
        }

        [Test]
        public void AStartedClipSwitchesAnInertializedCharacterOnce()
        {
            var entity = Character(true, 1, Ref(102));
            Tick();
            var manager = world.EntityManager;
            Assert.That(Plays(entity, 1), Is.True);
            Assert.That(manager.GetBuffer<TransitionIntent>(entity).Length, Is.EqualTo(1));
            Assert.That(manager.GetBuffer<TransitionIntent>(entity)[0].Seconds, Is.EqualTo(0.25f));
            Assert.That(manager.GetComponentData<TimelineClip>(entity).Played, Is.EqualTo(1u));
            var states = manager.GetBuffer<ClipState>(entity).Length;
            Tick();
            Assert.That(manager.GetBuffer<ClipState>(entity).Length, Is.EqualTo(states));
        }

        [Test]
        public void AStartedClipCrossFadesACharacterWithoutInertialization()
        {
            var entity = Character(false, 1, Ref(102));
            Tick();
            Assert.That(Plays(entity, 1), Is.True);
        }

        [Test]
        public void TwoClipsWithOneNamePlayTheDraggedOne()
        {
            walk.Dispose();
            walk = MakeClip(11u);
            var entity = Character(true, 1, Ref(102));
            Tick();
            Assert.That(Plays(entity, 1), Is.True);
            Assert.That(Plays(entity, 0), Is.False);
        }

        [Test]
        public void AClipTheCharacterLacksChangesNothingAndIsNotRetried()
        {
            var entity = Character(true, 1, Ref(999));
            Tick();
            var manager = world.EntityManager;
            Assert.That(manager.GetBuffer<ClipState>(entity).Length, Is.EqualTo(0));
            Assert.That(manager.GetBuffer<TransitionIntent>(entity).Length, Is.EqualTo(0));
            Assert.That(manager.GetComponentData<TimelineClip>(entity).Played, Is.EqualTo(1u));
        }

        [Test]
        public void NoNewRequestPlaysNothing()
        {
            var entity = Character(true, 0, Ref(102));
            Tick();
            Assert.That(world.EntityManager.GetBuffer<ClipState>(entity).Length, Is.EqualTo(0));
        }

        [Test]
        public void AClipLoopsAsItsOwnSettingSaysUnlessTheEndOverridesIt()
        {
            Assert.That(PlayClipTrack.RequestOf(new PlayClip { Clip = Ref(1, true) }, true).Loop, Is.True);
            Assert.That(PlayClipTrack.RequestOf(new PlayClip { Clip = Ref(1, false) }, true).Loop, Is.False);
            Assert.That(PlayClipTrack.RequestOf(new PlayClip { Clip = Ref(1, true), End = ClipEnd.Hold }, true).Loop, Is.False);
            Assert.That(PlayClipTrack.RequestOf(new PlayClip { Clip = Ref(1, false), End = ClipEnd.Loop }, true).Loop, Is.True);
        }

        [Test]
        public void PlayingBackwardOverAClipStartRequestsNothing()
        {
            var timeline = new TimelineClip();
            PlayClipKind.Apply(PlayClipTrack.RequestOf(new PlayClip { Clip = Ref(1) }, false), ref timeline);
            Assert.That(timeline.Requests, Is.EqualTo(0u));
            PlayClipKind.Apply(PlayClipTrack.RequestOf(new PlayClip { Clip = Ref(1) }, true), ref timeline);
            Assert.That(timeline.Requests, Is.EqualTo(1u));
        }

        [Test]
        public void AClipFieldKeepsTheDraggedClipAndWhetherItLoops()
        {
            AssetDatabase.CreateFolder("Assets", "SA.Tl.Tests.Temp");
            var clip = new AnimationClip { name = "Wave_Loop" };
            var settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = true;
            AnimationUtility.SetAnimationClipSettings(clip, settings);
            AssetDatabase.CreateAsset(clip, Folder + "/Wave_Loop.anim");
            var reference = AnimationClipRefs.Of(clip);
            Assert.That(reference.IsSet, Is.True);
            Assert.That(reference.Loops, Is.True);
            Assert.That(AnimationClipRefs.ClipOf(reference), Is.EqualTo(clip));
            Assert.That(AnimationClipRefs.SourceOf(clip).Is(reference), Is.True);
            Assert.That(AnimationClipRefs.Of(null).IsSet, Is.False);
            Assert.That(AnimationClipRefs.ClipOf(default), Is.Null);
        }
    }
}
