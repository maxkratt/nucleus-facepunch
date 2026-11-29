using UnityEditor;

namespace Nucleus.Integrations.Facepunch.Samples.LobbyBrowser.Editor
{
    /// <summary>
    /// Inspector presentation for <see cref="LobbyBrowserPanel"/>: the bootstrap, transport manager and transport it drives, the hosted lobby size and the search result limit.
    /// </summary>
    [CustomEditor(typeof(LobbyBrowserPanel))]
    public class LobbyBrowserPanelEditor : UnityEditor.Editor
    {
        /// <summary>
        /// The script reference the inspector's first row shows.
        /// </summary>
        private SerializedProperty _scriptSerializedProperty;
        /// <summary>
        /// The Steam bootstrap this panel waits on.
        /// </summary>
        private SerializedProperty _steamBootstrapSerializedProperty;
        /// <summary>
        /// The transport manager this panel drives.
        /// </summary>
        private SerializedProperty _unityTransportManagerSerializedProperty;
        /// <summary>
        /// The Facepunch transport this panel drives.
        /// </summary>
        private SerializedProperty _facepunchTransportSerializedProperty;
        /// <summary>
        /// The hosted lobby's maximum member count.
        /// </summary>
        private SerializedProperty _maximumLobbyMembersSerializedProperty;
        /// <summary>
        /// The search's maximum result count.
        /// </summary>
        private SerializedProperty _maximumSearchResultsSerializedProperty;
        /// <summary>
        /// The GUI skin this panel draws with.
        /// </summary>
        private SerializedProperty _guiSkinSerializedProperty;

        /// <inheritdoc/>
        public override void OnInspectorGUI()
        {
            // Drawn here rather than by Nucleus, whose script row adds a second help button that ignores this component's HelpURL.
            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.PropertyField(_scriptSerializedProperty);

            serializedObject.Update();
            EditorGUILayout.PropertyField(_steamBootstrapSerializedProperty);
            EditorGUILayout.PropertyField(_unityTransportManagerSerializedProperty);
            EditorGUILayout.PropertyField(_facepunchTransportSerializedProperty);
            EditorGUILayout.PropertyField(_maximumLobbyMembersSerializedProperty);
            EditorGUILayout.PropertyField(_maximumSearchResultsSerializedProperty);
            EditorGUILayout.PropertyField(_guiSkinSerializedProperty);
            serializedObject.ApplyModifiedProperties();
        }

        /// <summary>
        /// Finds each serialized property once, as the inspector opens, rather than on every repaint.
        /// </summary>
        private void OnEnable()
        {
            _scriptSerializedProperty = serializedObject.FindProperty("m_Script");
            _steamBootstrapSerializedProperty = serializedObject.FindProperty("_steamBootstrap");
            _unityTransportManagerSerializedProperty = serializedObject.FindProperty("_unityTransportManager");
            _facepunchTransportSerializedProperty = serializedObject.FindProperty("_facepunchTransport");
            _maximumLobbyMembersSerializedProperty = serializedObject.FindProperty("_maximumLobbyMembers");
            _maximumSearchResultsSerializedProperty = serializedObject.FindProperty("_maximumSearchResults");
            _guiSkinSerializedProperty = serializedObject.FindProperty("_guiSkin");
        }
    }
}
