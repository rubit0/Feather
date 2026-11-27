using System;
using System.IO;
using System.Linq;
using Feather.Analysis;
using UnityEditor;
using UnityEngine;

namespace Feather.Editor
{
    public static class FeatherMenuItems
    {
        [MenuItem("Component/Feather/Add JavaScript…", false, 0)]
        public static void OpenAddJavaScriptPicker()
        {
            AddJavaScriptPickerWindow.ShowWindow();
        }

        [MenuItem("Component/Feather/JavaScript Behaviour (empty)", false, 100)]
        public static void AddEmptyJavaScriptBehaviour()
        {
            var selected = Selection.activeGameObject;
            if (selected == null)
            {
                EditorUtility.DisplayDialog("No GameObject Selected",
                    "Select a GameObject, or use Component → Feather → Add JavaScript…", "OK");
                return;
            }

            Undo.AddComponent<JavaScriptBehaviour>(selected);
            Selection.activeGameObject = selected;
        }

        [MenuItem("Component/Feather/JavaScript Behaviour (empty)", true)]
        public static bool ValidateAddEmpty() => Selection.activeGameObject != null;

        // Unity 6 Create menu: keep this top-level; low priority so it sits near Scripting/Shader, not at the bottom (81).
        [MenuItem("Assets/Create/JavaScript Behaviour", false, 1)]
        public static void CreateJavaScriptFileInPlace()
        {
            var templatePath = FeatherPackageUtil.EditorFolder + "/Templates/JavaScriptBehaviour.js.txt";
            ProjectWindowUtil.CreateScriptAssetFromTemplateFile(templatePath, "JavaScriptBehaviour.js");
        }
    }

    public class AddJavaScriptPickerWindow : EditorWindow
    {
        private const string SearchControl = "FeatherBehaviourSearch";
        private const float RowHeight = 24f;

        private Vector2 _scroll;
        private string _filter = string.Empty;
        private (string Path, JavaScript Asset, string ClassName)[] _entries;
        private int _selected;
        private bool _focusSearch;
        private string _error;

        public static void ShowWindow()
        {
            var window = GetWindow<AddJavaScriptPickerWindow>(true, "Add JavaScript Behaviour", true);
            window.minSize = new Vector2(420, 260);
            window._focusSearch = true;
            window.Refresh();
            window.ShowUtility();
        }

        private void OnEnable() => Refresh();
        private void OnProjectChange() => Refresh();

        private void Refresh()
        {
            _entries = AssetDatabase.FindAssets("t:JavaScript", new[] { "Assets" })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(path => AssetImporter.GetAtPath(path) is JavaScriptImporter)
                .Select(path => (Path: path, Asset: AssetDatabase.LoadAssetAtPath<JavaScript>(path)))
                .Where(entry => entry.Asset != null && entry.Asset.ExtendsJsBehaviour && !entry.Asset.HasError)
                .Select(entry => (entry.Path, entry.Asset, entry.Asset.ClassName))
                .OrderBy(entry => entry.ClassName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(entry => entry.Path, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        private void OnGUI()
        {
            var gameObjects = Selection.gameObjects.Where(gameObject => !EditorUtility.IsPersistent(gameObject)).ToArray();
            var search = _filter.Trim();
            var matches = _entries.Where(entry =>
                entry.ClassName.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0 ||
                entry.Path.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0).ToArray();
            _selected = Mathf.Clamp(_selected, 0, Mathf.Max(0, matches.Length - 1));
            var selected = matches.Length > 0 ? matches[_selected].Asset : null;
            var duplicate = selected != null && HasDuplicateClass(selected);
            var canAdd = !duplicate && gameObjects.Any(gameObject => JavaScriptDragDropHandler.CanAttach(gameObject, selected));
            if (HandleKeyboard(matches.Length, canAdd, gameObjects, selected))
                return;

            GUI.SetNextControlName(SearchControl);
            var filter = EditorGUILayout.TextField("Search", _filter);
            if (_focusSearch && Event.current.type == EventType.Repaint)
            {
                EditorGUI.FocusTextInControl(SearchControl);
                _focusSearch = false;
            }
            if (_filter != filter)
            {
                _filter = filter;
                _selected = 0;
                _scroll = Vector2.zero;
                Repaint();
            }

            if (gameObjects.Length == 0)
                EditorGUILayout.HelpBox("Select a GameObject in the Hierarchy or Prefab Mode.", MessageType.Info);
            else if (matches.Length == 0)
                EditorGUILayout.HelpBox("No matching JavaScript behaviours.", MessageType.Info);
            else if (duplicate)
                EditorGUILayout.HelpBox($"More than one script declares '{selected.ClassName}'. Rename a class before attaching it.", MessageType.Warning);
            else if (!canAdd)
                EditorGUILayout.HelpBox("This behaviour is already attached to the selected GameObjects.", MessageType.Info);

            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            for (var i = 0; i < matches.Length; i++)
            {
                var entry = matches[i];
                var rect = EditorGUILayout.GetControlRect(false, RowHeight);
                var label = new GUIContent(string.Empty, entry.Path);
                if (GUI.Toggle(rect, i == _selected, label, EditorStyles.miniButton) && i != _selected)
                {
                    _selected = i;
                    Repaint();
                }
                var classWidth = Mathf.Min(rect.width * 0.55f,
                    EditorStyles.label.CalcSize(new GUIContent(entry.ClassName)).x + 12f);
                GUI.Label(new Rect(rect.x + 5f, rect.y, classWidth, rect.height), entry.ClassName, EditorStyles.label);
                GUI.Label(new Rect(rect.x + classWidth + 5f, rect.y, Mathf.Max(0f, rect.width - classWidth - 10f), rect.height),
                    entry.Path, EditorStyles.miniLabel);
            }
            EditorGUILayout.EndScrollView();

            if (!string.IsNullOrEmpty(_error))
                EditorGUILayout.HelpBox(_error, MessageType.Error);

            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(gameObjects.Length == 0))
                {
                    if (GUILayout.Button("Create and Add…"))
                        CreateAndAttach(gameObjects);
                }
                using (new EditorGUI.DisabledScope(!canAdd))
                {
                    if (GUILayout.Button("Add Behaviour"))
                        Attach(gameObjects, selected);
                }
            }
        }

        private bool HandleKeyboard(int count, bool canAdd, GameObject[] gameObjects, JavaScript selected)
        {
            var current = Event.current;
            if (current.type != EventType.KeyDown)
                return false;

            switch (current.keyCode)
            {
                case KeyCode.Escape:
                    current.Use();
                    Close();
                    return true;
                case KeyCode.Return:
                case KeyCode.KeypadEnter:
                    if (!canAdd)
                        return false;
                    current.Use();
                    Attach(gameObjects, selected);
                    return true;
                case KeyCode.UpArrow:
                case KeyCode.DownArrow:
                    if (count == 0)
                        return false;
                    var offset = current.keyCode == KeyCode.UpArrow ? -1 : 1;
                    _selected = Mathf.Clamp(_selected + offset, 0, count - 1);
                    _scroll.y = Mathf.Max(0, _selected * RowHeight - RowHeight);
                    current.Use();
                    Repaint();
                    return true;
                default:
                    return false;
            }
        }

        private bool HasDuplicateClass(JavaScript script) =>
            _entries.Count(entry => entry.ClassName == script.ClassName) > 1;

        private void Attach(GameObject[] gameObjects, JavaScript script)
        {
            JavaScriptDragDropHandler.AddJavaScriptComponents(gameObjects, new[] { script });
            Close();
        }

        private void CreateAndAttach(GameObject[] gameObjects)
        {
            var folder = AssetDatabase.GetAssetPath(Selection.activeObject);
            if (!AssetDatabase.IsValidFolder(folder) || !folder.StartsWith("Assets", StringComparison.Ordinal))
                folder = "Assets";
            var projectRoot = Directory.GetParent(Application.dataPath)!.FullName;

            var absolutePath = EditorUtility.SaveFilePanel("Create JavaScript Behaviour", Path.Combine(projectRoot, folder),
                "NewBehaviour", "js");
            if (string.IsNullOrEmpty(absolutePath))
                return;

            var path = Path.GetRelativePath(NormalizeMacSystemPath(projectRoot), NormalizeMacSystemPath(absolutePath))
                .Replace('\\', '/');
            if (!path.StartsWith("Assets/", StringComparison.Ordinal) ||
                !AssetDatabase.IsValidFolder(Path.GetDirectoryName(path)?.Replace('\\', '/')))
            {
                _error = "Choose a folder under this project's Assets folder.";
                return;
            }

            var className = Path.GetFileNameWithoutExtension(path);
            if (_entries.Any(entry => entry.ClassName == className))
            {
                _error = $"A JavaScript behaviour named '{className}' already exists.";
                return;
            }

            try
            {
                var templatePath = FeatherPackageUtil.EditorFolder + "/Templates/JavaScriptBehaviour.js.txt";
                var source = File.ReadAllText(templatePath).Replace("#SCRIPTNAME#", className).Replace("#NOTRIM#", string.Empty);
                if (!Analyzer.TryAnalyze(source, out var metadata, out _) ||
                    !Analyzer.HasJSBehaviour(metadata) || metadata.Class.Name != className)
                {
                    _error = "Use a valid JavaScript identifier for the file name.";
                    return;
                }

                using (var file = new FileStream(absolutePath, FileMode.CreateNew))
                using (var writer = new StreamWriter(file))
                    writer.Write(source);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
                var script = AssetDatabase.LoadAssetAtPath<JavaScript>(path);
                if (script == null || script.HasError)
                {
                    _error = $"Unity could not import '{path}' as a JavaScript behaviour.";
                    return;
                }

                Attach(gameObjects, script);
            }
            catch (IOException ex)
            {
                _error = ex.Message;
            }
            catch (UnauthorizedAccessException ex)
            {
                _error = ex.Message;
            }
        }

        private static string NormalizeMacSystemPath(string path)
        {
            // The save dialog can return /tmp or /var even when Unity opened the project through /private.
            if (Application.platform == RuntimePlatform.OSXEditor &&
                (path.StartsWith("/private/tmp/", StringComparison.Ordinal) ||
                 path.StartsWith("/private/var/", StringComparison.Ordinal) ||
                 path.StartsWith("/private/etc/", StringComparison.Ordinal)))
                return path.Substring("/private".Length);

            return path;
        }
    }
}
