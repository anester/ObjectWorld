# Spec 13: Shared code and variables

**Status:** agreed 2026-12-11.
**Idea:** write a snippet once and use it from every behavior, the workspace and every app in a
world. Keep world-level values in Variable objects.

| Task | State |
|---|---|
| 13.1 Spike: compile a library with Roslyn, use it from scripts, replace it after an edit | Done |
| 13.2 Code files in the world file | Done |
| 13.3 Compiling, errors, re-checking behaviors | Done |
| 13.4 The code editor: Shared code in the explorer, IntelliSense | Done |
| 13.5 The Variable object | Done |
| 13.6 Trust, apps, sample and help | Done |
| 13.7 Code library extensions | Done |

## 1. What the author writes

A world has any number of named **code files**, ordinary C#:

```csharp
public static class Money
{
    public static string Format(decimal value) => value.ToString("C");
}
```

Any behavior or the workspace then uses it with no import:

```csharp
Print(Money.Format(12.5m));
```

- Allowed: classes, records, structs, interfaces, enums, extension methods.
- A method must be inside a class. `global using static Money;` makes `Format(…)` callable bare.
- The default imports are the same as for scripts.

## 2. Shared code doesn't depend on the world

Shared code has no script globals (`World`, `Self`, `Event`, `Print`, `Vars`, `Bus`…). A method
that needs something takes it as a parameter:

```csharp
public static class Orders
{
    public static void ShowTotal(ObjectHandle label, decimal total) => …
    public static int CountObjects(IWorldRuntime world) => …
}
```

So a method never assumes the world has an object with a certain name; the caller decides what it
works on. Passing `World` is allowed when the author wants it.

## 3. No mutable statics

A mutable `static` field or property is a compile error. `const` and `static readonly` of
primitives, strings and immutable collections are allowed.

Why: host and instances share one compiler, so a static would be one value seen by every app
instance, which breaks the island rule (Spec 12 §6). World-level values go in Variables (§4).

13.1 found that a static field in a class declared inside a *behavior* did leak this way, since
compiled behaviors are cached and reused, so behaviors and the workspace follow the same rule
(error `OW0001`). Besides the types above, `DateTime`, `TimeSpan`, `Guid` and the like, enums, and
tuples of allowed types count as immutable.

## 4. Variables

A **Variable** is a nonvisual object that holds one world-level value.

| Property | Notes |
|---|---|
| name | what scripts call it |
| `kind` | Text, Number, True/false, or JSON (lists and records) |
| `value` | edited in the inspector; saved with the world |

```csharp
Vars["CurrentUser"].Value = "Ann";
Print(Vars["CurrentUser"].Value);
```

- Its `Changed` behavior runs when the value changes.
- The value is stored as text in every kind. `Value` reads as a string, double, bool or (for JSON)
  dictionaries and lists; `Number`, `IsTrue`, `Text` and `As<T>()` are typed ways in.
- Each app instance has its own copy of the app's Variables. It can't see the host world's;
  sharing across that line is the message bus (Spec 14).

## 5. Apps

Apps use the world's shared code. The code is shared, the data isn't: it only acts on what the
caller passes in (§2), and an instance can only pass its own objects.

An app brought in from another world carries its own code files (Spec 16) and uses those instead
of the world's.

## 6. Compiling

- All code files compile together into one in-memory library when the world opens and after an edit
  is saved.
- Behaviors and the workspace compile against it. The compile cache key includes the library's hash.
- If the library has errors, the **last good version stays in use** while editing. On open, with no
  good version, behaviors that use it fail with a clear diagnostic.
- Saving a change re-checks every behavior, including those in apps, and lists the ones it broke.
  The save isn't refused.

## 7. Editing

- The explorer gets a **Shared code** heading, with Add, Rename and Delete.
- It opens in the existing code editor with completion, squiggles and hover. Ctrl+S applies.
- Edits are undoable, like behavior edits.

The editor is a **Shared code** tab in the developer tools; selecting a file in the explorer opens it.
The explorer heading shows once there is a file (right-click the explorer, or the tab's **New file**
button, adds the first). Inside the app editor, files can only be added to an app that already
carries its own, since a first file would hide all of the world's code from the app.

## 8. Storage and trust

- Code files are stored on the world root: `{ name, source }`. `formatVersion` goes up by one.
- At most 100 files and 1 MB of source.
- Shared code is part of the behavior hash, so changing it asks for trust again. Untrusted worlds
  don't load it.

## 9. Code library extensions: reuse between worlds

Shared code stays in its world. To reuse code in several worlds, build it as a **code library**: a
.NET class library installed like an extension, with no UI and no object types.

```json
{
  "id": "me.textutils",
  "name": "Text utilities",
  "version": "1.0.0",
  "kind": "library",
  "sdk": "1.7",
  "assembly": "TextUtils.dll",
  "imports": ["Me.TextUtils"]
}
```

- No entry class or registration: its public types are available to every script and to shared code.
- Approved, enabled and disabled in the Extensions dialog like any extension.
- Like shared code, it is plain .NET and takes what it needs as parameters.
- Help includes a short "make a code library" walkthrough.
- The extension SDK is 1.7 (1.6 before this spec), and a library's manifest must say `"sdk": "1.7"`
  or later; the manifest file is `objectworld-extension.json`. A library lists no `types`.

## 10. Later

- Go to definition, find references.
- Breakpoints.
- Writing a code library inside ObjectWorld ("Export shared code as a library").
