using ObjectWorld.Core.Files;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Persistence;

/// <summary>Turns the documents of older worlds and apps into files (Spec 41 §10).</summary>
internal static class FileConversion
{
    public static WorldSnapshot Convert(WorldSnapshot world, LinkedFiles files, TypeRegistry types, List<string> kept)
    {
        var converted = files.Convert(world, kept);
        var objects = converted.Objects;
        foreach (var (id, app) in converted.Objects.Where(o => o.Value.App is not null && !ReferenceEquals(o.Value.App, world.Objects[o.Key].App)))
            objects = objects.SetItem(id, SameVersion(world.Objects[id], app, types));
        return converted with { Objects = objects };
    }

    public static ObjectSnapshot Convert(ObjectSnapshot app, LinkedFiles files, TypeRegistry types, List<string> kept) =>
        SameVersion(app, app with { App = app.App! with { World = files.Convert(app.App.World, kept) } }, types);

    /// <summary>A copy of a library app that wasn't edited still isn't after its documents became files.</summary>
    private static ObjectSnapshot SameVersion(ObjectSnapshot before, ObjectSnapshot after, TypeRegistry types) =>
        before.Properties.TryGetValue(PropertyKeys.LibraryHash, out var hash) && hash.AsStringOrNull() == AppFiles.ContentHash(before, types)
            ? after with { Properties = after.Properties.SetItem(PropertyKeys.LibraryHash, WorldValue.Of(AppFiles.ContentHash(after, types))) }
            : after;
}
