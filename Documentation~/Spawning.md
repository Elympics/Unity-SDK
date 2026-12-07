# Spawning prefabs

`ElympicsMonoBehaviour.ElympicsInstantiate(prefab, player)` spawns a prefab on the server and on every client, and
`ElympicsDestroy` removes it. Call them in `ElympicsUpdate` or `IInitializable.Initialize`.

## Which prefabs can be spawned

The prefab registry (`Assets/Resources/Elympics/ElympicsPrefabRegistry.asset`) lists the prefabs that can be spawned.
Snapshots identify a spawned prefab by an ID taken from its asset GUID. A prefab is registered if:

- **Instantiable** is enabled on the `ElympicsBehaviour` at its root. The toggle is shown only for a prefab root, in the
  Project window or in Prefab Mode.
- Or it's in a `Resources` folder outside `Editor` folders and contains an `ElympicsBehaviour`. Such prefabs can also
  be spawned with the obsolete overloads that take a path in Resources.

The Editor keeps the registry up to date when prefabs are imported, moved or deleted, and rescans the project before
every build. To rescan it by hand, use **Tools > Elympics > Rescan Prefab Registry** or the `elympics_rescan_prefab_registry`
CLI command. Commit the registry asset together with the prefabs.

Every registered prefab is included in builds and loaded when a match starts.

In rare cases two prefabs get the same ID from their GUIDs. The Editor then logs an error and builds fail. To fix it,
duplicate one of the prefabs (the copy gets a new GUID), switch its references to the copy and delete the original.

## Server and client must match

The server and the clients must be built from the same project state, so their registries match. After connecting,
each client sends its registry hash to the server and gets the server's hash back. On a mismatch, both sides log an
error. The hash covers only which prefabs are registered, not what is in them. A spawn that refers to a prefab the
client doesn't know, or to one with a different number of `ElympicsBehaviour`s than on the server, throws an exception
that tells you to rebuild. Prefabs registered on only one side don't affect the IDs of the others.

## Moving from paths in Resources

Prefabs in Resources that contain an `ElympicsBehaviour` stay registered, and
`ElympicsInstantiate(string pathInResources, …)` still works for them, though it's obsolete. Like every registered
prefab, they are now loaded when a match starts, not on their first spawn. A prefab in Resources without an
`ElympicsBehaviour` can no longer be spawned: add one to its root.

To stop depending on Resources:

1. Reference the prefab in a serialized field and pass it to `ElympicsInstantiate`.
2. Move the prefab out of `Resources` if nothing else loads it from there. While it's in Resources, **Instantiable** is
   shown enabled and can't be changed. When you move a prefab out in the Editor, the Editor enables **Instantiable** on
   its root `ElympicsBehaviour` so it stays registered. If only a child has an `ElympicsBehaviour`, it logs a warning
   instead: add one to the root and enable **Instantiable**. Moves made outside the Editor aren't detected.
3. Check that **Instantiable** is enabled on the prefab's root `ElympicsBehaviour`, adding one to the root if it has none.
