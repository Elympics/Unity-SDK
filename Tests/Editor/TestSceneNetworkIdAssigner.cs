#nullable enable

using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Elympics.Editor.Tests
{
    [Category("Scene")]
    public class TestSceneNetworkIdAssigner
    {
        [Test]
        public void EveryAutoIdIsReassignedEvenWhenAnEarlierOneAlreadyMatches()
        {
            using var scene = new AdditiveTestScene();
            var behaviours = Enumerable.Range(0, 3).Select(i => scene.Create($"Object{i}").AddComponent<ElympicsBehaviour>()).ToArray();
            var first = NetworkIdConstants.PredefinedBehaviourCount;
            behaviours[0].NetworkId = first;
            behaviours[1].NetworkId = first;
            behaviours[2].NetworkId = ElympicsBehaviour.UndefinedNetworkId;

            SceneNetworkIdAssigner.ResetAllIds(scene.Scene);

            Assert.That(behaviours.Select(behaviour => behaviour.NetworkId), Is.EqualTo(new[] { first, first + 1, first + 2 }));
        }

        [Test]
        public void ReassignedIdsAreReportedUntilTheSceneIsSaved() => RunInSavedSceneWithUnassignedBehaviour((scene, _, _) =>
        {
            SceneNetworkIdAssigner.ResetAllIds(scene);

            Assert.That(ValidateNetworkIdCodes(scene), Is.EqualTo(new[] { ElympicsSceneValidator.NetworkIdsUnsaved }));
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);
            Assert.That(ValidateNetworkIdCodes(scene), Is.Empty);
        });

        [Test]
        public void OneSaveWritesTheAssignedIds() => RunInSavedSceneWithUnassignedBehaviour((scene, scenePath, behaviour) =>
        {
            Assert.That(EditorSceneManager.SaveScene(scene), Is.True);

            Assert.That(behaviour.NetworkId, Is.EqualTo(NetworkIdConstants.PredefinedBehaviourCount));
            Assert.That(scene.isDirty, Is.False);
            Assert.That(ValidateNetworkIdCodes(scene), Is.Empty);
            Assert.That(File.ReadAllText(scenePath), Does.Contain($"networkId: {NetworkIdConstants.PredefinedBehaviourCount}"));
        });

        private static void RunInSavedSceneWithUnassignedBehaviour(Action<Scene, string, ElympicsBehaviour> test)
        {
            var folder = "Assets/NetworkIdTest_" + Path.GetRandomFileName().Replace(".", "");
            var scenePath = $"{folder}/Saved.unity";
            _ = Directory.CreateDirectory(folder);
            var previousActive = SceneManager.GetActiveScene();
            Scene scene = default;
            try
            {
                File.WriteAllText(scenePath, "%YAML 1.1\n%TAG !u! tag:unity3d.com,2011:\n");
                AssetDatabase.ImportAsset(scenePath);
                scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
                var gameObject = new GameObject("Behaviour");
                SceneManager.MoveGameObjectToScene(gameObject, scene);
                var behaviour = gameObject.AddComponent<ElympicsBehaviour>();
                behaviour.NetworkId = ElympicsBehaviour.UndefinedNetworkId;
                _ = EditorSceneManager.MarkSceneDirty(scene);
                test(scene, scenePath, behaviour);
            }
            finally
            {
                if (previousActive.IsValid() && previousActive.isLoaded)
                    _ = SceneManager.SetActiveScene(previousActive);
                if (scene.IsValid())
                    _ = EditorSceneManager.CloseScene(scene, true);
                _ = AssetDatabase.DeleteAsset(folder);
            }
        }

        private static string[] ValidateNetworkIdCodes(Scene scene) =>
            ElympicsSceneValidator.Validate(scene, null, Array.Empty<string>()).Select(finding => finding.Code).Where(code => code.StartsWith("NETWORK_ID", StringComparison.Ordinal)).ToArray();
    }
}
