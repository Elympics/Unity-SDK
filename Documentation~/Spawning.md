# Spawning prefabs

`ElympicsMonoBehaviour.ElympicsInstantiate(prefab, player)` spawns a prefab on the server and on every client, and
`ElympicsDestroy` removes it. Call them in `ElympicsUpdate` or `IInitializable.Initialize`.

## Which prefabs can be spawned

The prefab registry (`Assets/Resources/Elympics/ElympicsPrefabRegistry.asset`) lists the prefabs that can be spawned.
Snapshots identify a spawned prefab by its index in the registry. A prefab is registered if:

- **Spawnable** is enabled on the `ElympicsBehaviour` at its root. The toggle is shown only for a prefab root, in the
  Project window or in Prefab Mode.
- Or it's in a `Resources` folder outside `Editor` folders and contains an `ElympicsBehaviour`. Such prefabs can also
  be spawned with the obsolete overloads that take a path in Resources.

The Editor keeps the registry up to date when prefabs are imported, moved or deleted, and rescans the project before
every build. To rescan it by hand, use **Tools > Elympics > Rescan Prefab Registry** or the `elympics_rescan_prefab_registry`
CLI command. Commit the registry asset together with the prefabs.

Every registered prefab is included in builds and loaded when a match starts.

## Server and client must match

The server and the clients must be built from the same project state, so their registries match. After connecting,
each client sends its registry hash to the server and gets the server's hash back. On a mismatch, both sides log an
error. A spawn that refers to a prefab the client doesn't know throws an `ElympicsException`.

## Moving from paths in Resources

No code has to change: prefabs in Resources stay registered, and `ElympicsInstantiate(string pathInResources, …)`
still works, though it's obsolete. Like every registered prefab, they are now loaded when a match starts, not on their
first spawn. To stop depending on Resources:

1. Enable **Spawnable** on the prefab's root `ElympicsBehaviour`, adding one to the root if it has none.
2. Reference the prefab in a serialized field and pass it to `ElympicsInstantiate`.
3. Move the prefab out of `Resources` if nothing else loads it from there.

Snapshot-analysis files and replays recorded before this change name spawned prefabs by their path in Resources. They
can still be read while those prefabs stay at the same path.
