using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Elympics.Core.Logger;
using Elympics.Editor.Communication;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

#nullable enable

namespace Elympics.Editor.Config
{
    internal class ManageGamesInElympicsWindow : EditorWindow
    {
        #region Style classes

        private const string AccountGameRowClass = "elympics-account-game-row";
        private const string AccountGameNameClass = "elympics-account-game-name";
        private const string AccountGameIdClass = "elympics-account-game-id";

        #endregion

        #region Labels

        private const string WindowTitle = "Manage games in Elympics";

        private const string NotSyncedYetText = "Click Synchronize button to retrieve available regions for active game.";
        private const string NoRegionsAvailableText = "No available regions for active game.";
        private const string RegionsAvailableText = "Available regions for active game:";

        #endregion

        private const int TickIntervalMs = 200;

        private static readonly Vector2 DefaultWindowSize = new(500, 900);
        private static readonly Vector2 MinWindowSize = new(250, 500);
        private static readonly Vector2 MaxWindowSize = new(1000, 1800);

        private static readonly Color WrongUriColor = new(0xEC / 255f, 0xC7 / 255f, 0x0C / 255f);
        private static readonly Color ConnectingColor = new(0x00 / 255f, 0x61 / 255f, 0xE1 / 255f);
        private static readonly Color ConnectedColor = new(0x63 / 255f, 0xDE / 255f, 0x4B / 255f);
        private static readonly Color NotConnectedColor = new(0xE1 / 255f, 0x00 / 255f, 0x1E / 255f);

        // NOTE: All serialized fields survive domain reloads

        [SerializeField] private VisualTreeAsset? windowUxml;

        [SerializeField] private ElympicsConfig? config;

        private class SerializedConfig
        {
            public SerializedObject Config { get; }
            public SerializedProperty AvailableGames { get; }
            public SerializedProperty CustomApiEndpoint { get; }
            public SerializedProperty CustomAuthEndpoint { get; }
            public SerializedProperty CustomLobbyEndpoint { get; }
            public SerializedProperty CustomGameServersEndpoint { get; }

            public SerializedConfig(SerializedObject config)
            {
                Config = config;

                AvailableGames = Config.FindProperty("availableGames");
                CustomApiEndpoint = Config.FindProperty(nameof(ElympicsConfig.customApiEndpoint));
                CustomAuthEndpoint = Config.FindProperty(nameof(ElympicsConfig.customAuthEndpoint));
                CustomLobbyEndpoint = Config.FindProperty(nameof(ElympicsConfig.customLobbyEndpoint));
                CustomGameServersEndpoint = Config.FindProperty(nameof(ElympicsConfig.customGameServersEndpoint));
            }

            public void ApplyModifiedProperties() => Config.ApplyModifiedProperties();
        }

        private SerializedConfig? _serializedConfig;

        private IVisualElementScheduledItem? _tick;

        private EditorEndpointChecker? _webEndpointChecker;
        private EditorEndpointChecker? _gameServersEndpointChecker;

        private (string Text, Color Color)? _lastWebIndicator;
        private (string Text, Color Color)? _lastGameServersIndicator;

        private string[]? _availableRegions;
        private List<ElympicsWebIntegration.GameResponseModel> _accountGames = new();

        private UnityEditor.Editor? _gameConfigEditor;
        private bool? _lastIsLogin;
        private ElympicsEnvironment? _lastEnvironment;

        // NOT SERIALIZED for rebuilding the visual tree after a domain reload.
        private ElympicsConfig? _lastRebuildConfig;

        private class VisualElements
        {
            public VisualElement LoginView { get; }
            public VisualElement ManageView { get; }
            public Label LoginWebEndpointStatus { get; }
            public Label WebEndpointStatus { get; }
            public Label GameServersEndpointStatus { get; }
            public Label LoggedAs { get; }
            public VisualElement AccountGamesSection { get; }
            public VisualElement AccountGamesContainer { get; }
            public VisualElement RegionsSection { get; }
            public Label RegionsInfo { get; }
            public VisualElement RegionsContainer { get; }
            public VisualElement NoGameConfigSection { get; }
            public Button ImportGamesButton { get; }
            public VisualElement GameConfigSection { get; }
            public Label GameConfigHeader { get; }
            public VisualElement GameConfigRoot { get; }
            public Label ManageGameHeader { get; }
            public ListView AvailableGamesList { get; }
            public Button CreateFirstConfigButton { get; }
            public TextField LoginUsername { get; }
            public TextField LoginPassword { get; }
            public Button LoginButton { get; }
            public Button LogoutButton { get; }
            public EnumField LoginEnvironment { get; }
            public EnumField Environment { get; }
            public TextField[] ApiEndpointPresets { get; }
            public TextField AuthEndpointPreset { get; }
            public TextField LobbyEndpointPreset { get; }
            public TextField GameServersEndpointPreset { get; }
            public TextField[] CustomEndpointsWithChecks { get; }
            public List<VisualElement> PresetEndpointFields { get; }
            public List<VisualElement> CustomEndpointFields { get; }
            public Button SynchronizeButton { get; }
            public Button BuildUploadServerButton { get; }
            public Button LogVersionsButton { get; }
            public VisualElement ManageGameExtensions { get; }

            public VisualElements(VisualElement root)
            {
                LoginView = root.Q<VisualElement>("login-view");
                ManageView = root.Q<VisualElement>("manage-view");
                LoginWebEndpointStatus = root.Q<Label>("login-web-endpoint-status");
                WebEndpointStatus = root.Q<Label>("web-endpoint-status");
                GameServersEndpointStatus = root.Q<Label>("gs-endpoint-status");
                LoggedAs = root.Q<Label>("logged-as");
                AccountGamesSection = root.Q<VisualElement>("account-games-section");
                AccountGamesContainer = root.Q<VisualElement>("account-games-container");
                RegionsSection = root.Q<VisualElement>("regions-section");
                RegionsInfo = root.Q<Label>("regions-info");
                RegionsContainer = root.Q<VisualElement>("regions-container");
                NoGameConfigSection = root.Q<VisualElement>("no-game-config-section");
                ImportGamesButton = root.Q<Button>("import-games-button");
                GameConfigSection = root.Q<VisualElement>("game-config-section");
                GameConfigHeader = root.Q<Label>("game-config-header");
                GameConfigRoot = root.Q<VisualElement>("game-config-root");
                ManageGameHeader = root.Q<Label>("manage-game-header");
                AvailableGamesList = root.Q<ListView>("available-games");
                CreateFirstConfigButton = root.Q<Button>("create-first-config-button");
                LoginUsername = root.Q<TextField>("login-username");
                LoginPassword = root.Q<TextField>("login-password");
                LoginButton = root.Q<Button>("login-button");
                LogoutButton = root.Q<Button>("logout-button");
                LoginEnvironment = root.Q<EnumField>("login-environment");
                Environment = root.Q<EnumField>("environment");
                ApiEndpointPresets = new[] { root.Q<TextField>("login-api-endpoint-preset"), root.Q<TextField>("api-endpoint-preset") };
                AuthEndpointPreset = root.Q<TextField>("auth-endpoint-preset");
                LobbyEndpointPreset = root.Q<TextField>("lobby-endpoint-preset");
                GameServersEndpointPreset = root.Q<TextField>("gs-endpoint-preset");
                CustomEndpointsWithChecks = new[]
                {
                    root.Q<TextField>("login-api-endpoint-custom"), root.Q<TextField>("api-endpoint-custom"), root.Q<TextField>("gs-endpoint-custom"),
                };
                PresetEndpointFields = root.Query(className: "elympics-preset-endpoint").ToList();
                CustomEndpointFields = root.Query(className: "elympics-custom-endpoint").ToList();
                SynchronizeButton = root.Q<Button>("synchronize-button");
                BuildUploadServerButton = root.Q<Button>("build-upload-server-button");
                LogVersionsButton = root.Q<Button>("log-versions-button");
                ManageGameExtensions = root.Q<VisualElement>("manage-game-extensions");
            }
        }

        private VisualElements? _elements;

        private static bool isCreatingWindow;

        public static ManageGamesInElympicsWindow ShowWindow(SerializedObject elympicsConfig)
        {
            ManageGamesInElympicsWindow window;
            isCreatingWindow = true;
            try
            {
                window = CreateAndSetUpWindow(elympicsConfig);
            }
            finally
            {
                isCreatingWindow = false;
            }

            window.Rebuild(true);
            return window;
        }

        private static ManageGamesInElympicsWindow CreateAndSetUpWindow(SerializedObject elympicsConfig)
        {
            var initialSize = DefaultWindowSize;
            var usableHeight = EditorGUIUtility.GetMainWindowPosition().height * 0.9f;
            initialSize.y = Mathf.Min(initialSize.y, usableHeight);
            var maxSize = MaxWindowSize;
            maxSize.y = Mathf.Min(maxSize.y, usableHeight);

            var window = GetWindowWithRect<ManageGamesInElympicsWindow>(new Rect(Vector2.zero, initialSize), false, WindowTitle);
            window.minSize = MinWindowSize;
            window.maxSize = maxSize;
            var config = (ElympicsConfig)elympicsConfig.targetObject;
            window.config = config;

            return window;
        }

        private void CreateGUI()
        {
            if (isCreatingWindow)
                return;
            Rebuild();
        }

        private void OnEnable() => ManageGamesWindowSections.Changed += FillExtensionSections;

        private void OnDisable()
        {
            ManageGamesWindowSections.Changed -= FillExtensionSections;
            DestroyGameConfigEditor();
        }

        private void Rebuild(bool force = false)
        {
            if (windowUxml == null)
                return;

            if (!force && _lastRebuildConfig != null && _lastRebuildConfig == config && rootVisualElement.childCount > 0)
                return;

            _tick?.Pause();
            rootVisualElement.Unbind();
            rootVisualElement.Clear();
            DestroyGameConfigEditor();
            _lastIsLogin = null;
            _lastEnvironment = null;
            _lastWebIndicator = null;
            _lastGameServersIndicator = null;

            windowUxml.CloneTree(rootVisualElement);

            if (config == null)
                config = ElympicsConfig.Load();

            var noConfigInfo = rootVisualElement.Q<HelpBox>("no-config-info");
            if (config == null)
            {
                noConfigInfo.SetVisible(true);
                return;
            }

            _lastRebuildConfig = config;
            _serializedConfig = new SerializedConfig(new SerializedObject(config));

            // Production's public API doesn't serve /health, and every API serves the regions route without a login.
            _webEndpointChecker = new EditorEndpointChecker(ElympicsApiModels.ApiModels.Regions.Routes.AllRegionsRouteUnityFormat);
            _gameServersEndpointChecker = new EditorEndpointChecker();

            _elements = new VisualElements(rootVisualElement);
            BindLoginSection(_elements, _webEndpointChecker);
            BindEndpointsSection(_elements);
            BindAvailableGamesSection(_elements);
            BindGameManagementSection(_elements);
            FillExtensionSections();

            rootVisualElement.Bind(_serializedConfig.Config);

            UpdateLoginState();
            UpdateAccountGames();
            UpdateAvailableRegions();
            UpdateChosenGameConfig();

            // Better alternative to EditorApplication.update
            _tick = rootVisualElement.schedule.Execute(Tick).Every(TickIntervalMs);

            void Tick()
            {
                UpdateEndpointCheckers();
                UpdateLoginState();
            }
        }

        #region Ticking


        private void UpdateEndpointCheckers()
        {
            if (_webEndpointChecker is null || _gameServersEndpointChecker is null || _elements is null)
                return;

            _webEndpointChecker.Update();
            _gameServersEndpointChecker.Update();

            var webIndicator = GetEndpointIndicator(_webEndpointChecker);
            if (_lastWebIndicator != webIndicator)
            {
                _lastWebIndicator = webIndicator;
                SetEndpointStatus(_elements.LoginWebEndpointStatus, webIndicator);
                SetEndpointStatus(_elements.WebEndpointStatus, webIndicator);
            }

            var gameServersIndicator = GetEndpointIndicator(_gameServersEndpointChecker);
            if (_lastGameServersIndicator != gameServersIndicator)
            {
                _lastGameServersIndicator = gameServersIndicator;
                SetEndpointStatus(_elements.GameServersEndpointStatus, gameServersIndicator);
            }
        }

        private static void SetEndpointStatus(Label status, (string Text, Color Color) indicator)
        {
            status.text = indicator.Text;
            status.style.color = indicator.Color;
        }

        private static (string Text, Color Color) GetEndpointIndicator(EditorEndpointChecker checker)
        {
            if (!checker.IsUriCorrect)
                return ("Wrong uri", WrongUriColor);
            if (!checker.IsRequestDone)
                return ("Connecting...", ConnectingColor);
            return checker.IsRequestSuccessful
                ? ("Connected!", ConnectedColor)
                : ("Didn't connect", NotConnectedColor);
        }

        private void UpdateLoginState()
        {
            if (_elements is null)
                return;

            var isLogin = ElympicsConfig.IsLogin;
            if (_lastIsLogin == isLogin)
                return;
            _lastIsLogin = isLogin;

            _elements.LoginView.SetVisible(!isLogin);
            _elements.ManageView.SetVisible(isLogin);
            _elements.LoggedAs.text = ElympicsConfig.Username;
        }

        #endregion

        #region Login Section

        private static void BindLoginSection(VisualElements elements, EditorEndpointChecker webChecker)
        {
            var username = elements.LoginUsername;
            var password = elements.LoginPassword;

            BindToExternalValue(username, ElympicsConfig.Username, value => ElympicsConfig.Username = value);

            password.isPasswordField = true;
            BindToExternalValue(password, ElympicsConfig.Password, value => ElympicsConfig.Password = value);

            elements.LoginButton.clicked += () =>
            {
                if (!IsConnected(webChecker))
                    return;
                ElympicsWebIntegration.Login();
            };

            elements.LogoutButton.clicked += () =>
            {
                ElympicsWebIntegration.Logout();
                username.SetValueWithoutNotify(ElympicsConfig.Username);
                password.SetValueWithoutNotify(ElympicsConfig.Password);
            };
        }

        #endregion

        #region Elympics Endpoints Section

        private void BindEndpointsSection(VisualElements elements)
        {
            foreach (var preset in elements.PresetEndpointFields.OfType<TextField>())
                preset.isReadOnly = true;

            // Deferred: a change reaches the ElympicsConfig asset only after the binding applies it.
            _ = elements.LoginEnvironment.RegisterValueChangedCallback(_ => rootVisualElement.schedule.Execute(UpdateEnvironment));
            _ = elements.Environment.RegisterValueChangedCallback(_ => rootVisualElement.schedule.Execute(UpdateEnvironment));
            foreach (var field in elements.CustomEndpointsWithChecks)
                _ = field.RegisterValueChangedCallback(_ => rootVisualElement.schedule.Execute(UpdateEndpointView));

            UpdateEnvironment();

            elements.SynchronizeButton.clicked += Synchronize;
        }

        private void UpdateEnvironment()
        {
            if (config == null || _serializedConfig is null)
                return;

            var environment = config.Environment;
            if (_lastEnvironment is { } previous && previous != environment)
            {
                if (ElympicsEditorApi.LoginStore.IsLogin)
                {
                    ElympicsWebIntegration.Logout();
                    _elements?.LoginUsername.SetValueWithoutNotify(ElympicsConfig.Username);
                    _elements?.LoginPassword.SetValueWithoutNotify(ElympicsConfig.Password);
                    ElympicsLogger.LogInfo($"Logged out of Elympics: the login was for the {previous} environment, and the config now uses {environment}.");
                }
                _accountGames = new List<ElympicsWebIntegration.GameResponseModel>();
                _availableRegions = null;
                UpdateAccountGames();
                UpdateAvailableRegions();
                if (environment == ElympicsEnvironment.Custom && string.IsNullOrEmpty(config.customApiEndpoint) && ElympicsEndpoints.GetPreset(previous) is { } start)
                    PrefillCustomEndpoints(_serializedConfig, start);
            }
            _lastEnvironment = environment;
            UpdateEndpointView();
        }

        private static void PrefillCustomEndpoints(SerializedConfig serializedConfig, ElympicsEndpoints endpoints)
        {
            serializedConfig.Config.Update();
            serializedConfig.CustomApiEndpoint.stringValue = endpoints.ApiUrl;
            serializedConfig.CustomAuthEndpoint.stringValue = endpoints.AuthUrl;
            serializedConfig.CustomLobbyEndpoint.stringValue = endpoints.LobbyUrl;
            serializedConfig.CustomGameServersEndpoint.stringValue = endpoints.GameServersUrl;
            serializedConfig.ApplyModifiedProperties();
        }

        private void UpdateEndpointView()
        {
            if (config == null || _elements is null)
                return;

            var isCustom = config.Environment == ElympicsEnvironment.Custom;
            foreach (var preset in _elements.PresetEndpointFields)
                preset.SetVisible(!isCustom);
            foreach (var custom in _elements.CustomEndpointFields)
                custom.SetVisible(isCustom);

            var endpoints = config.Endpoints;
            foreach (var apiPreset in _elements.ApiEndpointPresets)
                apiPreset.SetValueWithoutNotify(endpoints.ApiUrl);
            _elements.AuthEndpointPreset.SetValueWithoutNotify(endpoints.AuthUrl);
            _elements.LobbyEndpointPreset.SetValueWithoutNotify(endpoints.LobbyUrl);
            _elements.GameServersEndpointPreset.SetValueWithoutNotify(endpoints.GameServersUrl);

            _webEndpointChecker?.UpdateUri(endpoints.ApiUrl);
            _gameServersEndpointChecker?.UpdateUri(GetGameServersHealthCheckEndpoint(endpoints));
        }

        /// <summary>Game servers are reached through region hosts, so check one of them when the environment names it.</summary>
        internal static string GetGameServersHealthCheckEndpoint(ElympicsEndpoints endpoints)
        {
            if (endpoints.HealthCheckRegion is not { } region || !Uri.TryCreate(endpoints.GameServersUrl, UriKind.Absolute, out var gameServers))
                return endpoints.GameServersUrl;
            var builder = new UriBuilder(gameServers);
            builder.Host = region + "-" + builder.Host;
            return builder.Uri.AbsoluteUri;
        }

        private void Synchronize()
        {
            if (_webEndpointChecker is null || !IsConnected(_webEndpointChecker) || config == null)
                return;

            if (config.Environment == ElympicsEnvironment.Custom)
                ElympicsWebIntegration.GetElympicsEndpoints(endpoint =>
                {
                    if (_serializedConfig is null)
                        return;
                    _serializedConfig.Config.Update();
                    _serializedConfig.CustomGameServersEndpoint.stringValue = endpoint.GameServers;
                    _serializedConfig.ApplyModifiedProperties();
                    UpdateEndpointView();
                });

            if (config.Endpoints.ServesFullEditorApi)
                ElympicsWebIntegration.GetGames(availableGamesOnline =>
                {
                    ElympicsLogger.LogInfo($"Received {availableGamesOnline.Count} games: {string.Join(", ", availableGamesOnline.Select(x => x.Name))}");
                    _accountGames = availableGamesOnline;
                    UpdateAccountGames();
                });
            else
                ElympicsLogger.LogInfo($"The {config.Environment} API doesn't list your account's games. Copy the game name and ID from the Elympics panel into the game config.");

            var gameId = config.GetCurrentGameConfig()?.GameId;
            if (gameId == null)
                return;
            ElympicsWebIntegration.GetAvailableRegionsForGameId(gameId,
                regionsResponse =>
                {
                    _availableRegions = regionsResponse.Select(x => x.Name).ToArray();
                    ElympicsLogger.LogInfo($"Received {regionsResponse.Count} regions: {string.Join(", ", _availableRegions)}");
                    UpdateAvailableRegions();
                },
                () =>
                {
                    _availableRegions = Array.Empty<string>();
                    ElympicsLogger.LogError($"Error receiving regions for game ID: {gameId}");
                    UpdateAvailableRegions();
                });
        }

        private void UpdateAccountGames()
        {
            if (_elements is null)
                return;

            _elements.AccountGamesContainer.Clear();
            if (_accountGames.Count == 0)
            {
                _elements.AccountGamesSection.SetVisible(false);
                return;
            }

            _elements.AccountGamesSection.SetVisible(true);
            foreach (var game in _accountGames)
            {
                var row = new VisualElement();
                row.AddToClassList(AccountGameRowClass);
                row.Add(CreateReadOnlyField(game.Name, AccountGameNameClass));
                row.Add(CreateReadOnlyField(game.Id, AccountGameIdClass));
                _elements.AccountGamesContainer.Add(row);
            }
        }

        private void UpdateAvailableRegions()
        {
            if (_elements is null)
                return;

            _elements.RegionsContainer.Clear();
            if (_availableRegions == null)
            {
                _elements.RegionsInfo.text = NotSyncedYetText;
                return;
            }

            if (_availableRegions.Length == 0)
            {
                _elements.RegionsInfo.text = NoRegionsAvailableText;
                return;
            }

            _elements.RegionsInfo.text = RegionsAvailableText;
            foreach (var region in _availableRegions.Where(region => !string.IsNullOrEmpty(region)))
                _elements.RegionsContainer.Add(CreateReadOnlyField(region));
        }

        private static TextField CreateReadOnlyField(string text, string? styleClass = null)
        {
            var field = new TextField { value = text, isReadOnly = true };
            if (styleClass != null)
                field.AddToClassList(styleClass);
            return field;
        }

        #endregion

        #region Available Games Section

        private void BindAvailableGamesSection(VisualElements elements)
        {
            elements.AvailableGamesList.RegisterCallback<ChangeEvent<Object>>(_ => UpdateChosenGameConfig());
            elements.CreateFirstConfigButton.clicked += CreateFirstGameConfig;
            elements.ImportGamesButton.clicked += ImportExistingGameConfigs;
        }

        private void CreateFirstGameConfig()
        {
            if (_serializedConfig is null)
                return;

            var gameConfig = CreateInstance<ElympicsGameConfig>();
            ElympicsTools.EnsureElympicsResourcesDirectoryExists();

            AssetDatabase.CreateAsset(gameConfig, ElympicsConfig.ElympicsResourcesPath + "/ElympicsGameConfig.asset");
            AssetDatabase.SaveAssets();

            AppendGameConfig(_serializedConfig.AvailableGames, gameConfig);
            _serializedConfig.ApplyModifiedProperties();
            UpdateChosenGameConfig();
        }

        private void ImportExistingGameConfigs()
        {
            if (_serializedConfig is null)
                return;

            var configs = GameConfigAssets.FindGuids();
            if (configs.Length <= 0)
            {
                ElympicsLogger.LogWarning($"No {nameof(ElympicsGameConfig)} found in assets");
                return;
            }

            foreach (var configGuid in configs)
                AppendGameConfig(_serializedConfig.AvailableGames, AssetDatabase.LoadAssetAtPath<ElympicsGameConfig>(AssetDatabase.GUIDToAssetPath(configGuid)));
            _serializedConfig.ApplyModifiedProperties();
            UpdateChosenGameConfig();
        }

        private void AppendGameConfig(SerializedProperty availableGames, Object gameConfig)
        {
            availableGames.InsertArrayElementAtIndex(availableGames.arraySize);
            availableGames.GetArrayElementAtIndex(availableGames.arraySize - 1).objectReferenceValue = gameConfig;
        }

        private void UpdateChosenGameConfig()
        {
            if (_elements is null || config is null)
                return;

            var gameConfig = config.GetCurrentGameConfig();
            var hasGameConfig = gameConfig != null;
            _elements.NoGameConfigSection.SetVisible(!hasGameConfig);
            _elements.GameConfigSection.SetVisible(hasGameConfig);
            _elements.RegionsSection.SetVisible(hasGameConfig);

            if (gameConfig == null)
            {
                //The import button is only visible in this branch, so the project-wide search is only worth running here
                _elements.ImportGamesButton.text = $"Find and import games ({GameConfigAssets.FindGuids().Length})";
                DestroyGameConfigEditor();
                _elements.GameConfigRoot.Clear();
                return;
            }

            UpdateGameHeaders(gameConfig.GameName);

            if (_gameConfigEditor != null && _gameConfigEditor.target == gameConfig)
                return;

            DestroyGameConfigEditor();
            _elements.GameConfigRoot.Clear();

            _gameConfigEditor = UnityEditor.Editor.CreateEditor(gameConfig);
            var inspector = _gameConfigEditor.CreateInspectorGUI();
            inspector.Bind(_gameConfigEditor.serializedObject);
            _elements.GameConfigRoot.Add(inspector);

            var gameName = inspector.Q<TextField>("game-name");
            if (gameName != null)
                _ = gameName.RegisterValueChangedCallback(evt => UpdateGameHeaders(evt.newValue));
        }

        private void UpdateGameHeaders(string gameName)
        {
            if (_elements is null)
                return;

            _elements.GameConfigHeader.text = $"{gameName} settings";
            _elements.ManageGameHeader.text = $"Manage {gameName} in Elympics";
        }

        private void DestroyGameConfigEditor()
        {
            if (_gameConfigEditor != null)
                DestroyImmediate(_gameConfigEditor);
            _gameConfigEditor = null;
        }

        #endregion

        #region Game Management in Elympics Section

        private void BindGameManagementSection(VisualElements elements)
        {
            elements.BuildUploadServerButton.clicked += () =>
            {
                if (!ElympicsWebIntegration.IsConnectedToElympics())
                    return;
                ElympicsWebIntegration.BuildAndUploadGame();
            };

            elements.LogVersionsButton.clicked += LogUploadedServerVersions;
        }

        private void FillExtensionSections()
        {
            if (_elements == null || config == null)
                return;

            _elements.ManageGameExtensions.Clear();
            foreach (var section in ManageGamesWindowSections.All)
            {
                try
                {
                    section.CreateGUI(_elements.ManageGameExtensions, config);
                }
                catch (Exception e)
                {
                    ElympicsLogger.LogError($"The {section.GetType().Name} section of the Manage Games window failed to build: {e}");
                }
            }
        }

        private void LogUploadedServerVersions()
        {
            if (config is null)
                return;

            var activeGameConfig = config.GetCurrentGameConfig();
            if (activeGameConfig == null || !ElympicsWebIntegration.IsConnectedToElympics())
                return;

            ElympicsWebIntegration.GetGameVersionsForGameId(activeGameConfig.GameId,
                gameVersions =>
                {
                    var log = new StringBuilder();
                    _ = log.AppendFormat("{0,-15} {1,-20}\n", "Game Version", "Upload Time");
                    foreach (var gameVersion in gameVersions.Versions)
                        _ = log.AppendFormat("{0,-15} {1,40}\n", gameVersion.Version, gameVersion.UploadedTime);

                    ElympicsLogger.LogInfo(log.ToString());
                });
        }

        #endregion

        private static void BindToExternalValue(TextField field, string? initialValue, Action<string> setValue)
        {
            field.SetValueWithoutNotify(initialValue ?? "");
            _ = field.RegisterValueChangedCallback(evt => setValue(evt.newValue));
        }

        private static bool IsConnected(EditorEndpointChecker webChecker)
        {
            if (webChecker is { IsUriCorrect: true, IsRequestSuccessful: true })
                return true;
            ElympicsLogger.LogError("Cannot connect to Elympics cloud! Check your Internet connection and configured Elympics endpoints.");
            return false;
        }
    }
}
