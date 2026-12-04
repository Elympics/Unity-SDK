#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Net;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Elympics.Tests
{
    [Category("HalfRemote")]
    public class TestHalfRemoteSettings
    {
        private ElympicsGameConfig _config = null!;

        [SetUp]
        public void SetUp()
        {
            _config = ScriptableObject.CreateInstance<ElympicsGameConfig>();
            _config.maxPlayers = 4;
            for (var i = 0; i < 3; i++)
                _config.TestPlayers.Add(new ElympicsGameConfig.InitialUserData());
            _config.TestMatchData.queueName = "config-queue";
            _config.TestMatchData.regionName = "config-region";
        }

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_config);

        #region Client

        [Test]
        public void EmptyClientDataResolvesToConfig()
        {
            var settings = HalfRemoteClientSettings.Resolve(new HalfRemoteClientLaunchData(), _config);

            Assert.That(settings.ServerUrl, Is.EqualTo(new Uri($"http://{_config.IpForHalfRemoteMode}:{_config.PortForHalfRemoteMode}/")));
            Assert.That(settings.PlayerIndex, Is.EqualTo(_config.PlayerIndexForHalfRemoteMode));
            Assert.That(settings.QueueName, Is.EqualTo("config-queue"));
            Assert.That(settings.RegionName, Is.EqualTo("config-region"));
            Assert.That(settings.GameEngineData, Is.Null);
            Assert.That(settings.MatchmakerData, Is.Null);
        }

        [Test]
        public void NullClientDataResolvesLikeEmpty()
        {
            var fromNull = HalfRemoteClientSettings.Resolve(null, _config);
            var fromEmpty = HalfRemoteClientSettings.Resolve(new HalfRemoteClientLaunchData(), _config);

            Assert.That(fromNull.ServerUrl, Is.EqualTo(fromEmpty.ServerUrl));
            Assert.That(fromNull.PlayerIndex, Is.EqualTo(fromEmpty.PlayerIndex));
        }

        [Test]
        public void ClientDataOverridesConfig()
        {
            var data = new HalfRemoteClientLaunchData("10.1.2.3:4567", playerIndex: 2, regionName: "r", queueName: "q",
                gameEngineData: new byte[] { 7 }, matchmakerData: new[] { 1.5f });

            var settings = HalfRemoteClientSettings.Resolve(data, _config);

            Assert.That(settings.ServerUrl, Is.EqualTo(new Uri("http://10.1.2.3:4567/")));
            Assert.That(settings.PlayerIndex, Is.EqualTo(2));
            Assert.That(settings.QueueName, Is.EqualTo("q"));
            Assert.That(settings.RegionName, Is.EqualTo("r"));
            Assert.That(settings.GameEngineData, Is.EqualTo(new byte[] { 7 }));
            Assert.That(settings.MatchmakerData, Is.EqualTo(new[] { 1.5f }));
        }

        [Test]
        public void ClientGivenEveryInterfaceAddressConnectsToLoopback()
        {
            var settings = HalfRemoteClientSettings.Resolve(new HalfRemoteClientLaunchData("0.0.0.0:9200"), _config);

            Assert.That(settings.ServerUrl, Is.EqualTo(new Uri("http://127.0.0.1:9200/")));
        }

        [TestCase("https://dev.example")]
        [TestCase("https://dev.example:8443/signaling")]
        [TestCase("http://192.168.1.5:9101")]
        [TestCase("https://localhost:8443/")]
        public void ClientUrlAddressIsTheSignalingUrl(string address)
        {
            var settings = HalfRemoteClientSettings.Resolve(new HalfRemoteClientLaunchData(address), null, _config);

            Assert.That(settings.ServerUrl, Is.EqualTo(new Uri(address)));
        }

        [TestCase("http://0.0.0.0:9101/signaling")]
        [TestCase("http://localhost:9101/signaling")]
        [TestCase("http://LocalHost:9101/signaling")]
        public void ClientUrlToAnyAddressOrLocalhostConnectsToLoopback(string address)
        {
            var settings = HalfRemoteClientSettings.Resolve(new HalfRemoteClientLaunchData(address), null, _config);

            Assert.That(settings.ServerUrl, Is.EqualTo(new Uri("http://127.0.0.1:9101/signaling")));
        }

        [Test]
        public void ClientUrlToLocalhostKeepsTheDefaultPort()
        {
            var settings = HalfRemoteClientSettings.Resolve(new HalfRemoteClientLaunchData("http://localhost"), null, _config);

            Assert.That(settings.ServerUrl, Is.EqualTo(new Uri("http://127.0.0.1/")));
        }

        [TestCase("localhost:9101")]
        [TestCase("dev.example")]
        [TestCase("ftp://dev.example")]
        [TestCase("https://user:secret@dev.example")]
        [TestCase("https://dev.example/?key=value")]
        [TestCase("https://dev.example/#fragment")]
        public void InvalidClientAddressThrows(string address) =>
            Assert.Throws<ElympicsException>(() => HalfRemoteClientSettings.Resolve(new HalfRemoteClientLaunchData(address), null, _config));

        [Test]
        public void ClientAddressBeatsUrlParameter()
        {
            var settings = HalfRemoteClientSettings.Resolve(new HalfRemoteClientLaunchData("10.1.2.3:4567"), new Uri("https://parameter.example"), _config);

            Assert.That(settings.ServerUrl, Is.EqualTo(new Uri("http://10.1.2.3:4567/")));
        }

        [Test]
        public void UrlParameterBeatsConfig()
        {
            var settings = HalfRemoteClientSettings.Resolve(null, new Uri("https://parameter.example/signaling"), _config);

            Assert.That(settings.ServerUrl, Is.EqualTo(new Uri("https://parameter.example/signaling")));
        }

        [Test]
        public void ClientFromUrlParameterUsesIt()
        {
            var envVariables = new Dictionary<string, string> { ["ELYMPICS_HALF_REMOTE_URL"] = "https://dev.example:8443" };
            try
            {
                Assert.IsTrue(ApplicationParameters.Parameters.Initialize(envVariables, Array.Empty<string>(), new NameValueCollection(), new NameValueCollection()));

                var settings = HalfRemoteClientSettings.Resolve(null, _config);

                Assert.That(settings.ServerUrl, Is.EqualTo(new Uri("https://dev.example:8443/")));
            }
            finally
            {
                _ = ApplicationParameters.InitializeParameters();
            }
        }

        [TestCase("https://dev.example", "https://dev.example/v2")]
        [TestCase("https://dev.example/signaling/", "https://dev.example/signaling/v2")]
        public void SignalingPathKeepsTheUrlPath(string url, string expected) =>
            Assert.That(new Uri(url).AppendPathSegments("v2"), Is.EqualTo(new Uri(expected)));

        [Test]
        public void ClientFromEveryInterfaceParameterConnectsToLoopback()
        {
            var envVariables = new Dictionary<string, string> { ["ELYMPICS_HALF_REMOTE_IP"] = "0.0.0.0" };
            try
            {
                Assert.IsTrue(ApplicationParameters.Parameters.Initialize(envVariables, Array.Empty<string>(), new NameValueCollection(), new NameValueCollection()));

                var settings = HalfRemoteClientSettings.Resolve(null, _config);

                Assert.That(settings.ServerUrl.Host, Is.EqualTo(IPAddress.Loopback.ToString()));
            }
            finally
            {
                _ = ApplicationParameters.InitializeParameters();
            }
        }

        #endregion

        #region Server

        [Test]
        public void EmptyServerDataListensOnConfigEndpoint()
        {
            var settings = HalfRemoteServerSettings.Resolve(new HalfRemoteServerLaunchData(), _config);
            var address = IPAddress.Parse(_config.IpForHalfRemoteMode);

            Assert.That(settings.WebEndPoint, Is.EqualTo(new IPEndPoint(address, _config.PortForHalfRemoteMode)));
            Assert.That(settings.PlayerCount, Is.EqualTo(3));
        }

        [Test]
        public void EmptyServerDataListensOnTheHalfRemoteParameters()
        {
            var envVariables = new Dictionary<string, string>
            {
                ["ELYMPICS_HALF_REMOTE_IP"] = "0.0.0.0",
                ["ELYMPICS_HALF_REMOTE_PORT"] = "9200",
            };
            try
            {
                Assert.IsTrue(ApplicationParameters.Parameters.Initialize(envVariables, Array.Empty<string>(), new NameValueCollection(), new NameValueCollection()));

                var settings = HalfRemoteServerSettings.Resolve(new HalfRemoteServerLaunchData(), _config);

                Assert.That(settings.WebEndPoint, Is.EqualTo(new IPEndPoint(IPAddress.Any, 9200)));
            }
            finally
            {
                _ = ApplicationParameters.InitializeParameters();
            }
        }

        [Test]
        public void ServerDataOverridesConfig()
        {
            var data = new HalfRemoteServerLaunchData("0.0.0.0", 9002, 2);

            var settings = HalfRemoteServerSettings.Resolve(data, _config);

            Assert.That(settings.WebEndPoint, Is.EqualTo(new IPEndPoint(IPAddress.Any, 9002)));
            Assert.That(settings.PlayerCount, Is.EqualTo(2));
        }

        [TestCase("::1")]
        [TestCase("127.1")]
        [TestCase("1")]
        public void NonDottedQuadServerHostnameIsInvalidPayload(string hostname)
        {
            var data = new HalfRemoteServerLaunchData(hostname);

            Assert.That(data.TryValidate(_config, ElympicsLaunchPlatform.Unrestricted, out var failure), Is.False);
            Assert.That(failure!.Code, Is.EqualTo(ElympicsLaunchErrorCode.InvalidPayload));
            Assert.That(failure.message, Does.Contain("IPv4"));
        }

        [TestCase(true, "::1")]
        [TestCase(false, "::1")]
        [TestCase(true, "localhost")]
        [TestCase(false, "localhost")]
        public void NonIPv4ConfigIpThrows(bool server, string ip)
        {
            JsonUtility.FromJsonOverwrite($"{{\"ipForHalfRemoteMode\":\"{ip}\"}}", _config);

            TestDelegate resolve = server
                ? () => HalfRemoteServerSettings.Resolve(null, _config)
                : () => HalfRemoteClientSettings.Resolve(null, _config);

            Assert.That(Assert.Throws<ElympicsException>(resolve).Message, Does.Contain("IPv4"));
        }

        [Test]
        public void MaxPlayersAboveTestPlayersUsesAllTestPlayers() =>
            Assert.That(HalfRemoteServerSettings.Resolve(new HalfRemoteServerLaunchData(maxPlayers: 4), _config).PlayerCount, Is.EqualTo(3));

        #endregion

        #region Custom matchmaking data

        private static readonly Dictionary<string, string> LaunchSeed = new() { [":pub:seed"] = "42" };

        private void AddConfigSeed()
        {
            _config.TestMatchData.customMatchmakingData.Add(new ElympicsGameConfig.CustomData { key = ":pub:seed", value = "7" });
            _config.TestMatchData.customMatchmakingData.Add(new ElympicsGameConfig.CustomData { key = "mode", value = "slow" });
        }

        [Test]
        public void CustomDataDefaultsToConfig()
        {
            AddConfigSeed();

            var resolved = HalfRemoteCustomData.Resolve(null, fromParameter: null, _config);

            Assert.That(resolved, Is.EquivalentTo(new Dictionary<string, string> { [":pub:seed"] = "7", ["mode"] = "slow" }));
        }

        [Test]
        public void DuplicateConfigCustomDataKeyIsNamed()
        {
            AddConfigSeed();
            _config.TestMatchData.customMatchmakingData.Add(new ElympicsGameConfig.CustomData { key = "mode", value = "fast" });

            var exception = Assert.Throws<InvalidOperationException>(() => HalfRemoteCustomData.Resolve(null, null, _config));
            Assert.That(exception.Message, Does.Contain("'mode'").And.Contain("Fix: "));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void SettingsWithoutLaunchDataFallBackToConfigCustomData(bool server)
        {
            AddConfigSeed();

            var resolved = server
                ? HalfRemoteServerSettings.Resolve(new HalfRemoteServerLaunchData(), _config).CustomMatchmakingData
                : HalfRemoteClientSettings.Resolve(new HalfRemoteClientLaunchData(), _config).CustomMatchmakingData;

            Assert.That(resolved, Is.EquivalentTo(new Dictionary<string, string> { [":pub:seed"] = "7", ["mode"] = "slow" }));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void LaunchDataOverridesConfig(bool server)
        {
            AddConfigSeed();

            var resolved = server
                ? HalfRemoteServerSettings.Resolve(new HalfRemoteServerLaunchData(customMatchmakingData: LaunchSeed), _config).CustomMatchmakingData
                : HalfRemoteClientSettings.Resolve(new HalfRemoteClientLaunchData(customMatchmakingData: LaunchSeed), _config).CustomMatchmakingData;

            Assert.That(resolved, Is.EquivalentTo(LaunchSeed));
        }

        [Test]
        public void ExplicitEmptyDataOverridesConfig()
        {
            AddConfigSeed();

            var settings = HalfRemoteServerSettings.Resolve(new HalfRemoteServerLaunchData(customMatchmakingData: new Dictionary<string, string>()), _config);

            Assert.That(settings.CustomMatchmakingData, Is.Empty);
        }

        [TestCase("42", 42u)]
        [TestCase("abc", null)]
        public void SeedIsReadOnlyWhenNumeric(string seed, uint? expectedSeed)
        {
            var data = new Dictionary<string, string> { [":pub:seed"] = seed };

            var settings = HalfRemoteServerSettings.Resolve(new HalfRemoteServerLaunchData(customMatchmakingData: data), _config);

            Assert.That(settings.CustomMatchmakingData, Is.EquivalentTo(data));
            Assert.That(new InitialMatchPlayerDatasGuid(Array.Empty<InitialMatchPlayerDataGuid>()) { CustomMatchmakingData = settings.CustomMatchmakingData }.Seed, Is.EqualTo(expectedSeed));
        }

        [Test]
        public void LaunchDataCopiesTheDictionary()
        {
            var data = new Dictionary<string, string> { [":pub:seed"] = "42" };
            var launchData = new HalfRemoteClientLaunchData(customMatchmakingData: data);

            data[":pub:seed"] = "43";
            data["mode"] = "fast";

            Assert.That(launchData.CustomMatchmakingData, Is.EquivalentTo(LaunchSeed));
        }

        [Test]
        public void ResolveOrderIsLaunchDataThenParameterThenConfig()
        {
            AddConfigSeed();
            var fromParameter = new Dictionary<string, string> { [":pub:seed"] = "5" };

            Assert.That(HalfRemoteCustomData.Resolve(LaunchSeed, fromParameter, _config), Is.EquivalentTo(LaunchSeed));
            Assert.That(HalfRemoteCustomData.Resolve(null, fromParameter, _config), Is.EquivalentTo(fromParameter));
            Assert.That(HalfRemoteCustomData.Resolve(null, null, _config), Is.EquivalentTo(new Dictionary<string, string> { [":pub:seed"] = "7", ["mode"] = "slow" }));
        }

        [Test]
        public void EmptyCustomMatchmakingDataKeyIsInvalidPayload()
        {
            var data = new HalfRemoteServerLaunchData(customMatchmakingData: new Dictionary<string, string> { [""] = "1" });

            Assert.That(data.TryValidate(_config, ElympicsLaunchPlatform.Unrestricted, out var failure), Is.False);
            Assert.That(failure!.Code, Is.EqualTo(ElympicsLaunchErrorCode.InvalidPayload));
        }

        #endregion
    }
}
