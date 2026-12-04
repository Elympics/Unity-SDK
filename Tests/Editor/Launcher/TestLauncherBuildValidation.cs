using System.Collections.Generic;
using System.IO;
using System.Linq;
using Elympics.Editor.Launcher;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Elympics.Editor.Tests
{
    [Category("Launcher")]
    public class TestLauncherBuildValidation
    {
        private const string Boot = "Assets/Boot.unity";
        private const string GameplayA = "Assets/A.unity";
        private const string GameplayB = "Assets/B.unity";

        private ElympicsConfig _config;
        private readonly List<Object> _created = new();

        [SetUp]
        public void SetUp()
        {
            _config = Create<ElympicsConfig>();
            _config.bootScene = Boot;
            AddGame("A", GameplayA);
            AddGame("B", GameplayB);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var created in _created)
                Object.DestroyImmediate(created);
            _created.Clear();
        }

        private T Create<T>() where T : ScriptableObject
        {
            var instance = ScriptableObject.CreateInstance<T>();
            _created.Add(instance);
            return instance;
        }

        private void AddGame(string name, string scene)
        {
            var game = Create<ElympicsGameConfig>();
            game.gameName = name;
            game.gameplayScene = scene;
            _config.availableGames.Add(game);
        }

        private List<string> GetProblems(params string[] buildScenes) =>
            ElympicsLauncherBuildValidation.FindProblems(_config, buildScenes);

        private static void AssertOneProblem(List<string> problems, string fragment) =>
            Assert.That(problems.Count(problem => problem.Contains(fragment)), Is.EqualTo(1), string.Join("\n", problems));

        [Test]
        public void ValidConfigurationHasNoProblems() =>
            Assert.That(GetProblems(Boot, GameplayA, GameplayB), Is.Empty);

        [Test]
        public void NullGameEntriesAreIgnored()
        {
            _config.availableGames.Add(null);
            Assert.That(GetProblems(Boot, GameplayA, GameplayB), Is.Empty);
        }

        [Test]
        public void MissingBootSceneIsAWarningNotAProblem()
        {
            _config.bootScene = "";
            Assert.That(GetProblems(GameplayA, GameplayB), Is.Empty);
            var warnings = ElympicsLauncherBuildValidation.FindWarnings(_config);
            Assert.That(warnings, Has.Count.EqualTo(1));
            Assert.That(warnings[0], Does.Contain("no boot scene"));
        }

        [Test]
        public void ValidBootSceneHasNoWarnings() =>
            Assert.That(ElympicsLauncherBuildValidation.FindWarnings(_config), Is.Empty);

        [TestCase(InsecureHttpOption.NotAllowed, false)]
        [TestCase(InsecureHttpOption.NotAllowed, true)]
        [TestCase(InsecureHttpOption.DevelopmentOnly, false)]
        public void RemoteServerIpOverRefusedHttpIsAWarningWithTheFix(InsecureHttpOption option, bool developmentBuild) =>
            Assert.That(ElympicsLauncherBuildValidation.FindInsecureHttpWarning("A", "192.168.1.5", option, developmentBuild),
                Does.Contain("192.168.1.5").And.Contain("Allow downloads over HTTP").And.Contain("Fix:"));

        [TestCase("192.168.1.5", InsecureHttpOption.AlwaysAllowed, false)]
        [TestCase("192.168.1.5", InsecureHttpOption.DevelopmentOnly, true)]
        [TestCase("127.0.0.1", InsecureHttpOption.NotAllowed, false)]
        [TestCase("0.0.0.0", InsecureHttpOption.NotAllowed, false)]
        public void AllowedHttpOrLocalServerIpHasNoHttpWarning(string serverIp, InsecureHttpOption option, bool developmentBuild) =>
            Assert.That(ElympicsLauncherBuildValidation.FindInsecureHttpWarning("A", serverIp, option, developmentBuild), Is.Null);

        [Test]
        public void BootSceneNotInBuildIsReportedWithOptOut()
        {
            var problems = GetProblems(GameplayA, GameplayB);
            AssertOneProblem(problems, Boot + " is not enabled");
            Assert.That(problems.Single(), Does.Contain("clear"));
        }

        [Test]
        public void GameplaySceneNotInBuildIsReportedPerGame()
        {
            var problems = GetProblems(Boot);
            Assert.That(problems, Has.Count.EqualTo(2));
            AssertOneProblem(problems, GameplayA);
            AssertOneProblem(problems, GameplayB);
        }

        [Test]
        public void GameWithoutGameplaySceneIsReported()
        {
            AddGame("C", "");
            AssertOneProblem(GetProblems(Boot, GameplayA, GameplayB), "C has no gameplay scene");
        }

        [Test]
        public void BootSceneThatIsAlsoAGameplaySceneIsReported()
        {
            _config.bootScene = GameplayA;
            AssertOneProblem(GetProblems(GameplayA, GameplayB), "must be a separate scene");
        }

        [Test]
        public void ScenesToAddAreTheExistingOnesMissingFromTheBuildBootFirst()
        {
            AddGame("C", GameplayA);
            var scenes = ElympicsLauncherBuildValidation.FindScenesToAdd(_config, new[] { GameplayB }, path => path != "Assets/Missing.unity");
            Assert.That(scenes, Is.EqualTo(new[] { Boot, GameplayA }));

            AddGame("D", "Assets/Missing.unity");
            Assert.That(ElympicsLauncherBuildValidation.FindScenesToAdd(_config, new[] { Boot, GameplayA, GameplayB }, path => path != "Assets/Missing.unity"), Is.Empty);
        }

        [Test]
        public void AddSceneEnablesAnExistingEntryInPlace()
        {
            var scenes = new[] { new EditorBuildSettingsScene(GameplayA, true), new EditorBuildSettingsScene(Boot, false) };
            var result = ElympicsLauncherBuildValidation.AddScene(scenes, Boot, asFirst: true);
            Assert.That(result.Select(scene => (scene.path, scene.enabled)), Is.EqualTo(new[] { (GameplayA, true), (Boot, true) }));
        }

        [Test]
        public void AddSceneInsertsTheBootSceneFirstAndAppendsOthers()
        {
            var scenes = new[] { new EditorBuildSettingsScene(GameplayA, true) };
            var result = ElympicsLauncherBuildValidation.AddScene(scenes, Boot, asFirst: true);
            result = ElympicsLauncherBuildValidation.AddScene(result, GameplayB, asFirst: false);
            Assert.That(result.Select(scene => scene.path), Is.EqualTo(new[] { Boot, GameplayA, GameplayB }));
            Assert.That(result.All(scene => scene.enabled));
        }

        [Test]
        public void RefreshBootSceneFollowsAMovedSceneAsset()
        {
            var folder = "Assets/BootSceneTest_" + Path.GetRandomFileName().Replace(".", "");
            _ = Directory.CreateDirectory(folder);
            try
            {
                var oldPath = $"{folder}/Old.unity";
                File.WriteAllText(oldPath, "%YAML 1.1\n%TAG !u! tag:unity3d.com,2011:\n");
                AssetDatabase.ImportAsset(oldPath);
                _config.bootSceneAsset = AssetDatabase.LoadAssetAtPath<SceneAsset>(oldPath);
                Assert.That(_config.bootSceneAsset, Is.Not.Null);
                _config.bootScene = oldPath;

                var newPath = $"{folder}/New.unity";
                Assert.That(AssetDatabase.MoveAsset(oldPath, newPath), Is.Empty);
                _config.RefreshBootScene();

                Assert.That(_config.BootScene, Is.EqualTo(newPath));
            }
            finally
            {
                _ = AssetDatabase.DeleteAsset(folder);
            }
        }

        [Test]
        public void RefreshBootSceneKeepsThePathWithoutASceneAsset()
        {
            _config.RefreshBootScene();
            Assert.That(_config.BootScene, Is.EqualTo(Boot));
        }
    }
}
