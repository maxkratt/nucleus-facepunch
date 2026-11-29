using UnityEditor;

namespace Nucleus.Integrations.Facepunch.Samples.DedicatedServer.Editor
{
    /// <summary>
    /// Inspector presentation for <see cref="ServerBrowserPanel"/>: the bootstrap, transport manager and transport it drives, and the search timeout.
    /// </summary>
    [CustomEditor(typeof(ServerBrowserPanel))]
    public class ServerBrowserPanelEditor : UnityEditor.Editor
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
        /// How long one search waits for servers to answer, in seconds.
        /// </summary>
        private SerializedProperty _searchTimeoutSecondsSerializedProperty;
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
            EditorGUILayout.PropertyField(_searchTimeoutSecondsSerializedProperty);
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
            _searchTimeoutSecondsSerializedProperty = serializedObject.FindProperty("_searchTimeoutSeconds");
            _guiSkinSerializedProperty = serializedObject.FindProperty("_guiSkin");
        }
    }
}
