#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using Elympics.Editor.Config;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Elympics.Editor.Tests
{
    public class TestElympicsConfigEndpoints
    {
        private ElympicsConfig _config = null!;
        private readonly Dictionary<string, string> _preferences = new();
        private Func<string, string> _originalReader = null!;

        [SetUp]
        public void SetUp()
        {
            _preferences.Clear();
            _originalReader = ElympicsEndpoints.ReadEditorPreference;
            ElympicsEndpoints.ReadEditorPreference = key => _preferences.TryGetValue(key, out var value) ? value : "";
            _config = ScriptableObject.CreateInstance<ElympicsConfig>();
            InitializeParameters(new Dictionary<string, string>());
        }

        [TearDown]
        public void TearDown()
        {
            ElympicsEndpoints.ReadEditorPreference = _originalReader;
            Object.DestroyImmediate(_config);
            InitializeParameters(new Dictionary<string, string>());
        }

        private static void InitializeParameters(Dictionary<string, string> envVariables) =>
            Assert.IsTrue(ApplicationParameters.Parameters.Initialize(envVariables, Array.Empty<string>(), new NameValueCollection(), new NameValueCollection()));

        [Test]
        public void NewConfigUsesProduction()
        {
            Assert.That(_config.Environment, Is.EqualTo(ElympicsEnvironment.Production));
            Assert.That(_config.ElympicsApiEndpoint, Is.EqualTo("https://api.elympics.ai"));
            Assert.That(_config.ElympicsAuthEndpoint, Is.EqualTo("https://api.elympics.ai/auth"));
            Assert.That(_config.ElympicsLobbyEndpoint, Is.EqualTo("https://lobby.elympics.ai"));
            Assert.That(_config.ElympicsGameServersEndpoint, Is.EqualTo("https://gs.elympics.ai/"));
            Assert.That(_config.ElympicsAvailableRegionsUrl, Is.EqualTo("https://api.elympics.ai/Regions/unity-format"));
        }

        [Test]
        public void StagingUsesTheStagingCluster()
        {
            _preferences[ElympicsEndpoints.EnvironmentPreferenceKey] = nameof(ElympicsEnvironment.Staging);

            Assert.That(_config.ElympicsApiEndpoint, Is.EqualTo("https://api-server.stg.elympics.ai"));
            Assert.That(_config.ElympicsAuthEndpoint, Is.EqualTo("https://api-server.stg.elympics.ai/auth"));
            Assert.That(_config.ElympicsLobbyEndpoint, Is.EqualTo("https://lobby.stg.elympics.ai"));
            Assert.That(_config.ElympicsGameServersEndpoint, Is.EqualTo("https://gs.stg.elympics.ai/"));
        }

        [Test]
        public void CustomUsesTheCustomEndpoints()
        {
            SetCustomEndpoints();

            Assert.That(_config.ElympicsApiEndpoint, Is.EqualTo("http://localhost:5000/api"));
            Assert.That(_config.ElympicsAuthEndpoint, Is.EqualTo("http://localhost:5000/api/auth"));
            Assert.That(_config.ElympicsLobbyEndpoint, Is.EqualTo("http://localhost:5002"));
            Assert.That(_config.ElympicsGameServersEndpoint, Is.EqualTo("http://localhost:9000/"));
        }

        [TestCase(ElympicsEnvironment.Production)]
        [TestCase(ElympicsEnvironment.Custom)]
        public void ParametersOverrideTheConfiguredEndpoints(ElympicsEnvironment environment)
        {
            SetCustomEndpoints();
            _preferences[ElympicsEndpoints.EnvironmentPreferenceKey] = environment.ToString();
            InitializeParameters(new Dictionary<string, string>
            {
                { "ELYMPICS_API", "https://api.example/x" },
                { "ELYMPICS_AUTH", "https://auth.example/y" },
                { "ELYMPICS_LOBBY", "https://lobby.example/z" },
                { "ELYMPICS_GS", "https://gs.example" },
            });

            Assert.That(_config.ElympicsApiEndpoint, Is.EqualTo("https://api.example/x"));
            Assert.That(_config.ElympicsAuthEndpoint, Is.EqualTo("https://auth.example/y"));
            Assert.That(_config.ElympicsLobbyEndpoint, Is.EqualTo("https://lobby.example/z"));
            Assert.That(_config.ElympicsGameServersEndpoint, Is.EqualTo("https://gs.example/"));
        }

        [Test]
        public void ProductionDoesNotServeTheFullEditorApi()
        {
            Assert.IsFalse(_config.Endpoints.ServesFullEditorApi);
            _preferences[ElympicsEndpoints.EnvironmentPreferenceKey] = nameof(ElympicsEnvironment.Staging);
            Assert.IsTrue(_config.Endpoints.ServesFullEditorApi);
            _preferences[ElympicsEndpoints.EnvironmentPreferenceKey] = nameof(ElympicsEnvironment.Custom);
            Assert.IsTrue(_config.Endpoints.ServesFullEditorApi);
        }

#pragma warning disable CS0618
        [Test]
        public void ObsoleteV2EndpointMapsServicesToTheEnvironment()
        {
            Assert.That(_config.GetV2Endpoint("api"), Is.EqualTo(new Uri("https://api.elympics.ai")));
            Assert.That(_config.GetV2Endpoint("auth"), Is.EqualTo(new Uri("https://api.elympics.ai/auth")));
            Assert.That(_config.GetV2Endpoint("lobby"), Is.EqualTo(new Uri("https://lobby.elympics.ai")));
            _ = Assert.Throws<ArgumentException>(() => _config.GetV2Endpoint("replay"));
        }
#pragma warning restore CS0618

        [TestCase("https://api.elympics.cc", ElympicsEnvironment.Production)]
        [TestCase("HTTPS://API.ELYMPICS.CC/", ElympicsEnvironment.Production)]
        [TestCase("https://api-stg.elympics.cc", ElympicsEnvironment.Staging)]
        public void LegacyElympicsWebEndpointsMoveToTheirPresets(string web, ElympicsEnvironment expected)
        {
            _config.elympicsWebEndpoint = web;
            _config.customGameServersEndpoint = "https://gs.elympics.cc";

            Assert.That(_config.MigrateLegacyEndpoints(), Does.Contain(expected.ToString()));

            Assert.That(_config.environment, Is.EqualTo(expected));
            Assert.That(_config.elympicsWebEndpoint, Is.Empty);
            Assert.That(_config.customGameServersEndpoint, Is.Empty);
        }

        [Test]
        public void OtherLegacyWebEndpointsMoveToCustomV2Endpoints()
        {
            _config.elympicsWebEndpoint = "http://localhost:5000/";
            _config.customGameServersEndpoint = "http://localhost:9000";

            Assert.That(_config.MigrateLegacyEndpoints(), Is.Not.Null);

            Assert.That(_config.environment, Is.EqualTo(ElympicsEnvironment.Custom));
            Assert.That(_config.customApiEndpoint, Is.EqualTo("http://localhost:5000/v2/api"));
            Assert.That(_config.customAuthEndpoint, Is.EqualTo("http://localhost:5000/v2/auth"));
            Assert.That(_config.customLobbyEndpoint, Is.EqualTo("http://localhost:5000/v2/lobby"));
            Assert.That(_config.customGameServersEndpoint, Is.EqualTo("http://localhost:9000"));
            Assert.That(_config.elympicsWebEndpoint, Is.Empty);
        }

        [Test]
        public void MigratedConfigIsLeftAlone()
        {
            _config.environment = ElympicsEnvironment.Staging;

            Assert.That(_config.MigrateLegacyEndpoints(), Is.Null);
            Assert.That(_config.environment, Is.EqualTo(ElympicsEnvironment.Staging));
        }

        [TestCase("https://api.elympics.cc", "https://gs.elympics.cc", ElympicsEnvironment.Production, "")]
        [TestCase("http://localhost:5000", "http://localhost:9000", ElympicsEnvironment.Custom, "http://localhost:9000")]
        public void LegacyAssetIsMigratedOnLoad(string web, string gameServers, ElympicsEnvironment expected, string expectedCustomGameServers)
        {
            var folder = "Assets/ElympicsConfigMigrationTest_" + Path.GetRandomFileName().Replace(".", "");
            _ = Directory.CreateDirectory(folder);
            try
            {
                var path = folder + "/Legacy.asset";
                File.WriteAllText(path, CreateLegacyAssetYaml(web, gameServers));
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);

                var config = AssetDatabase.LoadAssetAtPath<ElympicsConfig>(path);

                Assert.That(config, Is.Not.Null);
                Assert.That(config.environment, Is.EqualTo(expected));
                Assert.That(config.elympicsWebEndpoint, Is.Empty);
                Assert.That(config.customGameServersEndpoint, Is.EqualTo(expectedCustomGameServers));
            }
            finally
            {
                _ = AssetDatabase.DeleteAsset(folder);
            }
        }

        [Test]
        public void GameServersHealthCheckUsesTheRegionHost()
        {
            Assert.That(ManageGamesInElympicsWindow.GetGameServersHealthCheckEndpoint(ElympicsEndpoints.Production), Is.EqualTo("https://warsaw-gs.elympics.ai/"));
            Assert.That(ManageGamesInElympicsWindow.GetGameServersHealthCheckEndpoint(ElympicsEndpoints.Staging), Is.EqualTo("https://stg-gs.stg.elympics.ai/"));
            var custom = new ElympicsEndpoints("", "", "", "http://localhost:9000", null, true);
            Assert.That(ManageGamesInElympicsWindow.GetGameServersHealthCheckEndpoint(custom), Is.EqualTo("http://localhost:9000"));
        }

        private void SetCustomEndpoints()
        {
            _preferences[ElympicsEndpoints.EnvironmentPreferenceKey] = nameof(ElympicsEnvironment.Custom);
            _preferences[ElympicsEndpoints.CustomApiPreferenceKey] = "http://localhost:5000/api";
            _preferences[ElympicsEndpoints.CustomLobbyPreferenceKey] = "http://localhost:5002";
            _preferences[ElympicsEndpoints.CustomGameServersPreferenceKey] = "http://localhost:9000";
        }

        private static string CreateLegacyAssetYaml(string web, string gameServers) =>
            "%YAML 1.1\n%TAG !u! tag:unity3d.com,2011:\n--- !u!114 &11400000\nMonoBehaviour:\n"
            + "  m_ObjectHideFlags: 0\n  m_CorrespondingSourceObject: {fileID: 0}\n  m_PrefabInstance: {fileID: 0}\n  m_PrefabAsset: {fileID: 0}\n"
            + "  m_GameObject: {fileID: 0}\n  m_Enabled: 1\n  m_EditorHideFlags: 0\n"
            + $"  m_Script: {{fileID: 11500000, guid: {ElympicsConfigScriptGuid}, type: 3}}\n"
            + "  m_Name: Legacy\n  m_EditorClassIdentifier: \n"
            + $"  elympicsWebEndpoint: {web}\n  elympicsGameServersEndpoint: {gameServers}\n  availableGames: []\n";

        private const string ElympicsConfigScriptGuid = "3cbda3b6548e73a4abba8ab9879eefe1";
    }
}
