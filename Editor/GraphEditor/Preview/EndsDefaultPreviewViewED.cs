#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace ALTUSHKA.EasyNodeDialogSystem.Editor
{
    internal interface IEndsPreviewViewED
    {
        bool NeedsRepaint { get; }
        void Draw(Rect area, EndsDialogPreviewSessionED session, Action next, Action<int, bool> choose);
    }

    /// <summary> Standard ENDS screen layout, presentation is independent of the editor-only execution session. </summary>
    internal sealed class EndsDefaultPreviewViewED : IEndsPreviewViewED
    {
        private const float SCREEN_MARGIN_RATIO = 0.025f;
        private const float CHOICE_WIDTH_RATIO = 0.5f;
        private const float DEFAULT_REVEAL_SPEED = 40;
        private const int BUTTON_HEIGHT = 28;
        private const int BUTTON_GAP = 5;
        private const int TEXT_PADDING = 12;
        private const float TEXT_INSET_RATIO = 0.1f;
        private const float NAME_MAX_WIDTH_RATIO = 0.5f;
        private const int NAME_MIN_HEIGHT = 24;
        private const int FORCE_BUTTON_WIDTH = 50;
        private const int SCROLLBAR_WIDTH = 16;
        private const string WINDOW_PREFAB_GUID = "736b282fa1bda9144bac0307a6d9d0c0";
        private static readonly Color BACKGROUND_COLOR = new Color(0.18f, 0.18f, 0.18f);
        private readonly Dictionary<string, Sprite> _sprites = new Dictionary<string, Sprite>(StringComparer.Ordinal);
        private EndsDialogPreviewSessionED _session;
        private EndsPreviewStageED _previous = new EndsPreviewStageED();
        private EndsPreviewStageED _current = new EndsPreviewStageED();
        private int _revision = -1;
        private int _stageRevision = -1;
        private double _started;
        private float _revealLength;
        private bool _revealed;
        private Vector2 _choiceScroll;
        private Vector2 _textScroll;
        private PanelImage _textbar;
        private PanelImage _namebar;
        internal bool InstantText = true;
        internal bool Animate;
        internal float AnimationSeconds = 0.25f;
        internal Vector2 Resolution = new Vector2(EndsPreviewStageED.WIDTH, EndsPreviewStageED.HEIGHT);
        internal Rect BlockedInputRect;
        internal bool TechnicalInfoVisible;
        public bool NeedsRepaint => Animate && EditorApplication.timeSinceStartup - _started < AnimationSeconds || !InstantText && !_revealed && EditorApplication.timeSinceStartup - _started < _revealLength;

        private sealed class PanelImage
        {
            internal Texture2D Texture;
            internal Rect Coordinates;
            internal float Aspect = 5;
            internal float WidthRatio = 0.8f;

            internal PanelImage(Sprite sprite)
            {
                Texture = EndsPreviewStageED.GetTexture(sprite, out Coordinates);

                if (Texture == null) return;

                Vector2 minimum = new Vector2(float.MaxValue, float.MaxValue);
                Vector2 maximum = new Vector2(float.MinValue, float.MinValue);

                foreach (Vector2 vertex in sprite.vertices)
                {
                    Vector2 pixel = vertex * sprite.pixelsPerUnit + sprite.pivot + sprite.rect.position;
                    minimum = Vector2.Min(minimum, pixel);
                    maximum = Vector2.Max(maximum, pixel);
                }

                if (maximum.x > minimum.x && maximum.y > minimum.y) Coordinates = new Rect(minimum.x / Texture.width, minimum.y / Texture.height, (maximum.x - minimum.x) / Texture.width, (maximum.y - minimum.y) / Texture.height);

                Aspect = Coordinates.width * Texture.width / (Coordinates.height * Texture.height);
                WidthRatio = Coordinates.width * Texture.width / sprite.rect.width;
            }

            internal void Draw(Rect area, bool flipped = false)
            {
                if (Texture == null) { EditorGUI.DrawRect(area, Color.black); return; }

                Rect coordinates = Coordinates;

                if (flipped) coordinates = new Rect(coordinates.x, coordinates.yMax, coordinates.width, -coordinates.height);

                GUI.DrawTextureWithTexCoords(area, Texture, coordinates, true);
            }
        }

        internal EndsDefaultPreviewViewED()
        {
            RefreshSkin();
        }

        internal void RefreshSkin()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(WINDOW_PREFAB_GUID));
            Sprite textbar = null;
            Sprite namebar = null;

            if (prefab != null)
            {
                foreach (Component component in prefab.GetComponentsInChildren<Component>(true))
                {
                    if (component == null || component.GetType().FullName != "UnityEngine.UI.Image") continue;
                    if (component.name != "Textbar" && component.name != "Namebar") continue;

                    using (var serialized = new SerializedObject(component))
                    {
                        Sprite sprite = serialized.FindProperty("m_Sprite").objectReferenceValue as Sprite;

                        if (component.name == "Textbar") textbar = sprite;
                        else namebar = sprite;
                    }
                }
            }

            _textbar = new PanelImage(textbar);
            _namebar = new PanelImage(namebar ?? textbar);
        }

        internal static Rect LayoutChoices(IReadOnlyList<EndsDialogPreviewSessionED.Option> options, Rect area, GUIStyle style, out List<Rect> rows, bool alignRight = false)
        {
            float width = Mathf.Max(1, area.width * CHOICE_WIDTH_RATIO);
            float availableHeight = Mathf.Max(0, area.height);
            float contentWidth = width;
            float height = 0;
            rows = new List<Rect>();

            for (int pass = 0; pass < 2; pass++)
            {
                rows.Clear();
                height = 0;

                foreach (EndsDialogPreviewSessionED.Option option in options)
                {
                    float textWidth = contentWidth;

                    if (!option.Available) textWidth -= FORCE_BUTTON_WIDTH + BUTTON_GAP;

                    float rowHeight = Mathf.Max(BUTTON_HEIGHT, style.CalcHeight(new GUIContent(option.Text), Mathf.Max(1, textWidth)));
                    rows.Add(new Rect(0, height, contentWidth, rowHeight));
                    height += rowHeight + BUTTON_GAP;
                }

                if (rows.Count > 0) height -= BUTTON_GAP;
                if (pass == 0 && height > availableHeight) contentWidth = Mathf.Max(1, width - SCROLLBAR_WIDTH);
                else break;
            }

            float viewportHeight = Mathf.Min(height, availableHeight);

            float x = area.center.x - width * 0.5f;

            if (alignRight) x = area.xMax - width;

            return new Rect(x, area.center.y - viewportHeight * 0.5f, width, viewportHeight);
        }

        public void Draw(Rect area, EndsDialogPreviewSessionED session, Action next, Action<int, bool> choose)
        {
            if (_session != session || _revision != session.LineRevision)
            {
                _previous = _current;
                _current = session.Stage.Clone();
                _session = session;
                _revision = session.LineRevision;
                _stageRevision = session.StageRevision;
                _started = EditorApplication.timeSinceStartup;
                _revealLength = (session.Line?.Text?.Length ?? 0) / DEFAULT_REVEAL_SPEED;
                _revealed = session.Line?.IsInstant == true;
                _textScroll = Vector2.zero;
                _sprites.Clear();
            }
            else if (_stageRevision != session.StageRevision)
            {
                _current = session.Stage.Clone();
                _previous = _current;
                _stageRevision = session.StageRevision;
            }

            EditorGUI.DrawRect(area, BACKGROUND_COLOR);
            Rect screen = EndsPreviewStageED.Fit(area, Resolution);
            Rect blockedInput = BlockedInputRect;
            blockedInput.position -= screen.position;

            if (screen.width <= 0 || screen.height <= 0) return;

            Handles.DrawSolidRectangleWithOutline(screen, BACKGROUND_COLOR, new Color(0.38f, 0.38f, 0.38f));
            GUI.BeginGroup(screen);

            try
            {
                screen.position = Vector2.zero;
                float progress = 1;

                if (Animate) progress = Mathf.Clamp01((float)(EditorApplication.timeSinceStartup - _started) / Mathf.Max(0.01f, AnimationSeconds));

                var characters = new HashSet<string>(_current.Portraits.Keys, StringComparer.Ordinal);

                if (progress < 1) characters.UnionWith(_previous.Portraits.Keys);

                foreach (string name in characters)
                {
                    _previous.Portraits.TryGetValue(name, out CharacterActionData before);
                    _current.Portraits.TryGetValue(name, out CharacterActionData after);
                    CharacterActionData action = after ?? before;
                    float opacity = 1;

                    if (after == null) opacity = 1 - progress;
                    else if (before == null) opacity = progress;
                    else if (progress < 1) action = new CharacterActionData { CharacterName = after.CharacterName, EmotionName = after.EmotionName, PosX = Mathf.Lerp(before.PosX, after.PosX, progress),
                        PosY = Mathf.Lerp(before.PosY, after.PosY, progress), Zoom = Mathf.Lerp(before.Zoom, after.Zoom, progress) };

                    string key = action.CharacterName + "/" + action.EmotionName;

                    if (!_sprites.TryGetValue(key, out Sprite sprite))
                    {
                        sprite = session.Snapshot.GetSprite(action.CharacterName, action.EmotionName);
                        _sprites.Add(key, sprite);
                    }

                    EndsPreviewStageED.DrawSprite(screen, action, sprite, opacity, Resolution);
                }

                float margin = screen.width * SCREEN_MARGIN_RATIO;
                float barWidth = Mathf.Min(screen.width - margin * 2, screen.width * _textbar.WidthRatio);
                float barHeight = barWidth / _textbar.Aspect;
                Rect bar = new Rect((screen.width - barWidth) * 0.5f, screen.height - barHeight - margin, barWidth, barHeight);
                _textbar.Draw(bar);
                var speakerStyle = new GUIStyle(EditorStyles.boldLabel) { fontSize = 15, clipping = TextClipping.Clip };
                speakerStyle.normal.textColor = session.Line?.SpeakerColor ?? Color.white;
                string speaker = session.Line?.SpeakerDisplayName ?? "";
                float nameWidth = Mathf.Clamp(speakerStyle.CalcSize(new GUIContent(speaker)).x + TEXT_PADDING * 4, _namebar.Aspect * NAME_MIN_HEIGHT, bar.width * NAME_MAX_WIDTH_RATIO);
                float nameHeight = nameWidth / _namebar.Aspect;

                if (!string.IsNullOrEmpty(speaker))
                {
                    Rect name = new Rect(bar.x + bar.width * TEXT_INSET_RATIO, bar.y - nameHeight - BUTTON_GAP, nameWidth, nameHeight);
                    _namebar.Draw(name, true);
                    speakerStyle.alignment = TextAnchor.MiddleCenter;
                    GUI.Label(name, speaker, speakerStyle);
                }

                string text = session.Line?.Text ?? "";

                if (!InstantText && !_revealed && session.Line?.IsInstant != true)
                {
                    int visible = Mathf.Min(text.Length, Mathf.FloorToInt((float)(EditorApplication.timeSinceStartup - _started) * DEFAULT_REVEAL_SPEED));
                    text = text.Substring(0, visible);
                }

                var textStyle = new GUIStyle(EditorStyles.wordWrappedLabel) { fontSize = 14, richText = true };
                textStyle.normal.textColor = Color.white;
                Rect textViewport = new Rect(bar.x + bar.width * TEXT_INSET_RATIO, bar.y + TEXT_PADDING, bar.width * (1 - TEXT_INSET_RATIO * 2), Mathf.Max(1, bar.height - TEXT_PADDING * 2));
                float textWidth = textViewport.width - TEXT_PADDING * 2;
                Rect textContent = new Rect(0, 0, textWidth, Mathf.Max(textViewport.height, textStyle.CalcHeight(new GUIContent(text), textWidth)));
                _textScroll = GUI.BeginScrollView(textViewport, _textScroll, textContent);
                GUI.Label(textContent, text, textStyle);
                GUI.EndScrollView();

                if (session.Node?.NodeType == NodeType.Choice && !session.Stopped)
                {
                    var choiceStyle = new GUIStyle(GUI.skin.button) { wordWrap = true, alignment = TextAnchor.MiddleCenter, fixedHeight = 0, padding = new RectOffset(TEXT_PADDING, TEXT_PADDING, BUTTON_GAP * 2, BUTTON_GAP * 2) };
                    float choiceBottom = bar.y - BUTTON_GAP;

                    if (!string.IsNullOrEmpty(speaker)) choiceBottom -= nameHeight + BUTTON_GAP;

                    Rect choiceArea = new Rect(BUTTON_GAP, BUTTON_GAP, Mathf.Max(0, screen.width - BUTTON_GAP * 2), Mathf.Max(0, choiceBottom - BUTTON_GAP));
                    Rect viewport = LayoutChoices(session.Options, choiceArea, choiceStyle, out List<Rect> rows, TechnicalInfoVisible);
                    Rect content = new Rect(0, 0, rows[0].width, rows[rows.Count - 1].yMax);
                    _choiceScroll = GUI.BeginScrollView(viewport, _choiceScroll, content);

                    try
                    {
                        for (int i = 0; i < session.Options.Count; i++)
                        {
                            EndsDialogPreviewSessionED.Option option = session.Options[i];
                            Rect row = rows[i];
                            float forceWidth = 0;

                            if (!option.Available) forceWidth = FORCE_BUTTON_WIDTH + BUTTON_GAP;

                            using (new EditorGUI.DisabledScope(!option.Available))
                            {
                                if (GUI.Button(new Rect(row.x, row.y, row.width - forceWidth, row.height), new GUIContent(option.Text, option.Reason), choiceStyle)) choose(option.Index, false);
                            }

                            if (!option.Available && GUI.Button(new Rect(row.xMax - FORCE_BUTTON_WIDTH, row.y, FORCE_BUTTON_WIDTH, row.height), new GUIContent("Force", "Debug override, bypasses availability and is recorded in history."))) choose(option.Index, true);
                        }
                    }
                    finally
                    {
                        GUI.EndScrollView();
                    }
                }
                Event current = Event.current;

                if (!session.Stopped && session.Node?.NodeType != NodeType.Choice && current.type == EventType.MouseUp && current.button == 0 && screen.Contains(current.mousePosition) && !blockedInput.Contains(current.mousePosition))
                {
                    if (!InstantText && !_revealed && EditorApplication.timeSinceStartup - _started < _revealLength) _revealed = true;
                    else next();

                    current.Use();
                }
            }
            finally
            {
                GUI.EndGroup();
            }
        }
    }
}
#endif