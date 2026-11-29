#if NUCLEUS_SAMPLES_INPUT_SYSTEM
using UnityEditor;

namespace Nucleus.Integrations.Facepunch.Samples.Editor
{
    /// <summary>
    /// Inspector presentation for <see cref="PlayerMover"/>: the move speed, the height above the ground, and where and when a fallen
    /// object is put back.
    /// </summary>
    [CustomEditor(typeof(PlayerMover))]
    public class PlayerMoverEditor : UnityEditor.Editor
    {
        /// <summary>
        /// The script reference the inspector's first row shows.
        /// </summary>
        private SerializedProperty _scriptSerializedProperty;
        /// <summary>
        /// How fast the player moves.
        /// </summary>
        private SerializedProperty _moveSpeedSerializedProperty;
        /// <summary>
        /// The height the player is held above the ground.
        /// </summary>
        private SerializedProperty _groundOffsetSerializedProperty;
        /// <summary>
        /// The height a fallen player is respawned at.
        /// </summary>
        private SerializedProperty _respawnHeightSerializedProperty;
        /// <summary>
        /// The position a fallen player is respawned at.
        /// </summary>
        private SerializedProperty _respawnPositionSerializedProperty;

        /// <inheritdoc/>
        public override void OnInspectorGUI()
        {
            // Drawn here rather than by Nucleus, whose script row adds a second help button that ignores this component's HelpURL.
            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.PropertyField(_scriptSerializedProperty);

            serializedObject.Update();
            EditorGUILayout.PropertyField(_moveSpeedSerializedProperty);
            EditorGUILayout.PropertyField(_groundOffsetSerializedProperty);
            EditorGUILayout.PropertyField(_respawnHeightSerializedProperty);
            EditorGUILayout.PropertyField(_respawnPositionSerializedProperty);
            serializedObject.ApplyModifiedProperties();
        }

        /// <summary>
        /// Finds each serialized property once, as the inspector opens, rather than on every repaint.
        /// </summary>
        private void OnEnable()
        {
            _scriptSerializedProperty = serializedObject.FindProperty("m_Script");
            _moveSpeedSerializedProperty = serializedObject.FindProperty("_moveSpeed");
            _groundOffsetSerializedProperty = serializedObject.FindProperty("_groundOffset");
            _respawnHeightSerializedProperty = serializedObject.FindProperty("_respawnHeight");
            _respawnPositionSerializedProperty = serializedObject.FindProperty("_respawnPosition");
        }
    }
}
#endif
