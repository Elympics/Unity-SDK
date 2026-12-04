using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Elympics.Core.Logger;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

#nullable enable

namespace Elympics.Editor.Config
{
    internal class ElympicsSettings : ScriptableObject
    {
        private const string SdkPackagePath = "Packages/com.daftmobile.elympics/";
        private const string GameIdClassName = "elympics-game-id";
        private const float MakeActiveColumnWidth = 80;
        private const float RemoveColumnWidth = 60;

        public VisualTreeAsset? settingsUxml;

        /// <summary>Every build target Unity knows, whether or not its build support is installed.</summary>
        private static readonly NamedBuildTarget[] AllNamedBuildTargets = typeof(NamedBuildTarget)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.FieldType == typeof(NamedBuildTarget) && !field.IsDefined(typeof(ObsoleteAttribute)))
            .Select(field => (NamedBuildTarget)field.GetValue(null))
            .Where(target => target != NamedBuildTarget.Unknown)
            .ToArray();

        [SettingsProvider]
        public static SettingsProvider CreateProvider()
        {
            return new SettingsProvider(SettingsPath, SettingsScope.Project)
            {
                activateHandler = (_, root) =>
                {
                    var instance = CreateInstance<ElympicsSettings>();
                    if (instance.settingsUxml != null)
                        root.Add(PrepareInspectorTree(instance.settingsUxml));
                },
                keywords = new HashSet<string>(new[] { "Elympics", "Game", "Define" })
            };
        }

        private const string SettingsPath = "Project/Elympics";

        internal static void Open() => SettingsService.OpenProjectSettings(SettingsPath);

        private static void BuildGamesSection(VisualElement settingsTree)
        {
            var noConfigInfo = settingsTree.Q<VisualElement>("no-config-info");
            var createConfigButton = settingsTree.Q<Button>("create-config-button");
            var gamesContainer = settingsTree.Q<VisualElement>("games-container");
            var gamesButtons = settingsTree.Q<VisualElement>("games-buttons");
            var createGameButton = settingsTree.Q<Button>("create-game-button");
            var importGamesButton = settingsTree.Q<Button>("import-games-button");
            var gameConfigContainer = settingsTree.Q<VisualElement>("game-config-container");

            ElympicsGameConfig? selectedGame = null;
            ElympicsGameConfig? shownGame = null;

            createConfigButton.clicked += () =>
            {
                _ = ElympicsTools.CreateConfigAsset();
                Refresh();
            };
            createGameButton.clicked += () =>
            {
                if (ElympicsConfig.Load() is not { } config)
                    return;
                ElympicsTools.EnsureElympicsResourcesDirectoryExists();
                var path = AssetDatabase.GenerateUniqueAssetPath($"{ElympicsConfig.ElympicsResourcesPath}/{GameConfigList.DefaultGameConfigFileName}");
                selectedGame = GameConfigList.CreateGameConfig(config, path);
                Refresh();
            };
            importGamesButton.clicked += () =>
            {
                if (ElympicsConfig.Load() is not { } config)
                    return;
                var added = GameConfigList.Import(config, GameConfigList.LoadProjectGameConfigs());
                if (added == 0)
                    ElympicsLogger.LogWarning($"No new {nameof(ElympicsGameConfig)} found in assets");
                Refresh();
            };

            Refresh();

            void Refresh()
            {
                var config = ElympicsConfig.Load();
                var hasConfig = config != null;
                noConfigInfo.style.display = hasConfig ? DisplayStyle.None : DisplayStyle.Flex;
                createConfigButton.style.display = hasConfig ? DisplayStyle.None : DisplayStyle.Flex;
                gamesButtons.style.display = hasConfig ? DisplayStyle.Flex : DisplayStyle.None;
                gamesContainer.Clear();

                if (config == null)
                {
                    ShowGameConfig(null);
                    return;
                }

                var games = config.availableGames;
                var activeGame = config.GetCurrentGameConfig();
                if (selectedGame == null || !games.Contains(selectedGame))
                    selectedGame = activeGame;

                if (games.Count == 0)
                    gamesContainer.Add(new HelpBox("There is no game config yet. Create one or find the ones in this project.", HelpBoxMessageType.Info));
                foreach (var game in games.Where(game => game != null))
                    gamesContainer.Add(CreateGameRow(config, game, game == activeGame, game == selectedGame));

                ShowGameConfig(selectedGame);
            }

            VisualElement CreateGameRow(ElympicsConfig config, ElympicsGameConfig game, bool isActive, bool isSelected)
            {
                var row = new VisualElement();
                row.style.flexDirection = FlexDirection.Row;
                row.style.alignItems = Align.Center;
                row.style.paddingLeft = 4;
                row.style.paddingRight = 4;
                row.style.paddingTop = 2;
                row.style.paddingBottom = 2;
                if (isSelected)
                    row.style.backgroundColor = new Color(0.5f, 0.5f, 0.5f, 0.25f);
                row.RegisterCallback<ClickEvent>(_ =>
                {
                    selectedGame = game;
                    Refresh();
                });

                var displayName = string.IsNullOrEmpty(game.GameName) ? game.name : game.GameName;
                var name = new Label(displayName) { tooltip = displayName };
                name.style.unityFontStyleAndWeight = isActive ? FontStyle.Bold : FontStyle.Normal;
                name.style.flexGrow = 1;
                name.style.flexShrink = 1;
                name.style.flexBasis = 0;
                name.style.minWidth = 0;
                name.style.overflow = Overflow.Hidden;
                name.style.textOverflow = TextOverflow.Ellipsis;
                row.Add(name);

                var id = new Label(game.GameId);
                id.AddToClassList(GameIdClassName);
                id.RegisterCallback<GeometryChangedEvent>(AlignGameIds);
                id.style.opacity = 0.7f;
                id.style.flexShrink = 0;
                id.style.marginLeft = 6;
                id.style.marginRight = 6;
                row.Add(id);

                if (isActive)
                {
                    var activeLabel = new Label("Active");
                    activeLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
                    activeLabel.style.unityTextAlign = TextAnchor.MiddleCenter;
                    row.Add(SizeActionColumn(activeLabel, MakeActiveColumnWidth));
                    row.Add(SizeActionColumn(new VisualElement(), RemoveColumnWidth));
                }
                else
                {
                    var makeActive = new Button(() =>
                    {
                        GameConfigList.MakeActive(config, config.availableGames.IndexOf(game));
                        Refresh();
                    })
                    { text = "Make active" };
                    row.Add(SizeActionColumn(makeActive, MakeActiveColumnWidth));

                    var remove = new Button(() =>
                    {
                        GameConfigList.Remove(config, game);
                        Refresh();
                    })
                    { text = "Remove", tooltip = "Takes the game out of the list. Its asset stays in the project." };
                    row.Add(SizeActionColumn(remove, RemoveColumnWidth));
                }
                return row;
            }

            // Widens every game ID to the longest one, so the buttons line up.
            void AlignGameIds(GeometryChangedEvent evt)
            {
                ((VisualElement)evt.target).UnregisterCallback<GeometryChangedEvent>(AlignGameIds);
                var ids = gamesContainer.Query<Label>(className: GameIdClassName).ToList();
                var width = ids.Select(label => label.layout.width).DefaultIfEmpty().Max();
                foreach (var label in ids)
                    label.style.minWidth = width;
            }

            static VisualElement SizeActionColumn(VisualElement element, float width)
            {
                element.style.width = width;
                element.style.flexShrink = 0;
                element.style.marginLeft = 2;
                element.style.marginRight = 2;
                return element;
            }

            void ShowGameConfig(ElympicsGameConfig? game)
            {
                if (game == shownGame && (game == null || gameConfigContainer.childCount > 0))
                    return;
                gameConfigContainer.Clear();
                shownGame = game;
                if (game == null)
                    return;
                var title = new Label($"{(string.IsNullOrEmpty(game.GameName) ? game.name : game.GameName)} settings");
                title.style.fontSize = 14;
                title.style.unityFontStyleAndWeight = FontStyle.Bold;
                title.style.marginBottom = 4;
                gameConfigContainer.Add(title);
                gameConfigContainer.Add(new InspectorElement(game));
            }
        }

        private static VisualElement PrepareInspectorTree(VisualTreeAsset sourceTree)
        {
            VisualElement settingsTree = sourceTree.CloneTree();

            BuildGamesSection(settingsTree);

            var scriptingDefinesContainer = settingsTree.Q<VisualElement>("scripting-defines-container");
            // Lists come from every package (the SDK's first) and from Assets.
            var defineListPaths = AssetDatabase.FindAssets($"t:{nameof(ElympicsDefineList)}", new[] { "Assets", "Packages" })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Distinct()
                .OrderBy(path => !path.StartsWith(SdkPackagePath))
                .ThenBy(path => path);
            foreach (var defineListPath in defineListPaths)
                foreach (var define in AssetDatabase.LoadAssetAtPath<ElympicsDefineList>(defineListPath))
                    scriptingDefinesContainer.Add(CreateDefineRow(define));
            scriptingDefinesContainer.RegisterCallback<GeometryChangedEvent>(AlignToggleLabels);

            return settingsTree;

            // Widens the label column to the longest define name, so all checkboxes line up.
            static void AlignToggleLabels(GeometryChangedEvent evt)
            {
                var container = (VisualElement)evt.target;
                container.UnregisterCallback<GeometryChangedEvent>(AlignToggleLabels);
                var labels = container.Query<Label>(className: Toggle.labelUssClassName).ToList();
                var width = labels.Select(label => label.layout.width).DefaultIfEmpty().Max();
                foreach (var label in labels)
                    label.style.minWidth = width;
            }

            static VisualElement CreateDefineRow(ElympicsDefineList.ElympicsDefineDescription define)
            {
                var name = define.Name;
                var usesAllTargets = define.BuildTargets.Count == 0;
                var targets = usesAllTargets
                    ? AllNamedBuildTargets
                    : define.BuildTargets.Select(ParseNamedBuildTarget).OfType<NamedBuildTarget>().ToArray();

                var toggle = new Toggle(name);
                toggle.labelElement.style.minWidth = 250; // Unity's default label width in Project Settings
                toggle.style.marginLeft = 0;
                var definedCount = targets.Count(target =>
                {
                    PlayerSettings.GetScriptingDefineSymbols(target, out var defines);
                    return defines.Contains(name);
                });
                toggle.SetValueWithoutNotify(targets.Length > 0 && definedCount == targets.Length);
                toggle.showMixedValue = definedCount > 0 && definedCount < targets.Length;
                _ = toggle.RegisterValueChangedCallback(evt =>
                {
                    toggle.showMixedValue = false;
                    foreach (var target in targets)
                    {
                        PlayerSettings.GetScriptingDefineSymbols(target, out var currentDefines);
                        PlayerSettings.SetScriptingDefineSymbols(target, evt.newValue
                            ? currentDefines.Append(name).Distinct().ToArray()
                            : currentDefines.Where(s => s != name).ToArray());
                    }
                });

                var targetLabel = new Label(usesAllTargets ? "all build targets" : string.Join(", ", targets.Select(target => target.TargetName)));
                targetLabel.style.unityFontStyleAndWeight = FontStyle.Italic;
                targetLabel.style.alignSelf = Align.Center;
                targetLabel.style.marginLeft = 4;
                var header = new VisualElement();
                header.style.flexDirection = FlexDirection.Row;
                header.Add(toggle);
                header.Add(targetLabel);

                var description = new Label(define.Description);
                description.style.whiteSpace = WhiteSpace.Normal;
                description.style.marginLeft = 18;
                description.style.marginBottom = 6;
                description.style.opacity = 0.8f;

                var row = new VisualElement();
                row.Add(header);
                row.Add(description);
                return row;
            }

            static NamedBuildTarget? ParseNamedBuildTarget(string targetName)
            {
                if (targetName == NamedBuildTarget.Server.TargetName)
                    return NamedBuildTarget.Server;
                if (Enum.TryParse<BuildTargetGroup>(targetName, out var group) && group != BuildTargetGroup.Unknown)
                    return NamedBuildTarget.FromBuildTargetGroup(group);
                ElympicsLogger.LogWarning($"Unknown build target \"{targetName}\" in an {nameof(ElympicsDefineList)}.");
                return null;
            }
        }
    }
}
