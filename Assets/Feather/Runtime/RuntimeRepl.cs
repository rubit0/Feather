using System;
using System.Collections.Generic;
using System.Linq;
using Jint;
using Jint.Native;
using Jint.Native.Object;
using Jint.Runtime.Interop;
using UnityEngine;

namespace Feather
{
    [AddComponentMenu("Feather/Runtime REPL")]
    public sealed class RuntimeRepl : MonoBehaviour
    {
        private const string InputControl = "FeatherReplInput";
        private const string SourceName = "Feather REPL";
        private const int MaxEntries = 100;
        private const int MaxEntryLength = 2000;
        private static readonly Color PanelColor = new Color32(20, 24, 31, 253);
        private static readonly Color OutputColor = new Color32(13, 17, 23, 255);
        private static readonly Color TextColor = new Color32(231, 237, 243, 255);
        private static readonly Color MutedColor = new Color32(173, 188, 202, 255);
        private static readonly Color AccentColor = new Color32(255, 205, 116, 255);
        private static readonly Color ErrorColor = new Color32(255, 155, 152, 255);
        private static RuntimeRepl _active;

        [SerializeField] private GameObject initialTarget;
        [SerializeField] private KeyCode toggleKey = KeyCode.F2;
        [SerializeField] private bool showShortcut = true;

        private readonly List<(string Text, Color Color)> _entries = new List<(string, Color)>();
        private readonly List<string> _history = new List<string>();
        private readonly GUIContent _line = new GUIContent();
        private readonly float[] _lineHeights = new float[MaxEntries];
        private string _input = string.Empty;
        private string _draft = string.Empty;
        private string _pending;
        private int _historyIndex;
        private bool _focusInput;
        private Vector2 _scroll;
        private GameObject _selected;
        private Engine _lastEngine;
        private CursorLockMode _cursorLock;
        private bool _cursorVisible;
        private GUIStyle _body;
        private GUIStyle _title;
        private GUIStyle _inputStyle;
        private GUIStyle _buttonStyle;

        public static bool IsOpen => _active != null;

        private void Awake()
        {
            if (!Debug.isDebugBuild)
            {
                enabled = false;
                return;
            }

            _selected = initialTarget != null ? initialTarget : gameObject;
            Append("Type JavaScript to inspect the running scene. Enter :help for console commands.", MutedColor);
        }

        public void Open()
        {
            if (!Application.isPlaying || !Debug.isDebugBuild || !isActiveAndEnabled || IsOpen)
                return;

            _active = this;
            _cursorLock = Cursor.lockState;
            _cursorVisible = Cursor.visible;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            _focusInput = true;
            Application.logMessageReceived += CaptureLog;
        }

        public void Close()
        {
            if (_active != this)
                return;

            Application.logMessageReceived -= CaptureLog;
            _active = null;
            _pending = null;
            Cursor.lockState = _cursorLock;
            Cursor.visible = _cursorVisible;
        }

        private void OnDisable() => Close();

        private void LateUpdate()
        {
            if (_active != this)
                return;

            if (Cursor.lockState != CursorLockMode.None)
                Cursor.lockState = CursorLockMode.None;
            if (!Cursor.visible)
                Cursor.visible = true;

            var engine = Runtime.Instance?.Engine;
            if (engine != null && engine != _lastEngine)
            {
                if (_lastEngine != null)
                    Append("JavaScript reloaded. Command history is still available.", MutedColor);
                _lastEngine = engine;
            }

            if (_pending == null)
                return;

            var command = _pending;
            _pending = null;
            if (command.StartsWith(":", StringComparison.Ordinal))
                RunConsoleCommand(command);
            else
                Evaluate(engine, command);
        }

        private void Evaluate(Engine engine, string command)
        {
            if (engine == null)
            {
                Append("Feather is still starting. Run the command again when it is ready.", ErrorColor);
                return;
            }

            try
            {
                var result = GeneratorStepConstraint.Evaluate(engine, () =>
                {
                    engine.SetValue("selected", _selected != null ? JsValue.FromObject(engine, _selected) : JsValue.Null);
                    return FormatValue(engine.Evaluate(command, SourceName));
                });
                Append(result, TextColor);
            }
            catch (Exception error)
            {
                Append(Runtime.FormatReplException(error), ErrorColor);
            }
        }

        private static string FormatValue(JsValue value)
        {
            if (value is ObjectWrapper wrapper)
            {
                if (wrapper.Target is string[] strings)
                    return "[" + string.Join(", ", strings.Take(8)) + (strings.Length > 8 ? ", …]" : "]");
                if (wrapper.Target is UnityEngine.Object target)
                    return target != null ? $"{target.name} ({target.GetType().Name})" : "null";
                return value.ToString();
            }

            if (value is not ObjectInstance instance || value is Jint.Native.Function.Function)
                return value.ToString();

            var isArray = value is JsArray;
            var entries = instance.GetOwnProperties()
                .Where(entry => !isArray || entry.Key.ToString() != "length")
                .Take(9)
                .Select(entry =>
                {
                    var preview = entry.Value.IsDataDescriptor() ? FormatPreview(entry.Value.Value) : "<accessor>";
                    return isArray ? preview : $"{entry.Key}: {preview}";
                })
                .ToArray();
            var contents = string.Join(", ", entries.Take(8)) + (entries.Length > 8 ? ", …" : string.Empty);
            return isArray ? $"[{contents}]" : $"{{ {contents} }}";
        }

        private static string FormatPreview(JsValue value)
        {
            if (value is ObjectInstance)
                return "…";
            if (value == null)
                return "undefined";
            var text = value.ToString();
            if (text.Length > 120)
                text = text.Substring(0, 120) + "…";
            return value.IsString() ? "\"" + text + "\"" : text;
        }

        private void RunConsoleCommand(string command)
        {
            if (command == ":clear")
                _entries.Clear();
            else if (command == ":help")
                Append(":select <name> or :select <scene path>  Set the active GameObject as selected\n" +
                    ":clear  Clear output\nExample: Feather.listScripts()", MutedColor);
            else if (command.StartsWith(":select ", StringComparison.Ordinal))
            {
                var name = command.Substring(8).Trim();
                var target = GameObject.Find(name);
                if (target == null)
                    Append($"No active GameObject found for '{name}'.", ErrorColor);
                else
                    _selected = target;
            }
            else
                Append("Unknown console command. Type :help for the available commands.", ErrorColor);
        }

        private void Append(string text, Color color)
        {
            if (text.Length > MaxEntryLength)
                text = text.Substring(0, MaxEntryLength) + "…";
            if (_entries.Count == MaxEntries)
                _entries.RemoveAt(0);
            _entries.Add((text, color));
            _scroll.y = float.MaxValue;
        }

        private void CaptureLog(string message, string stackTrace, LogType type) =>
            Append(message, type switch
            {
                LogType.Warning => AccentColor,
                LogType.Error or LogType.Exception or LogType.Assert => ErrorColor,
                _ => MutedColor
            });

        private void Submit()
        {
            if (_pending != null || string.IsNullOrWhiteSpace(_input))
                return;

            _pending = _input.Trim();
            Append("> " + _pending, AccentColor);
            if (_history.Count == 0 || _history[_history.Count - 1] != _pending)
            {
                if (_history.Count == MaxEntries)
                    _history.RemoveAt(0);
                _history.Add(_pending);
            }
            _historyIndex = _history.Count;
            _input = _draft = string.Empty;
            _focusInput = true;
        }

        private void MoveHistory(int offset)
        {
            if (_historyIndex == _history.Count)
                _draft = _input;
            _historyIndex = Mathf.Clamp(_historyIndex + offset, 0, _history.Count);
            _input = _historyIndex == _history.Count ? _draft : _history[_historyIndex];
            _focusInput = true;
        }

        private void OnGUI()
        {
            if (!Application.isPlaying || !Debug.isDebugBuild || (IsOpen && _active != this))
                return;

            var current = Event.current;
            var pressedKey = current.type == EventType.KeyDown ? current.keyCode : KeyCode.None;
            var shiftHeld = current.shift;
            if (pressedKey != KeyCode.None && (pressedKey == toggleKey || (_active == this && pressedKey == KeyCode.Escape)))
            {
                current.Use();
                if (_active == this)
                    Close();
                else
                    Open();
            }
            EnsureStyles();
            if (_active != this)
            {
                if (showShortcut)
                    DrawShortcut();
                return;
            }

            var width = Mathf.Min(Screen.width - 24f, 920f);
            var height = Mathf.Min(Screen.height - 24f, 510f);
            if (width < 280f || height < 212f)
                return;

            var panel = new Rect((Screen.width - width) / 2f, (Screen.height - height) / 2f, width, height);
            Fill(new Rect(0, 0, Screen.width, Screen.height), new Color(0f, 0f, 0f, 0.35f));
            Fill(panel, PanelColor);
            Fill(new Rect(panel.x, panel.y, panel.width, 2), AccentColor);
            GUI.Label(new Rect(panel.x + 16, panel.y + 11, width - 100, 28), "Feather REPL", _title);
            if (GUI.Button(new Rect(panel.xMax - 77, panel.y + 13, 61, 25), "Close", _buttonStyle))
                Close();

            var target = _selected != null ? _selected.name : "None";
            GUI.Label(new Rect(panel.x + 16, panel.y + 42, width - 32, 20), "Selected GameObject  ·  " + target, _body);
            DrawOutput(new Rect(panel.x + 16, panel.y + 69, width - 32, height - 169));

            var inputBeforeEvent = _input;
            GUI.SetNextControlName(InputControl);
            _input = GUI.TextArea(new Rect(panel.x + 16, panel.yMax - 91, width - 110, 57), _input, MaxEntryLength, _inputStyle);
            HandleCommandKeys(current, pressedKey, shiftHeld, inputBeforeEvent);
            if (_focusInput && current.type == EventType.Repaint)
            {
                GUI.FocusControl(InputControl);
                _focusInput = false;
            }
            DrawCommandButtons(panel);

            var shortcuts = width >= 560f
                ? "Enter run  ·  Shift+Enter new line  ·  ↑ ↓ history  ·  Esc close"
                : "Enter run  ·  Esc close";
            GUI.Label(new Rect(panel.x + 16, panel.yMax - 28, width - 32, 20), shortcuts, _body);
        }

        private void DrawCommandButtons(Rect panel)
        {
            var x = panel.xMax - 86;
            var y = panel.yMax - 91;
            var wasEnabled = GUI.enabled;
            GUI.enabled = wasEnabled && !string.IsNullOrWhiteSpace(_input);
            if (GUI.Button(new Rect(x, y, 70, 28), "Run", _buttonStyle))
                Submit();

            GUI.enabled = wasEnabled && _historyIndex > 0;
            if (GUI.Button(new Rect(x, y + 32, 33, 25), new GUIContent("↑", "Previous command"), _buttonStyle))
                MoveHistory(-1);
            GUI.enabled = wasEnabled && _historyIndex < _history.Count;
            if (GUI.Button(new Rect(x + 37, y + 32, 33, 25), new GUIContent("↓", "Next command"), _buttonStyle))
                MoveHistory(1);
            GUI.enabled = wasEnabled;
        }

        private void HandleCommandKeys(Event current, KeyCode pressedKey, bool shiftHeld, string inputBeforeEvent)
        {
            if (pressedKey == KeyCode.None || GUI.GetNameOfFocusedControl() != InputControl)
                return;

            if (!shiftHeld && pressedKey is KeyCode.Return or KeyCode.KeypadEnter)
            {
                _input = inputBeforeEvent;
                Submit();
            }
            else if ((_historyIndex < _history.Count || !_input.Contains("\n")) &&
                     pressedKey is KeyCode.UpArrow or KeyCode.DownArrow)
            {
                MoveHistory(pressedKey == KeyCode.UpArrow ? -1 : 1);
            }
            else
                return;

            var editor = (TextEditor)GUIUtility.GetStateObject(typeof(TextEditor), GUIUtility.keyboardControl);
            editor.text = _input;
            editor.cursorIndex = editor.selectIndex = _input.Length;
            if (current.type != EventType.Used)
                current.Use();
        }

        private void DrawShortcut()
        {
            var hint = new Rect(Screen.width - 131, Screen.height - 65, 115, 27);
            if (GUI.Button(hint, $"{toggleKey}  ·  REPL", _buttonStyle))
                Open();
        }

        private void DrawOutput(Rect rect)
        {
            Fill(rect, OutputColor);
            var contentWidth = rect.width - 22f;
            var contentHeight = 10f;
            for (var i = 0; i < _entries.Count; i++)
            {
                _line.text = _entries[i].Text;
                _lineHeights[i] = _body.CalcHeight(_line, contentWidth - 12f);
                contentHeight += _lineHeights[i] + 5f;
            }

            _scroll.y = Mathf.Clamp(_scroll.y, 0f, Mathf.Max(0f, contentHeight - rect.height));
            using var scope = new GUI.ScrollViewScope(rect, _scroll, new Rect(0, 0, contentWidth, contentHeight));
            _scroll = scope.scrollPosition;
            var y = 6f;
            for (var i = 0; i < _entries.Count; i++)
            {
                var height = _lineHeights[i];
                _line.text = _entries[i].Text;
                _body.normal.textColor = _entries[i].Color;
                GUI.Label(new Rect(8, y, contentWidth - 12f, height), _line, _body);
                y += height + 5f;
            }
            _body.normal.textColor = MutedColor;
        }

        private void EnsureStyles()
        {
            if (_body != null)
                return;

            _body = new GUIStyle(GUI.skin.label) { fontSize = 14, wordWrap = true, richText = false };
            _body.normal.textColor = MutedColor;
            _title = new GUIStyle(_body) { fontSize = 21, fontStyle = FontStyle.Bold };
            _title.normal.textColor = TextColor;
            _inputStyle = new GUIStyle(GUI.skin.textArea) { fontSize = 15, wordWrap = true, richText = false };
            _buttonStyle = new GUIStyle(GUI.skin.button) { fontSize = 14 };
        }

        private static void Fill(Rect rect, Color color)
        {
            var previous = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = previous;
        }
    }
}
