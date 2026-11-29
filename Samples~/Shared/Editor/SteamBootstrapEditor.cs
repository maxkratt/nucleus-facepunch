using UnityEditor;
using UnityEngine;

namespace Nucleus.Integrations.Facepunch.Samples.Editor
{
    /// <summary>
    /// Inspector presentation for <see cref="SteamBootstrap"/>: the App ID, then either the relaunch check or the game server option
    /// with its ports and listing, and whether Steam is up and the local SteamID while playing.
    /// </summary>
    [CustomEditor(typeof(SteamBootstrap))]
    public class SteamBootstrapEditor : UnityEditor.Editor
    {
        /// <summary>
        /// The script reference the inspector's first row shows.
        /// </summary>
        private SerializedProperty _scriptSerializedProperty;
        /// <summary>
        /// The App ID Steam starts the game under.
        /// </summary>
        private SerializedProperty _appIdSerializedProperty;
        /// <summary>
        /// Whether this bootstrap signs in as a dedicated game server.
        /// </summary>
        private SerializedProperty _gameServerEnabledSerializedProperty;
        /// <summary>
        /// Whether a build started outside Steam is relaunched through Steam, shown only while not a game server.
        /// </summary>
        private SerializedProperty _relaunchThroughSteamEnabledSerializedProperty;
        /// <summary>
        /// The game server's port.
        /// </summary>
        private SerializedProperty _gameServerPortSerializedProperty;
        /// <summary>
        /// The game server's query port.
        /// </summary>
        private SerializedProperty _gameServerQueryPortSerializedProperty;
        /// <summary>
        /// The game's folder name, which Steam's server browser matches servers by.
        /// </summary>
        private SerializedProperty _gameServerModDirectorySerializedProperty;
        /// <summary>
        /// The game's description, shown in Steam's server browser.
        /// </summary>
        private SerializedProperty _gameServerDescriptionSerializedProperty;

        /// <inheritdoc/>
        public override void OnInspectorGUI()
        {
            // Drawn here rather than by Nucleus, whose script row adds a second help button that ignores this component's HelpURL.
            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.PropertyField(_scriptSerializedProperty);

            serializedObject.Update();
            EditorGUILayout.PropertyField(_appIdSerializedProperty);

            // The relaunch check is the user's Steam only, so a game server hides it.
            if (!_gameServerEnabledSerializedProperty.boolValue)
                EditorGUILayout.PropertyField(_relaunchThroughSteamEnabledSerializedProperty, new GUIContent("Relaunch Through Steam"));

            EditorGUILayout.PropertyField(_gameServerEnabledSerializedProperty, new GUIContent("Game Server", _gameServerEnabledSerializedProperty.tooltip));

            using (new EditorGUI.IndentLevelScope())
            {
                if (_gameServerEnabledSerializedProperty.boolValue)
                {
                    EditorGUILayout.PropertyField(_gameServerPortSerializedProperty);
                    EditorGUILayout.PropertyField(_gameServerQueryPortSerializedProperty);
                    EditorGUILayout.PropertyField(_gameServerModDirectorySerializedProperty);
                    EditorGUILayout.PropertyField(_gameServerDescriptionSerializedProperty);
                }
            }

            serializedObject.ApplyModifiedProperties();

            if (!EditorApplication.isPlaying)
                return;

            SteamBootstrap steamBootstrap = (SteamBootstrap)target;

            EditorGUILayout.LabelField("Steam Initialized", steamBootstrap.IsSteamInitialized.ToString());
            EditorGUILayout.LabelField("SteamID", steamBootstrap.OwnSteamId.ToString());
        }

        /// <summary>
        /// Finds each serialized property once, as the inspector opens, rather than on every repaint.
        /// </summary>
        private void OnEnable()
        {
            _scriptSerializedProperty = serializedObject.FindProperty("m_Script");
            _appIdSerializedProperty = serializedObject.FindProperty("_appId");
            _gameServerEnabledSerializedProperty = serializedObject.FindProperty("_gameServerEnabled");
            _relaunchThroughSteamEnabledSerializedProperty = serializedObject.FindProperty("_relaunchThroughSteamEnabled");
            _gameServerPortSerializedProperty = serializedObject.FindProperty("_gameServerPort");
            _gameServerQueryPortSerializedProperty = serializedObject.FindProperty("_gameServerQueryPort");
            _gameServerModDirectorySerializedProperty = serializedObject.FindProperty("_gameServerModDirectory");
            _gameServerDescriptionSerializedProperty = serializedObject.FindProperty("_gameServerDescription");
        }
    }
}
