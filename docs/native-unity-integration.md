# Feather native Unity integration plan

Make a Feather behaviour behave predictably alongside a C# MonoBehaviour from creation through a player build. Keep existing scripts, prefab references, and public APIs working as the authoring workflow improves. Use the demo and a small mixed C# and JavaScript fixture as the reference projects.

## 1. Component attachment and existing Inspector controls

Implementation started here with runtime attachment, editor Undo grouping, and object-reference validation.

- Initialize dynamically attached JavaScript behaviours without toggling the GameObject or its children. Match Unity's activation and lifecycle order, including when the GameObject has an inactive parent or the behaviour disables itself in Awake.
- Group editor attachment, script binding, and field initialization into one Undo operation. Verify that Undo leaves the GameObject and its existing components in place and Redo restores the configured behaviour.
- Use serialized property handling for scalar and list object references. Reject invalid assignments without clearing the current value, respect scene and asset restrictions, and show the expected JavaScript class.
- Check drag-and-drop from the Project window into the Hierarchy, Inspector, and Scene view, including Prefab Mode and multi-selection. Compare Undo and Redo with the C# fixture.

## 2. Inspector schema and prefab persistence

The importer now stores field and method metadata. Bridge slots retain their serialized indices across additions and reordering, and removed fields stay available for migration. Use `@Public @FormerlySerializedAs("oldName") newName = 3;` to preserve the value of a field renamed without a change in type or list shape.

The migration check on Unity 6000.5.9f1 covered an imported script change, a base prefab, a variant, and two instances with distinct overrides. The overrides retained their Unity property paths after the scene reopened. Native Apply, Revert, and Undo still operated on the intended field. Same-script selections can edit scalars, references, and ordinary lists even when the fields use different serialized indices. The editor verifies each destination before writing and groups the edits into one Undo action. Edit UnityEvent listeners on one behaviour at a time when their slots differ.

An incompatible field kind or scalar-to-list change keeps the old slot and adds a compatible slot with the current script default. Returning to the old shape makes the archived value available again. **Reset JavaScript Fields** in the component menu restores current defaults while keeping the script and archived values. Unity’s **Copy Component** and **Paste Component Values** copy the serialized fields and the script binding together.

- Store validated field and method metadata on imported JavaScript assets. Read the same schema during attachment, Inspector drawing, Play Mode initialization, and build validation. Keep a compatibility path for existing assets and runtime-registered source.
- Reconcile existing bridge slots after schema changes independently of Inspector drawing. Process the prefab source before instances, preserve serialized indices, and append fields without shifting other slots. Design explicit rename metadata and test type changes before automating any destructive migration. Preserve authored defaults and overrides, including fields serialized before Feather tracked edits.
- Add same-script multi-object editing with mixed-value indicators and independent Undo and Redo. Use Unity's serialized property controls for prefab override styling, Apply and Revert, ordinary lists, and object references. Define the behavior of Reset, Copy Component, and Paste Component Values.
- Complete this phase when two prefab instances and a variant retain different authored values after adding, renaming, reordering, and removing fields with the Inspector closed. Save and reopen the scene and compare serialized prefab modifications to confirm that overrides still target the intended fields.

## 3. Component discovery and event wiring

The behaviour picker supports keyboard search and create-and-attach. Inspector references use a class-filtered picker, and UnityEvents can add a compatible JavaScript method by name. The editor regression fixture verified invalid attachment rejection, filtering on a GameObject with two JavaScript behaviours, persistent event invocation, and listener Undo and Redo. JavaScript helpers remain available through `require()` and do not appear as attachable behaviours.

- Use one attachment path for drag-and-drop, the picker, and create-and-attach. Add keyboard navigation, class and path search, clear disabled states, and a script heading that opens the source. Filter object picker candidates by the expected JavaScript class, including when the same GameObject has several Feather behaviours. Review empty, invalid, renamed, and duplicate-name cases.
- Expose compatible JavaScript methods by name when wiring UnityEvents. Keep existing string-based listeners working and report missing or renamed targets without rewriting serialized event data.
- Verify that a user can create, attach, configure, and wire an event using the Inspector without learning the bridge class or typing a callback name.

## 4. Play Mode, reload, and debugging

Cross-file diagnostics include the originating file, line, and column and use Unity 6 Console hyperlinks. The Unity fixture verified an exception through `require` from a directory with a space in its name. A prototype using the bundled Jint assembly stopped at a source breakpoint and stepped to the next statement. The current editor integration provides Console navigation.

Hot reload prepares a separate JavaScript session. If parsing or top-level evaluation fails, the running session keeps its behaviour instances, peer references, timers, and registered callbacks. A successful reload creates fresh JavaScript instances from the serialized Inspector values, cancels old timers and JavaScript download callbacks, and leaves Unity objects in place. Put scene changes in lifecycle methods so top-level code can be evaluated safely when a replacement is prepared.

Five Play Mode regressions passed on Unity 6000.5.9f1. They cover normal attachment, inactive parents, disabling in Awake, generator runaway handling, and invalid-save recovery followed by one reload for two valid imports. Two further Unity tests disabled domain reload, then disabled both domain and scene reload. Both compared lifecycle order with C#, exercised additive scene loading and unloading, and verified a fresh engine in the second Play session. JavaScript authoring in Edit Mode remains limited to metadata and serialized fields.

The bundled Jint release can stall on a generator that yields inside a loop. Feather stops a generator step that exceeds its statement limit and reports it in the Console. Use an interval callback for repeating work.

- Test lifecycle parity against a C# observer across activation, destruction, additive scene loads, and Enter Play Mode configurations with domain or scene reload disabled. Decide which editor-only callbacks to support and what can safely execute in Edit Mode.
- Batch related imports and validate a candidate engine before replacing the running engine. Define the state-preservation policy explicitly and test that a failed save leaves the previous scripts running. Include peer references, queued callbacks, and timers in reload regression coverage.
- Carry each JavaScript source path through evaluation so Console errors open the original file at the correct line and column. Include GameObject context and test an exception that originates in a different file. Prototype breakpoint and stepping support on the bundled Jint version after source navigation works.

## 5. Native component types and release checks

An isolated Unity 6000.5.9f1 consumer installed Feather from a local Git snapshot and imported its Demo Scene sample through Package Manager. A development Mono macOS player built successfully and ran both the mixed C# and JavaScript fixture and the demo scene.

Unity 6000.2.9f1 also installed the Git package, compiled the older editor API paths, resolved Unity UI as a package dependency, and imported the demo. It was the oldest installed editor during this check. The Unity 6000.0 manifest minimum remains unverified because the checks used the installed editor versions. Player verification covered Mono on macOS.

Keep the shared host. The picker, Inspector, and mixed-language fixture cover the authoring workflow in this plan. Per-script entries in the built-in Add Component menu, per-script Script Execution Order, and typed C# `GetComponent<T>()` would require Unity types for individual scripts. Generated wrappers would introduce a C# compilation step and require stable GUID handling for prefab references. Revisit them if a project needs one of those type-based features.

- Keep the shared host for the preceding phases. If users still need per-script Add Component entries, Unity's Script Execution Order, or typed C# lookup, prototype generated wrappers for one existing script. Compare compile time, stable script GUIDs, prefab migration, runtime registration, and IL2CPP support before adopting wrappers.
- Run automated Edit Mode checks on schema, prefab overrides, Undo and Redo, and build preparation. Run Play Mode checks on attachment, lifecycle, reload failure recovery, and peer references.
- Install Feather from its UPM Git path in a clean Unity project, import the sample, and run a development player build. Exercise the sample and the mixed-language fixture in the editor and player. Check the development editor and the minimum version declared in the package manifest. Include an IL2CPP build when making compatibility claims about IL2CPP.
- Finish with a manual editor pass covering keyboard navigation, invalid drops, multi-selection, Prefab Mode, Undo and Redo, event wiring, and Console-to-source navigation. Record the Unity version, build backend, result, and any outstanding UX defects before calling the integration complete.

### Release review

| Check | Result |
| --- | --- |
| Create and attach, keyboard search, and duplicate attachment | In Unity 6000.2.9f1, searched by path, moved between results with the arrow keys, and attached with Return. The picker disabled an already-attached behaviour. Created and attached new scripts in the project Assets folder and in a subfolder. Fixed picker row clipping and macOS save paths through the `/tmp` alias. |
| References, multi-edit, and prefab authoring | Used the class-filtered picker and edited a mixed-value field across two selected objects. Rejected a plain JavaScript helper drop on the Hierarchy. Attached a behaviour to a prefab child by dragging from the Project window onto its Hierarchy row. Unity 6000.5.9f1 regression checks covered differing field layouts, independent references, grouped Undo and Redo, and native prefab Apply and Revert. |
| UnityEvent wiring and Console navigation | Selected a JavaScript method by name, undid and redid the listener through Unity’s Edit menu, and invoked it in Play Mode. A click on its Console stack frame passed the original path containing a space and the location `3:11` to the configured editor command. |
| Inspector and Scene view drops | Unity 6000.2.9f1 and 6000.5.9f1 passed programmatic dispatch through Unity’s registered drop handlers. The checks covered an Inspector selection containing multiple GameObjects, an asset Inspector with an unrelated scene selection, a prefab child in Scene view, previews without changes, and Undo and Redo. A standalone helper did not attach. In a hands-on check on Unity 6000.2.9f1, dragging from the Project window into the Inspector and onto the cube in Scene view each attached a behaviour to the prefab child. The editor log confirmed each surface used its own drop handler. |
| Package and player | Clean local Git installation, Package Manager sample import, and a Unity 6000.5.9f1 macOS Mono development build passed. The built player ran the mixed C# and JavaScript fixture and the demo scene. |
