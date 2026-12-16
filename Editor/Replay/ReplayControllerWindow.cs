using Elympics.SnapshotAnalysis;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Elympics.Editor.Replay
{
    [InitializeOnLoad]
    public class ReplayControllerWindow : EditorWindow
    {
        private const string MenuPath = "Tools/Elympics/" + EditorTitle;
        private const string EditorTitle = "Replay Controller";
        private static readonly Vector2 MinWindowSize = new Vector2Int(660, 400);

        public IReplayManipulator ReplayManipulator => _replayController;

        [SerializeField] private VisualTreeAsset uxml;
        [SerializeField] private VisualTreeAsset tickEntryTemplate;
        [SerializeField] private VisualTreeAsset inputDataTemplate;

        private TickListDisplayer _tickListDisplayer;
        private TickDataDisplayer _tickDataDisplayer;
        private EditorReplayController _replayController;

        [SerializeField] private bool _serverView;

        static ReplayControllerWindow() => ReplayControllerHooks.Host = new EditorHost();

        private sealed class EditorHost : IReplayEditorHost
        {
            public IReplayManipulator GetManipulator() => GetWindow<ReplayControllerWindow>().ReplayManipulator;
            public bool UseServerView => HasOpenInstances<ReplayControllerWindow>() && GetWindow<ReplayControllerWindow>()._serverView;
        }

        [MenuItem(MenuPath)]
        public static void OpenWindow() => _ = GetWindow<ReplayControllerWindow>();

        private void OnEnable()
        {
            minSize = MinWindowSize;
            titleContent = new GUIContent(EditorTitle);

            var serverViewToggle = new Toggle("Server view")
            {
                tooltip = "Re-simulate the recorded match with the game's server code and report where it diverges. Applies to the next replay.",
                value = _serverView,
            };
            _ = serverViewToggle.RegisterValueChangedCallback(change => _serverView = change.newValue);
            rootVisualElement.Add(serverViewToggle);

            uxml.CloneTree(rootVisualElement);

            _tickDataDisplayer = new TickDataDisplayer(rootVisualElement, inputDataTemplate);
            _tickListDisplayer = new TickListDisplayer(rootVisualElement, tickEntryTemplate, _tickDataDisplayer);
            _replayController = new EditorReplayController(rootVisualElement, _tickListDisplayer, _tickDataDisplayer);
        }
    }
}
