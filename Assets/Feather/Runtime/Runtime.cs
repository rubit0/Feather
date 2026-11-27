using System;
using System.Collections.Generic;
using System.Linq;
using Feather.Analysis;
using Jint;
using Jint.Native;
using Jint.Native.Object;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Feather
{
    public partial class Runtime : MonoBehaviour
    {
        private sealed class ScriptSession
        {
            internal Engine Engine;
            internal bool HasErrors;
            internal Dictionary<string, ScriptMeta> Scripts = new Dictionary<string, ScriptMeta>();
            internal readonly Dictionary<string, string> Contents = new Dictionary<string, string>();
            internal readonly Dictionary<string, JavaScript> Assets = new Dictionary<string, JavaScript>();
            internal readonly HashSet<string> AssetPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            internal readonly HashSet<string> RequiredPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            internal readonly HashSet<string> AttemptedOverrides = new HashSet<string>(StringComparer.Ordinal);
            internal readonly Dictionary<string, object> RequireCache = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            internal readonly List<JsValue> SceneCallbacks = new List<JsValue>();
        }

        private ScriptSession _session = new ScriptSession();
        private bool _reloadingHosts;
        private bool _preparingSession;

        public static Runtime Instance { get; private set; }
        public Engine Engine => _session.Engine;
        public Dictionary<string, ScriptMeta> LoadedScripts
        {
            get => _session.Scripts;
            set => _session.Scripts = value;
        }

        /// <summary>Scripts registered at runtime (AssetBundle, backend) — re-applied on engine rebuild.</summary>
        private readonly Dictionary<string, string> _runtimeScripts = new Dictionary<string, string>(StringComparer.Ordinal);
        /// <summary>Classes excluded by <see cref="UnloadScript"/> for this session (skip on rebuild).</summary>
        private readonly HashSet<string> _unloadedScripts = new HashSet<string>(StringComparer.Ordinal);

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            DontDestroyOnLoad(gameObject);
            RebuildEngineAndLoadAll();
        }

        private void OnDestroy()
        {
            if (_sceneLoadedHooked)
            {
                SceneManager.sceneLoaded -= OnUnitySceneLoaded;
                _sceneLoadedHooked = false;
            }
            if (Instance == this)
                Instance = null;
        }

        public ObjectInstance InstantiateClass(ClassMeta classMeta)
        {
            return Engine.Evaluate($"new {classMeta.Name}()").AsObject();
        }

        public void RebuildEngineAndLoadAll()
        {
            if (_reloadingHosts)
                return;

            if (Engine == null)
                BuildSession(installBeforeLoad: true);
            else
                TryReloadEngine(Application.isPlaying);
        }

        private ScriptSession BuildSession(bool installBeforeLoad = false)
        {
            var session = new ScriptSession { Engine = UnityApiSurface.CreateEngine() };
            if (installBeforeLoad)
                _session = session;

            RegisterFeatherApi(session);

#if UNITY_EDITOR
            if (!installBeforeLoad)
                ValidateRequiredAssets(session);
            LoadScriptsFromProject(session);
#else
            LoadScriptsFromPlayerManifest(session);
            LoadScriptsFromResources(session);
#endif

            LoadRuntimeRegisteredScripts(session);
            return session;
        }

        private bool TryReloadEngine(bool reloadHosts = false)
        {
            if (_reloadingHosts)
                return false;

            _reloadingHosts = true;
            _preparingSession = true;
            try
            {
                ScriptSession candidate;
                try
                {
                    candidate = BuildSession();
                }
                catch (Exception error)
                {
                    Debug.LogError($"[Feather] Could not prepare a replacement session: {FormatJsDiagnostic(error)}", this);
                    return false;
                }
                if (candidate.HasErrors)
                {
                    Debug.LogWarning("[Feather] Reload cancelled. The previous JavaScript session is still running.");
                    return false;
                }

                var hosts = reloadHosts
                    ? FindHosts(includeInactive: true)
                    : Array.Empty<JavaScriptBehaviour>();
                InvalidateHosts(hosts);
                _session = candidate;
                _preparingSession = false;
                ActivateHosts(hosts);
                FeatherSettings.Log($"Loaded {LoadedScripts.Count} JavaScript classes");
                return true;
            }
            finally
            {
                _reloadingHosts = false;
                _preparingSession = false;
            }
        }

        /// <summary>
        /// Register a jsBehaviour class from source at runtime (AssetBundle, downloaded text, etc.).
        /// Returns the class name, or null if analysis/execution failed or the class already exists (use replace).
        /// </summary>
        public string RegisterScript(string source, string assetName = null, bool replace = false)
        {
            if (_preparingSession)
                return null;

            if (string.IsNullOrWhiteSpace(source))
            {
                Debug.LogError("[Feather] RegisterScript: source is empty.");
                return null;
            }

            if (Engine == null)
            {
                Debug.LogError("[Feather] RegisterScript: Runtime is not ready.");
                return null;
            }

            if (!Analyzer.TryAnalyze(source, out var meta, out var error))
            {
                Debug.LogError($"[Feather] RegisterScript: {error}");
                return null;
            }

            if (!Analyzer.HasJSBehaviour(meta))
            {
                Debug.LogWarning("[Feather] RegisterScript: class must extend jsBehaviour.");
                return null;
            }

            var className = meta.Class.Name;
            if (LoadedScripts.ContainsKey(className) && !replace)
                return null;

            if (LoadedScripts.ContainsKey(className) && replace)
            {
                var hadPreviousOverride = _runtimeScripts.TryGetValue(className, out var previousSource);
                _runtimeScripts[className] = source;
                var replaced = TryReloadEngine(Application.isPlaying);
                if (!replaced)
                {
                    if (hadPreviousOverride)
                        _runtimeScripts[className] = previousSource;
                    else
                        _runtimeScripts.Remove(className);
                }
                return replaced ? className : null;
            }

            var wasUnloaded = _unloadedScripts.Remove(className);
            var displayName = string.IsNullOrEmpty(assetName) ? className : assetName;
            var registered = LoadScriptFromText(_session, displayName, source, displayName);
            if (registered != null)
            {
                _runtimeScripts[className] = source;
                if (wasUnloaded && Application.isPlaying)
                    ReloadAllHosts();
            }
            else if (wasUnloaded)
                _unloadedScripts.Add(className);
            return registered;
        }

        internal bool IsScriptUnloaded(string className) => _unloadedScripts.Contains(className);

        /// <summary>Register a <see cref="JavaScript"/> asset (e.g. from an AssetBundle).</summary>
        public string RegisterScript(JavaScript script, bool replace = false)
        {
            if (script == null) return null;
            return RegisterScript(script.text, script.name, replace);
        }

        /// <summary>Register every <c>.js</c> asset in a loaded bundle. Returns how many classes were registered.</summary>
        public int RegisterScriptsFromBundle(AssetBundle bundle, bool replace = false)
        {
            if (bundle == null) return 0;

            var count = 0;
            foreach (var assetName in bundle.GetAllAssetNames())
            {
                if (!assetName.EndsWith(".js", StringComparison.OrdinalIgnoreCase))
                    continue;

                var js = bundle.LoadAsset<JavaScript>(assetName);
                if (js != null)
                {
                    if (RegisterScript(js, replace) != null)
                        count++;
                    continue;
                }

                var text = bundle.LoadAsset<TextAsset>(assetName);
                if (text == null) continue;

                var name = System.IO.Path.GetFileNameWithoutExtension(assetName);
                if (RegisterScript(text.text, name, replace) != null)
                    count++;
            }

            return count;
        }

        /// <summary>
        /// <see cref="AssetBundle.LoadFromFile(string)"/> then <see cref="RegisterScriptsFromBundle"/>.
        /// Returns the loaded bundle (still open for prefabs), or null if the path failed.
        /// </summary>
        public AssetBundle LoadBundleFromFile(string path, bool replace = false)
        {
            if (string.IsNullOrEmpty(path))
            {
                Debug.LogError("[Feather] LoadBundleFromFile: path is empty.");
                return null;
            }

            var bundle = AssetBundle.LoadFromFile(path);
            if (bundle == null)
            {
                Debug.LogError($"[Feather] LoadBundleFromFile: failed to load '{path}'.");
                return null;
            }

            RegisterScriptsFromBundle(bundle, replace);
            return bundle;
        }

        private void LoadRuntimeRegisteredScripts(ScriptSession session)
        {
            foreach (var kv in _runtimeScripts.ToArray())
            {
                if (session.Scripts.ContainsKey(kv.Key) || !session.AttemptedOverrides.Add(kv.Key))
                    continue;
                LoadScriptFromText(session, kv.Key, kv.Value, "runtime:" + kv.Key);
            }
        }

        public void ReloadScript(JavaScript scriptAsset)
        {
            if (scriptAsset != null)
                ReloadAllScripts();
        }

        public void ReloadAllScripts()
        {
            if (TryReloadEngine(reloadHosts: true))
                Debug.Log($"[Feather] Reloaded {LoadedScripts.Count} JavaScript classes.");
        }

        private void ReloadAllHosts()
        {
            if (_reloadingHosts)
                return;
            var hosts = FindHosts(includeInactive: true);
            InvalidateHosts(hosts);
            ActivateHosts(hosts);
        }

        private static void InvalidateHosts(JavaScriptBehaviour[] hosts)
        {
            foreach (var host in hosts)
                if (host != null)
                    host.InvalidateJsInstance();
        }

        private static void ActivateHosts(JavaScriptBehaviour[] hosts)
        {
            foreach (var host in hosts)
                if (host != null && host.script != null)
                    host.RunReloadLifecycle();
        }

        private static JavaScriptBehaviour[] FindHosts(bool includeInactive)
        {
            var inactive = includeInactive ? FindObjectsInactive.Include : FindObjectsInactive.Exclude;
#if UNITY_6000_5_OR_NEWER
            return FindObjectsByType<JavaScriptBehaviour>(inactive);
#else
            return FindObjectsByType<JavaScriptBehaviour>(inactive, FindObjectsSortMode.None);
#endif
        }

        private object RequireScript(ScriptSession session, string path)
        {
            if (string.IsNullOrEmpty(path))
                throw new Exception("Feather.require: path is empty");

            var cacheKey = path.Replace("\\", "/");
            if (session.RequireCache.TryGetValue(cacheKey, out var cached))
                return cached;

            var resourcesPath = cacheKey;
            if (resourcesPath.EndsWith(".js")) resourcesPath = resourcesPath.Substring(0, resourcesPath.Length - 3);

            JavaScript asset = Resources.Load<JavaScript>(resourcesPath);
            if (asset == null)
                asset = Resources.Load<JavaScript>("Feather/Scripts/" + System.IO.Path.GetFileNameWithoutExtension(path));

            // Player copies may still be TextAsset .txt
            if (asset == null)
            {
                var textAsset = Resources.Load<TextAsset>(resourcesPath)
                    ?? Resources.Load<TextAsset>("Feather/Scripts/" + System.IO.Path.GetFileNameWithoutExtension(path));
                if (textAsset != null)
                {
                    try
                    {
                        var sourcePath = FormatAssetPath(textAsset);
                        session.Engine.Execute(textAsset.text, sourcePath);
                        session.RequiredPaths.Add(sourcePath);
                        session.RequireCache[cacheKey] = true;
                        return true;
                    }
                    catch (Exception ex)
                    {
                        throw new Exception($"{textAsset.name}: {ex.Message}", ex);
                    }
                }
            }

#if UNITY_EDITOR
            if (asset == null)
            {
                var guids = UnityEditor.AssetDatabase.FindAssets(System.IO.Path.GetFileNameWithoutExtension(path) + " t:JavaScript");
                foreach (var guid in guids)
                {
                    var p = UnityEditor.AssetDatabase.GUIDToAssetPath(guid);
                    if (p.EndsWith(".js") || p.EndsWith(".jsu") || p.EndsWith(".jsfeather"))
                    {
                        if (p.Replace("\\", "/").EndsWith(path.Replace("\\", "/")) ||
                            System.IO.Path.GetFileNameWithoutExtension(p) == System.IO.Path.GetFileNameWithoutExtension(path))
                        {
                            asset = UnityEditor.AssetDatabase.LoadAssetAtPath<JavaScript>(p);
                            break;
                        }
                    }
                }
            }
#endif

            if (asset == null)
                throw new Exception($"Feather.require: could not find '{path}'");

            try
            {
                var sourcePath = FormatAssetPath(asset);
                session.Engine.Execute(asset.text, sourcePath);
                session.RequiredPaths.Add(sourcePath);
                session.RequireCache[cacheKey] = true;
                return true;
            }
            catch (Exception ex)
            {
                throw new Exception(FormatJsException(ex, asset), ex);
            }
        }

        private void LoadScriptsFromResources(ScriptSession session)
        {
            foreach (var s in Resources.LoadAll<JavaScript>("Scripts"))
                LoadScript(session, s);
            foreach (var s in Resources.LoadAll<JavaScript>("Feather/Scripts"))
                LoadScript(session, s);

            // Legacy TextAsset copies from older build collect
            foreach (var s in Resources.LoadAll<TextAsset>("Feather/Scripts"))
                LoadScriptFromText(session, s.name, s.text, s.name);
        }

        private void LoadScriptsFromPlayerManifest(ScriptSession session)
        {
            var manifest = Resources.Load<ScriptManifest>("Feather/ScriptManifest");
            if (manifest == null || manifest.scripts == null) return;
            foreach (var s in manifest.scripts)
            {
                if (s != null) LoadScript(session, s);
            }
        }

#if UNITY_EDITOR
        private void ValidateRequiredAssets(ScriptSession session)
        {
            foreach (var path in _session.RequiredPaths)
            {
                if (!path.StartsWith("Assets/", StringComparison.Ordinal) &&
                    !path.StartsWith("Packages/", StringComparison.Ordinal))
                    continue;

                var asset = UnityEditor.AssetDatabase.LoadMainAssetAtPath(path);
                var source = asset switch
                {
                    JavaScript javaScript => javaScript.text,
                    TextAsset text => text.text,
                    _ => null
                };
                if (source == null)
                    continue;

                try
                {
                    Analyzer.ParseScript(source);
                }
                catch (Esprima.ParserException error)
                {
                    session.HasErrors = true;
                    Debug.LogError($"[Feather] Failed to parse required script {FormatException(error, path, true)}", asset);
                }
            }
        }

        private void LoadScriptsFromProject(ScriptSession session)
        {
            var guids = UnityEditor.AssetDatabase.FindAssets("t:JavaScript", new[] { "Assets" });
            var paths = guids.Select(UnityEditor.AssetDatabase.GUIDToAssetPath).OrderBy(path => path, StringComparer.Ordinal);
            var classPaths = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var path in paths)
            {
                var extension = System.IO.Path.GetExtension(path).ToLowerInvariant();
                if (extension is not (".js" or ".jsu" or ".jsfeather"))
                    continue;

                var asset = UnityEditor.AssetDatabase.LoadAssetAtPath<JavaScript>(path);
                if (asset == null)
                    continue;

                if (asset.ExtendsJsBehaviour && classPaths.TryGetValue(asset.ClassName, out var existingPath))
                {
                    session.HasErrors = true;
                    Debug.LogError($"[Feather] Duplicate JavaScript class '{asset.ClassName}' in {path} and {existingPath}.", asset);
                    continue;
                }
                if (asset.ExtendsJsBehaviour)
                    classPaths.Add(asset.ClassName, path);

                LoadScript(session, asset);
            }
        }
#endif

        private void LoadScript(ScriptSession session, JavaScript scriptAsset)
        {
            if (scriptAsset != null)
                LoadScriptFromText(session, scriptAsset.name, scriptAsset.text, FormatAssetPath(scriptAsset), scriptAsset);
        }

        private string LoadScriptFromText(ScriptSession session, string assetName, string body, string displayPath,
            JavaScript scriptAsset = null)
        {
            try
            {
                ScriptMeta scriptMeta;
                string error;
                var analyzed = scriptAsset != null
                    ? scriptAsset.TryGetMetadata(out scriptMeta, out error)
                    : Analyzer.TryAnalyze(body, out scriptMeta, out error);
                if (!analyzed || !Analyzer.HasJSBehaviour(scriptMeta))
                {
                    // Helper scripts are executed by require, not as behaviours.
                    var expectedBehaviour = scriptAsset == null || _session.AssetPaths.Contains(displayPath) ||
                        _session.Assets.ContainsValue(scriptAsset) ||
                        (!analyzed && error != Analyzer.NoClassDeclarationError && body.Contains("jsBehaviour"));
                    if (expectedBehaviour)
                    {
                        session.HasErrors = true;
                        var reason = analyzed ? "The script no longer declares a jsBehaviour." : error;
                        Debug.LogError($"[Feather] Failed to load {displayPath}: {reason}", scriptAsset);
                    }
                    return null;
                }

                var className = scriptMeta.Class.Name;
                if (_unloadedScripts.Contains(className) || session.Scripts.ContainsKey(className))
                    return null;

#if UNITY_EDITOR
                var fileName = assetName.Contains('.') ? assetName.Split('.')[0] : assetName;
                if (!string.Equals(className, fileName, StringComparison.Ordinal))
                {
                    Debug.LogWarning(
                        $"[Feather] Class '{className}' in {displayPath} does not match file name '{fileName}'. " +
                        "Prefer matching names (C# convention).");
                }
#endif

                var sourcePath = displayPath;
                if (scriptAsset != null && _runtimeScripts.TryGetValue(className, out var runtimeSource) && body != runtimeSource)
                {
                    sourcePath = "runtime:" + className;
                    if (!session.AttemptedOverrides.Add(className))
                        return null;
                    body = runtimeSource;
                    if (!Analyzer.TryAnalyze(body, out scriptMeta, out var overrideError))
                    {
                        session.HasErrors = true;
                        Debug.LogError($"[Feather] Failed to analyze runtime override '{className}': {overrideError}");
                        return null;
                    }
                }

                session.Engine.Execute(body, sourcePath);
                session.Scripts.Add(className, scriptMeta);
                session.Contents[className] = body;
                if (scriptAsset != null)
                {
                    session.Assets[className] = scriptAsset;
                    session.AssetPaths.Add(displayPath);
                }
                FeatherSettings.LogScriptLoad($"Loaded {className} from {assetName}");
                return className;
            }
            catch (Exception ex)
            {
                session.HasErrors = true;
                Debug.LogError($"[Feather] Failed to load {FormatException(ex, displayPath, true)}", scriptAsset);
                return null;
            }
        }

        private string GetScriptClassName(JavaScript scriptAsset)
        {
            if (!string.IsNullOrEmpty(scriptAsset.ClassName))
                return scriptAsset.ClassName;
            if (scriptAsset.TryGetMetadata(out var meta, out _) && meta.Class != null)
                return meta.Class.Name;
            return scriptAsset.name.Split('.')[0];
        }

        private static string FormatAssetPath(UnityEngine.Object asset)
        {
#if UNITY_EDITOR
            var p = UnityEditor.AssetDatabase.GetAssetPath(asset);
            return string.IsNullOrEmpty(p) ? asset.name : p;
#else
            return asset.name;
#endif
        }
    }
}
