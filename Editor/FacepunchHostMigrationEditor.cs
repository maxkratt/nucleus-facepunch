using Nucleus.Integrations.Unity.Editor;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine.UIElements;

namespace Nucleus.Integrations.Unity.Facepunch.Editor
{
    /// <summary>
    /// Inspector presentation for <see cref="FacepunchHostMigration"/>: the shared host migration inspector, with the address an IP address
    /// host is reached at.
    /// </summary>
    [CustomEditor(typeof(FacepunchHostMigration))]
    [CanEditMultipleObjects]
    public class FacepunchHostMigrationEditor : NetworkHostMigrationEditor
    {
        /// <summary>
        /// The Steam heading and hosted address, shown only for a host addressed by IP address.
        /// </summary>
        private VisualElement _steamVisualElement;
        /// <summary>
        /// The transport beside the component, whose addressing decides whether the address is shown, or null when there is none.
        /// </summary>
        private FacepunchTransport _facepunchTransport;

        /// <inheritdoc/>
        /// <remarks>The transport's own edits are tracked too, since its addressing decides whether the address is shown.</remarks>
        protected override void BuildServiceSettings(VisualElement rootVisualElement)
        {
            _steamVisualElement = new();
            _steamVisualElement.Add(NucleusInspectorGUI.CreateHeading("Steam"));
            _steamVisualElement.Add(new PropertyField(serializedObject.FindProperty("_hostedAddress")));
            rootVisualElement.Add(_steamVisualElement);

            _facepunchTransport = ((FacepunchHostMigration)target).GetComponent<FacepunchTransport>();

            if (_facepunchTransport != null)
                _steamVisualElement.TrackSerializedObjectValue(new(_facepunchTransport), OnTransportChanged);
        }

        /// <inheritdoc/>
        protected override void Refresh()
        {
            base.Refresh();

            // Only a host addressed by IP address has an address of its own to publish. A mixed selection shows it, so nothing in use is hidden.
            bool isHostedAddressShown = serializedObject.isEditingMultipleObjects || _facepunchTransport == null || _facepunchTransport.Addressing is FacepunchAddressing.IpAddress;

            NucleusInspectorGUI.SetDisplayed(_steamVisualElement, isHostedAddressShown);
        }

        /// <summary>
        /// Shows or hides the address after the transport beside the component was edited.
        /// </summary>
        /// <param name="transportSerializedObject">The transport that was edited.</param>
        private void OnTransportChanged(SerializedObject transportSerializedObject) => Refresh();
    }
}
