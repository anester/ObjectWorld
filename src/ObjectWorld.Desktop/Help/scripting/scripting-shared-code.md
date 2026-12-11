---
id: scripting/shared-code
path: Scripting
keywords: shared code, library, class, static, reuse, code file, global using, extension method, record, code library
order: 25
---
# Shared code

Write a class once and use it from every behavior, the workspace and every app in the world.
Add a file with **New code file** (right-click the explorer, or the **Shared code** tab in the
developer tools). Files are ordinary C#:

```csharp shared
public static class Money
{
    public static string Format(decimal value) => value.ToString("C");
}
```

```csharp
Print(Money.Format(12.5m));
```

- Classes, records, structs, interfaces, enums and extension methods are fine. A method has to be
  inside a class. `global using static Money;` makes `Format(…)` callable bare.
- **Ctrl+S** applies the file. While an edit has errors, the last good version stays in use and
  the tab lists the errors. After an edit, the tab and Diagnostics list the behaviors it broke.
- Shared code has no `World`, `Self`, `Print`, `Vars` or `Secrets`. A method that needs something
  takes it as a parameter, such as a `LabelObject`, a `VariableObject` or the `IWorldRuntime`:

```csharp shared
public static class Orders
{
    public static void ShowTotal(LabelObject label, decimal total) => label.Text = total.ToString("C");
}
```

- **No mutable statics** (a `static` field or property you can change), here or in behaviors: every
  running app would share one value. `const`, and `static readonly` numbers, text and immutable
  collections, are allowed. Keep world-level values in a [Variable](help:types/variable).
- Apps use the world's shared code, but only on what they pass in, so each running copy still acts
  on its own objects. An app imported from another world brings its own code files and uses those.
- It runs only in trusted worlds, and changing it outside ObjectWorld asks for trust again.

## Code libraries

Shared code stays in its world. To reuse code in several worlds, build a .NET class library and
install it like an extension; see "Make a code library" below.

### Make a code library

1. Create a class library for .NET 10. It needs no ObjectWorld packages; if a method should work on
   world objects, reference `ObjectWorld.Core` for `ObjectHandle`, `LabelObject` and the rest.
2. Add public static classes. Like shared code, they take what they need as parameters.
3. Next to `TextUtils.dll`, put an `objectworld-extension.json`:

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

4. Copy the folder into the extensions folder, restart ObjectWorld and approve it in the Extensions
   dialog. A library can be disabled there like any extension.

Its public types are then available to every script and every shared code file, and the namespaces
in `imports` are imported already. A library has no entry class and adds no object types.
