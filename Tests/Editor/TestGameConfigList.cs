#nullable enable

using System.IO;
using System.Linq;
using Elympics.Editor.Config;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Elympics.Editor.Tests
{
    public class TestGameConfigList
    {
        private ElympicsConfig _config = null!;
        private string _folder = null!;

        [SetUp]
        public void SetUp()
        {
            _config = ScriptableObject.CreateInstance<ElympicsConfig>();
            _folder = "Assets/GameConfigListTest_" + Path.GetRandomFileName().Replace(".", "");
            _ = Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_config);
            _ = AssetDatabase.DeleteAsset(_folder);
        }

        [Test]
        public void MakeActiveMovesTheGameToTheFront()
        {
            var games = CreateGames(3);
            _config.availableGames.AddRange(games);

            GameConfigList.MakeActive(_config, 2);

            Assert.That(_config.availableGames, Is.EqualTo(new[] { games[2], games[0], games[1] }));
            Assert.That(_config.GetCurrentGameConfig(), Is.SameAs(games[2]));
        }

        [Test]
        public void MakeActiveOnTheActiveGameChangesNothing()
        {
            var games = CreateGames(2);
            _config.availableGames.AddRange(games);

            GameConfigList.MakeActive(_config, 0);

            Assert.That(_config.availableGames, Is.EqualTo(games));
        }

        [Test]
        public void RemoveTakesTheGameOutOfTheListAndKeepsItsAsset()
        {
            var games = CreateGames(3);
            _config.availableGames.AddRange(games);

            GameConfigList.Remove(_config, games[1]);

            Assert.That(_config.availableGames, Is.EqualTo(new[] { games[0], games[2] }));
            Assert.That(AssetDatabase.LoadAssetAtPath<ElympicsGameConfig>($"{_folder}/Game1.asset"), Is.SameAs(games[1]));
        }

        [Test]
        public void RemovingTheActiveGameMakesTheNextOneActive()
        {
            var games = CreateGames(2);
            _config.availableGames.AddRange(games);

            GameConfigList.Remove(_config, games[0]);

            Assert.That(_config.GetCurrentGameConfig(), Is.SameAs(games[1]));
        }

        [Test]
        public void CreateGameConfigWritesTheAssetAndAppendsIt()
        {
            var existing = CreateGames(1)[0];
            _config.availableGames.Add(existing);

            var created = GameConfigList.CreateGameConfig(_config, $"{_folder}/Created.asset");

            Assert.That(AssetDatabase.LoadAssetAtPath<ElympicsGameConfig>($"{_folder}/Created.asset"), Is.SameAs(created));
            Assert.That(_config.availableGames, Is.EqualTo(new[] { existing, created }));
            Assert.That(_config.GetCurrentGameConfig(), Is.SameAs(existing));
        }

        [Test]
        public void ImportAppendsOnlyGamesNotInTheListYet()
        {
            var games = CreateGames(3);
            _config.availableGames.Add(games[1]);

            var added = GameConfigList.Import(_config, new ElympicsGameConfig?[] { games[0], games[1], null, games[2] });

            Assert.That(added, Is.EqualTo(2));
            Assert.That(_config.availableGames, Is.EquivalentTo(games));
            Assert.That(_config.availableGames.Count, Is.EqualTo(3));
        }

        [Test]
        public void ImportOfNothingAddsNothing()
        {
            Assert.That(GameConfigList.Import(_config, Enumerable.Empty<ElympicsGameConfig?>()), Is.EqualTo(0));
            Assert.That(_config.availableGames, Is.Empty);
        }

        private ElympicsGameConfig[] CreateGames(int count) => Enumerable.Range(0, count)
            .Select(i =>
            {
                var game = ScriptableObject.CreateInstance<ElympicsGameConfig>();
                AssetDatabase.CreateAsset(game, $"{_folder}/Game{i}.asset");
                return game;
            })
            .ToArray();
    }
}
