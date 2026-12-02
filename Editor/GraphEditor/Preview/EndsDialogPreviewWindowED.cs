#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace ALTUSHKA.EasyNodeDialogSystem.Editor
{
    internal sealed class EndsDialogPreviewWindowED : EditorWindow
    {
        #region FIELDS

        private const int MIN_WIDTH = 900;
        private const int MIN_HEIGHT = 550;
        private const int INSPECTOR_MIN_WIDTH = 320;
        private const int INSPECTOR_MAX_WIDTH = 560;
        private const int TOOLBAR_BUTTON_WIDTH = 72;
        private const int INSPECTOR_DEFAULT_WIDTH = 380;
        private const int SPLITTER_WIDTH = 1;
        private const int SPLITTER_HIT_PADDING = 3;
        private const int PANEL_PADDING = 5;
        private const int DEFAULT_SCREEN_WIDTH = 960;
        private const int TOOLBAR_HEIGHT = 20;
        private const int WINDOW_CHROME_HEIGHT = TOOLBAR_HEIGHT * 3 + PANEL_PADDING;
        private const int SCREEN_MIN_SIZE = 64;
        private const int SCREEN_MAX_SIZE = 8192;
        private const int VARIABLE_VALUE_WIDTH = 115;
        private const int VARIABLE_FILTER_WIDTH = 105;
        private const int VARIABLE_HEADER_GAP = 3;
        private const int TECHNICAL_SCROLLBAR_WIDTH = 16;
        private const int TECHNICAL_STRIPE_WIDTH = 2;
        private const int TECHNICAL_BORDER_WIDTH = 1;
        private const int TECHNICAL_FOLDOUT_WIDTH = 14;
        private const float TECHNICAL_LABEL_WIDTH_RATIO = 0.4f;
        private const int SMALL_BUTTON_WIDTH = 24;
        private const double SOURCE_REFRESH_INTERVAL = 0.12;
        private const string PRESETS_KEY = "ENDS.Preview.Presets.";
        private const string WINDOW_RECT_KEY = "ENDS.Preview.WindowRect";
        private static readonly string[] INSPECTOR_TABS = { "Variables", "History" };
        [SerializeField] private DialogDatabase _source;
        [SerializeField] private DialogEditorWindowED _owner;
        [SerializeField] private string _dialogName;
        [SerializeField] private string _startNode;
        [SerializeField] private bool _fromRuntime;
        [SerializeField] private bool _voice;
        [SerializeField] private bool _onlyChanged;
        [SerializeField] private int _tab;
        [SerializeField] private string _presetName = "";
        [SerializeField] private float _inspectorWidth = INSPECTOR_DEFAULT_WIDTH;
        [SerializeField] private int _screenWidth = 1920;
        [SerializeField] private int _screenHeight = 1080;
        [SerializeField] private bool _customScreenSize;
        [SerializeField] private bool _initialStateExpanded;
        [SerializeField] private bool _technicalInfo = true;
        private EndsDialogPreviewSessionED _session;
        private EndsDefaultPreviewViewED _defaultView;
        private IEndsPreviewViewED _view;
        private string _sourceSnapshot;
        private string _error;
        private bool _sourceRefreshPending;
        private double _nextSourceRefresh;
        private Action _pendingAction;
        private Vector2 _inspectorScroll;
        private Vector2 _variablesScroll;
        private string _historySearch = "";
        private string _variableSearch = "";
        private Vector2 _technicalScroll;
        private float _technicalHeight;
        private float _technicalWidth;
        private readonly HashSet<(DialogDatabase Database, string Dialog, string Node, string Path)> _collapsedTechnicalBlocks = new HashSet<(DialogDatabase, string, string, string)>();

        #endregion FIELDS

        #region UNITY

        private void OnEnable()
        {
            minSize = new Vector2(MIN_WIDTH, MIN_HEIGHT);
            titleContent = new GUIContent("Quick Preview");
            _tab = Mathf.Clamp(_tab, 0, INSPECTOR_TABS.Length - 1);
            _defaultView = new EndsDefaultPreviewViewED();
            _view = _defaultView;
            EndsSessionED.StateChanged += OnSourceChanged;
            DialogEditorWindowED.PreviewChanged += OnGraphPreviewChanged;
            EditorApplication.projectChanged += OnProjectChanged;
            EditorApplication.update += OnEditorUpdate;
        }

        private void OnDisable()
        {
            EndsSessionED.StateChanged -= OnSourceChanged;
            DialogEditorWindowED.PreviewChanged -= OnGraphPreviewChanged;
            EditorApplication.projectChanged -= OnProjectChanged;
            EditorApplication.update -= OnEditorUpdate;
            EndsEditorAudioPreviewED.ReleaseRepaintTarget(this);
            _session?.Dispose();
            _session = null;

            if (!docked) EditorPrefs.SetString(WINDOW_RECT_KEY, JsonUtility.ToJson(new WindowGeometry { Position = position.position, Size = position.size }));
        }

        private void OnEditorUpdate()
        {
            if (_sourceRefreshPending && _session != null && _source != null && EditorApplication.timeSinceStartup >= _nextSourceRefresh && !EditorApplication.isCompiling)
            {
                _sourceRefreshPending = false;
                string content = EditorJsonUtility.ToJson(_source);

                if (content != _sourceSnapshot)
                {
                    Run(() => _session.RefreshSource(_source), false);

                    if (_error == null) _sourceSnapshot = content;

                    _dialogName = _session.StartDialog;
                }
            }

            if (_view != null && _view.NeedsRepaint) Repaint();
        }

        private void OnProjectChanged()
        {
            _defaultView.RefreshSkin();
            OnSourceChanged(_source);
        }

        private void OnGraphPreviewChanged(DialogEditorWindowED owner)
        {
            if (_owner != owner || _source == null || _session == null) return;

            try
            {
                if (_session.RefreshLiveActions((dialog, node) => owner.ReadPreviewActions(_source, dialog, node))) Repaint();
            }
            catch (Exception exception)
            {
                _error = exception.Message;
                Repaint();
            }
        }

        private void OnSourceChanged(DialogDatabase database)
        {
            if (_source == null || database != _source && EndsSessionED.SourceAsset(database) != EndsSessionED.SourceAsset(_source)) return;

            if (!_sourceRefreshPending) _nextSourceRefresh = EditorApplication.timeSinceStartup + SOURCE_REFRESH_INTERVAL;

            _sourceRefreshPending = true;
        }

        private void OnGUI()
        {
            if (_source == null)
            {
                EditorGUILayout.HelpBox("Open a dialog and click Quick Preview next to Changes.", MessageType.Info);

                return;
            }
            if (_session == null)
            {
                EditorGUILayout.HelpBox("Start a preview session. Script reloads close temporary preview sessions.", MessageType.Info);

                if (GUILayout.Button("Start preview")) Run(ReloadSnapshot);

                return;
            }

            DrawToolbar();
            DrawStartSelection();

            float bodyTop = TOOLBAR_HEIGHT * 2 + PANEL_PADDING;
            Rect body = new Rect(0, bodyTop, position.width, position.height - bodyTop);
            float inspectorWidth = Mathf.Clamp(_inspectorWidth, INSPECTOR_MIN_WIDTH, Mathf.Min(INSPECTOR_MAX_WIDTH, body.width - INSPECTOR_MIN_WIDTH));
            Rect screenArea = new Rect(body.x, body.y, Mathf.Max(0, body.width - inspectorWidth - SPLITTER_WIDTH), Mathf.Max(0, body.height - TOOLBAR_HEIGHT));
            Rect splitter = new Rect(screenArea.xMax, body.y, SPLITTER_WIDTH, body.height);
            Rect inspector = new Rect(splitter.xMax, body.y, inspectorWidth, body.height);
            _defaultView.Resolution = new Vector2(_screenWidth, _screenHeight);
            _defaultView.TechnicalInfoVisible = _technicalInfo;
            Rect screen = EndsPreviewStageED.Fit(screenArea, _defaultView.Resolution);
            Rect technical = new Rect(screen.x + PANEL_PADDING, screen.y + PANEL_PADDING, Mathf.Max(0, screen.width * 0.5f - PANEL_PADDING * 2), Mathf.Max(0, screen.height - PANEL_PADDING * 2));

            Rect blockedTechnical = technical;

            if (_technicalHeight > 0) blockedTechnical.height = Mathf.Min(blockedTechnical.height, _technicalHeight);
            if (_technicalWidth > 0) blockedTechnical.width = Mathf.Min(blockedTechnical.width, _technicalWidth);
            if (_technicalInfo) _defaultView.BlockedInputRect = blockedTechnical;
            else _defaultView.BlockedInputRect = new Rect(technical.position, new Vector2(SMALL_BUTTON_WIDTH + PANEL_PADDING * 2, TOOLBAR_HEIGHT + PANEL_PADDING * 2));

            EventType previewEvent = Event.current.type;
            bool blockPreviewInput = (Event.current.isMouse || previewEvent == EventType.ScrollWheel) && _defaultView.BlockedInputRect.Contains(Event.current.mousePosition);

            if (blockPreviewInput) Event.current.type = EventType.Ignore;

            try
            {
                _view.Draw(screenArea, _session, () => Queue(_session.Continue), (index, force) => Queue(() => _session.Choose(index, force)));
            }
            finally
            {
                if (blockPreviewInput) Event.current.type = previewEvent;
            }

            if (_technicalInfo) DrawTechnicalOverlay(technical);
            else
            {
                Rect frame = _defaultView.BlockedInputRect;
                DrawTechnicalFrame(frame);
                Rect eye = new Rect(frame.x + PANEL_PADDING, frame.y + PANEL_PADDING, SMALL_BUTTON_WIDTH, TOOLBAR_HEIGHT);

                if (GUI.Button(eye, new GUIContent(EditorGUIUtility.FindTexture("animationvisibilitytoggleoff"), "Show technical information."), EditorStyles.miniButton))
                {
                    _technicalInfo = true;
                    Repaint();
                }
            }

            string status = _session.StopReason ?? "Click the screen to continue. Unavailable options can be inspected or forced.";
            GUI.Label(new Rect(body.x, screenArea.yMax, screenArea.width, TOOLBAR_HEIGHT), status, EditorStyles.miniLabel);
            EditorGUI.DrawRect(splitter, new Color(0.12f, 0.12f, 0.12f));
            Rect splitterHit = new Rect(splitter.x - SPLITTER_HIT_PADDING, splitter.y, splitter.width + SPLITTER_HIT_PADDING * 2, splitter.height);
            EditorGUIUtility.AddCursorRect(splitterHit, MouseCursor.ResizeHorizontal);
            int splitterId = GUIUtility.GetControlID(FocusType.Passive);
            Event current = Event.current;

            if (current.type == EventType.MouseDown && current.button == 0 && splitterHit.Contains(current.mousePosition))
            {
                GUIUtility.hotControl = splitterId;
                current.Use();
            }
            else if (GUIUtility.hotControl == splitterId && current.type == EventType.MouseDrag)
            {
                _inspectorWidth = Mathf.Clamp(body.xMax - current.mousePosition.x, INSPECTOR_MIN_WIDTH, INSPECTOR_MAX_WIDTH);
                current.Use();
                Repaint();
            }
            else if (GUIUtility.hotControl == splitterId && current.type == EventType.MouseUp)
            {
                GUIUtility.hotControl = 0;
                current.Use();
            }

            Rect inspectorContent = new Rect(inspector.x + PANEL_PADDING, inspector.y, inspector.width - PANEL_PADDING * 2, inspector.height);
            GUILayout.BeginArea(inspectorContent);

            try
            {
                _tab = GUILayout.Toolbar(_tab, INSPECTOR_TABS);

                if (!string.IsNullOrEmpty(_error)) EditorGUILayout.HelpBox(_error, MessageType.Error);

                if (_tab == 0) DrawVariables(inspectorContent.width);
                else
                {
                    using (var scroll = new EditorGUILayout.ScrollViewScope(_inspectorScroll))
                    {
                        _inspectorScroll = scroll.scrollPosition;
                        DrawHistory();
                    }
                }
            }
            finally
            {
                GUILayout.EndArea();
            }

            if (_pendingAction != null)
            {
                Action action = _pendingAction;
                _pendingAction = null;
                Run(action);
                GUIUtility.ExitGUI();
            }
        }

        #endregion UNITY

        #region PREVIEW LIFETIME

        internal static void ShowPreview(DialogDatabase source, string dialogName, DialogEditorWindowED owner)
        {
            bool alreadyOpen = HasOpenInstances<EndsDialogPreviewWindowED>();
            EndsDialogPreviewWindowED window = GetWindow<EndsDialogPreviewWindowED>("Quick Preview");
            window._source = source;
            window._owner = owner;
            window._dialogName = dialogName;
            window._startNode = null;
            window._session?.Dispose();
            window._session = null;
            window.Run(window.ReloadSnapshot);

            if (!alreadyOpen)
            {
                WindowGeometry geometry = JsonUtility.FromJson<WindowGeometry>(EditorPrefs.GetString(WINDOW_RECT_KEY, "{}"));

                if (geometry.Size.x >= MIN_WIDTH && geometry.Size.y >= MIN_HEIGHT) window.position = new Rect(geometry.Position, geometry.Size);
                else window.FitWindowToScreen();
            }

            window.Show();
            window.Focus();
        }

        internal void SetView(IEndsPreviewViewED view)
        {
            _view = view ?? _defaultView;
            Repaint();
        }

        private void Queue(Action action)
        {
            _pendingAction = action;
        }

        private void Run(Action action, bool playVoice = true)
        {
            if (playVoice) EndsEditorAudioPreviewED.ReleaseRepaintTarget(this);

            _error = null;
            int revision = _session?.LineRevision ?? -1;

            try
            {
                action();

                if (playVoice && _voice && _session?.Line?.VoiceClip != null && _session.LineRevision != revision)
                {
                    EndsEditorAudioPreviewED.SetRepaintTarget(this);
                    EndsEditorAudioPreviewED.PlayFromTime(_session.Line.VoiceClip, 0);
                }
            }
            catch (Exception exception)
            {
                _error = exception.Message;
            }

            Repaint();
        }

        private void ReloadSnapshot()
        {
            string values = _session?.InitialValues.ToJson();
            var replacement = new EndsDialogPreviewSessionED(_source, _dialogName, _startNode, _fromRuntime);

            if (values != null)
            {
                EndsPreviewVariablesED initial = replacement.InitialValues.Clone();
                initial.ApplyJson(values);
                replacement.SetInitialValues(initial);
            }

            _session?.Dispose();
            _session = replacement;
            _sourceSnapshot = EditorJsonUtility.ToJson(_source);
            _sourceRefreshPending = false;
        }

        private void FitWindowToScreen()
        {
            Rect desktop = UnityEditorInternal.InternalEditorUtility.GetBoundsOfDesktopAtPoint(position.center);
            float ratio = (float)_screenWidth / _screenHeight;
            float width = Mathf.Min(DEFAULT_SCREEN_WIDTH, desktop.width - _inspectorWidth - SPLITTER_WIDTH - WINDOW_CHROME_HEIGHT);
            float height = width / ratio;

            if (height > desktop.height - WINDOW_CHROME_HEIGHT * 2)
            {
                height = desktop.height - WINDOW_CHROME_HEIGHT * 2;
                width = height * ratio;
            }

            Vector2 size = new Vector2(Mathf.Max(MIN_WIDTH, width + _inspectorWidth + SPLITTER_WIDTH), Mathf.Max(MIN_HEIGHT, height + WINDOW_CHROME_HEIGHT));
            Vector2 center = position.center;

            if (_owner != null) center = _owner.position.center;

            position = new Rect(Mathf.Clamp(center.x - size.x * 0.5f, desktop.xMin, desktop.xMax - size.x), Mathf.Clamp(center.y - size.y * 0.5f, desktop.yMin, desktop.yMax - size.y), size.x, size.y);
        }

        private void Navigate(string dialog, string node)
        {
            if (_owner == null || !_owner.FocusGraphNode(dialog, node)) _error = "The node is no longer available in the source graph. Open the source dialog or reload the preview snapshot.";
        }

        #endregion PREVIEW LIFETIME

        #region TOOLBARS

        private void DrawToolbar()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                using (new EditorGUI.DisabledScope(!_session.CanBack))
                {
                    if (GUILayout.Button(new GUIContent("← Back", "Restore the previous step, including variables and sprites."), EditorStyles.toolbarButton, GUILayout.Width(TOOLBAR_BUTTON_WIDTH))) Queue(_session.Back);
                }

                using (new EditorGUI.DisabledScope(_session.Stopped || _session.Node?.NodeType == NodeType.Choice))
                {
                    if (GUILayout.Button(new GUIContent("▸ Step", "Execute exactly one node."), EditorStyles.toolbarButton, GUILayout.Width(TOOLBAR_BUTTON_WIDTH))) Queue(() => _session.Step());
                    if (GUILayout.Button(new GUIContent("→ Next", "Continue to the next line or choice. You can also click the preview screen."), EditorStyles.toolbarButton, GUILayout.Width(TOOLBAR_BUTTON_WIDTH))) Queue(_session.Continue);
                }

                if (GUILayout.Button(new GUIContent("↻ Restart", "Restart the preview from the selected dialog and start node."), EditorStyles.toolbarButton, GUILayout.Width(TOOLBAR_BUTTON_WIDTH))) Queue(() => _session.Restart(_dialogName, _startNode));

                GUILayout.FlexibleSpace();
                DrawPlaybackMenu();
                int divisor = _screenWidth;
                int remainder = _screenHeight;

                while (remainder != 0)
                {
                    int next = divisor % remainder;
                    divisor = remainder;
                    remainder = next;
                }

                var screenContent = new GUIContent(_screenWidth + " × " + _screenHeight + " (" + _screenWidth / divisor + ":" + _screenHeight / divisor + ")", "Screen resolution and aspect ratio.");
                float screenWidth = Mathf.Ceil(EditorStyles.toolbarDropDown.CalcSize(screenContent).x);
                Rect screenRect = GUILayoutUtility.GetRect(screenContent, EditorStyles.toolbarDropDown, GUILayout.Width(screenWidth));

                if (GUI.Button(screenRect, screenContent, EditorStyles.toolbarDropDown)) PopupWindow.Show(screenRect, new ScreenPopup(this));
            }
        }

        private void DrawPlaybackMenu()
        {
            Rect playbackRect = GUILayoutUtility.GetRect(new GUIContent("Playback"), EditorStyles.toolbarDropDown, GUILayout.Width(TOOLBAR_BUTTON_WIDTH));

            if (GUI.Button(playbackRect, new GUIContent("Playback", "Configure preview text, sprite animations and voice playback."), EditorStyles.toolbarDropDown))
            {
                var menu = new GenericMenu();
                menu.AddItem(new GUIContent("Instant text"), _defaultView.InstantText, () => { _defaultView.InstantText = !_defaultView.InstantText; Repaint(); });
                menu.AddItem(new GUIContent("Animate sprites"), _defaultView.Animate, () => { _defaultView.Animate = !_defaultView.Animate; Repaint(); });
                menu.AddItem(new GUIContent("Voice"), _voice, () =>
                {
                    _voice = !_voice;

                    if (!_voice) EndsEditorAudioPreviewED.ReleaseRepaintTarget(this);

                    Repaint();
                });
                menu.DropDown(playbackRect);
            }
        }

        private void DrawStartSelection()
        {
            var labelStyle = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleLeft, fixedHeight = TOOLBAR_HEIGHT, margin = new RectOffset() };
            var popupStyle = new GUIStyle(EditorStyles.popup) { alignment = TextAnchor.MiddleLeft, fixedHeight = TOOLBAR_HEIGHT, margin = new RectOffset() };

            using (new EditorGUILayout.HorizontalScope(GUILayout.Height(TOOLBAR_HEIGHT)))
            {
                GUILayout.Label("Dialog:", labelStyle, GUILayout.Width(labelStyle.CalcSize(new GUIContent("Dialog:")).x));
                Rect dialogRect = GUILayoutUtility.GetRect(new GUIContent(_dialogName), popupStyle, GUILayout.MinWidth(TOOLBAR_BUTTON_WIDTH * 2), GUILayout.ExpandWidth(true));

                if (GUI.Button(dialogRect, _dialogName, popupStyle))
                {
                    var entries = new List<KeyValuePair<string, string>>();

                    foreach (DialogEntry dialog in _session.Snapshot.Dialogs)
                    {
                        if (dialog != null) entries.Add(new KeyValuePair<string, string>(dialog.dialogName, dialog.dialogName));
                    }

                    PopupWindow.Show(dialogRect, new SelectionPopup("Dialogs", entries, name => Run(() => { _dialogName = name; _startNode = null; _session.Restart(name); })));
                }

                string startCaption = _startNode;

                if (string.IsNullOrEmpty(startCaption)) startCaption = "Start of dialog";

                GUILayout.Space(PANEL_PADDING);
                GUILayout.Label("Start:", labelStyle, GUILayout.Width(labelStyle.CalcSize(new GUIContent("Start:")).x));
                Rect startRect = GUILayoutUtility.GetRect(new GUIContent(startCaption), popupStyle, GUILayout.Width(TOOLBAR_BUTTON_WIDTH * 2));

                if (GUI.Button(startRect, new GUIContent(startCaption, "Search nodes by ID, type or text inside the selector."), popupStyle))
                {
                    var entries = new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>(null, "Start of dialog") };
                    DialogEntry dialog = _session.Snapshot.Dialogs.Find(entry => entry != null && entry.dialogName == _dialogName);

                    foreach (DialogNode node in dialog?.nodes ?? new List<DialogNode>())
                    {
                        if (node == null || node.NodeType == NodeType.Start) continue;

                        string caption = node.nodeId + " - " + node.NodeType;

                        if (node.LineData != null) caption += " - " + node.LineData.GetTextForLanguage(_session.Language);

                        entries.Add(new KeyValuePair<string, string>(node.nodeId, caption.Replace("\n", " ")));
                    }

                    PopupWindow.Show(startRect, new SelectionPopup("Start node", entries, id => Run(() => { _startNode = id; _session.Restart(_dialogName, id); })));
                }

                List<string> languages = _session.Snapshot.AvailableLanguages;

                if (languages != null && languages.Count > 0)
                {
                    GUILayout.Space(PANEL_PADDING);
                    GUILayout.Label("Language:", labelStyle, GUILayout.Width(labelStyle.CalcSize(new GUIContent("Language:")).x));
                    int language = Mathf.Max(0, languages.IndexOf(_session.Language));
                    Rect languageRect = GUILayoutUtility.GetRect(new GUIContent(_session.Language), popupStyle, GUILayout.Width(TOOLBAR_BUTTON_WIDTH));
                    int chosen = EditorGUI.Popup(languageRect, language, languages.ToArray(), popupStyle);

                    if (chosen != language) Queue(() => { _session.Language = languages[chosen]; _session.RefreshLanguage(); });
                }

            }
        }

        #endregion TOOLBARS

        #region SELECTORS

        [Serializable]
        private sealed class WindowGeometry
        {
            public Vector2 Position;
            public Vector2 Size;
        }

        private sealed class SelectionPopup : PopupWindowContent
        {
            private const int WIDTH = 440;
            private const int HEIGHT = 360;
            private const int ROW_HEIGHT = 24;
            private readonly List<KeyValuePair<string, string>> _entries;
            private readonly Action<string> _select;
            private readonly string _title;
            private float _contentHeight;
            private string _search = "";
            private Vector2 _scroll;
            private bool _focusSearch = true;

            internal SelectionPopup(string title, List<KeyValuePair<string, string>> entries, Action<string> select)
            {
                _title = title;
                _entries = entries;
                _select = select;
                _contentHeight = entries.Count * ROW_HEIGHT;
            }

            public override Vector2 GetWindowSize() => new Vector2(WIDTH, Mathf.Min(HEIGHT, EndsPopupLayoutED.HEADER_HEIGHT + EndsPopupLayoutED.CONTENT_TOP_PADDING * 2 + ROW_HEIGHT + Mathf.Max(ROW_HEIGHT, _contentHeight)));

            public override void OnGUI(Rect rect)
            {
                EndsPopupLayoutED.DrawTitleHeader(_title, () => editorWindow.Close());
                GUILayout.Space(EndsPopupLayoutED.CONTENT_TOP_PADDING);
                EndsPopupLayoutED.BeginContentPadding();

                try
                {
                    GUI.SetNextControlName("QuickPreviewSelectorSearch");
                    _search = EditorGUILayout.TextField(_search, EditorStyles.toolbarSearchField);

                    if (_focusSearch && Event.current.type == EventType.Repaint)
                    {
                        EditorGUI.FocusTextInControl("QuickPreviewSelectorSearch");
                        _focusSearch = false;
                    }

                    using (var scroll = new EditorGUILayout.ScrollViewScope(_scroll))
                    {
                        _scroll = scroll.scrollPosition;
                        bool found = false;
                        float contentHeight = 0;
                        var style = new GUIStyle(EditorStyles.label) { wordWrap = true };

                        foreach (KeyValuePair<string, string> entry in _entries)
                        {
                            if (!string.IsNullOrEmpty(_search) && entry.Value.IndexOf(_search, StringComparison.OrdinalIgnoreCase) < 0) continue;

                            bool enter = !found && Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Return;
                            found = true;
                            float height = Mathf.Max(ROW_HEIGHT, style.CalcHeight(new GUIContent(entry.Value), WIDTH - EndsPopupLayoutED.CONTENT_SIDE_PADDING * 2 - SMALL_BUTTON_WIDTH));
                            contentHeight += height + EditorGUIUtility.standardVerticalSpacing;

                            if (GUILayout.Button(new GUIContent(entry.Value, entry.Value), style, GUILayout.Height(height)) || enter)
                            {
                                _select(entry.Key);
                                editorWindow.Close();
                                GUIUtility.ExitGUI();
                            }
                        }

                        if (!found) EditorGUILayout.HelpBox("No matching results.", MessageType.None);

                        _contentHeight = contentHeight;
                    }

                    GUILayout.Space(EndsPopupLayoutED.CONTENT_TOP_PADDING);
                }
                finally
                {
                    EndsPopupLayoutED.EndContentPadding();
                }

                if (Event.current.type == EventType.Repaint && editorWindow.position.size != GetWindowSize())
                {
                    editorWindow.position = new Rect(editorWindow.position.position, GetWindowSize());
                    editorWindow.Repaint();
                }
            }
        }

        private sealed class ScreenPopup : PopupWindowContent
        {
            private const int WIDTH = 260;
            private const int HEIGHT = EndsPopupLayoutED.HEADER_HEIGHT + EndsPopupLayoutED.CONTENT_TOP_PADDING * 2 + TOOLBAR_HEIGHT * 4;
            private const int LABEL_WIDTH = 56;
            private static readonly string[] PRESETS = { "1920 × 1080 (16:9)", "1280 × 720 (16:9)", "2560 × 1440 (16:9)", "3840 × 2160 (16:9)", "1920 × 1200 (16:10)", "1600 × 1200 (4:3)", "1080 × 1920 (9:16)", "1080 × 1080 (1:1)", "Custom" };
            private static readonly Vector2Int[] SIZES = { new Vector2Int(1920, 1080), new Vector2Int(1280, 720), new Vector2Int(2560, 1440), new Vector2Int(3840, 2160), new Vector2Int(1920, 1200), new Vector2Int(1600, 1200), new Vector2Int(1080, 1920), new Vector2Int(1080, 1080) };
            private readonly EndsDialogPreviewWindowED _owner;

            internal ScreenPopup(EndsDialogPreviewWindowED owner)
            {
                _owner = owner;
            }

            public override Vector2 GetWindowSize() => new Vector2(WIDTH, HEIGHT);

            public override void OnGUI(Rect rect)
            {
                EndsPopupLayoutED.DrawTitleHeader("Preview screen", () => editorWindow.Close());
                GUILayout.Space(EndsPopupLayoutED.CONTENT_TOP_PADDING);
                EndsPopupLayoutED.BeginContentPadding();
                float labelWidth = EditorGUIUtility.labelWidth;
                EditorGUIUtility.labelWidth = LABEL_WIDTH;

                try
                {
                    int selected = SIZES.Length;

                    if (!_owner._customScreenSize)
                    {
                        for (int i = 0; i < SIZES.Length; i++)
                        {
                            if (SIZES[i].x == _owner._screenWidth && SIZES[i].y == _owner._screenHeight) selected = i;
                        }
                    }

                    int chosen = EditorGUILayout.Popup(selected, PRESETS);

                    if (chosen != selected)
                    {
                        _owner._customScreenSize = chosen == SIZES.Length;

                        if (!_owner._customScreenSize)
                        {
                            _owner._screenWidth = SIZES[chosen].x;
                            _owner._screenHeight = SIZES[chosen].y;
                        }
                    }

                    EditorGUI.BeginChangeCheck();
                    _owner._screenWidth = Mathf.Clamp(EditorGUILayout.DelayedIntField(new GUIContent("Width", "Apply the width with Enter or by leaving this field."), _owner._screenWidth), SCREEN_MIN_SIZE, SCREEN_MAX_SIZE);
                    _owner._screenHeight = Mathf.Clamp(EditorGUILayout.DelayedIntField(new GUIContent("Height", "Apply the height with Enter or by leaving this field."), _owner._screenHeight), SCREEN_MIN_SIZE, SCREEN_MAX_SIZE);

                    if (EditorGUI.EndChangeCheck()) _owner._customScreenSize = true;

                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (GUILayout.Button("Swap dimensions"))
                        {
                            int width = _owner._screenWidth;
                            _owner._screenWidth = _owner._screenHeight;
                            _owner._screenHeight = width;
                            _owner._customScreenSize = true;
                        }

                        if (GUILayout.Button("Fit window")) _owner.FitWindowToScreen();
                    }

                    if (GUI.changed) _owner.Repaint();

                    GUILayout.Space(EndsPopupLayoutED.CONTENT_TOP_PADDING);
                }
                finally
                {
                    EditorGUIUtility.labelWidth = labelWidth;
                    EndsPopupLayoutED.EndContentPadding();
                }
            }
        }

        #endregion SELECTORS

        #region INSPECTOR

        private sealed class TechnicalRow
        {
            internal string Label;
            internal string Text;
            internal Color Color;
        }

        private sealed class TechnicalBlock
        {
            internal readonly string Title;
            internal (DialogDatabase Database, string Dialog, string Node, string Path) Key;
            internal bool Expanded = true;
            internal Color Tint = Color.gray;
            internal readonly List<TechnicalRow> Rows = new List<TechnicalRow>();
            internal readonly List<TechnicalBlock> Children = new List<TechnicalBlock>();

            internal TechnicalBlock(string title, params TechnicalRow[] rows)
            {
                Title = title;
                Rows.AddRange(rows);
            }
        }

        private static void DrawTechnicalFrame(Rect area)
        {
            Handles.DrawSolidRectangleWithOutline(area, new Color(0.14f, 0.14f, 0.14f, 0.7f), new Color(0.45f, 0.45f, 0.45f, 0.8f));
        }

        private void DrawTechnicalOverlay(Rect area)
        {
            if (area.width <= 0 || area.height <= 0) return;

            Color normal = EditorStyles.wordWrappedMiniLabel.normal.textColor;
            Color available = new Color(0.47f, 0.78f, 0.53f);
            Color unavailable = new Color(0.88f, 0.48f, 0.46f);
            Color effectColor = new Color(0.45f, 0.75f, 0.85f);
            Color automatic = new Color(0.9f, 0.72f, 0.4f);
            Color ignored = Color.white;

            if (!EditorGUIUtility.isProSkin) ignored = Color.black;

            var blocks = new List<TechnicalBlock>();

            if (_session.Stopped) blocks.Add(new TechnicalBlock("Stopped", new TechnicalRow { Label = "Reason", Text = _session.StopReason, Color = automatic }) { Tint = automatic });

            if (!_session.Stopped && _session.Node?.NodeType == NodeType.Line && _session.Node.LineData != null)
            {
                string behavior = "Waiting for player input";
                Color color = normal;

                if (_session.Node.LineData.isInstant)
                {
                    behavior = "⚡ Automatic transition";
                    color = automatic;
                }

                blocks.Add(new TechnicalBlock("Playback", new TechnicalRow { Label = "Game", Text = behavior, Color = color }, new TechnicalRow { Label = "Preview", Text = "Paused for inspection", Color = normal }) { Tint = color });
            }
            else if (!_session.Stopped && _session.Node?.NodeType == NodeType.Choice)
            {
                bool canChoose = false;

                foreach (EndsDialogPreviewSessionED.Option option in _session.Options)
                {
                    if (option.Available) canChoose = true;
                }

                string behavior = "Waiting for player choice";
                Color color = normal;

                if (!canChoose)
                {
                    behavior = "Ends because no options are available";
                    color = automatic;
                }

                blocks.Add(new TechnicalBlock("Playback", new TechnicalRow { Label = "Game", Text = behavior, Color = color }) { Tint = color });
            }

            foreach (EndsDialogPreviewSessionED.Option option in _session.Options)
            {
                string status = "False";
                Color color = unavailable;

                if (option.Available)
                {
                    status = "True";
                    color = available;
                }

                var block = new TechnicalBlock("Option " + (option.Index + 1), new TechnicalRow { Label = "Available", Text = status, Color = color }) { Tint = color };
                block.Children.Add(BuildConditionsBlock(option.Conditions, option.Summary, normal, available, unavailable, ignored));

                if (option.EffectDetails.Count > 0)
                {
                    var consequences = new TechnicalBlock("Consequences") { Tint = effectColor };

                    for (int i = 0; i < option.EffectDetails.Count; i++)
                    {
                        EndsDialogPreviewSessionED.TraceEntry detail = option.EffectDetails[i];
                        Color effectTint = effectColor;

                        if (detail.Ignored) effectTint = ignored;
                        else if (detail.Result == false) effectTint = unavailable;

                        string variable = detail.Variable;

                        if (string.IsNullOrEmpty(variable)) variable = "Not selected";

                        var consequence = new TechnicalBlock("Consequence " + (i + 1), new TechnicalRow { Label = "Variable", Text = variable, Color = normal }) { Tint = effectTint };

                        if (!string.IsNullOrEmpty(detail.Status)) consequence.Rows.Add(new TechnicalRow { Label = "Status", Text = detail.Status, Color = effectTint });
                        else
                        {
                            string before = detail.CurrentValue;
                            string after = detail.NewValue;

                            if (string.IsNullOrEmpty(before)) before = "\"\"";
                            if (string.IsNullOrEmpty(after)) after = "\"\"";

                            consequence.Rows.Add(new TechnicalRow { Label = "Current value", Text = before, Color = normal });
                            consequence.Rows.Add(new TechnicalRow { Label = "After selection", Text = after, Color = effectTint });
                        }

                        consequences.Children.Add(consequence);
                    }

                    block.Children.Add(consequences);
                }

                blocks.Add(block);
            }

            if (_session.Node?.NodeType == NodeType.Condition)
            {
                var conditions = new List<EndsDialogPreviewSessionED.TraceEntry>();
                EndsDialogPreviewSessionED.TraceEntry decision = null;
                int active = 0;

                foreach (EndsDialogPreviewSessionED.TraceEntry entry in _session.Inspection)
                {
                    if (entry.Kind == "condition")
                    {
                        conditions.Add(entry);

                        if (!entry.Ignored) active++;
                    }
                    else if (entry.Kind == "current") decision = entry;
                }

                string rule = "";

                if (active == 0) rule = "No active conditions";
                else if (active > 1)
                {
                    if (_session.Node.ConditionData.IsAndLogic) rule = "All active conditions must be True (&&).";
                    else rule = "At least one active condition must be True (||).";
                }

                blocks.Add(BuildConditionsBlock(conditions, rule, normal, available, unavailable, ignored));
                string status = "Not evaluated";
                string next = "";
                Color color = normal;

                if (decision?.Result.HasValue == true)
                {
                    status = "False";
                    next = _session.Node.ConditionData.FalseNodeId;
                    color = unavailable;

                    if (decision.Result == true)
                    {
                        status = "True";
                        next = _session.Node.ConditionData.TrueNodeId;
                        color = available;
                    }
                }

                if (string.IsNullOrEmpty(next)) next = "Not connected";

                blocks.Add(new TechnicalBlock("Result", new TechnicalRow { Label = "Conditions", Text = status, Color = color }, new TechnicalRow { Label = "Next node", Text = next, Color = normal }) { Tint = color });
            }
            else if (_session.Node?.NodeType == NodeType.Redirect)
            {
                string target = _session.Node.RedirectData?.TargetDialogName;
                string category = _session.Node.RedirectData?.TargetCategory;

                if (string.IsNullOrEmpty(target)) target = "Not selected";
                if (string.IsNullOrEmpty(category)) category = "Not selected";

                blocks.Add(new TechnicalBlock("Redirect target", new TechnicalRow { Label = "Category", Text = category, Color = normal }, new TechnicalRow { Label = "Dialog", Text = target, Color = normal }));
            }
            else if (_session.Node?.NodeType == NodeType.Start || _session.Node?.NodeType == NodeType.Line)
            {
                string next = _session.Node.StartData?.NextNodeId;

                if (_session.Node.NodeType == NodeType.Line) next = _session.Node.LineData?.NextNodeId;
                if (string.IsNullOrEmpty(next)) next = "Not connected";

                blocks.Add(new TechnicalBlock("Next node", new TechnicalRow { Label = "Node", Text = next, Color = normal }));
            }

            var style = new GUIStyle(EditorStyles.wordWrappedMiniLabel);
            string caption = _session.Node?.nodeId + " - " + _session.Node?.NodeType;
            float maximumWidth = area.width;
            float width = EditorStyles.miniBoldLabel.CalcSize(new GUIContent(caption)).x + SMALL_BUTTON_WIDTH * 2 + PANEL_PADDING * 4;

            foreach (TechnicalBlock block in blocks)
            {
                PrepareTechnicalBlock(block, "");
                width = Mathf.Max(width, MeasureTechnicalNaturalWidth(block, style) + PANEL_PADDING * 2);
            }

            area.width = Mathf.Min(maximumWidth, Mathf.Ceil(width));
            float headerHeight = TOOLBAR_HEIGHT + PANEL_PADDING * 2;
            float availableHeight = Mathf.Max(0, area.height - headerHeight - PANEL_PADDING);
            float contentWidth = Mathf.Max(1, area.width - PANEL_PADDING * 2);
            float contentHeight = 0;

            for (int pass = 0; pass < 2; pass++)
            {
                contentHeight = 0;

                foreach (TechnicalBlock block in blocks)
                {
                    contentHeight += MeasureTechnicalBlock(block, style, contentWidth) + PANEL_PADDING;
                }

                if (blocks.Count > 0) contentHeight -= PANEL_PADDING;
                if (pass == 0 && contentHeight > availableHeight)
                {
                    area.width = Mathf.Min(maximumWidth, area.width + TECHNICAL_SCROLLBAR_WIDTH);
                    contentWidth = Mathf.Max(1, area.width - PANEL_PADDING * 2 - TECHNICAL_SCROLLBAR_WIDTH);
                }
                else break;
            }

            bool scrolling = contentHeight > availableHeight;
            area.height = Mathf.Min(area.height, headerHeight + Mathf.Min(contentHeight, availableHeight) + PANEL_PADDING);
            _technicalHeight = area.height;
            _technicalWidth = area.width;
            _defaultView.BlockedInputRect = area;
            DrawTechnicalFrame(area);
            Rect eye = new Rect(area.x + PANEL_PADDING, area.y + PANEL_PADDING, SMALL_BUTTON_WIDTH, TOOLBAR_HEIGHT);

            if (GUI.Button(eye, new GUIContent(EditorGUIUtility.FindTexture("animationvisibilitytoggleon"), "Hide technical information."), EditorStyles.miniButton))
            {
                _technicalInfo = false;
                Repaint();
            }

            using (new EditorGUI.DisabledScope(_owner == null || _session.Node == null))
            {
                Rect go = new Rect(eye.xMax + PANEL_PADDING, eye.y, SMALL_BUTTON_WIDTH, TOOLBAR_HEIGHT);

                if (GUI.Button(go, new GUIContent("↗", "Center the open graph on this node without selecting it."), EditorStyles.miniButton)) Queue(() => Navigate(_session.Dialog?.dialogName, _session.Node?.nodeId));
            }

            GUI.Label(new Rect(eye.xMax + SMALL_BUTTON_WIDTH + PANEL_PADDING * 2, eye.y, area.width - SMALL_BUTTON_WIDTH * 2 - PANEL_PADDING * 4, TOOLBAR_HEIGHT), new GUIContent(caption, caption), EditorStyles.miniBoldLabel);
            Rect body = new Rect(area.x + PANEL_PADDING, area.y + headerHeight, Mathf.Max(0, area.width - PANEL_PADDING * 2), Mathf.Max(0, area.height - headerHeight - PANEL_PADDING));

            if (body.width <= 0 || body.height <= 0) return;
            if (scrolling) _technicalScroll = GUI.BeginScrollView(body, _technicalScroll, new Rect(0, 0, contentWidth, contentHeight));
            else GUI.BeginGroup(body);

            try
            {
                float y = 0;

                foreach (TechnicalBlock block in blocks)
                {
                    float height = MeasureTechnicalBlock(block, style, contentWidth);
                    Rect card = new Rect(0, y, contentWidth, height);
                    DrawTechnicalBlock(card, block, style);
                    y += height + PANEL_PADDING;
                }
            }
            finally
            {
                if (scrolling) GUI.EndScrollView();
                else GUI.EndGroup();
            }
        }

        private static TechnicalBlock BuildConditionsBlock(IReadOnlyList<EndsDialogPreviewSessionED.TraceEntry> conditions, string summary, Color normal, Color available, Color unavailable, Color ignored)
        {
            var group = new TechnicalBlock("Conditions");

            if (!string.IsNullOrEmpty(summary)) group.Rows.Add(new TechnicalRow { Label = "Rule", Text = summary, Color = normal });

            for (int i = 0; i < conditions.Count; i++)
            {
                EndsDialogPreviewSessionED.TraceEntry detail = conditions[i];
                Color color = ignored;

                if (detail.Result == true) color = available;
                else if (detail.Result == false) color = unavailable;

                string variable = detail.Variable;

                if (string.IsNullOrEmpty(variable)) variable = "Not selected";

                var condition = new TechnicalBlock("Condition " + (i + 1), new TechnicalRow { Label = "Variable", Text = variable, Color = normal }) { Tint = color };

                if (!string.IsNullOrEmpty(detail.Requirement)) condition.Rows.Add(new TechnicalRow { Label = "Requirement", Text = detail.Requirement, Color = normal });
                if (!string.IsNullOrEmpty(detail.CurrentValue)) condition.Rows.Add(new TechnicalRow { Label = "Current value", Text = detail.CurrentValue, Color = normal });

                string status = detail.Status;
                string label = "Status";

                if (detail.Result.HasValue)
                {
                    status = detail.Result.Value.ToString();
                    label = "Result";
                }

                condition.Rows.Add(new TechnicalRow { Label = label, Text = status, Color = color });
                group.Children.Add(condition);
            }

            return group;
        }

        private void PrepareTechnicalBlock(TechnicalBlock block, string parent)
        {
            string path = parent + "/" + block.Title;
            block.Key = (_source, _session.Dialog?.dialogName, _session.Node?.nodeId, path);
            block.Expanded = !_collapsedTechnicalBlocks.Contains(block.Key);

            foreach (TechnicalBlock child in block.Children)
            {
                PrepareTechnicalBlock(child, path);
            }
        }

        private static float MeasureTechnicalNaturalWidth(TechnicalBlock block, GUIStyle style)
        {
            style.fontStyle = FontStyle.Bold;
            float width = Mathf.Ceil(style.CalcSize(new GUIContent(block.Title)).x) + TECHNICAL_FOLDOUT_WIDTH + 1;
            style.fontStyle = FontStyle.Normal;

            if (!block.Expanded) return width + PANEL_PADDING * 2;

            float labelWidth = 0;
            float valueWidth = 0;

            foreach (TechnicalRow row in block.Rows)
            {
                labelWidth = Mathf.Max(labelWidth, Mathf.Ceil(style.CalcSize(new GUIContent(row.Label + ":")).x) + 1);

                foreach (string line in (row.Text ?? "").Split('\n'))
                {
                    valueWidth = Mathf.Max(valueWidth, Mathf.Ceil(style.CalcSize(new GUIContent(line)).x) + 1);
                }
            }

            if (block.Rows.Count > 0) width = Mathf.Max(width, labelWidth + PANEL_PADDING + valueWidth, labelWidth / TECHNICAL_LABEL_WIDTH_RATIO);

            foreach (TechnicalBlock child in block.Children)
            {
                width = Mathf.Max(width, MeasureTechnicalNaturalWidth(child, style));
            }

            return width + PANEL_PADDING * 2;
        }

        private static float MeasureTechnicalLabels(TechnicalBlock block, GUIStyle style, float width)
        {
            style.fontStyle = FontStyle.Normal;
            float labelWidth = 0;

            foreach (TechnicalRow row in block.Rows)
            {
                labelWidth = Mathf.Max(labelWidth, Mathf.Ceil(style.CalcSize(new GUIContent(row.Label + ":")).x) + 1);
            }

            return Mathf.Min(labelWidth, Mathf.Max(0, width - PANEL_PADDING * 2) * TECHNICAL_LABEL_WIDTH_RATIO);
        }

        private static float MeasureTechnicalBlock(TechnicalBlock block, GUIStyle style, float width)
        {
            float innerWidth = Mathf.Max(1, width - PANEL_PADDING * 2);
            style.fontStyle = FontStyle.Bold;
            float height = PANEL_PADDING + Mathf.Max(EditorGUIUtility.singleLineHeight, style.CalcHeight(new GUIContent(block.Title), Mathf.Max(1, innerWidth - TECHNICAL_FOLDOUT_WIDTH))) + PANEL_PADDING;
            style.fontStyle = FontStyle.Normal;

            if (!block.Expanded) return height;

            float labelWidth = MeasureTechnicalLabels(block, style, width);
            float valueWidth = Mathf.Max(1, innerWidth - labelWidth - PANEL_PADDING);

            foreach (TechnicalRow row in block.Rows)
            {
                float labelHeight = style.CalcHeight(new GUIContent(row.Label + ":"), Mathf.Max(1, labelWidth));
                float valueHeight = style.CalcHeight(new GUIContent(row.Text), valueWidth);
                height += Mathf.Max(labelHeight, valueHeight) + PANEL_PADDING;
            }

            foreach (TechnicalBlock child in block.Children)
            {
                height += MeasureTechnicalBlock(child, style, innerWidth) + PANEL_PADDING;
            }

            return height;
        }

        private void DrawTechnicalBlock(Rect card, TechnicalBlock block, GUIStyle style)
        {
            float inset = TECHNICAL_BORDER_WIDTH * 0.5f;
            Rect border = new Rect(card.x + inset, card.y + inset, Mathf.Max(0, card.width - TECHNICAL_BORDER_WIDTH), Mathf.Max(0, card.height - TECHNICAL_BORDER_WIDTH));
            Handles.DrawSolidRectangleWithOutline(border, Color.clear, new Color(0.45f, 0.45f, 0.45f, 0.65f));
            EditorGUI.DrawRect(new Rect(card.x, card.y, TECHNICAL_STRIPE_WIDTH, card.height), block.Tint);
            float y = card.y + PANEL_PADDING;
            float innerWidth = Mathf.Max(1, card.width - PANEL_PADDING * 2);
            style.fontStyle = FontStyle.Bold;
            style.normal.textColor = EditorStyles.miniBoldLabel.normal.textColor;
            float titleWidth = Mathf.Max(1, innerWidth - TECHNICAL_FOLDOUT_WIDTH);
            float titleHeight = Mathf.Max(EditorGUIUtility.singleLineHeight, style.CalcHeight(new GUIContent(block.Title), titleWidth));
            Rect header = new Rect(card.x + PANEL_PADDING, y, innerWidth, titleHeight);
            bool expanded = EditorGUI.Foldout(header, block.Expanded, GUIContent.none, true);

            if (expanded != block.Expanded)
            {
                if (expanded) _collapsedTechnicalBlocks.Remove(block.Key);
                else _collapsedTechnicalBlocks.Add(block.Key);

                Repaint();
            }

            GUI.Label(new Rect(header.x + TECHNICAL_FOLDOUT_WIDTH, y, titleWidth, titleHeight), block.Title, style);

            if (!block.Expanded) return;

            y += titleHeight + PANEL_PADDING;
            style.fontStyle = FontStyle.Normal;
            float labelWidth = MeasureTechnicalLabels(block, style, card.width);
            float valueWidth = Mathf.Max(1, innerWidth - labelWidth - PANEL_PADDING);
            Color labelColor = EditorStyles.wordWrappedMiniLabel.normal.textColor;

            foreach (TechnicalRow row in block.Rows)
            {
                float labelHeight = style.CalcHeight(new GUIContent(row.Label + ":"), Mathf.Max(1, labelWidth));
                float valueHeight = style.CalcHeight(new GUIContent(row.Text), valueWidth);
                float height = Mathf.Max(labelHeight, valueHeight);
                style.normal.textColor = labelColor;
                GUI.Label(new Rect(card.x + PANEL_PADDING, y, labelWidth, height), row.Label + ":", style);
                style.normal.textColor = row.Color;
                GUI.Label(new Rect(card.x + PANEL_PADDING + labelWidth + PANEL_PADDING, y, valueWidth, height), row.Text, style);
                y += height + PANEL_PADDING;
            }

            foreach (TechnicalBlock child in block.Children)
            {
                float height = MeasureTechnicalBlock(child, style, innerWidth);
                DrawTechnicalBlock(new Rect(card.x + PANEL_PADDING, y, innerWidth, height), child, style);
                y += height + PANEL_PADDING;
            }
        }

        private void DrawVariables(float width)
        {
            var reminder = new GUIContent("Edit these preview values to test conditions immediately. Database defaults and game values stay unchanged.");
            var reminderStyle = new GUIStyle(EditorStyles.helpBox) { wordWrap = true, padding = new RectOffset(PANEL_PADDING, PANEL_PADDING, PANEL_PADDING, PANEL_PADDING), margin = new RectOffset(0, 0, 0, 0) };
            float reminderHeight = reminderStyle.CalcHeight(reminder, Mathf.Max(1, width - PANEL_PADDING * 2));
            float headerHeight = PANEL_PADDING * 2 + EditorGUIUtility.singleLineHeight + VARIABLE_HEADER_GAP * 2 + reminderHeight + TOOLBAR_HEIGHT;
            Rect header = GUILayoutUtility.GetRect(0, headerHeight, GUILayout.ExpandWidth(true));
            GUI.Box(header, GUIContent.none, EditorStyles.helpBox);
            Rect title = new Rect(header.x + PANEL_PADDING, header.y + PANEL_PADDING, header.width - PANEL_PADDING * 2, EditorGUIUtility.singleLineHeight);
            GUI.Label(title, "Current preview values", EditorStyles.boldLabel);
            Rect help = new Rect(title.x, title.yMax + VARIABLE_HEADER_GAP, title.width, reminderHeight);
            GUI.Label(help, reminder, reminderStyle);
            Rect search = new Rect(title.x, help.yMax + VARIABLE_HEADER_GAP, Mathf.Max(1, title.width - VARIABLE_FILTER_WIDTH - PANEL_PADDING), TOOLBAR_HEIGHT);
            Rect filterRect = new Rect(search.xMax + PANEL_PADDING, search.y, VARIABLE_FILTER_WIDTH, search.height);
            var searchStyle = new GUIStyle(EditorStyles.toolbarSearchField) { fixedHeight = 0, alignment = TextAnchor.MiddleLeft };
            var buttonStyle = new GUIStyle(EditorStyles.miniButton) { fixedHeight = 0, alignment = TextAnchor.MiddleCenter };
            _variableSearch = GUI.TextField(search, _variableSearch, searchStyle);
            _onlyChanged = GUI.Toggle(filterRect, _onlyChanged, new GUIContent("Changed only", "Show values that differ from the initial preview state."), buttonStyle);

            GUILayout.Space(PANEL_PADDING);

            using (var scroll = new EditorGUILayout.ScrollViewScope(_variablesScroll, GUILayout.ExpandHeight(true)))
            {
                _variablesScroll = scroll.scrollPosition;

                int shown = 0;

                foreach (KeyValuePair<string, object> variable in _session.Variables.Values)
                {
                    _session.InitialValues.Values.TryGetValue(variable.Key, out object initial);

                    if (_onlyChanged && Equals(initial, variable.Value)) continue;
                    if (!string.IsNullOrEmpty(_variableSearch) && variable.Key.IndexOf(_variableSearch, StringComparison.OrdinalIgnoreCase) < 0) continue;

                    shown++;

                    using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                    {
                        string type = variable.Value.GetType().Name;

                        if (variable.Value is int) type = "Int";
                        else if (variable.Value is bool) type = "Bool";
                        else if (variable.Value is float) type = "Float";

                        using (new EditorGUILayout.HorizontalScope())
                        {
                            string caption = variable.Key;

                            if (!Equals(initial, variable.Value)) caption += " *";

                            GUILayout.Label(new GUIContent(caption, type + ", initial: " + EndsDialogPreviewSessionED.Format(initial)), GUILayout.MinWidth(0), GUILayout.ExpandWidth(true));
                            EditorGUI.BeginChangeCheck();
                            object value = variable.Value;

                            if (value is bool boolean) value = EditorGUILayout.Toggle(boolean, GUILayout.Width(VARIABLE_VALUE_WIDTH));
                            else if (value is int integer) value = EditorGUILayout.DelayedIntField(integer, GUILayout.Width(VARIABLE_VALUE_WIDTH));
                            else if (value is float number) value = EditorGUILayout.DelayedFloatField(number, GUILayout.Width(VARIABLE_VALUE_WIDTH));
                            else value = EditorGUILayout.DelayedTextField((string)value, GUILayout.Width(VARIABLE_VALUE_WIDTH));

                            if (EditorGUI.EndChangeCheck())
                            {
                                string name = variable.Key;
                                object changed = value;
                                Queue(() => _session.ChangeVariable(name, changed));
                            }

                            using (new EditorGUI.DisabledScope(Equals(initial, variable.Value)))
                            {
                                if (GUILayout.Button(new GUIContent("↺", "Reset to the initial preview value."), GUILayout.Width(SMALL_BUTTON_WIDTH)))
                                {
                                    string name = variable.Key;
                                    Queue(() => _session.ChangeVariable(name, initial));
                                }
                            }
                        }

                        EditorGUILayout.LabelField(type + "  |  Initial: " + EndsDialogPreviewSessionED.Format(initial), EditorStyles.miniLabel);
                    }
                }

                if (shown == 0) EditorGUILayout.HelpBox("No matching variables.", MessageType.None);

            }

            GUILayout.Space(PANEL_PADDING);
            _initialStateExpanded = EditorGUILayout.Foldout(_initialStateExpanded, "Initial state and presets", true);

            if (_initialStateExpanded)
            {
                EditorGUILayout.HelpBox("These actions restart the preview. Current value edits above affect this session immediately.", MessageType.None);

                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("Start with defaults")) Queue(() => { _fromRuntime = false; _session.SetInitialValues(new EndsPreviewVariablesED(_session.Snapshot)); });
                    if (GUILayout.Button(new GUIContent("Start with G", "Copy current G values without modifying G, then restart the preview."))) Queue(() => { _fromRuntime = true; _session.SetInitialValues(new EndsPreviewVariablesED(_session.Snapshot, true)); });
                }

                if (GUILayout.Button("Use current values as start values")) Queue(() => _session.SetInitialValues(_session.Variables));

                DrawPresets();
            }
        }

        private void DrawPresets()
        {
            string key = PRESETS_KEY + Application.dataPath + "/" + AssetDatabase.AssetPathToGUID(EndsSessionED.AssetPath(_source));
            EndsMcpJsonED presets = EndsMcpJsonED.Parse(EditorPrefs.GetString(key, "{}"));
            _presetName = EditorGUILayout.TextField("Preset", _presetName);

            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(string.IsNullOrWhiteSpace(_presetName)))
                {
                    if (GUILayout.Button("Save preset")) Queue(() => { presets.Set(_presetName.Trim(), EndsMcpJsonED.Parse(_session.Variables.ToJson())); EditorPrefs.SetString(key, presets.Write()); });
                }

                Rect loadRect = GUILayoutUtility.GetRect(new GUIContent("Load preset"), GUI.skin.button, GUILayout.ExpandWidth(true));

                if (GUI.Button(loadRect, "Load preset"))
                {
                    var menu = new GenericMenu();

                    if (presets.Keys.Count == 0) menu.AddDisabledItem(new GUIContent("No saved presets"));

                    foreach (string name in presets.Keys)
                    {
                        string selected = name;
                        menu.AddItem(new GUIContent(name.Replace("/", " ")), false, () => Run(() =>
                        {
                            var values = new EndsPreviewVariablesED(_session.Snapshot);
                            values.ApplyJson(presets.Get(selected).Write());
                            _presetName = selected;
                            _session.SetInitialValues(values);
                        }));
                    }

                    menu.DropDown(loadRect);
                }

                using (new EditorGUI.DisabledScope(presets.Get(_presetName.Trim()) == null))
                {
                    if (GUILayout.Button("Delete")) Queue(() => { presets.Remove(_presetName.Trim()); EditorPrefs.SetString(key, presets.Write()); });
                }
            }

            EditorGUILayout.HelpBox("Presets are local editor settings. They are not stored in the database or exported with the package.", MessageType.None);
        }

        private void DrawHistory()
        {
            _historySearch = EditorGUILayout.TextField(_historySearch, EditorStyles.toolbarSearchField);

            if (GUILayout.Button("Copy report"))
            {
                var lines = new List<string>();

                foreach (EndsDialogPreviewSessionED.TraceEntry entry in _session.Trace)
                {
                    lines.Add(entry.Dialog + "/" + entry.Node + " [" + entry.Kind + "] " + entry.Text);
                }

                EditorGUIUtility.systemCopyBuffer = string.Join("\n", lines);
            }

            foreach (EndsDialogPreviewSessionED.TraceEntry entry in _session.Trace)
            {
                if (!string.IsNullOrEmpty(_historySearch) && (entry.Text + entry.Node + entry.Kind).IndexOf(_historySearch, StringComparison.OrdinalIgnoreCase) < 0) continue;

                DrawTrace(entry);
            }
        }

        private void DrawTrace(EndsDialogPreviewSessionED.TraceEntry entry)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                if (GUILayout.Button(entry.Dialog + " / " + entry.Node + " (" + entry.Kind + ")", EditorStyles.linkLabel)) Queue(() => Navigate(entry.Dialog, entry.Node));

                EditorGUILayout.LabelField(entry.Text, EditorStyles.wordWrappedLabel);
            }
        }

        #endregion INSPECTOR
    }
}
#endif