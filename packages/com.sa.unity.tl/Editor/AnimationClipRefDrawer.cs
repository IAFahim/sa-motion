using UnityEditor;
using UnityEngine;

namespace SA.Tl.Editor
{
    [CustomPropertyDrawer(typeof(AnimationClipRef))]
    public sealed class AnimationClipRefDrawer : PropertyDrawer
    {
        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            var current = AnimationClipRefs.ClipOf(Read(property));
            EditorGUI.BeginChangeCheck();
            var picked = (AnimationClip)EditorGUI.ObjectField(position, label, current, typeof(AnimationClip), false);
            if (!EditorGUI.EndChangeCheck())
                return;
            var blend = Sibling(property, nameof(PlayClip.BlendSeconds));
            if (current == null && picked != null && blend != null && blend.floatValue == 0f)
                blend.floatValue = AnimationClipRefs.FirstBlendSeconds;
            Write(property, AnimationClipRefs.Of(picked));
        }

        static SerializedProperty Sibling(SerializedProperty property, string name)
        {
            var path = property.propertyPath;
            var dot = path.LastIndexOf('.');
            return property.serializedObject.FindProperty(dot < 0 ? name : path.Substring(0, dot + 1) + name);
        }

        static AnimationClipRef Read(SerializedProperty property) => new AnimationClipRef
        {
            AssetX = property.FindPropertyRelative(nameof(AnimationClipRef.AssetX)).uintValue,
            AssetY = property.FindPropertyRelative(nameof(AnimationClipRef.AssetY)).uintValue,
            AssetZ = property.FindPropertyRelative(nameof(AnimationClipRef.AssetZ)).uintValue,
            AssetW = property.FindPropertyRelative(nameof(AnimationClipRef.AssetW)).uintValue,
            LocalId = property.FindPropertyRelative(nameof(AnimationClipRef.LocalId)).longValue,
            Loops = property.FindPropertyRelative(nameof(AnimationClipRef.Loops)).boolValue,
        };

        static void Write(SerializedProperty property, in AnimationClipRef value)
        {
            property.FindPropertyRelative(nameof(AnimationClipRef.AssetX)).uintValue = value.AssetX;
            property.FindPropertyRelative(nameof(AnimationClipRef.AssetY)).uintValue = value.AssetY;
            property.FindPropertyRelative(nameof(AnimationClipRef.AssetZ)).uintValue = value.AssetZ;
            property.FindPropertyRelative(nameof(AnimationClipRef.AssetW)).uintValue = value.AssetW;
            property.FindPropertyRelative(nameof(AnimationClipRef.LocalId)).longValue = value.LocalId;
            property.FindPropertyRelative(nameof(AnimationClipRef.Loops)).boolValue = value.Loops;
            property.serializedObject.ApplyModifiedProperties();
        }
    }
}
