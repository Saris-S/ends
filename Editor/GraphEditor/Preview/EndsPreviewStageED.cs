#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace ALTUSHKA.EasyNodeDialogSystem.Editor
{
    /// <summary> Shared character composition and drawing for local Line and whole-dialog editor previews. </summary>
    internal sealed class EndsPreviewStageED
    {
        internal const float WIDTH = 1920;
        internal const float HEIGHT = 1080;
        private readonly Dictionary<string, CharacterActionData> _portraits = new Dictionary<string, CharacterActionData>(StringComparer.Ordinal);
        internal IReadOnlyDictionary<string, CharacterActionData> Portraits => _portraits;

        internal void Apply(IReadOnlyList<CharacterActionData> actions)
        {
            foreach (CharacterActionData action in actions ?? Array.Empty<CharacterActionData>())
            {
                if (action == null || string.IsNullOrEmpty(action.CharacterName) || DialogReferenceUtility.IsMissing(action.ReferenceState)) continue;
                if (action.Action == CharacterAction.Hide) _portraits.Remove(action.CharacterName);
                else _portraits[action.CharacterName] = action;
            }
        }

        internal EndsPreviewStageED Clone()
        {
            var copy = new EndsPreviewStageED();

            foreach (KeyValuePair<string, CharacterActionData> item in _portraits)
            {
                copy._portraits.Add(item.Key, item.Value);
            }

            return copy;
        }

        internal static Rect Fit(Rect area, Vector2? resolution = null)
        {
            Vector2 size = resolution ?? new Vector2(WIDTH, HEIGHT);
            float width = Mathf.Max(0, Mathf.Min(area.width, area.height * size.x / size.y));
            float height = width * size.y / size.x;

            return new Rect(area.center.x - width * 0.5f, area.center.y - height * 0.5f, width, height);
        }

        internal static Texture2D GetTexture(Sprite sprite, out Rect coordinates)
        {
            coordinates = default;

            if (sprite == null) return null;

            Texture2D texture = UnityEditor.Sprites.SpriteUtility.GetSpriteTexture(sprite, false);

            if (texture == null) return null;

            Rect rectangle = sprite.rect;
            coordinates = new Rect(rectangle.x / texture.width, rectangle.y / texture.height, rectangle.width / texture.width, rectangle.height / texture.height);

            return texture;
        }

        internal static void DrawSprite(Rect screen, CharacterActionData action, Sprite sprite, float opacity = 1, Vector2? resolution = null)
        {
            if (action == null) return;

            Texture2D texture = GetTexture(sprite, out Rect coordinates);

            if (texture == null) return;

            Vector2 canvas = resolution ?? new Vector2(WIDTH, HEIGHT);
            float fit = Mathf.Min(canvas.x / sprite.rect.width, canvas.y / sprite.rect.height);
            float scale = screen.width / canvas.x;
            Vector2 size = sprite.rect.size * fit * action.Zoom * scale;
            Vector2 center = screen.size * 0.5f + new Vector2(action.PosX, -action.PosY) * scale;
            Color previous = GUI.color;
            GUI.BeginGroup(screen);

            try
            {
                GUI.color = new Color(previous.r, previous.g, previous.b, previous.a * opacity);
                GUI.DrawTextureWithTexCoords(new Rect(center - size * 0.5f, size), texture, coordinates, true);
            }
            finally
            {
                GUI.color = previous;
                GUI.EndGroup();
            }
        }
    }
}
#endif