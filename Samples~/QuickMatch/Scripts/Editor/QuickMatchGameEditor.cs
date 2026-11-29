using UnityEditor;

namespace Nucleus.Integrations.Facepunch.Samples.QuickMatch.Editor
{
    /// <summary>
    /// Inspector presentation for <see cref="QuickMatchGame"/>: the bootstrap, transport manager and transport it drives.
    /// </summary>
    [CustomEditor(typeof(QuickMatchGame))]
    public class QuickMatchGameEditor : UnityEditor.Editor
    {
        /// <summary>
        /// The script reference the inspector's first row shows.
        /// </summary>
        private SerializedProperty _scriptSerializedProperty;
        /// <summary>
        /// The Steam bootstrap this game waits on.
        /// </summary>
        private SerializedProperty _steamBootstrapSerializedProperty;
        /// <summary>
        /// The transport manager this game drives.
        /// </summary>
        private SerializedProperty _unityTransportManagerSerializedProperty;
        /// <summary>
        /// The Facepunch transport this game drives.
        /// </summary>
        private SerializedProperty _facepunchTransportSerializedProperty;
        /// <summary>
        /// The GUI skin this game draws with.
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
            _guiSkinSerializedProperty = serializedObject.FindProperty("_guiSkin");
        }
    }
}
