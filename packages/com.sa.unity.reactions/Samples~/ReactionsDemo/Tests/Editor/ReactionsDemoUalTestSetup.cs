using System;
using System.IO;
using NUnit.Framework;
using SA.Reactions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;

namespace SA.Reactions.Samples.Tests.Editor
{
    public class ReactionsDemoUalTestSetup : IPrebuildSetup, IPostBuildCleanup
    {
        const string ScratchRoot = "Assets/_Scratch";
        const string ScratchFolder = "Assets/_Scratch/ReactionsDemoUAL";
        public const string ScenePath = ScratchFolder + "/ReactionsDemoUAL.unity";

        public void Setup()
        {
            var bootstrap = EditorSceneManager.GetActiveScene().path;
            if (AssetDatabase.IsValidFolder(ScratchFolder))
                AssetDatabase.DeleteAsset(ScratchFolder);
            var result = ReactionsDemoBuilder.BuildUal(ScratchFolder + "/");
            if (!result.StartsWith("built ", StringComparison.Ordinal))
                Debug.LogError("SA: PlayMode setup failed: " + result);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            if (!string.IsNullOrEmpty(bootstrap))
                EditorSceneManager.OpenScene(bootstrap, OpenSceneMode.Single);
        }

        public void Cleanup()
        {
            if (AssetDatabase.IsValidFolder(ScratchFolder))
                AssetDatabase.DeleteAsset(ScratchFolder);
            if (AssetDatabase.IsValidFolder(ScratchRoot) && Directory.GetFileSystemEntries(ScratchRoot).Length == 0)
                AssetDatabase.DeleteAsset(ScratchRoot);
            AssetDatabase.Refresh();
        }
    }

    public class ReactionsDemoBuilderEditModeTests
    {
        const string ScratchRoot = "Assets/_Scratch";
        const string TestFolder = "Assets/_Scratch/ReactionsDemoBuilderTest";

        [Test]
        public void BuildUalWiresLayToIdleAndIdleLoopOnNewAndExistingPrefabs()
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>("Packages/com.humanoid.clips/Models/UAL1_Standard.fbx");
            if (model == null)
                Assert.Ignore("Humanoid Clips package is not installed.");
            var previous = EditorSceneManager.GetActiveScene().path;
            if (AssetDatabase.IsValidFolder(TestFolder))
                AssetDatabase.DeleteAsset(TestFolder);
            try
            {
                var built = ReactionsDemoBuilder.BuildUal(TestFolder + "/");
                Assert.AreEqual("built " + TestFolder + "/ReactionsDemoUAL.unity", built);
                var prefabPath = TestFolder + "/UAL Ragdoll.prefab";
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                Assert.IsNotNull(prefab);
                var ragdoll = prefab.GetComponent<RagdollAuthoring>();
                Assert.IsNotNull(ragdoll);
                Assert.IsNotNull(ragdoll.GetUpFromBack);
                Assert.AreEqual("LayToIdle", ragdoll.GetUpFromBack.name);
                Assert.IsFalse(ragdoll.GetUpFromBack.isLooping);
                Assert.IsNotNull(ragdoll.StandAfterGetUp);
                Assert.AreEqual("Idle_Loop", ragdoll.StandAfterGetUp.name);
                Assert.IsTrue(ragdoll.StandAfterGetUp.isLooping);

                var contents = PrefabUtility.LoadPrefabContents(prefabPath);
                try
                {
                    var edit = contents.GetComponent<RagdollAuthoring>();
                    edit.GetUpFromBack = null;
                    edit.StandAfterGetUp = null;
                    PrefabUtility.SaveAsPrefabAsset(contents, prefabPath);
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(contents);
                }

                var rebuilt = ReactionsDemoBuilder.BuildUal(TestFolder + "/");
                Assert.AreEqual("built " + TestFolder + "/ReactionsDemoUAL.unity", rebuilt);
                var upgraded = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath).GetComponent<RagdollAuthoring>();
                Assert.IsNotNull(upgraded.GetUpFromBack);
                Assert.AreEqual("LayToIdle", upgraded.GetUpFromBack.name);
                Assert.IsNotNull(upgraded.StandAfterGetUp);
                Assert.AreEqual("Idle_Loop", upgraded.StandAfterGetUp.name);
            }
            finally
            {
                if (!string.IsNullOrEmpty(previous))
                    EditorSceneManager.OpenScene(previous, OpenSceneMode.Single);
                else
                    EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
                if (AssetDatabase.IsValidFolder(TestFolder))
                    AssetDatabase.DeleteAsset(TestFolder);
                if (AssetDatabase.IsValidFolder(ScratchRoot) && Directory.GetFileSystemEntries(ScratchRoot).Length == 0)
                    AssetDatabase.DeleteAsset(ScratchRoot);
                AssetDatabase.Refresh();
            }
        }
    }
}
