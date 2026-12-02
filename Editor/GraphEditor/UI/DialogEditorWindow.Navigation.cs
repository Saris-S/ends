#if UNITY_EDITOR
using UnityEngine;

namespace ALTUSHKA.EasyNodeDialogSystem.Editor
{
    public partial class DialogEditorWindowED
    {
        private DialogNode _pendingGraphFocusNode;

        #region GRAPH NAVIGATION

        internal bool FocusGraphNode(string dialogName, string nodeId = null)
        {
            DialogEntry dialog = database?.Dialogs.Find(entry => entry != null && entry.dialogName == dialogName);
            DialogNode node;

            if (string.IsNullOrEmpty(nodeId)) node = dialog?.nodes.Find(entry => entry != null && entry.NodeType == NodeType.Start);
            else node = dialog?.nodes.Find(entry => entry != null && entry.nodeId == nodeId);

            if (node == null) return false;
            if (selectedDialogName != dialogName) selectedNodes.Clear();

            selectedDialogName = dialogName;
            isEditingDialog = true;
            _pendingGraphFocusNode = node;

            if (editorRect.width > 0 && editorRect.height > 0) CenterGraphNode(node);

            Focus();
            Repaint();

            return true;
        }

        private void CenterGraphNode(DialogNode node)
        {
            Rect viewport = new Rect(Vector2.zero, editorRect.size);

            if (showConditions)
            {
                float width = Mathf.Min(CONDITION_NODE_WIDTH, viewport.width);
                viewport.x += width;
                viewport.width -= width;
            }
            if (_showChanges) viewport.width -= Mathf.Min(CONDITION_NODE_WIDTH, viewport.width);
            if (viewport.width <= 0) viewport = new Rect(Vector2.zero, editorRect.size);

            Vector2 headerCenter = node.Position + new Vector2(GetScaledNodeWidth(node) / zoomScale, NODE_TOOLBAR_HEIGHT) * 0.5f;
            editorOffset = headerCenter - viewport.center / zoomScale;
        }

        #endregion GRAPH NAVIGATION
    }
}
#endif