using System.Collections.Generic;
using Tl;
using Tl.Unity;
using Unity.Entities;
using UnityEngine;
using UnityEngine.UIElements;

namespace SA.Tl.ClipSwitcher
{
    [RequireComponent(typeof(UIDocument))]
    public sealed class ClipSwitcherPanel : MonoBehaviour
    {
        [Tooltip("The clips the panel lists, in order. Drag clips the character's RigAuthoring lists.")]
        public List<ClipChoice> Choices = new List<ClipChoice>();
        [Tooltip("How long a switch picked in the panel takes, in seconds.")]
        [Range(0f, 1f)] public float BlendSeconds = 0.25f;

        Label playing;
        Label mode;
        EntityQuery characters;
        World world;

        void OnEnable()
        {
            var root = GetComponent<UIDocument>().rootVisualElement;
            root.Clear();
            var panel = new VisualElement();
            panel.style.position = Position.Absolute;
            panel.style.left = 12;
            panel.style.top = 12;
            panel.style.bottom = 12;
            panel.style.width = 260;
            panel.style.backgroundColor = new Color(0.1f, 0.1f, 0.12f, 0.85f);
            panel.style.paddingLeft = panel.style.paddingRight = panel.style.paddingTop = panel.style.paddingBottom = 8;
            root.Add(panel);

            playing = new Label("Playing: -");
            mode = new Label("Timeline drives the character");
            var timeline = new Button(PlayTimeline) { text = "Play timeline" };
            var blend = new Slider("Blend seconds", 0f, 1f) { value = BlendSeconds };
            playing.style.color = Color.white;
            playing.style.whiteSpace = WhiteSpace.Normal;
            mode.style.color = new Color(0.78f, 0.9f, 1f);
            blend.labelElement.style.color = Color.white;
            blend.RegisterValueChangedCallback(change => BlendSeconds = change.newValue);
            var list = new ScrollView();
            list.style.flexGrow = 1;
            foreach (var choice in Choices)
            {
                var picked = choice;
                list.Add(new Button(() => Play(picked)) { text = choice.Name });
            }
            foreach (var element in new VisualElement[] { playing, mode, timeline, blend, list })
                panel.Add(element);
        }

        void Update()
        {
            if (!Ready())
                return;
            using var entities = characters.ToEntityArray(Unity.Collections.Allocator.Temp);
            if (entities.Length == 0)
                return;
            var clip = world.EntityManager.GetComponentData<TimelineClip>(entities[0]).Clip;
            playing.text = "Playing: " + NameOf(clip);
        }

        bool Ready()
        {
            if (world != null && world.IsCreated)
                return true;
            world = World.DefaultGameObjectInjectionWorld;
            if (world == null || !world.IsCreated)
                return false;
            characters = world.EntityManager.CreateEntityQuery(ComponentType.ReadWrite<TimelineClip>(), ComponentType.ReadOnly<ClipSwitcherTimeline>(), ComponentType.ReadWrite<TimelineRequest>());
            return true;
        }

        string NameOf(in AnimationClipRef clip)
        {
            foreach (var choice in Choices)
                if (choice.Clip.Is(clip))
                    return choice.Name;
            return clip.IsSet ? "?" : "-";
        }

        void Play(ClipChoice choice)
        {
            if (!Ready())
                return;
            var manager = world.EntityManager;
            using var entities = characters.ToEntityArray(Unity.Collections.Allocator.Temp);
            foreach (var entity in entities)
            {
                manager.GetBuffer<TimelineRequest>(entity).StopAll();
                var timeline = manager.GetComponentData<TimelineClip>(entity);
                timeline.Clip = choice.Clip;
                timeline.BlendSeconds = BlendSeconds;
                timeline.Loop = choice.Clip.Loops;
                timeline.Requests++;
                manager.SetComponentData(entity, timeline);
            }
            mode.text = "You drive the character";
        }

        void PlayTimeline()
        {
            if (!Ready())
                return;
            var manager = world.EntityManager;
            using var entities = characters.ToEntityArray(Unity.Collections.Allocator.Temp);
            foreach (var entity in entities)
            {
                var requests = manager.GetBuffer<TimelineRequest>(entity);
                requests.StopAll();
                requests.Start(manager.GetComponentData<ClipSwitcherTimeline>(entity).Timeline);
            }
            mode.text = "Timeline drives the character";
        }
    }
}
