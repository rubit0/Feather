# Feather - JavaScript Scripting for Unity

[![Unity](https://img.shields.io/badge/Unity-6-blue)](https://unity3d.com)
[![JavaScript](https://img.shields.io/badge/JavaScript-ES6-yellow)](https://developer.mozilla.org/en-US/docs/Web/JavaScript)
[![Jint](https://img.shields.io/badge/Runtime-Jint-green)](https://github.com/sebastienros/jint)

Feather enables **JavaScript scripting in Unity** with IntelliSense, inspector fields like MonoBehaviours, and drag-and-drop `.js` components. No manual setup — add the UPM package, create a script, attach it.

The package version is **2.2.0**. See the [Unity integration notes](docs/native-unity-integration.md) for implementation details and verification results.

## Install (UPM)

**Git URL** (Window → Package Manager → **+** → **Add package from git URL…**):

```
https://github.com/rubit0/Feather.git?path=/Assets/Feather
```

Or in `Packages/manifest.json`:

```json
{
  "dependencies": {
    "com.rubit0.feather": "https://github.com/rubit0/Feather.git?path=/Assets/Feather"
  }
}
```

To select a Git revision, append an existing tag, branch, or commit after the path, such as `...?path=/Assets/Feather#main`.

This repository is a Unity project used to develop Feather. The installable package is [`Assets/Feather`](Assets/Feather) (contains `package.json`); it is **not** under `Packages/`.

This checkout uses the Universal Render Pipeline. Open [DemoScene.unity](Assets/Feather/Samples/Demo/DemoScene.unity) to run the demo from the project.

## Quick Start

1. Select a GameObject and open **Component → Feather → Add JavaScript…**. Search for an existing behaviour or choose **Create and Add…**.
2. Press Play.

You can also create a script through **Assets → Create → JavaScript Behaviour** and drag it onto the GameObject in the Hierarchy, Inspector, or Scene view.

`RuntimeStarter` creates a persistent `FeatherRuntime` before the first scene loads. IntelliSense (`jsconfig.json`, `Unity*.d.ts`, `Feather.d.ts`) is generated automatically on first load.

```javascript
class HelloWorld extends jsBehaviour {
    @Public
    targetObject = GameObject;

    @Public
    speed = 5.0;

    Start() {
        Unity.Debug.Log('Hello from JavaScript!');
    }

    Update() {
        if (Unity.Input.GetKeyDown(Unity.KeyCode.Space)) {
            Unity.Debug.Log(`speed=${this.speed}`);
        }
    }
}
```

Prefer **class name == file name** (same as C#).

## Key Features

- **Direct `.js` components** — drag onto GameObjects like scripts
- **Inspector fields** — `@Public` + typed markers (`= MeshRenderer`, `= Coin`, `List(GameObject)`)
- **IntelliSense** — auto-generated; regenerate in **Project Settings → Feather**
- **Hot reload** — a valid save in Play Mode recreates JavaScript instances from serialized Inspector values. If validation fails, the current session keeps running.
- **Console navigation** — click a JavaScript source location in a Console error to open the originating file, line, and column.
- **Generator coroutines** — `this.startCoroutine(this.myGenerator())` with `yield null` / seconds
- **Helpers** — `invoke`, `invokeRepeating`, `startCoroutine`, `this.wait` / `this.nextFrame`, `Feather.require`, `Feather.findBehaviour(s)`
- **Player builds** — scripts collected automatically on build
- **Runtime registration** — load scripts from AssetBundles, memory, or a URL (see below)

## Property System

Only `@Public` fields appear in the Inspector.

```javascript
@Public @Header("Refs") @Required targetObject = GameObject;
@Public @Assets texture = Texture2D;
@Public @Scene follow = Transform;
@Public @Range(0, 20) speed = 5.0;
@Public tint = Color;
@Public offset = Vector3;
@Public enemies = List(GameObject);
@Public otherScript = Coin;           // JS class ref → peer JS instance at runtime
@Public onDone = UnityEvent;
```

**JS behaviour refs:** `@Public other = Coin` — Inspector slot filtered to that class; runtime injects the peer JS instance.

### Editing fields and events

- Select GameObjects with the same JavaScript behaviour to edit common fields together. Unity shows mixed values when the selections differ.
- To rename a field while preserving its serialized value and prefab overrides, declare the old name with `@FormerlySerializedAs`. Keep the same field type and list shape.

  ```javascript
  @Public @FormerlySerializedAs("speed") moveSpeed = 5.0;
  ```

- Use **Reset JavaScript Fields** in the component menu to restore the current script defaults.
- For a `UnityEvent` field, expand **Add JavaScript Listener**, select the target GameObject, and choose a parameterless JavaScript method. Existing UnityEvent listeners remain usable.

**Operators:** JS has no C# overloads — use `Color.multiply(a, b)`, `Vector3.add(a, b)`, etc.

**Finding objects:**

```javascript
const light = Unity.Object.FindObjectOfType(Unity.Light);
const other = Feather.findBehaviour(Coin);
const all = Feather.findBehaviours(Coin);
const inactive = Feather.findBehaviours(Coin, { includeInactive: true });
const fromGo = Feather.getBehaviour(someGameObject, Coin);
const inScene = Feather.findBehavioursInScene("DemoScene", Coin);
```

**Coroutines / yields:**

```javascript
*fade() {
  yield this.wait(0.5);
  yield this.nextFrame();
  yield Feather.waitUntil(() => this.ready);
}
this.startCoroutine(this.fade());
```

## Runtime script loading

Scripts in the project are loaded at startup. For **AssetBundles** or **backend-delivered** source, register before activating prefabs/scenes that use those classes.

**C#**

```csharp
Runtime.Instance.RegisterScript(source, "MyClass");
Runtime.Instance.RegisterScript(jsAsset);
Runtime.Instance.RegisterScriptsFromBundle(bundle);
Runtime.Instance.LoadBundleFromFile(path); // LoadFromFile + register; returns the open bundle
Runtime.Instance.RegisterScript(newSource, "MyClass", replace: true);
```

**JavaScript** (same API on `Feather`)

```javascript
Feather.registerScript(source, "MyClass");
Feather.registerScript(jsAsset);
Feather.registerScriptsFromBundle(bundle);
Feather.registerScript(newSource, "MyClass", true);

// LoadFromFile + register scripts in one step (bundle stays open for prefabs)
const bundle = Feather.loadBundleFromFile(path);
// … Instantiate prefabs from bundle …
bundle.Unload(false);

// Or from downloaded bytes / URL
Feather.loadBundleFromMemory(bytes);
Feather.downloadAndRegister(url, (className, error) => {
  if (error) console.log(error);
  else Feather.createBehaviour(go, className);
});

if (!Feather.isScriptLoaded(MyClass)) {
  Feather.loadBundleFromFile(path);
}

Feather.listScripts();           // registered class names
Feather.getScript(MyClass);      // class ctor
Feather.unloadScript(MyClass);   // session unload (re-register to restore)
Feather.reloadAll();             // recreate all JS hosts
Feather.onSceneLoaded((scene, mode) => { /* … */ });
```

Registered scripts persist across engine rebuilds for the session. Prefabs must already reference the `JavaScript` asset (or use hosts wired in the bundle). Inspector bridge fields are baked at edit time — new classes discovered only at runtime need prefabs built with matching bridge data.

## Runtime REPL

In the Demo Scene, press **F2** in Play Mode to open the Feather REPL. **Enter** runs a command, **Shift+Enter** adds a line, and **Esc** closes the overlay. The arrow buttons beside **Run** browse command history. The demo suspends movement and restart input while the REPL is open.

The REPL evaluates in the live JavaScript session. In the demo, `selected` starts as the GameManager GameObject.

```javascript
const game = Feather.getBehaviour(selected, GameManager);
game.collectedCount
```

Use `:select <GameObject name>` to change the target, `:clear` to clear output, or `:help` to see the commands. The overlay shows evaluation results, JavaScript errors, and Unity logs received while it is open. A successful hot reload resets JavaScript variables and keeps the overlay's command history for the life of its scene component.

To enable the REPL in another scene, add **Feather → Runtime REPL** to a GameObject. It runs in the Editor and development players. Use `Feather.isReplOpen()` to suspend game input while the overlay is open.

## Settings

**Edit → Project Settings → Feather**

| Control | Purpose |
|---------|---------|
| **Generate / Update JS Project** | Refresh `Unity*.d.ts`, `Feather.d.ts`, `Project.d.ts`, `jsconfig.json`, `link.xml` |
| **Open .js files with** | Auto / Cursor / VS Code / Unity default / custom |
| **API Packages** | Opt into UPM packages for JS types / AllowClr |
| **Allow System.Reflection** | Off by default |
| Logging | Verbose / script load / component add |

## Architecture

| Piece | Role |
|-------|------|
| `JavaScriptBehaviour` | MonoBehaviour host + serialized bridge fields |
| `Runtime` | Jint engine, script load, require, hot reload, `RegisterScript` |
| `UnityApiSurface` | Shared AllowClr assemblies (runtime + `.d.ts` + link.xml) |
| `Analyzer` | Esprima parse of class fields/methods |
| `JavaScriptImporter` | `.js` → `JavaScript` asset |

## Requirements

- Unity 6 (project targets 6000.5)
- Editor checks covered Unity 6000.2.9f1 and 6000.5.9f1. Player checks covered macOS Mono. Unity 6000.0 and IL2CPP remain unverified.
- IDE with TypeScript/JavaScript support (Cursor / VS Code recommended)

## Honest limits

- Jint has overhead vs native C#; avoid heavy per-frame math in JS when possible
- Generics / `ref` / `out` / extension methods are weak via CLR interop
- Remote JS is arbitrary code — trust/sign your update channel
- Optional packages (Input System, Cinemachine, URP) via **API Packages** in settings

## License

MIT — see [LICENSE](LICENSE)
