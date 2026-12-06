using Avalonia.Headless.XUnit;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Extensibility;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Spec 7 §9: an Image can show a File object's path and reloads when the File changes.</summary>
public sealed class ImageFileTests : IDisposable
{
    private const string OnePixelPng = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==";

    /// <summary>Stands in for the Files extension's File: the same key and the properties the Image reads.</summary>
    private sealed class FakeFiles : IObjectWorldExtension
    {
        public void Register(IExtensionBuilder builder) =>
            builder.AddType(new ObjectTypeDefinition(BuiltInTypes.FileTypeKey, "File", isVisual: false, isUserCreatable: true, ContainmentKind.None,
            [
                new PropertyDefinition("path", ValueKind.String, WorldValue.Of("")),
                new PropertyDefinition("size", ValueKind.Int, WorldValue.Of(0L), persisted: false),
                new PropertyDefinition("modified", ValueKind.DateTime, WorldValue.Null, allowNull: true, persisted: false),
            ]));
    }

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "objectworld-tests", "image-file", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (DirectoryNotFoundException) { }
    }

    [AvaloniaFact]
    public void Image_ShowsTheReferencedFile_AndReloadsWhenItChanges()
    {
        Directory.CreateDirectory(_folder);
        var png = Path.Combine(_folder, "photo.png");
        File.WriteAllBytes(png, Convert.FromBase64String(OnePixelPng));

        var environment = new WorldEnvironment(new ManualDispatcher(), ExtensionCatalog.Build(
            [BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source, new ExtensionSource("objectworld.files", new FakeFiles())]));
        var shell = new ShellViewModel(() => environment.CreateWorld());
        using var host = new WorldViewHost(shell, RendererRegistry.CreateBuiltIn());

        var image = shell.World.Create<ImageObject>("Photo");
        image.Path = Path.Combine(_folder, "ignored.png");
        var view = Assert.IsType<ImageView>(host.Views[image.Id]);
        Assert.False(view.HasImage);

        var file = shell.World.Create(BuiltInTypes.FileTypeKey, "Photo file");
        file.SetProperty("path", png);
        image.SetReference("file", file);
        Assert.True(view.HasImage); // the File's path wins over the Image's own

        File.Delete(png);
        file.SetProperty("modified", WorldValue.Of(DateTimeOffset.UtcNow)); // as the File's runtime does after a change
        Assert.False(view.HasImage);
        Assert.Contains("not found", view.PlaceholderText);

        File.WriteAllBytes(png, Convert.FromBase64String(OnePixelPng));
        file.SetProperty("size", WorldValue.Of(70L));
        Assert.True(view.HasImage);

        image.ClearReference("file");
        Assert.False(view.HasImage); // back to the Image's own path
        Assert.Contains(BuiltInTypes.ImageFileSlot, shell.World.Types.Get(TypeKeys.Image).ReferenceSlots);
    }
}
