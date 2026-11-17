using System;
using System.Collections;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Elympics.ElympicsSystems;
using Elympics.Replication;
using GameEngineCore;
using MessagePack;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Elympics.Tests
{
    [TestFixture]
    [Category("Core")]
    public class ServerHelloTests
    {
        private const int MaxPlayers = 2;
        private const string PlayerUserId = "00000000-046c-0000-0001-000012345678";
        private static readonly Hash128 ServerHash = new(1, 2, 3, 4);

        private GameObject _serverObject;
        private GameEngineAdapter _gameEngineAdapter;
        private List<(ElympicsServerHelloMessage Message, string UserId)> _reliableReplies;

        [SetUp]
        public void SetUp()
        {
            ElympicsWorld.Current = new ElympicsWorld(MaxPlayers);
            _serverObject = new GameObject("Elympics Server", typeof(ElympicsServer), typeof(ElympicsBehavioursManager), typeof(ElympicsFactory));
            var server = _serverObject.GetComponent<ElympicsServer>();
            var behavioursManager = _serverObject.GetComponent<ElympicsBehavioursManager>();
            behavioursManager.factory = _serverObject.GetComponent<ElympicsFactory>();
            var config = ScriptableObject.CreateInstance<ElympicsGameConfig>();
            config.maxPlayers = MaxPlayers;

            _gameEngineAdapter = new GameEngineAdapter(config);
            // Initialized before the server subscribes, so the server's match initialization doesn't run.
            _gameEngineAdapter.Initialize(new InitialMatchData
            {
                UserData = new[]
                {
                    new InitialMatchUserData { UserId = Guid.Parse("00000000-046c-0000-0000-000012345678") },
                    new InitialMatchUserData { UserId = Guid.Parse(PlayerUserId) },
                },
            });
            _reliableReplies = new List<(ElympicsServerHelloMessage, string)>();
            _gameEngineAdapter.InGameDataForPlayerOnReliableChannelGenerated += (data, userId) =>
                _reliableReplies.Add(((ElympicsServerHelloMessage)MessagePackSerializer.Deserialize<IFromServer>(data), userId));

            server.PrefabRegistry = CreateRegistry(ServerHash);
            server.InitializeInternal(config, _gameEngineAdapter, behavioursManager, new NullServerPlayerHandler(), null!, null!);
            behavioursManager.InitializeInternal(server, MaxPlayers);
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_serverObject);
            ElympicsBehavioursManager.ResetStatics();
        }

        [UnityTest]
        public IEnumerator MatchingHelloIsAnsweredWithoutError()
        {
            ReceiveClientHello(ServerHash.ToString());

            yield return WaitForReply();

            Assert.That(_reliableReplies, Has.Count.EqualTo(1));
            Assert.That(_reliableReplies[0].Message.PrefabRegistryHash, Is.EqualTo(ServerHash.ToString()));
            Assert.That(_reliableReplies[0].UserId, Is.EqualTo(PlayerUserId));
            LogAssert.NoUnexpectedReceived();
        }

        [UnityTest]
        public IEnumerator MismatchedHelloLogsAnErrorAndIsStillAnswered()
        {
            ReceiveClientHello(new Hash128(5, 6, 7, 8).ToString());

            yield return WaitForReply();

            LogAssert.Expect(LogType.Error, new Regex("prefab registry of player 1 .* differs from the server's.*Fix:"));
            Assert.That(_reliableReplies, Has.Count.EqualTo(1));
            Assert.That(_reliableReplies[0].Message.PrefabRegistryHash, Is.EqualTo(ServerHash.ToString()));
        }

        [UnityTest]
        public IEnumerator RepeatedHelloIsAnsweredOncePerConnection()
        {
            ReceiveClientHello(ServerHash.ToString());
            ReceiveClientHello(ServerHash.ToString());

            yield return WaitForReply();
            yield return null;

            Assert.That(_reliableReplies, Has.Count.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator HelloAfterARejoinWithoutDisconnectIsAnsweredAgain()
        {
            _gameEngineAdapter.OnPlayerConnected(PlayerUserId);
            ReceiveClientHello(ServerHash.ToString());
            yield return WaitForReply();

            _gameEngineAdapter.OnPlayerConnected(PlayerUserId);
            ReceiveClientHello(ServerHash.ToString());
            yield return WaitForReply(2);

            Assert.That(_reliableReplies, Has.Count.EqualTo(2));
        }

        [UnityTest]
        public IEnumerator InvalidHashIsNotEchoedToTheLog()
        {
            ReceiveClientHello("<invalid>\nhash");

            yield return WaitForReply();

            LogAssert.Expect(LogType.Error, new Regex(@"prefab registry of player 1 \(an invalid hash\) differs"));
        }

        private void ReceiveClientHello(string hash) =>
            _gameEngineAdapter.OnInGameDataFromPlayerReliableReceived(
                MessagePackSerializer.Serialize<IToServer>(new ElympicsClientHelloMessage { PrefabRegistryHash = hash }), PlayerUserId);

        /// <summary>The server handles the hello on the main thread loop.</summary>
        private IEnumerator WaitForReply(int replyCount = 1)
        {
            for (var frame = 0; frame < 10 && _reliableReplies.Count < replyCount; frame++)
                yield return null;
        }

        private static ElympicsPrefabRegistry CreateRegistry(Hash128 hash)
        {
            var registry = ScriptableObject.CreateInstance<ElympicsPrefabRegistry>();
            registry.SetContents(Array.Empty<ElympicsPrefabRegistry.Entry>(), hash, 1);
            return registry;
        }
    }
}
