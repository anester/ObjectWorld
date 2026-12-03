using ObjectWorld.Core;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.TestExtension.Dependency;

[assembly: ObjectWorldExtension(typeof(ObjectWorld.TestExtension.TestExtension))]

namespace ObjectWorld.TestExtension;

/// <summary>Minimal extension used to prove loading, isolation and scripting against extension types.</summary>
public sealed class TestExtension : IObjectWorldExtension
{
    public const string GreeterKey = "test.greeter";

    public void Register(IExtensionBuilder builder)
    {
        builder.AddType(new ObjectTypeDefinition(GreeterKey, "Greeter", isVisual: false, isUserCreatable: true, ContainmentKind.None,
                [new PropertyDefinition("greeting", ValueKind.String, WorldValue.Of("hello"))]))
            .WithHandle((world, id) => new GreeterObject(world, id));
        FileReaderType.Register(builder);
        builder.AddScriptImport("ObjectWorld.TestExtension");
    }
}

public sealed class GreeterObject(WorldRuntime world, ObjectId id) : ObjectHandle(world, id)
{
    public string Greeting
    {
        get => GetString("greeting");
        set => Set("greeting", WorldValue.Of(value));
    }

    /// <summary>Calls into the extension's private dependency.</summary>
    public string Shout() => Shouter.Shout(Greeting);
}
