# Build-only code stripping

`[ElympicsServerBuildOnly]` and `[ElympicsClientBuildOnly]` keep the code of marked methods and types out of the
other side's player builds. A client build doesn't contain the bodies of your server-only methods (spawn tables,
reward rolls, validation), so they can't be decompiled from it. A server build doesn't contain your client-only code.

**Read the four warnings below before you use the attributes.** Each one causes bugs or leaks when it's overlooked.

> [!WARNING]
> **1. A stripped method still exists, is still called, and returns `default`.**
> The weaver doesn't delete marked code. It replaces each body with a stub that does nothing and **returns
> `default`**: `null`, `0`, `false`, an all-zero struct. **Every `out` parameter is set to `default` too.**
> Code that calls it in the wrong build doesn't fail. It keeps running on those values:
> `TryGetReward(out var reward)` is `false` with `reward == default`, `GetSpawnPoints()` is `null`, and
> `CalculateDamage()` is `0`. The first call logs one warning (an error in development builds), and that's all.
> See [What a stub does](#what-a-stub-does).

> [!WARNING]
> **2. This is build-only stripping, NOT a role check. It never replaces `Elympics.IsServer` / `Elympics.IsClient`.**
> The attributes only decide what goes into a kind of player build. They don't check which role the code runs in, and
> **the Editor never strips anything**: in Play Mode, and in client builds with `ELYMPICS_KEEP_SERVER_BUILD_ONLY_CODE`,
> marked code runs on every side as if it weren't marked. Guard every call exactly as you would without the attribute.

> [!WARNING]
> **3. Fields and serialized data are NOT stripped and therefore NOT protected.**
> Only code is stripped. Field declarations ship in every build, and so do their serialized values: everything set in
> scenes, prefabs and ScriptableObjects. `const` values and string literals used by unmarked code ship too. A drop
> table in a serialized field of an `[ElympicsServerBuildOnly]` component ships in the client build in full. Keep
> secret data in code (a field initializer of a marked type, or a marked method's body), or don't put it into the
> client build at all.

> [!WARNING]
> **4. Unmarked code called by a marked method still ships.**
> Only the marked body is stripped, together with the lambdas, local functions and `async`/iterator state machines
> written inside it. When a marked `SpawnEnemies()` calls an unmarked `ComputeSpawnTable()`, the client build loses
> the body of `SpawnEnemies()` but contains `ComputeSpawnTable()` in full. **Mark whole classes that hold an algorithm,
> not only its entry point.**

## What is stripped where

| Build | `[ElympicsServerBuildOnly]` | `[ElympicsClientBuildOnly]` |
|---|---|---|
| Editor (Play Mode, every role) | kept | kept |
| Client player: any build without `UNITY_SERVER` (desktop, mobile, WebGL) | **stripped** | kept |
| Client player with `ELYMPICS_KEEP_SERVER_BUILD_ONLY_CODE` defined | kept, **ships** | kept |
| Server player: Dedicated Server build (`UNITY_SERVER`), bots included | kept | **stripped** |

- Bots run inside the server build, so their `[ElympicsClientBuildOnly]` code is stripped as well. Don't mark code that
  bots need with `[ElympicsClientBuildOnly]`.
- Stripping works the same with Mono and IL2CPP. It happens before IL2CPP converts the code.
- The attributes work in your own assemblies: `Assembly-CSharp` and every assembly definition, packages included.
  **Assemblies whose names start with `Unity.`, `UnityEngine.`, `UnityEditor.`, `System.`, `Microsoft.`, `Mono.` or
  `nunit.`, and the Elympics SDK's own assemblies, are never processed: marked code in them ships unstripped.** Don't
  give an assembly definition with marked code such a name.

## What you can mark

- **A method, property or event**: its body (both accessors) is stripped. Constructors and fields can't be marked:
  mark the type instead. An auto-property initializer (`{ get; } = ...`) or a field-like event initializer runs in
  the type's constructor, so its data and lambdas ship unless the whole type is marked.
- **A class, struct or interface**: every member with code is stripped, nested types included. Fields are kept as
  declarations (see warning 3).

## What a stub does

| Member | In a build that strips it |
|---|---|
| `void` method | Does nothing. |
| Returns a number, `bool`, `char` or enum | Returns `0` / `false`. |
| Returns a class, array, string, delegate or interface | Returns **`null`**. |
| Returns a struct or a generic `T` | Returns `default(T)`: every field zero or `null`. |
| `out` parameters | Set to `default`. `ref` parameters are left unchanged. |
| Returns `Task` | Returns `Task.CompletedTask`. |
| Returns `Task<T>` | Returns `Task.FromResult(default(T))`. |
| Returns `UniTask`, `UniTask<T>`, `ValueTask`, `ValueTask<T>` | Returns `default`: an already completed task with a `default` result. |
| Returns `IEnumerator`, `IEnumerable` or their generic and async forms | Returns an **empty sequence**: a coroutine over it ends at once, and `foreach` / `await foreach` run zero times. |
| `async` method | Skips the whole body, every `await` included, and returns as above. |
| Property | The getter returns `default`; the setter does nothing. |
| Event | `add` and `remove` do nothing: handlers are never subscribed, so they never run. |
| Constructor of a marked class | Calls only the base constructor. **Field initializers don't run**, so every non-serialized field stays `default`. The base or `this` constructor gets the constructor's own parameters if that's all it was passed, and `default` arguments otherwise, so a base constructor that checks its arguments throws. |
| Constructor of a marked struct | Zeroes the struct. |
| Static constructor of a marked type | Does nothing: static fields stay `default`. |
| Lambdas, local functions, `async` and iterator state machines inside a stripped body | Stripped too. |

### What gets logged

A stub logs once per process (on a generic type, once per type argument list, such as `Foo<int>` and `Foo<string>`), as a **warning** in release builds and as an **error** in development builds:

- the first call of each **directly marked** method, property accessor or event accessor, and of each override or
  interface implementation that inherits a method mark;
- the first construction or static use of a **marked type**. For a marked component placed in a scene, that's when
  the scene loads.

**Members stripped only because their type is marked never log.** Their callers get `default` silently.

## Using it correctly

Keep the role check, and let the attribute only hide the code:

```csharp
public class Chest : ElympicsMonoBehaviour
{
    private readonly ElympicsInt reward = new();   // synced state lives in an unmarked component

    public void Open(int seed)
    {
        if (!Elympics.IsServer)   // the guard is still needed: the attribute is not a role check
            return;
        reward.Value = RollReward(seed);
    }

    [ElympicsServerBuildOnly]
    private int RollReward(int seed) => /* secret drop table */ 0;
}
```

Wrong: relying on the attribute instead of a guard.

```csharp
public void Open(int seed) => reward.Value = RollReward(seed);
// Editor: clients run the real roll too. Client build: clients write 0 into reward.
```

A **marked type exists on one side only**. Create it under a role check, and add marked components at runtime:

```csharp
[ElympicsServerBuildOnly]
internal sealed class SpawnTable
{
    private readonly int[] weights = { 5, 10, 85 };   // runs in the constructor, so it's stripped with it

    public int PickEnemy(int roll) { /* ... */ return 0; }
}

// in an unmarked component
private SpawnTable spawnTable;   // stays null on clients

private void Start()
{
    if (Elympics.IsServer)
        spawnTable = new SpawnTable();
}
```

Rules for marked types:

- **Never place a marked component in a scene or prefab.** Its serialized values ship (warning 3), and in the build
  that strips it, its `Awake`, `Start` and `Update` do nothing. Use `AddComponent` under a role check instead.
- **No `ElympicsVar` fields, own or inherited.** A marked type exists in one kind of build only, so it can't hold
  synced state, and the build fails. Keep synced state in an unmarked component.
- **No `[ElympicsRpc]` methods.** An RPC must exist on both sides. The build fails.
- **Non-serialized fields are `default` on the stripped side.** Unmarked code that reads them there gets `null`.

## Inheritance

Marks are inherited across assemblies:

- **A type is marked** when it, a type that contains it, any base class or any interface it implements (directly,
  through another interface or through a base class) is marked.
- **A method is marked** when it's marked itself, overrides a marked method, or implements a marked interface method
  (implicitly or explicitly). Marking an `abstract` or interface method is how you mark all its implementations.
- Something stripped **only** through an inherited mark gets a build warning. Mark it explicitly to silence it.
- A marked interface method can't be implemented by a method that the type inherits from an unmarked base class: that
  one body also runs for the base class and its other subclasses, so it can't be stripped for one of them. The build
  fails. Mark the base method too, or implement the method in the derived type.
- A type or method can't be marked with both attributes, directly or through inheritance. The build fails.

## Single-player and half-remote server

These modes run the server simulation inside a client build. **A client build with `[ElympicsServerBuildOnly]` code
stripped still launches them, and the simulation runs the stubs**: each stripped member does nothing, returns
`default` and logs once (see [What a stub does](#what-a-stub-does)). Mark only code that these modes can do without.

To run a fallback there instead, check `ElympicsServerBuildOnlyAttribute.IsCodeStripped` before the call. A stub that
isn't called doesn't log:

```csharp
reward.Value = ElympicsServerBuildOnlyAttribute.IsCodeStripped ? RollRewardOffline(seed) : RollReward(seed);
```

It's `true` in client players without `ELYMPICS_KEEP_SERVER_BUILD_ONLY_CODE` and `false` in the Editor and in server
players, so **Play Mode never runs the fallback**: test it in a client build.
`ElympicsClientBuildOnlyAttribute.IsCodeStripped` is the same check for server players.

`SnapshotReplayLaunchData` launches work in such a build too. A replay plays in the client role: the game's own client
code runs (`ElympicsUpdate`, `IClientHandlerGuid` callbacks), fed with the recorded inputs and corrected by the recorded
snapshots. Server-role code doesn't run, so `[ElympicsServerBuildOnly]` stubs are not reached by it. A server build
(`UNITY_SERVER`) and the Editor's "Server view" in the Replay Controller re-simulate the match in the server role instead.
There the game's server code runs, `IServerHandlerGuid.OnServerInit` included. Server builds and the Editor keep
`[ElympicsServerBuildOnly]` code, so no `[ElympicsServerBuildOnly]` stub is reached there. A client build always plays the client role, also with
`ELYMPICS_KEEP_SERVER_BUILD_ONLY_CODE`.

If a client build must run the single-player and half-remote server modes with all of its server code, define `ELYMPICS_KEEP_SERVER_BUILD_ONLY_CODE` (Project Settings > Elympics).
That build keeps all `[ElympicsServerBuildOnly]` code, so **the server code ships in it and can be decompiled**.
Don't define it for builds whose server code you want to protect. It doesn't change `[ElympicsClientBuildOnly]`.

## Build errors and warnings

The weaver runs only when you build a player, not when the Editor compiles. A client build checks the
`[ElympicsServerBuildOnly]` rules, a server build checks the `[ElympicsClientBuildOnly]` rules, and both check for
conflicting marks. A client build with `ELYMPICS_KEEP_SERVER_BUILD_ONLY_CODE` checks nothing. Build both kinds before
you release.

These **errors** fail the build:

| Problem | Fix |
|---|---|
| Marked with both attributes, directly or through inheritance | Remove one of the marks. |
| An `[ElympicsRpc]` is marked, directly or through its type | Remove the mark, or move the RPC out of the marked type. |
| A marked type declares or inherits an `ElympicsVar` field | Move the synced state to an unmarked component. |
| A marked method or property returns by reference | Return by value, or mark single methods instead of the type. |
| A marked interface method is implemented by a method inherited from an unmarked base class, or by a method that only forwards to one | Mark that base method, or implement the method in the derived type. |
| The weaver can't match an override or interface implementation to a marked method | Mark the method or the type explicitly, as the error says. |
| A constructor of a marked type calls no base or `this` constructor (only possible in hand-written IL) | Call a base constructor. |
| A marked body ships unstripped (the post-build check below) | If the method is declared in a precompiled DLL (a managed plugin), move the marked code into source. Otherwise, report it to Elympics. |

These **warnings** don't fail it:

- *"... was stripped from this client build only because ... is [ElympicsServerBuildOnly]"*: an inherited mark (see
  [Inheritance](#inheritance)). Mark it explicitly to silence the warning.
- *"... is an extern method ... with no body to strip, so it ships"*: `extern` and P/Invoke methods hold no C# code,
  so they're kept and their native library still ships. Exclude the library from that kind of build in its plugin
  import settings.
- *"Couldn't resolve ... from assembly ..., which ... needs"*: the weaver couldn't load an assembly to look for
  inherited marks. The post-build check still fails the build if this let marked code ship.
- *"Couldn't resolve ..., the type of ..., so Elympics can't check that it isn't an ElympicsVar"*: the weaver couldn't
  check that field of a marked type against the [no `ElympicsVar` rule](#using-it-correctly), and no later check does.
  Make sure the field isn't an `ElympicsVar`.

## The build report

After the weaver, the Elympics post-build check reads the built assemblies:

- It **fails the build** if any marked body would ship unstripped, for example because the weaver didn't run on an
  assembly. It also fails the build if it can't tell the kind of build while anything is marked, or if the file of the
  Elympics assembly or of a script assembly that the build lists is missing. It skips the same excluded assemblies as the weaver, listed in
  [What is stripped where](#what-is-stripped-where), so marks in them aren't checked.
- It logs one message listing the stripped types and members, headed by the four warnings from the top of this page,
  and logs each inherited-mark and `extern` warning separately. It does this on cached builds too. The weaver's
  *"Couldn't resolve"* warnings appear only in builds where the weaver runs.
- It writes the same list to `Logs/ElympicsBuildOnlyStripping-<platform>-<client|server>.txt` in your project. The
  list never goes into the build output folder: it's a map of what was hidden.
- A build with nothing marked logs nothing to the console unless `ELYMPICS_KEEP_SERVER_BUILD_ONLY_CODE` is defined. It
  still writes the `Logs/` file.

## Known limitations

- **Metadata stays in every build:** type, method, parameter and field names, signatures, `const` values and the
  attributes themselves. A decompiler shows that `SpawnTable.PickEnemy(int)` exists and is server-only, but not its
  code.
- String literals and array data are removed only when nothing but stripped code uses them. Data that unmarked code
  shares still ships.
- Reflection still finds marked members. Invoking them runs the stub.
- A stubbed coroutine ends at once without doing anything, and without an error. Guard coroutine starts with
  `Elympics.IsServer` / `Elympics.IsClient`.
- `extern` methods are kept (see [Build errors and warnings](#build-errors-and-warnings)).
- Only code Unity compiles from source (`Assembly-CSharp`, assembly definitions, source packages) is stripped. A
  precompiled DLL (a managed plugin) isn't processed, so a marked body in it isn't stripped and the post-build check
  fails the build. Keep build-only code in source.
- The Editor never strips, so you see stub behaviour only in a player build.
