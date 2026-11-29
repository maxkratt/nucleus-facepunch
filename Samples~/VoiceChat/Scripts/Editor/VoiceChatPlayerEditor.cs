using UnityEditor;

namespace Nucleus.Integrations.Facepunch.Samples.VoiceChat.Editor
{
    /// <summary>
    /// Inspector presentation for <see cref="VoiceChatPlayer"/>: the push to talk key, the audio source and the lit renderer.
    /// </summary>
    [CustomEditor(typeof(VoiceChatPlayer))]
    public class VoiceChatPlayerEditor : UnityEditor.Editor
    {
        /// <summary>
        /// The script reference the inspector's first row shows.
        /// </summary>
        private SerializedProperty _scriptSerializedProperty;
        /// <summary>
        /// The key held to speak.
        /// </summary>
        private SerializedProperty _pushToTalkKeySerializedProperty;
        /// <summary>
        /// The audio source voice chat plays through.
        /// </summary>
        private SerializedProperty _audioSourceSerializedProperty;
        /// <summary>
        /// The renderer lit while this player speaks.
        /// </summary>
        private SerializedProperty _bodyRendererSerializedProperty;
        /// <summary>
        /// The name tag shown above this player.
        /// </summary>
        private SerializedProperty _playerNameTagSerializedProperty;

        /// <inheritdoc/>
        public override void OnInspectorGUI()
        {
            // Drawn here rather than by Nucleus, whose script row adds a second help button that ignores this component's HelpURL.
            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.PropertyField(_scriptSerializedProperty);

            serializedObject.Update();
            EditorGUILayout.PropertyField(_pushToTalkKeySerializedProperty);
            EditorGUILayout.PropertyField(_audioSourceSerializedProperty);
            EditorGUILayout.PropertyField(_bodyRendererSerializedProperty);
            EditorGUILayout.PropertyField(_playerNameTagSerializedProperty);
            serializedObject.ApplyModifiedProperties();
        }

        /// <summary>
        /// Finds each serialized property once, as the inspector opens, rather than on every repaint.
        /// </summary>
        private void OnEnable()
        {
            _scriptSerializedProperty = serializedObject.FindProperty("m_Script");
            _pushToTalkKeySerializedProperty = serializedObject.FindProperty("_pushToTalkKey");
            _audioSourceSerializedProperty = serializedObject.FindProperty("_audioSource");
            _bodyRendererSerializedProperty = serializedObject.FindProperty("_bodyRenderer");
            _playerNameTagSerializedProperty = serializedObject.FindProperty("_playerNameTag");
        }
    }
}
