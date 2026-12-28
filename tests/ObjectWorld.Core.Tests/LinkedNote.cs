using System.Text;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Tests;

/// <summary>A made-up type that is a link to a text file, for testing links without any built-in type.</summary>
internal static class LinkedNote
{
    public const string Key = "test.note";

    /// <summary>The type as it was before there were files: everything is in the object.</summary>
    public static TypeRegistry OldRegistry()
    {
        var registry = BuiltInTypes.CreateRegistry();
        registry.Register(new ObjectTypeDefinition(Key, "Note", isVisual: false, isUserCreatable: true, ContainmentKind.None,
        [
            new("body", ValueKind.String, WorldValue.Of("")),
            new("locked", ValueKind.Bool, WorldValue.Of(false)),
            new("color", ValueKind.String, WorldValue.Of("blue")),
        ]));
        return registry;
    }

    public static TypeRegistry Registry()
    {
        var registry = BuiltInTypes.CreateRegistry();
        registry.Register(new ObjectTypeDefinition(Key, "Note", isVisual: false, isUserCreatable: true, ContainmentKind.None,
        [
            new("body", ValueKind.String, WorldValue.Of(""), validator: PropertyDefinition.MaxLength(1000)),
            new("locked", ValueKind.Bool, WorldValue.Of(false)),
            new("color", ValueKind.String, WorldValue.Of("blue")),
            new(LinkedFileDefinition.FileProperty, ValueKind.String, WorldValue.Of("")) { WorldFile = true },
            new(LinkedFileDefinition.StatusProperty, ValueKind.String, WorldValue.Of(""), persisted: false),
        ])
        {
            SchemaVersion = 2,
            MigrateProperties = (_, _) => { },
            LinkedFile = new LinkedFileDefinition
            {
                Folder = "Notes",
                Keys = ["body", "locked"],
                ReadOnlyKey = "locked",
                MaxBytes = 4000,
                NameFor = (_, entry) => entry is null ? ("txt", "text") : null,
                Write = (p, _) => p["body"].AsString().Contains('\0') ? throw new WorldFileException("No nulls.") : Encoding.UTF8.GetBytes(p["body"].AsString()),
                Read = (entry, bytes) => entry.Name.EndsWith(".bin", StringComparison.Ordinal) ? throw new WorldFileException("Not a note.")
                    : new Dictionary<string, WorldValue> { ["body"] = WorldValue.Of(Encoding.UTF8.GetString(bytes)) },
            },
        });
        return registry;
    }
}
