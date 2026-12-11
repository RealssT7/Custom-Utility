using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace CustomUtility.SelectionUtility.Editor
{
    public class SelectionUtility : EditorWindow
    {
        public enum ToolAction
        {
            Select,
            Rename,
            Replace
        }

        public enum RenameMode
        {
            NewName,
            FindAndReplace,
            AddToStart,
            AddToEnd,
            RemoveFromStart,
            RemoveFromEnd
        }

        private static readonly string[] ActionLabels = { "Select", "Rename", "Replace" };
        private static readonly string[] RenameLabels =
            { "New Name", "Find and Replace", "Add to Start", "Add to End", "Remove from Start", "Remove from End" };
        private static readonly string[] MatchLabels = { "Match All", "Match Any" };

        private const float RowHeight = 20f;
        private const double PlayRefreshSeconds = 0.5;
        private const float Pad = 6f;
        private const float KindWidth = 104f;
        private const int MaxHighlights = 500;
        private static readonly Color HighlightColor = new(0.3f, 0.75f, 1f, 1f);
        private static readonly Color NewNameColor = new(0.45f, 0.78f, 0.5f);
        private static readonly Color ClashColor = new(0.95f, 0.65f, 0.2f);
        private static readonly List<Renderer> RendererBuffer = new();
        private static readonly List<Collider> ColliderBuffer = new();
        private static readonly Vector3[] Corners = new Vector3[8];
        private const float TestWidth = 124f;
        private const float KeepWidth = 96f;

        private static readonly GUIContent[] KeepLabels =
        {
            new("Position"), new("Rotation"), new("Scale"), new("Parent"), new("Name"), new("Tag"), new("Layer"),
            new("Components", "Add the components the new object doesn't have"),
            new("References", "Point links to the old objects at the new ones")
        };

        [SerializeField] private List<SelectionRule> rules = new();
        [SerializeField] private bool matchAny;
        [SerializeField] private bool includeInactive;
        [SerializeField] private ToolAction action;
        [SerializeField] private RenameMode renameMode = RenameMode.FindAndReplace;
        [SerializeField] private string renameText = "";
        [SerializeField] private string renameWith = "";
        [SerializeField] private int removeCount = 1;
        [SerializeField] private bool numberNames = true;
        [SerializeField] private GameObject replacement;
        [SerializeField] private bool keepPosition = true;
        [SerializeField] private bool keepRotation = true;
        [SerializeField] private bool keepScale = true;
        [SerializeField] private bool keepParent = true;
        [SerializeField] private bool keepName;
        [SerializeField] private bool keepTag;
        [SerializeField] private bool keepLayer;
        [SerializeField] private bool keepComponents;
        [SerializeField] private bool keepReferences = true;

        private readonly List<GameObject> _results = new();
        private readonly HashSet<int> _skipped = new();
        private readonly Dictionary<int, string> _newNames = new();
        private readonly HashSet<int> _clashes = new();
        private readonly Dictionary<int, string> _notReplaced = new();
        private List<GameObject> _ticked = new();
        private List<GameObject> _targets = new();
        private bool _dirty = true;
        private double _refreshedAt = double.MinValue;
        private bool _held;
        private Vector2 _scroll;
        private float _viewHeight = 200f;
        private float _aboveList = 120f;
        private float _belowList = 140f;
        private GUIStyle _dimLabel, _rowLabel, _newNameLabel, _clashLabel;

        public IReadOnlyList<GameObject> Results => _results;
        public bool Held => _held;
        public bool HasRules => rules.Count > 0;
        public bool IncludeInactive => includeInactive;

        [MenuItem("Custom Utility/Selection Utility")]
        private static void OpenFromMenu() => Open();

        public static SelectionUtility Open()
        {
            var window = GetWindow<SelectionUtility>();
            window.titleContent = new GUIContent("Selection Utility", EditorGUIUtility.IconContent("FilterByType").image);
            window.minSize = new Vector2(380, 440);
            window.Show();
            return window;
        }

        private void OnEnable()
        {
            Selection.selectionChanged += OnSelectionChanged;
            EditorApplication.hierarchyChanged += OnHierarchyChanged;
            Undo.undoRedoPerformed += OnUndoRedo;
            SceneView.duringSceneGui += DrawInScene;
            EditorApplication.update += RefreshWhenDue;
            MarkDirty();
        }

        private void OnDisable()
        {
            Selection.selectionChanged -= OnSelectionChanged;
            EditorApplication.hierarchyChanged -= OnHierarchyChanged;
            Undo.undoRedoPerformed -= OnUndoRedo;
            SceneView.duringSceneGui -= DrawInScene;
            EditorApplication.update -= RefreshWhenDue;
            SceneView.RepaintAll();
        }

        private bool RefreshDue => !EditorApplication.isPlaying || EditorApplication.timeSinceStartup - _refreshedAt >= PlayRefreshSeconds;

        private void RefreshWhenDue()
        {
            if (_dirty && RefreshDue) Repaint();
        }

        private void OnSelectionChanged()
        {
            if (!HasRules) _dirty = true;
            Repaint();
        }

        private void OnHierarchyChanged()
        {
            if (_held) Repaint();
            else MarkDirty();
        }

        private void OnUndoRedo()
        {
            _held = false;
            MarkDirty();
        }

        private void MarkDirty()
        {
            _dirty = true;
            Repaint();
        }

        private void RulesChanged()
        {
            _held = false;
            MarkDirty();
        }

        public void LoadRules(IEnumerable<SelectionRule> newRules)
        {
            rules = newRules.Select(r => r.Clone()).ToList();
            matchAny = false;
            _skipped.Clear();
            RulesChanged();
        }

        public void AddRule(SelectionRule rule)
        {
            if (rule.Kind == RuleKind.Tag && string.IsNullOrEmpty(rule.Text)) rule.Text = "Untagged";
            rules.Add(rule);
            RulesChanged();
        }

        public List<GameObject> Ticked() =>
            _results.Where(go => go != null && !_skipped.Contains(go.GetInstanceID())).ToList();

        public void SetTicked(GameObject go, bool ticked)
        {
            if (ticked) _skipped.Remove(go.GetInstanceID());
            else _skipped.Add(go.GetInstanceID());
            Repaint();
            SceneView.RepaintAll();
        }

        public void Refresh()
        {
            _held = false;
            _results.Clear();
            _results.AddRange(HasRules
                ? SelectionFinder.Find(rules, matchAny, includeInactive)
                : SelectionFinder.SelectedInScene());
            _dirty = false;
            _refreshedAt = EditorApplication.timeSinceStartup;
            SceneView.RepaintAll();
        }

        private void OnGUI()
        {
            Styles();
            HandleShortcut();
            if (Event.current.type == EventType.Layout)
            {
                if (_dirty && RefreshDue) Refresh();
                UpdatePreview();
            }

            DrawToolbar();
            DrawRules();
            DrawResultsHeader();
            var above = Event.current.type == EventType.Repaint ? GUILayoutUtility.GetLastRect().yMax : _aboveList;
            DrawResults(Mathf.Max(RowHeight * 4, position.height - _aboveList - _belowList));
            var bottom = EditorGUILayout.BeginVertical();
            DrawActionTabs();
            DrawActionSettings();
            DrawApplyBar();
            EditorGUILayout.EndVertical();

            if (Event.current.type != EventType.Repaint) return;
            if (Mathf.Abs(above - _aboveList) < 0.5f && Mathf.Abs(bottom.height - _belowList) < 0.5f) return;
            _aboveList = above;
            _belowList = bottom.height;
            Repaint();
        }

        private void Styles()
        {
            if (_dimLabel != null) return;
            _dimLabel = new GUIStyle(EditorStyles.label) { normal = { textColor = EditorStyles.centeredGreyMiniLabel.normal.textColor } };
            _rowLabel = new GUIStyle(EditorStyles.label) { clipping = TextClipping.Clip };
            _newNameLabel = new GUIStyle(_rowLabel) { normal = { textColor = NewNameColor } };
            _clashLabel = new GUIStyle(_rowLabel) { normal = { textColor = ClashColor } };
        }

        private void HandleShortcut()
        {
            var e = Event.current;
            if (e.type != EventType.KeyDown || !(e.control || e.command)) return;
            if (e.keyCode != KeyCode.Return && e.keyCode != KeyCode.KeypadEnter) return;
            if (CanApply(_ticked, _targets, out _))
            {
                GUI.FocusControl(null);
                Apply();
            }

            e.Use();
        }

        private void DrawToolbar()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);

            var addRect = GUILayoutUtility.GetRect(new GUIContent("Add Rule"), EditorStyles.toolbarDropDown, GUILayout.Width(80));
            if (EditorGUI.DropdownButton(addRect, new GUIContent("Add Rule"), FocusType.Passive, EditorStyles.toolbarDropDown))
            {
                var menu = new GenericMenu();
                foreach (RuleKind kind in Enum.GetValues(typeof(RuleKind)))
                    menu.AddItem(new GUIContent(ObjectNames.NicifyVariableName(kind.ToString())), false,
                        () => AddRule(new SelectionRule { Kind = kind }));
                menu.DropDown(addRect);
            }

            var similarRect = GUILayoutUtility.GetRect(new GUIContent("Similar to Selected"), EditorStyles.toolbarDropDown, GUILayout.Width(128));
            if (EditorGUI.DropdownButton(similarRect, new GUIContent("Similar to Selected", "Rules that find objects like the selected one"),
                    FocusType.Passive, EditorStyles.toolbarDropDown))
            {
                var menu = new GenericMenu();
                var active = Selection.activeGameObject;
                foreach (SimilarBy by in Enum.GetValues(typeof(SimilarBy)))
                {
                    var similar = SelectSimilar.RulesFor(by, active);
                    var label = new GUIContent(by.ToString());
                    if (similar == null) menu.AddDisabledItem(label);
                    else menu.AddItem(label, false, () => LoadRules(similar));
                }

                menu.DropDown(similarRect);
            }

            GUILayout.FlexibleSpace();

            if (rules.Count > 1)
            {
                var any = EditorGUILayout.Popup(matchAny ? 1 : 0, MatchLabels, EditorStyles.toolbarPopup, GUILayout.Width(82)) == 1;
                if (any != matchAny)
                {
                    matchAny = any;
                    RulesChanged();
                }
            }

            var inactive = GUILayout.Toggle(includeInactive, new GUIContent("Inactive", "Include inactive objects"), EditorStyles.toolbarButton);
            if (inactive != includeInactive)
            {
                includeInactive = inactive;
                RulesChanged();
            }

            if (HasRules && GUILayout.Button("Clear", EditorStyles.toolbarButton))
            {
                rules.Clear();
                _skipped.Clear();
                RulesChanged();
            }

            EditorGUILayout.EndHorizontal();
        }

        private void DrawRules()
        {
            GUILayout.Space(Pad);
            if (!HasRules)
            {
                EditorGUILayout.BeginHorizontal();
                GUILayout.Space(Pad);
                GUILayout.Label("No rules: the list is the current selection. Add a rule to search the scene.",
                    EditorStyles.wordWrappedMiniLabel);
                GUILayout.Space(Pad);
                EditorGUILayout.EndHorizontal();
                GUILayout.Space(Pad);
                return;
            }

            EditorGUI.BeginChangeCheck();
            for (var i = 0; i < rules.Count; i++)
                if (!DrawRule(rules[i]))
                {
                    rules.RemoveAt(i);
                    i--;
                    RulesChanged();
                }

            if (EditorGUI.EndChangeCheck()) RulesChanged();
            GUILayout.Space(Pad);
        }

        private bool DrawRule(SelectionRule rule)
        {
            EditorGUILayout.BeginHorizontal();
            GUILayout.Space(Pad);

            var kind = (RuleKind)EditorGUILayout.EnumPopup(rule.Kind, GUILayout.Width(KindWidth));
            if (kind != rule.Kind)
            {
                rule.Kind = kind;
                rule.Not = false;
                rule.Test = NameTest.Contains;
                rule.Text = kind == RuleKind.Tag ? "Untagged" : "";
                if (rule.Target != null && !rule.TargetType.IsInstanceOfType(rule.Target)) rule.Target = null;
            }

            rule.TestIndex = EditorGUILayout.Popup(rule.TestIndex, SelectionRule.TestLabels(rule.Kind), GUILayout.Width(TestWidth));

            switch (rule.Kind)
            {
                case RuleKind.Name:
                    rule.Text = EditorGUILayout.TextField(rule.Text);
                    rule.MatchCase = GUILayout.Toggle(rule.MatchCase, new GUIContent("Aa", "Match case"), EditorStyles.miniButton, GUILayout.Width(28));
                    break;
                case RuleKind.Component:
                    var label = new GUIContent(rule.ComponentType != null ? rule.ComponentType.Name : "Choose…");
                    var rect = GUILayoutUtility.GetRect(label, EditorStyles.popup, GUILayout.ExpandWidth(true));
                    if (EditorGUI.DropdownButton(rect, label, FocusType.Keyboard, EditorStyles.popup))
                        new ComponentTypeDropdown(type =>
                        {
                            rule.ComponentType = type;
                            RulesChanged();
                        }).Show(rect);
                    break;
                case RuleKind.Tag:
                    rule.Text = EditorGUILayout.TagField(rule.Text);
                    break;
                case RuleKind.Layer:
                    rule.Layer = EditorGUILayout.LayerField(rule.Layer);
                    break;
                case RuleKind.MissingScript:
                    GUILayout.FlexibleSpace();
                    break;
                default:
                    rule.Target = EditorGUILayout.ObjectField(rule.Target, rule.TargetType, rule.Kind == RuleKind.Parent);
                    break;
            }

            var keep = !GUILayout.Button(new GUIContent("✕", "Remove rule"), EditorStyles.miniButton, GUILayout.Width(22));
            GUILayout.Space(Pad);
            EditorGUILayout.EndHorizontal();
            return keep;
        }

        private void DrawResultsHeader()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            var ticked = _ticked.Count;
            var what = _held ? "changed" : HasRules ? "found" : "selected";
            var text = ticked == _results.Count ? $"{_results.Count} {what}" : $"{_results.Count} {what}, {ticked} ticked";
            GUILayout.Label(text, EditorStyles.miniLabel);
            GUILayout.FlexibleSpace();
            if (_held && GUILayout.Button(new GUIContent("Search Again", "The list keeps the objects just changed. Search with the rules again."), EditorStyles.toolbarButton))
                RulesChanged();
            if (GUILayout.Button("All", EditorStyles.toolbarButton))
            {
                _skipped.Clear();
                GUI.FocusControl(null);
                SceneView.RepaintAll();
            }

            if (GUILayout.Button("None", EditorStyles.toolbarButton))
            {
                foreach (var go in _results.Where(go => go != null)) _skipped.Add(go.GetInstanceID());
                GUI.FocusControl(null);
                SceneView.RepaintAll();
            }

            EditorGUILayout.EndHorizontal();
        }

        private void DrawResults(float height)
        {
            _scroll = EditorGUILayout.BeginScrollView(_scroll, GUILayout.Height(height));
            var area = GUILayoutUtility.GetRect(0, Mathf.Max(_results.Count * RowHeight, RowHeight), GUILayout.ExpandWidth(true));

            if (_results.Count == 0)
            {
                GUI.Label(new Rect(area.x + Pad, area.y, area.width, RowHeight),
                    HasRules ? "Nothing matches." : "Nothing selected.", _dimLabel);
            }
            else
            {
                var first = Mathf.Max(0, Mathf.FloorToInt(_scroll.y / RowHeight));
                var last = Mathf.Min(_results.Count, first + Mathf.CeilToInt(_viewHeight / RowHeight) + 1);
                for (var i = first; i < last; i++)
                    DrawRow(new Rect(area.x, area.y + i * RowHeight, area.width, RowHeight), i);
            }

            EditorGUILayout.EndScrollView();
            if (Event.current.type == EventType.Repaint) _viewHeight = GUILayoutUtility.GetLastRect().height;
        }

        private void DrawRow(Rect row, int index)
        {
            var go = _results[index];
            if (go == null) return;
            var id = go.GetInstanceID();
            var e = Event.current;

            if (e.type == EventType.Repaint)
            {
                if (Selection.Contains(go)) EditorGUI.DrawRect(row, new Color(0.24f, 0.48f, 0.9f, 0.18f));
                else if (index % 2 == 1) EditorGUI.DrawRect(row, new Color(0, 0, 0, 0.06f));
            }

            var ticked = !_skipped.Contains(id);
            var toggleRect = new Rect(row.x + Pad, row.y + 2, 16, row.height - 2);
            var nowTicked = GUI.Toggle(toggleRect, ticked, GUIContent.none);
            if (nowTicked != ticked) SetTicked(go, nowTicked);

            var content = row;
            content.xMin = toggleRect.xMax + 4;
            content.xMax -= Pad;
            var parentWidth = Mathf.Min(110, content.width * 0.3f);
            var parentRect = new Rect(content.xMax - parentWidth, row.y, parentWidth, row.height);
            var hasPreview = action != ToolAction.Select && ticked;
            var nameWidth = hasPreview ? (content.width - parentWidth) * 0.5f : content.width - parentWidth;
            var nameRect = new Rect(content.x, row.y, nameWidth, row.height);
            var previewRect = new Rect(nameRect.xMax, row.y, content.width - parentWidth - nameWidth, row.height);

            var old = GUI.color;
            if (!ticked) GUI.color = new Color(old.r, old.g, old.b, 0.45f);
            GUI.Label(nameRect, EditorGUIUtility.ObjectContent(go, typeof(GameObject)), _rowLabel);
            GUI.color = old;

            if (hasPreview && action == ToolAction.Replace && _notReplaced.TryGetValue(id, out var why))
            {
                GUI.Label(previewRect, new GUIContent("→ " + why), _dimLabel);
            }
            else if (hasPreview)
            {
                var clash = _clashes.Contains(id);
                var preview = action == ToolAction.Rename
                    ? _newNames.TryGetValue(id, out var n) ? n : go.name
                    : replacement != null ? replacement.name : "…";
                GUI.Label(previewRect, new GUIContent("→ " + preview, clash ? "Another object under the same parent already has this name" : null),
                    clash ? _clashLabel : _newNameLabel);
            }

            var parent = go.transform.parent;
            GUI.Label(parentRect, parent ? parent.name : go.scene.name, _dimLabel);

            var clickRect = new Rect(content.x, row.y, content.width, row.height);
            if (e.type == EventType.MouseDown && e.button == 0 && clickRect.Contains(e.mousePosition))
            {
                EditorGUIUtility.PingObject(go);
                if (e.clickCount == 2 && HasRules)
                {
                    Selection.activeGameObject = go;
                    SceneView.FrameLastActiveSceneView();
                }

                e.Use();
            }
        }

        private void DrawActionTabs()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            for (var i = 0; i < ActionLabels.Length; i++)
                if (GUILayout.Toggle((int)action == i, ActionLabels[i], EditorStyles.toolbarButton, GUILayout.Width(72)) && (int)action != i)
                {
                    action = (ToolAction)i;
                    GUI.FocusControl(null);
                }

            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();
        }

        private void DrawActionSettings()
        {
            GUILayout.Space(Pad);
            EditorGUILayout.BeginHorizontal();
            GUILayout.Space(Pad);
            EditorGUILayout.BeginVertical();
            var labelWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = 96;

            switch (action)
            {
                case ToolAction.Select:
                    GUILayout.Label("Selects the ticked objects in the Hierarchy.", EditorStyles.wordWrappedMiniLabel);
                    break;
                case ToolAction.Rename:
                    renameMode = (RenameMode)EditorGUILayout.Popup("Rename", (int)renameMode, RenameLabels);
                    switch (renameMode)
                    {
                        case RenameMode.NewName:
                            renameText = EditorGUILayout.TextField("Name", renameText);
                            numberNames = EditorGUILayout.Toggle(new GUIContent("Number", "Add _01, _02… in list order"), numberNames);
                            break;
                        case RenameMode.FindAndReplace:
                            renameText = EditorGUILayout.TextField("Find", renameText);
                            renameWith = EditorGUILayout.TextField("Replace With", renameWith);
                            break;
                        case RenameMode.AddToStart:
                        case RenameMode.AddToEnd:
                            renameText = EditorGUILayout.TextField("Text", renameText);
                            break;
                        default:
                            removeCount = Mathf.Max(0, EditorGUILayout.IntField("Characters", removeCount));
                            break;
                    }

                    break;
                case ToolAction.Replace:
                    replacement = (GameObject)EditorGUILayout.ObjectField("With", replacement, typeof(GameObject), true);
                    EditorGUILayout.BeginHorizontal();
                    EditorGUILayout.PrefixLabel("Keep");
                    var columns = Mathf.Clamp(Mathf.FloorToInt((position.width - EditorGUIUtility.labelWidth - Pad * 2) / KeepWidth), 2, 4);
                    EditorGUILayout.BeginVertical();
                    Keep(0, columns, ref keepPosition);
                    Keep(1, columns, ref keepRotation);
                    Keep(2, columns, ref keepScale);
                    Keep(3, columns, ref keepParent);
                    Keep(4, columns, ref keepName);
                    Keep(5, columns, ref keepTag);
                    Keep(6, columns, ref keepLayer);
                    Keep(7, columns, ref keepComponents);
                    Keep(8, columns, ref keepReferences);
                    EditorGUILayout.EndVertical();
                    EditorGUILayout.EndHorizontal();
                    break;
            }

            EditorGUIUtility.labelWidth = labelWidth;
            EditorGUILayout.EndVertical();
            GUILayout.Space(Pad);
            EditorGUILayout.EndHorizontal();
        }

        private static void Keep(int index, int columns, ref bool value)
        {
            if (index % columns == 0) EditorGUILayout.BeginHorizontal();
            value = EditorGUILayout.ToggleLeft(KeepLabels[index], value, GUILayout.Width(KeepWidth));
            if (index % columns != columns - 1 && index != KeepLabels.Length - 1) return;
            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();
        }

        private void DrawApplyBar()
        {
            GUILayout.Space(Pad);
            EditorGUILayout.BeginHorizontal();
            GUILayout.Space(Pad);
            var ready = CanApply(_ticked, _targets, out var reason);
            var hint = ready
                ? Application.platform == RuntimePlatform.OSXEditor ? "⌘ Return" : "Ctrl+Enter"
                : reason;
            GUILayout.Label(hint, _dimLabel);
            GUILayout.FlexibleSpace();
            using (new EditorGUI.DisabledScope(!ready))
                if (GUILayout.Button($"{ActionLabels[(int)action]} {_targets.Count}", GUILayout.Width(120), GUILayout.Height(24)))
                {
                    GUI.FocusControl(null);
                    Apply();
                }
            GUILayout.Space(Pad);
            EditorGUILayout.EndHorizontal();
            GUILayout.Space(Pad);
        }

        public bool CanApply(out string reason) => CanApply(Ticked(), Targets(), out reason);

        private bool CanApply(List<GameObject> ticked, List<GameObject> targets, out string reason)
        {
            reason = null;
            if (ticked.Count == 0) reason = "Nothing ticked";
            else if (action == ToolAction.Rename && renameMode == RenameMode.NewName && string.IsNullOrEmpty(renameText)) reason = "Enter a name";
            else if (action == ToolAction.Rename && renameMode == RenameMode.FindAndReplace && string.IsNullOrEmpty(renameText)) reason = "Enter the text to find";
            else if (action == ToolAction.Replace && replacement == null) reason = "Choose an object to replace with";
            else if (action == ToolAction.Replace && targets.Count == 0) reason = "Nothing to replace";
            return reason == null;
        }

        public List<GameObject> Targets() => TargetsOf(Ticked());

        private List<GameObject> TargetsOf(List<GameObject> ticked)
        {
            if (action != ToolAction.Replace) return ticked;
            var set = ticked.Select(go => go.transform).ToHashSet();
            return ticked.Where(go => go.scene.IsValid() && NotReplacedBecause(go, set) == null).ToList();
        }

        private string NotReplacedBecause(GameObject go, HashSet<Transform> ticked)
        {
            if (replacement != null && replacement.scene.IsValid())
            {
                var model = replacement.transform;
                if (go.transform == model || model.IsChildOf(go.transform) || go.transform.IsChildOf(model)) return "kept, it is the one in With";
            }

            for (var t = go.transform.parent; t != null; t = t.parent)
                if (ticked.Contains(t)) return "goes with its parent";
            return null;
        }

        public void Apply()
        {
            var targets = Targets();
            switch (action)
            {
                case ToolAction.Select:
                    Selection.objects = targets.ToArray<Object>();
                    break;
                case ToolAction.Rename:
                    Rename(targets);
                    _held = HasRules;
                    break;
                case ToolAction.Replace:
                    var copies = Replace(targets);
                    for (var i = 0; i < _results.Count; i++)
                        if (!ReferenceEquals(_results[i], null) && copies.TryGetValue(_results[i].GetInstanceID(), out var copy))
                            _results[i] = copy;
                    _results.RemoveAll(go => go == null);
                    _held = HasRules;
                    break;
            }

            if (_held) Repaint();
            else MarkDirty();
        }

        public bool Clashes(GameObject go) => _clashes.Contains(go.GetInstanceID());

        public void UpdatePreview()
        {
            _newNames.Clear();
            _clashes.Clear();
            _notReplaced.Clear();
            _ticked = Ticked();
            _targets = TargetsOf(_ticked);
            if (action == ToolAction.Replace)
            {
                var set = _ticked.Select(go => go.transform).ToHashSet();
                foreach (var go in _ticked)
                {
                    var why = NotReplacedBecause(go, set);
                    if (why != null) _notReplaced[go.GetInstanceID()] = why;
                }
            }

            if (action != ToolAction.Rename) return;

            var targets = _ticked;
            for (var i = 0; i < targets.Count; i++) _newNames[targets[i].GetInstanceID()] = NewName(targets[i].name, i, targets.Count);

            foreach (var group in targets.GroupBy(go => (go.transform.parent, go.scene)))
            {
                var renamed = group.Select(go => go.GetInstanceID()).ToHashSet();
                var siblings = group.Key.parent != null
                    ? group.Key.parent.Cast<Transform>().Select(t => t.gameObject)
                    : group.Key.scene.GetRootGameObjects();
                var taken = siblings.Where(go => !renamed.Contains(go.GetInstanceID())).Select(go => go.name).ToHashSet();
                foreach (var same in group.GroupBy(go => _newNames[go.GetInstanceID()]))
                    if (same.Count() > 1 || taken.Contains(same.Key))
                        foreach (var go in same)
                            _clashes.Add(go.GetInstanceID());
            }
        }

        public string NewName(string name, int index, int count)
        {
            switch (renameMode)
            {
                case RenameMode.NewName:
                    var baseName = renameText ?? "";
                    if (!numberNames || count < 2) return baseName;
                    var digits = Mathf.Max(2, count.ToString().Length);
                    return $"{baseName}_{(index + 1).ToString().PadLeft(digits, '0')}";
                case RenameMode.FindAndReplace:
                    return string.IsNullOrEmpty(renameText) ? name : name.Replace(renameText, renameWith ?? "");
                case RenameMode.AddToStart:
                    return (renameText ?? "") + name;
                case RenameMode.AddToEnd:
                    return name + (renameText ?? "");
                case RenameMode.RemoveFromStart:
                    return removeCount <= 0 || name.Length < removeCount ? name : name.Remove(0, removeCount);
                case RenameMode.RemoveFromEnd:
                    return removeCount <= 0 || name.Length < removeCount ? name : name.Remove(name.Length - removeCount, removeCount);
            }

            return name;
        }

        private void Rename(List<GameObject> targets)
        {
            Undo.IncrementCurrentGroup();
            var group = Undo.GetCurrentGroup();
            for (var i = 0; i < targets.Count; i++)
            {
                Undo.RecordObject(targets[i], "Rename");
                targets[i].name = NewName(targets[i].name, i, targets.Count);
            }

            Undo.CollapseUndoOperations(group);
        }

        private Dictionary<int, GameObject> Replace(List<GameObject> targets)
        {
            Undo.IncrementCurrentGroup();
            var group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Replace");

            var linked = replacement.scene.IsValid() && PrefabUtility.IsOutermostPrefabInstanceRoot(replacement);
            var source = linked ? PrefabUtility.GetCorrespondingObjectFromSource(replacement) : replacement;
            var overrides = linked ? PrefabUtility.GetPropertyModifications(replacement) : null;
            var fromAsset = EditorUtility.IsPersistent(source);
            var created = new Dictionary<int, GameObject>();
            var map = new Dictionary<Object, Object>();
            var added = new List<Component>();

            foreach (var target in targets)
            {
                GameObject copy;
                if (fromAsset)
                {
                    copy = (GameObject)PrefabUtility.InstantiatePrefab(source, target.scene);
                    if (overrides != null) PrefabUtility.SetPropertyModifications(copy, overrides);
                }
                else
                {
                    copy = Instantiate(source);
                    copy.name = source.name;
                    if (copy.scene != target.scene) SceneManager.MoveGameObjectToScene(copy, target.scene);
                }

                Undo.RegisterCreatedObjectUndo(copy, "Replace");

                if (keepParent)
                {
                    copy.transform.SetParent(target.transform.parent, false);
                    copy.transform.SetSiblingIndex(target.transform.GetSiblingIndex());
                }

                if (keepPosition) copy.transform.position = target.transform.position;
                if (keepRotation) copy.transform.rotation = target.transform.rotation;
                if (keepScale) copy.transform.localScale = target.transform.localScale;
                if (keepName) copy.name = target.name;
                if (keepTag) copy.tag = target.tag;
                if (keepLayer) copy.layer = target.layer;

                if (keepComponents)
                    foreach (var component in target.GetComponents<Component>())
                    {
                        if (component == null || component is Transform || copy.GetComponent(component.GetType()) != null) continue;
                        var component2 = Undo.AddComponent(copy, component.GetType());
                        if (component2 == null) continue;
                        EditorUtility.CopySerialized(component, component2);
                        added.Add(component2);
                    }

                MapParts(target, copy, map);
                created[target.GetInstanceID()] = copy;
            }

            Relink(keepReferences ? ComponentsOutside(targets) : added, map);

            foreach (var target in targets) Undo.DestroyObjectImmediate(target);

            Selection.objects = created.Values.ToArray<Object>();
            Undo.CollapseUndoOperations(group);
            return created;
        }

        private static void MapParts(GameObject from, GameObject to, Dictionary<Object, Object> map)
        {
            map[from] = to;
            foreach (var same in from.GetComponents<Component>().Where(c => c != null).GroupBy(c => c.GetType()))
            {
                var theirs = to.GetComponents(same.Key).Where(c => c.GetType() == same.Key).ToArray();
                var i = 0;
                foreach (var component in same)
                    if (i < theirs.Length) map[component] = theirs[i++];
            }

            var used = new HashSet<Transform>();
            foreach (Transform child in from.transform)
            {
                Transform match = null;
                foreach (Transform other in to.transform)
                    if (other.name == child.name && used.Add(other))
                    {
                        match = other;
                        break;
                    }

                if (match != null) MapParts(child.gameObject, match.gameObject, map);
            }
        }

        private List<Component> ComponentsOutside(List<GameObject> targets)
        {
            var replaced = targets.Select(go => go.transform).ToHashSet();
            bool Inside(Transform t)
            {
                for (; t != null; t = t.parent)
                    if (replaced.Contains(t)) return true;
                return false;
            }

            return SelectionFinder.AllObjects(true)
                .Where(go => !Inside(go.transform))
                .SelectMany(go => go.GetComponents<Component>())
                .Where(c => c != null && c is not Transform)
                .ToList();
        }

        private static void Relink(IEnumerable<Component> components, Dictionary<Object, Object> map)
        {
            foreach (var component in components)
            {
                var serialized = new SerializedObject(component);
                var property = serialized.GetIterator();
                var changed = false;
                var enter = true;
                while (property.NextVisible(enter))
                {
                    enter = property.propertyType is SerializedPropertyType.Generic or SerializedPropertyType.ManagedReference;
                    if (property.propertyType != SerializedPropertyType.ObjectReference) continue;
                    var value = property.objectReferenceValue;
                    if (value == null || !map.TryGetValue(value, out var to)) continue;
                    property.objectReferenceValue = to;
                    changed = true;
                }

                if (changed) serialized.ApplyModifiedProperties();
            }
        }

        private void DrawInScene(SceneView view)
        {
            if (!HasRules || Event.current.type != EventType.Repaint) return;
            var zTest = Handles.zTest;
            Handles.zTest = CompareFunction.Always;
            using (new Handles.DrawingScope(HighlightColor))
            {
                var shown = 0;
                foreach (var go in _results)
                {
                    if (go == null || !go.activeInHierarchy || _skipped.Contains(go.GetInstanceID())) continue;
                    if (++shown > MaxHighlights) break;
                    DrawBox(BoundsOf(go));
                }
            }

            Handles.zTest = zTest;
        }

        private static void DrawBox(Bounds b)
        {
            var min = b.min;
            var max = b.max;
            Corners[0] = new Vector3(min.x, min.y, min.z);
            Corners[1] = new Vector3(max.x, min.y, min.z);
            Corners[2] = new Vector3(max.x, min.y, max.z);
            Corners[3] = new Vector3(min.x, min.y, max.z);
            Corners[4] = new Vector3(min.x, max.y, min.z);
            Corners[5] = new Vector3(max.x, max.y, min.z);
            Corners[6] = new Vector3(max.x, max.y, max.z);
            Corners[7] = new Vector3(min.x, max.y, max.z);
            for (var i = 0; i < 4; i++)
            {
                Handles.DrawLine(Corners[i], Corners[(i + 1) % 4], 2f);
                Handles.DrawLine(Corners[i + 4], Corners[(i + 1) % 4 + 4], 2f);
                Handles.DrawLine(Corners[i], Corners[i + 4], 2f);
            }
        }

        private static Bounds BoundsOf(GameObject go)
        {
            var found = false;
            var bounds = new Bounds();

            void Add(Bounds b)
            {
                if (found) bounds.Encapsulate(b);
                else bounds = b;
                found = true;
            }

            go.GetComponentsInChildren(false, RendererBuffer);
            foreach (var renderer in RendererBuffer)
                if (renderer.enabled && renderer is not ParticleSystemRenderer)
                    Add(renderer.bounds);
            if (!found)
            {
                go.GetComponentsInChildren(false, ColliderBuffer);
                foreach (var collider in ColliderBuffer) Add(collider.bounds);
            }

            var position = go.transform.position;
            return found ? bounds : new Bounds(position, Vector3.one * HandleUtility.GetHandleSize(position) * 0.25f);
        }
    }
}
