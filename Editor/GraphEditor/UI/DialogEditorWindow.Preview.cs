#if UNITY_EDITOR
using System;
using UnityEngine;

namespace ALTUSHKA.EasyNodeDialogSystem.Editor
{
    public partial class DialogEditorWindowED
    {
        private static readonly GUIContent _previewContent = new GUIContent("Quick Preview", "Preview the current working dialog without Play Mode. Variables and consequences stay inside the preview snapshot.");
        internal static event Action<DialogEditorWindowED> PreviewChanged;

    }
}
#endif