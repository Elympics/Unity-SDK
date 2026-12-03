#nullable enable

using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Elympics.Editor.Config
{
    [CustomEditor(typeof(ElympicsConfig))]
    internal class ElympicsConfigEditor : UnityEditor.Editor
    {
        public VisualTreeAsset? inspectorUxml;

        private (Object Reference, VisualElement Inspector)? _currentGameConfig;

        public override VisualElement CreateInspectorGUI()
        {
            ((ElympicsConfig)target).RefreshBootScene();
            serializedObject.Update();
            var root = new VisualElement();
            if (inspectorUxml != null)
                root.Add(PrepareInspectorTree(inspectorUxml));
            return root;
        }

        // TODO: make a user friendly version if there is no available game config (for example, during first time elympics setup)
        //       https://gitlab.app.daftmobile.com/elympics/unity-sdk/-/issues/112

        private VisualElement PrepareInspectorTree(VisualTreeAsset sourceTree)
        {
            VisualElement inspectorTree = sourceTree.CloneTree();

            var config = (ElympicsConfig)serializedObject.targetObject;

            var sdkVersion = inspectorTree.Q<Label>("sdk-version");
            var availableGames = inspectorTree.Q<ListView>("available-games");
            var chosenGameConfig = inspectorTree.Q<GroupBox>("chosen-game-config");
            var gameTitle = inspectorTree.Q<Label>("game-title");
            var gameConfigNestingRoot = inspectorTree.Q<GroupBox>("game-config-nesting-root");
            var noGameConfigInfo = inspectorTree.Q<HelpBox>("no-game-config-info");
            var bootSceneAsset = inspectorTree.Q<ObjectField>("boot-scene-object");
            var bootScenePath = inspectorTree.Q<TextField>("boot-scene-path");
            var launcherBuildProblems = inspectorTree.Q<HelpBox>("launcher-build-problems");
            var buildSceneButtons = inspectorTree.Q("build-scene-buttons");
            var endpoints = inspectorTree.Q("endpoints");
            var environment = new LabelField("Environment");
            var apiEndpoint = new LabelField("API");
            var lobbyEndpoint = new LabelField("Lobby");
            var gameServersEndpoint = new LabelField("Game servers");
            var platformEndpoint = new LabelField("Platform");
            var customEndpoints = new[] { apiEndpoint, lobbyEndpoint, gameServersEndpoint, platformEndpoint };
            endpoints.Add(environment);
            foreach (var endpoint in customEndpoints)
                endpoints.Add(endpoint);

            _ = bootSceneAsset.RegisterValueChangedCallback(evt =>
            {
                var asset = evt.newValue as SceneAsset;
                // Written to the bound field only on user change: a write before Bind() would be discarded.
                bootScenePath.value = asset != null ? AssetDatabase.GetAssetOrScenePath(asset) : string.Empty;
            });
            // Deferred: the change reaches the ElympicsConfig asset only after the binding applies it.
            _ = bootScenePath.RegisterValueChangedCallback(_ => inspectorTree.schedule.Execute(UpdateLauncherBuildProblems));
            // Every attach refreshes the endpoints and launcher problems, so a re-attached tree catches preference and scene-list changes made while it was detached.
            inspectorTree.RegisterCallback<AttachToPanelEvent>(_ =>
            {
                EditorBuildSettings.sceneListChanged += UpdateLauncherBuildProblems;
                ElympicsPreferences.Changed += UpdateEndpoints;
                UpdateEndpoints();
                UpdateLauncherBuildProblems();
            });
            inspectorTree.RegisterCallback<DetachFromPanelEvent>(_ =>
            {
                EditorBuildSettings.sceneListChanged -= UpdateLauncherBuildProblems;
                ElympicsPreferences.Changed -= UpdateEndpoints;
            });

            availableGames.RegisterCallback<ChangeEvent<Object>>(_ =>
            {
                UpdateChosenGameConfig();
                UpdateLauncherBuildProblems();
            });

            inspectorTree.Q<Button>("open-settings-button").clicked += ElympicsSettings.Open;

            UpdateSdkVersion();
            UpdateChosenGameConfig();

            return inspectorTree;

            void UpdateEndpoints()
            {
                environment.SetValueWithoutNotify(ElympicsEndpoints.CurrentEnvironment.ToString());
                apiEndpoint.SetValueWithoutNotify(ElympicsEndpoints.Api);
                lobbyEndpoint.SetValueWithoutNotify(ElympicsEndpoints.Lobby);
                gameServersEndpoint.SetValueWithoutNotify(ElympicsEndpoints.GameServers);
                platformEndpoint.SetValueWithoutNotify(ElympicsEndpoints.Platform);
                foreach (var endpoint in customEndpoints)
                    endpoint.SetVisible(ElympicsEndpoints.CurrentEnvironment == ElympicsEnvironment.Custom);
            }

            void UpdateLauncherBuildProblems()
            {
                var problems = Launcher.ElympicsLauncherBuildValidation.FindProblems(config);
                var warnings = Launcher.ElympicsLauncherBuildValidation.FindWarnings(config);
                var sections = new List<string>();
                if (problems.Count > 0)
                    sections.Add("Client builds will fail:\n- " + string.Join("\n- ", problems));
                if (warnings.Count > 0)
                    sections.Add("Warning:\n- " + string.Join("\n- ", warnings));
                launcherBuildProblems.text = string.Join("\n", sections);
                launcherBuildProblems.messageType = problems.Count > 0 ? HelpBoxMessageType.Error : HelpBoxMessageType.Warning;
                launcherBuildProblems.SetVisible(sections.Count > 0);

                buildSceneButtons.Clear();
                var scenesToAdd = Launcher.ElympicsLauncherBuildValidation.FindScenesToAdd(config);
                var nameGameplayScenes = scenesToAdd.Count(scene => scene != config.BootScene) > 1;
                foreach (var scene in scenesToAdd)
                {
                    var isBoot = scene == config.BootScene;
                    var name = !isBoot && nameGameplayScenes ? $" {Path.GetFileNameWithoutExtension(scene)}" : "";
                    buildSceneButtons.Add(new Button(() => AddToBuildSettings(scene))
                    {
                        text = $"Add {(isBoot ? "boot" : "gameplay")} scene{name} to build",
                        tooltip = $"Adds {scene} to Build Settings.",
                    });
                }
                if (scenesToAdd.Count > 1)
                    buildSceneButtons.Add(new Button(() =>
                    {
                        foreach (var scene in scenesToAdd)
                            AddToBuildSettings(scene);
                    })
                    { text = "Add all to build", tooltip = "Adds every scene above to Build Settings." });
            }

            void AddToBuildSettings(string scene) =>
                Launcher.ElympicsLauncherBuildValidation.AddToBuildSettings(scene, asFirst: scene == config.BootScene);

            void UpdateSdkVersion()
            {
                sdkVersion.text = $"Elympics SDK version: {ElympicsConfig.SdkVersion}";
            }

            void UpdateChosenGameConfig()
            {
                chosenGameConfig.SetVisible(false);
                noGameConfigInfo.SetVisible(false);

                var gameConfig = config.GetCurrentGameConfig();
                if (gameConfig == null)
                {
                    noGameConfigInfo.SetVisible(true);
                    _ = CreateChosenGameEditorIfChanged(null);
                    return;
                }

                chosenGameConfig.SetVisible(true);
                gameTitle.text = gameConfig.GameName;

                if (!CreateChosenGameEditorIfChanged(gameConfig))
                    return;
                gameConfigNestingRoot.Clear();
                if (_currentGameConfig.HasValue)
                    gameConfigNestingRoot.Add(_currentGameConfig.Value.Inspector);
            }
        }

        private bool CreateChosenGameEditorIfChanged(ElympicsGameConfig? gameConfig)
        {
            if (gameConfig == null)
            {
                _currentGameConfig = null;
                return true;
            }

            if (_currentGameConfig != null && _currentGameConfig.Value.Reference == gameConfig)
                return false;

            var editor = CreateEditor(gameConfig);
            var element = editor.CreateInspectorGUI();
            element.Bind(editor.serializedObject);
            _currentGameConfig = (gameConfig, element);
            return true;
        }

        private sealed class LabelField : BaseField<string>
        {
            private readonly Label _text;

            public LabelField(string label) : this(label, new Label()) { }

            private LabelField(string label, Label text) : base(label, text)
            {
                _text = text;
                _text.selection.isSelectable = true;
                AddToClassList(alignedFieldUssClassName);
            }

            public override void SetValueWithoutNotify(string newValue)
            {
                base.SetValueWithoutNotify(newValue);
                _text.text = newValue;
            }
        }
    }
}
