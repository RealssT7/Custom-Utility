using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEngine;

namespace CustomUtility.ConsoleUtility
{
    public partial class CustomConsole : MonoBehaviour
    {
        private enum Kind { Input, Output, Log, Warning, Error }

        private sealed class Entry
        {
            public Kind Kind;
            public string Text;
            public string Trace;
            public string Time;
            public int Count = 1;
            public bool Expanded;
            public string Shown;
            public float Height;
            public float Width = -1;
            public bool Fresh = true;
        }

        private sealed class Suggestion
        {
            public string Label;
            public string Completion;
        }

        private sealed class Pending
        {
            public Command Command;
            public object[] Values;
            public List<Component> Targets;
        }

        private const string FieldName = "CustomConsoleInput";
        private const string HistoryKey = "CustomConsole.History";
        private const string HeightKey = "CustomConsole.Height";
        private const int MaxSuggestions = 8;
        private const int HistorySize = 100;
        private const int BufferSize = 1000;

        private static readonly Queue<(string message, string trace, LogType type)> Incoming = new();
        private static readonly Color DefaultAccent = new(0.45f, 0.76f, 1f);
        private static readonly Color DefaultDim = new(0.5f, 0.54f, 0.6f);

        [Header("Opening")]
        [SerializeField] private KeyCode openKey = KeyCode.BackQuote;
        [SerializeField, Tooltip("The Editor and development builds always have the console")]
        private bool includeInReleaseBuilds;
        [SerializeField] private bool pauseWhileOpen;

        [Header("Look")]
        [SerializeField, Range(0.15f, 1f)] private float height = 0.45f;
        [SerializeField, Tooltip("0 scales with the screen height")] private float scale;
        [SerializeField] private int fontSize = 15;
        [SerializeField] private Font font;
        [SerializeField] private Color background = new(0.07f, 0.08f, 0.1f, 0.94f);
        [SerializeField] private Color textColor = new(0.87f, 0.89f, 0.93f);
        [SerializeField] private Color dimColor = DefaultDim;
        [SerializeField] private Color accentColor = DefaultAccent;
        [SerializeField] private Color logColor = new(0.68f, 0.71f, 0.76f);
        [SerializeField] private Color warningColor = new(1f, 0.78f, 0.36f);
        [SerializeField] private Color errorColor = new(1f, 0.47f, 0.44f);

        [Header("Output")]
        [SerializeField] private bool showUnityLogs = true;
        [SerializeField] private bool showTimestamps;
        [SerializeField] private int maxEntries = 500;

        public static CustomConsole Instance { get; private set; }
        public static bool IsOpen => Instance != null && Instance._open;
        public static event Action<bool> OpenChanged;

        private readonly List<Entry> _entries = new();
        private readonly List<string> _history = new();
        private readonly List<(Rect rect, Entry entry)> _visible = new();
        private readonly List<Rect> _rows = new();
        private readonly List<Rect> _labels = new();
        private List<Suggestion> _suggestions = new();
        private List<Suggestion> _cycle;
        private int _cycleIndex = -1;
        private string _hint;
        private string _analyzed;
        private string _input = "";
        private string _draft = "";
        private int _historyIndex;
        private Pending _pending;
        private bool _open;
        private bool _dismissed;
        private bool _caretToEnd;
        private bool _resizing;
        private bool _dragging;
        private float _slide;
        private float _height;
        private float _scroll;
        private float _total;
        private float _pausedScale = 1;
        private CursorLockMode _cursorLock;
        private bool _cursorVisible = true;
        private Rect _panel, _row, _prompt, _field, _view, _track, _thumb, _grip, _popup, _hintRect;
        private GUIStyle _text, _single, _fieldStyle;
        private float _styleScale;
        private float _line;
        private float _char;

        private float Scale => scale > 0 ? scale : Mathf.Max(1f, Screen.height / 1080f);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Instance = null;
            OpenChanged = null;
            lock (Incoming) Incoming.Clear();
            Application.logMessageReceivedThreaded -= Collect;
            if (Debug.isDebugBuild) Application.logMessageReceivedThreaded += Collect;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void CreateIfMissing()
        {
            if (Instance != null || !Debug.isDebugBuild) return;
            if (FindAnyObjectByType<CustomConsole>(FindObjectsInactive.Include) != null) return;
            new GameObject("Custom Console").AddComponent<CustomConsole>();
        }

        private static void Collect(string message, string trace, LogType type)
        {
            lock (Incoming)
            {
                Incoming.Enqueue((message, trace, type));
                if (Incoming.Count > BufferSize) Incoming.Dequeue();
            }
        }

        internal static string Accent(string text) => Paint(text, Instance != null ? Instance.accentColor : DefaultAccent);

        internal static string Dim(string text) => Paint(text, Instance != null ? Instance.dimColor : DefaultDim);

        public void SetOpen(bool open)
        {
            if (_open == open) return;
            _open = open;
            if (open)
            {
                CommandRegistry.Load();
                _scroll = 0;
                _caretToEnd = true;
                _cursorLock = Cursor.lockState;
                _cursorVisible = Cursor.visible;
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
                if (pauseWhileOpen)
                {
                    _pausedScale = Time.timeScale;
                    Time.timeScale = 0;
                }
            }
            else
            {
                CancelPending(false);
                _resizing = _dragging = false;
                Cursor.lockState = _cursorLock;
                Cursor.visible = _cursorVisible;
                if (pauseWhileOpen && Time.timeScale == 0) Time.timeScale = _pausedScale;
            }

            OpenChanged?.Invoke(open);
        }

        public void Toggle() => SetOpen(!_open);

        public void Clear()
        {
            _entries.Clear();
            _scroll = 0;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this || !Debug.isDebugBuild && !includeInReleaseBuilds)
            {
                enabled = false;
                Destroy(this);
                return;
            }

            Instance = this;
            CommandRegistry.Prewarm();
            if (transform.parent == null) DontDestroyOnLoad(gameObject);
            useGUILayout = false;
            if (font == null) font = Resources.Load<Font>("SpaceMono-Regular");
            _height = Mathf.Clamp(PlayerPrefs.GetFloat(HeightKey, height), 0.15f, 1f);
            var saved = PlayerPrefs.GetString(HistoryKey, "");
            if (saved.Length > 0) _history.AddRange(saved.Split('\n'));
            _historyIndex = _history.Count;
            Application.logMessageReceivedThreaded -= Collect;
            Application.logMessageReceivedThreaded += Collect;
            Write(Kind.Output, Dim("Type help to see the commands. Tab completes, Up and Down bring back earlier ones."));
        }

        private void OnDestroy()
        {
            if (Instance != this) return;
            SetOpen(false);
            Instance = null;
        }

        private void Update()
        {
            if (Instance != this) return;
            while (true)
            {
                (string message, string trace, LogType type) log;
                lock (Incoming)
                {
                    if (Incoming.Count == 0) break;
                    log = Incoming.Dequeue();
                }

                if (showUnityLogs) Write(KindOf(log.type), log.message, log.trace);
            }

            _slide = Mathf.MoveTowards(_slide, _open ? 1 : 0, Time.unscaledDeltaTime / 0.15f);
        }

        private void OnGUI()
        {
            if (Instance != this) return;
            var e = Event.current;
            if (!_open)
            {
                if (e.type == EventType.KeyDown && e.keyCode == openKey)
                {
                    SetOpen(true);
                    e.Use();
                }

                if (_slide <= 0) return;
            }

            GUI.depth = -1000;
            Styles();
            var settings = GUI.skin.settings;
            var cursor = settings.cursorColor;
            var selection = settings.selectionColor;
            settings.cursorColor = accentColor;
            settings.selectionColor = new Color(accentColor.r, accentColor.g, accentColor.b, 0.35f);

            if (_input != _analyzed) Analyze();
            Layout();
            if (_open)
            {
                Keys(e);
                Mouse(e);
            }

            if (_input != _analyzed) Analyze();
            if (e.type == EventType.Repaint) DrawPanel();
            Field();
            if (e.type == EventType.Repaint) DrawOverlay();

            settings.cursorColor = cursor;
            settings.selectionColor = selection;
        }

        private void Write(Kind kind, string text, string trace = null)
        {
            if (string.IsNullOrEmpty(text)) return;
            trace = string.IsNullOrWhiteSpace(trace) ? null : trace.TrimEnd();
            if (kind >= Kind.Log && _entries.Count > 0)
            {
                var last = _entries[_entries.Count - 1];
                if (last.Kind == kind && last.Text == text && last.Trace == trace)
                {
                    last.Count++;
                    last.Width = -1;
                    return;
                }
            }

            _entries.Add(new Entry { Kind = kind, Text = text, Trace = trace, Time = DateTime.Now.ToString("HH:mm:ss") });
            if (_entries.Count > maxEntries) _entries.RemoveRange(0, _entries.Count - maxEntries);
        }

        private void Keys(Event e)
        {
            if (e.type != EventType.KeyDown) return;
            if (e.keyCode == openKey)
            {
                SetOpen(false);
                e.Use();
                return;
            }

            switch (e.keyCode)
            {
                case KeyCode.None:
                    if (e.character == '\n' || e.character == '\r' || e.character == '\t' || IsOpenCharacter(e.character)) e.Use();
                    return;
                case KeyCode.Return:
                case KeyCode.KeypadEnter:
                    Submit();
                    break;
                case KeyCode.Tab:
                    Complete(e.shift ? -1 : 1);
                    break;
                case KeyCode.UpArrow:
                    Recall(-1);
                    break;
                case KeyCode.DownArrow:
                    Recall(1);
                    break;
                case KeyCode.PageUp:
                    _scroll += _view.height * 0.8f;
                    break;
                case KeyCode.PageDown:
                    _scroll -= _view.height * 0.8f;
                    break;
                case KeyCode.Escape:
                    Escape();
                    break;
                case KeyCode.L when e.control:
                    Clear();
                    break;
                default:
                    return;
            }

            e.Use();
        }

        private void Mouse(Event e)
        {
            var mouse = e.mousePosition;
            switch (e.type)
            {
                case EventType.MouseDown when e.button == 0:
                    for (var i = 0; i < _labels.Count; i++)
                    {
                        if (!_labels[i].Contains(mouse)) continue;
                        RunLine((i + 1).ToString());
                        e.Use();
                        return;
                    }

                    for (var i = 0; i < _rows.Count; i++)
                    {
                        if (!_rows[i].Contains(mouse)) continue;
                        SetInput((_cycle ?? _suggestions)[_firstRow + i].Completion);
                        e.Use();
                        return;
                    }

                    if (_popup.Contains(mouse))
                    {
                        e.Use();
                        return;
                    }

                    if (_grip.Contains(mouse))
                    {
                        _resizing = true;
                        e.Use();
                        return;
                    }

                    if (_track.Contains(mouse))
                    {
                        _dragging = true;
                        Drag(mouse.y);
                        e.Use();
                        return;
                    }

                    foreach (var (rect, entry) in _visible)
                    {
                        if (entry.Trace == null || !rect.Contains(mouse)) continue;
                        entry.Expanded = !entry.Expanded;
                        entry.Width = -1;
                        e.Use();
                        return;
                    }

                    return;
                case EventType.MouseDrag when _resizing:
                    _height = Mathf.Clamp(mouse.y / Screen.height, 0.15f, 1f);
                    e.Use();
                    return;
                case EventType.MouseDrag when _dragging:
                    Drag(mouse.y);
                    e.Use();
                    return;
                case EventType.MouseUp when _resizing || _dragging:
                    if (_resizing) PlayerPrefs.SetFloat(HeightKey, _height);
                    _resizing = _dragging = false;
                    e.Use();
                    return;
                case EventType.ScrollWheel when _panel.Contains(mouse):
                    _scroll -= e.delta.y * _line;
                    e.Use();
                    return;
            }
        }

        private void Field()
        {
            GUI.enabled = _open;
            GUI.SetNextControlName(FieldName);
            var typed = GUI.TextField(_field, _input, _fieldStyle);
            GUI.enabled = true;
            if (typed != _input)
            {
                _input = typed;
                Edited();
            }

            if (!_open) return;
            if (GUI.GetNameOfFocusedControl() != FieldName)
            {
                GUI.FocusControl(FieldName);
                _caretToEnd = true;
                return;
            }

            if (!_caretToEnd) return;
            var editor = (TextEditor)GUIUtility.GetStateObject(typeof(TextEditor), GUIUtility.keyboardControl);
            editor.text = _input;
            editor.MoveTextEnd();
            _caretToEnd = false;
        }

        private void Submit()
        {
            var line = _input.Trim();
            SetInput("");
            _draft = "";
            _dismissed = false;
            if (line.Length == 0) return;

            _history.Remove(line);
            _history.Add(line);
            if (_history.Count > HistorySize) _history.RemoveRange(0, _history.Count - HistorySize);
            _historyIndex = _history.Count;
            PlayerPrefs.SetString(HistoryKey, string.Join("\n", _history));
            RunLine(line);
        }

        private void RunLine(string line)
        {
            _scroll = 0;
            Write(Kind.Input, line);
            if (_pending != null && Pick(line)) return;
            Run(line);
        }

        private void Run(string line)
        {
            if (!CommandParser.TryResolve(line, out var command, out var values, out var error))
            {
                Write(Kind.Error, error);
                return;
            }

            if (!command.NeedsTarget)
            {
                Invoke(command, null, values, null);
                return;
            }

            var targets = FindObjectsByType(command.DeclaringType, FindObjectsInactive.Exclude, FindObjectsSortMode.None)
                .OfType<Component>()
                .OrderBy(HierarchyPath, StringComparer.Ordinal)
                .ToList();
            if (targets.Count == 0)
            {
                Write(Kind.Error, $"No {command.DeclaringType.Name} in the scene");
                return;
            }

            if (targets.Count == 1)
            {
                Invoke(command, targets[0], values, null);
                return;
            }

            _pending = new Pending { Command = command, Values = values, Targets = targets };
            var text = new StringBuilder($"{targets.Count} objects have {command.DeclaringType.Name}. Pick one by its number, or type all.");
            for (var i = 0; i < targets.Count; i++)
                text.Append('\n').Append(Accent((i + 1).ToString().PadLeft(3))).Append("  ").Append(targets[i].name);
            Write(Kind.Output, text.ToString());
        }

        private bool Pick(string line)
        {
            var pending = _pending;
            var count = pending.Targets.Count;
            if (line.Equals("all", StringComparison.OrdinalIgnoreCase))
            {
                _pending = null;
                foreach (var target in pending.Targets.Where(t => t != null))
                    Invoke(pending.Command, target, pending.Values, target.name);
                return true;
            }

            if (int.TryParse(line, out var number))
            {
                if (number < 1 || number > count)
                {
                    Write(Kind.Error, $"Pick a number from 1 to {count}");
                    return true;
                }

                _pending = null;
                var target = pending.Targets[number - 1];
                if (target == null) Write(Kind.Error, "That object no longer exists");
                else Invoke(pending.Command, target, pending.Values, null);
                return true;
            }

            _pending = null;
            return false;
        }

        private void Invoke(Command command, object target, object[] values, string label)
        {
            try
            {
                var result = command.Run(target, values);
                if (result is IEnumerator routine)
                {
                    var host = target as MonoBehaviour;
                    (host != null && host.isActiveAndEnabled ? host : this).StartCoroutine(routine);
                    return;
                }

                var text = CommandParser.Show(result);
                if (!string.IsNullOrEmpty(text)) Write(Kind.Output, label == null ? text : $"{label}: {text}");
            }
            catch (Exception exception)
            {
                if (exception is TargetInvocationException { InnerException: { } inner }) exception = inner;
                Write(Kind.Error, $"{command.Name}: {exception.Message}", exception.StackTrace);
            }
        }

        private void CancelPending(bool say)
        {
            if (_pending == null) return;
            _pending = null;
            if (say) Write(Kind.Output, Dim("Cancelled"));
        }

        private void Escape()
        {
            if (_pending != null)
            {
                CancelPending(true);
                return;
            }

            if (!_dismissed && (_cycle != null || _suggestions.Count > 0 || _hint != null))
            {
                _dismissed = true;
                _cycle = null;
                return;
            }

            SetOpen(false);
        }

        private void Recall(int step)
        {
            if (_history.Count == 0) return;
            if (_historyIndex == _history.Count) _draft = _input;
            _historyIndex = Mathf.Clamp(_historyIndex + step, 0, _history.Count);
            SetInput(_historyIndex == _history.Count ? _draft : _history[_historyIndex]);
            _dismissed = true;
        }

        private void Complete(int step)
        {
            if (_cycle == null)
            {
                if (_suggestions.Count == 0) return;
                _dismissed = false;
                _cycle = _suggestions;
                _cycleIndex = step > 0 ? 0 : _cycle.Count - 1;
            }
            else
            {
                _cycleIndex = (_cycleIndex + step + _cycle.Count) % _cycle.Count;
            }

            SetInput(_cycle[_cycleIndex].Completion, true);
            if (_cycle.Count > 1) return;
            _cycle = null;
            _cycleIndex = -1;
        }

        private void SetInput(string text, bool keepCycle = false)
        {
            _input = text;
            _caretToEnd = true;
            if (keepCycle) return;
            _cycle = null;
            _cycleIndex = -1;
        }

        private void Edited()
        {
            _cycle = null;
            _cycleIndex = -1;
            _dismissed = false;
            _historyIndex = _history.Count;
        }

        private void Analyze()
        {
            _analyzed = _input;
            _suggestions = new List<Suggestion>();
            _hint = null;
            if (_pending != null && IsPick(_input)) return;

            var state = CommandParser.Analyze(_input);
            if (state.InName)
            {
                var matches = CommandRegistry.Find(state.Token, MaxSuggestions);
                if (matches.Count == 0) return;
                var usages = matches.Select(m => CommandRegistry.UsageOf(m.Overloads)).ToList();
                var column = usages.Max(u => u.Length) + 3;
                for (var i = 0; i < matches.Count; i++)
                {
                    var match = matches[i];
                    var label = Highlight(match.Name, match.Hits) +
                                Paint(usages[i].Substring(match.Name.Length), dimColor) +
                                new string(' ', column - usages[i].Length) +
                                Paint(CommandRegistry.DescriptionOf(match.Overloads), dimColor);
                    var takesValues = match.Overloads.Any(c => c.Parameters.Count > 0);
                    _suggestions.Add(new Suggestion { Label = label, Completion = match.Name + (takesValues ? " " : "") });
                }

                return;
            }

            if (state.Command == null) return;
            _hint = Hint(state);
            if (state.Parameter < 0) return;

            var prefix = _input.Substring(0, state.TokenStart);
            var type = state.Command.Parameters[state.Parameter].Type;
            foreach (var value in CommandParser.ValueSuggestions(type, state.Token, MaxSuggestions))
            {
                var at = state.Token.Length == 0 ? -1 : value.IndexOf(state.Token, StringComparison.OrdinalIgnoreCase);
                var hits = at < 0 ? new int[0] : Enumerable.Range(at, state.Token.Length).ToArray();
                _suggestions.Add(new Suggestion { Label = Highlight(value, hits), Completion = prefix + value + " " });
            }
        }

        private string Hint(CommandParser.InputState state)
        {
            var command = state.Command;
            var required = state.Overloads.Min(c => c.Parameters.Count(p => !p.Optional));
            var text = new StringBuilder(command.Name);
            for (var i = 0; i < command.Parameters.Count; i++)
            {
                var parameter = command.Parameters[i];
                var optional = parameter.Optional || i >= required;
                var open = optional ? "[" : "<";
                var close = optional ? "]" : ">";
                text.Append(' ').Append(i == state.Parameter
                    ? Paint($"{open}{parameter.Name}: {CommandParser.Describe(parameter.Type)}{close}", accentColor)
                    : Paint($"{open}{parameter.Name}{close}", dimColor));
            }

            var description = CommandRegistry.DescriptionOf(state.Overloads);
            if (description.Length > 0) text.Append("   ").Append(Paint(description, dimColor));
            return text.ToString();
        }

        private static bool IsPick(string input)
        {
            var text = input.Trim();
            return text.Length == 0 || text.All(char.IsDigit) || "all".StartsWith(text, StringComparison.OrdinalIgnoreCase);
        }

        private bool IsOpenCharacter(char c)
        {
            var key = (int)openKey;
            if (c == 0 || key < 32 || key > 126) return false;
            return char.ToLowerInvariant(c) == (char)key || openKey == KeyCode.BackQuote && c == '~';
        }

        private static Kind KindOf(LogType type) => type switch
        {
            LogType.Log => Kind.Log,
            LogType.Warning => Kind.Warning,
            _ => Kind.Error
        };

        private static string HierarchyPath(Component component)
        {
            var path = new List<string>();
            for (var t = component.transform; t != null; t = t.parent) path.Add(t.GetSiblingIndex().ToString("D6"));
            path.Reverse();
            return string.Join(".", path);
        }
    }
}
