using System;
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
        const string ScratchKey = "SA.Reactions.Samples.GetUp.ScratchFolder";
        const string SceneName = "/ReactionsDemoUAL.unity";

        internal static string CreateScratch()
        {
            var guid = AssetDatabase.CreateFolder("Assets", "_SAReactionsDemoTest-" + Guid.NewGuid().ToString("N"));
            return string.IsNullOrEmpty(guid) ? throw new InvalidOperationException("Could not create the demo test folder.") : guid;
        }

        internal static void DeleteScratch(string guid)
        {
            if (string.IsNullOrEmpty(guid))
                return;
            var path = AssetDatabase.GUIDToAssetPath(guid);
            if (AssetDatabase.IsValidFolder(path))
                AssetDatabase.DeleteAsset(path);
        }

        public void Setup()
        {
            var cached = SessionState.GetString(ScratchKey, "");
            if (!string.IsNullOrEmpty(cached) && AssetDatabase.LoadAssetAtPath<SceneAsset>(AssetDatabase.GUIDToAssetPath(cached) + SceneName) != null)
                return;

            var bootstrap = EditorSceneManager.GetActiveScene().path;
            var guid = CreateScratch();
            SessionState.SetString(ScratchKey, guid);
            try
            {
                try
                {
                    var result = ReactionsDemoBuilder.BuildUal(AssetDatabase.GUIDToAssetPath(guid) + "/");
                    if (!result.StartsWith("built ", StringComparison.Ordinal))
                        throw new InvalidOperationException("SA: PlayMode setup failed: " + result);
                    AssetDatabase.SaveAssets();
                    AssetDatabase.Refresh();
                }
                finally
                {
                    if (!string.IsNullOrEmpty(bootstrap))
                        EditorSceneManager.OpenScene(bootstrap, OpenSceneMode.Single);
                }
            }
            catch
            {
                Cleanup();
                throw;
            }
        }

        public void Cleanup()
        {
            var guid = SessionState.GetString(ScratchKey, "");
            SessionState.EraseString(ScratchKey);
            DeleteScratch(guid);
        }
    }

    public class ReactionsDemoBuilderEditModeTests
    {
        [Test]
        public void BuildUalWiresLayToIdleAndIdleLoopOnNewAndExistingPrefabs()
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>("Packages/com.humanoid.clips/Models/UAL1_Standard.fbx");
            if (model == null)
                Assert.Ignore("Humanoid Clips package is not installed.");
            var previous = EditorSceneManager.GetActiveScene().path;
            var guid = ReactionsDemoUalTestSetup.CreateScratch();
            var folder = AssetDatabase.GUIDToAssetPath(guid);
            try
            {
                var built = ReactionsDemoBuilder.BuildUal(folder + "/");
                Assert.AreEqual("built " + folder + "/ReactionsDemoUAL.unity", built);
                var prefabPath = folder + "/UAL Ragdoll.prefab";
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

                var rebuilt = ReactionsDemoBuilder.BuildUal(folder + "/");
                Assert.AreEqual("built " + folder + "/ReactionsDemoUAL.unity", rebuilt);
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
                ReactionsDemoUalTestSetup.DeleteScratch(guid);
            }
        }
    }
}
