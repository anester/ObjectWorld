using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using ObjectWorld.Core;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Extensibility;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.Tests;

/// <summary>A visual extension type rendered through the public SDK, exactly as a third-party one would be.</summary>
public class VisualExtensionTests
{
    private sealed class BadgeView : ObjectView
    {
        private readonly TextBlock _text = new();

        public BadgeView(IRenderContext context, ObjectId id) : base(context, id) => SetContent(_text);

        public string Shown => _text.Text ?? "";

        protected override void Update(ObjectSnapshot snapshot) =>
            _text.Text = $"[{snapshot.GetProperty("caption").AsString()}]";
    }

    private sealed class BadgeExtension : IObjectWorldExtension
    {
        public void Register(IExtensionBuilder builder)
        {
            builder.AddType(new ObjectTypeDefinition("demo.badge", "Badge", isVisual: true, isUserCreatable: true, ContainmentKind.None,
                [.. BuiltInTypes.GeometryProperties(80, 24), new PropertyDefinition("caption", ValueKind.String, WorldValue.Of("new"))]));
            builder.AddRenderer("demo.badge", (c, id) => new BadgeView(c, id));

            builder.AddType(new ObjectTypeDefinition("demo.broken", "Broken", isVisual: true, isUserCreatable: true, ContainmentKind.None,
                BuiltInTypes.GeometryProperties(80, 24)));
            builder.AddRenderer("demo.broken", (_, _) => throw new InvalidOperationException("renderer bug"));
        }
    }

    private static (ShellViewModel Shell, WorldViewHost Host) Create()
    {
        var dispatcher = new ManualDispatcher();
        var environment = new WorldEnvironment(dispatcher, ExtensionCatalog.Build(
            [BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source, new ExtensionSource("demo", new BadgeExtension())]));
        var shell = new ShellViewModel(() => environment.CreateWorld());
        return (shell, new WorldViewHost(shell, environment.CreateRenderers()));
    }

    [AvaloniaFact]
    public void ExtensionType_AppearsInPalette_AndRendersWithItsView()
    {
        var (shell, host) = Create();
        using var _ = host;

        Assert.Contains(shell.PaletteTypes, t => t.Key == "demo.badge");
        var badge = shell.CreateFromPalette("demo.badge").ObjectId!.Value;
        var view = Assert.IsType<BadgeView>(host.Views[badge]);
        Assert.Equal("[new]", view.Shown);

        shell.World.Get(badge).SetProperty("caption", "live");
        Assert.Equal("[live]", view.Shown);
    }

    [AvaloniaFact]
    public void ThrowingRenderer_FallsBackToPlaceholder_WithDiagnostic()
    {
        var (shell, host) = Create();
        using var _ = host;

        var broken = shell.CreateFromPalette("demo.broken").ObjectId!.Value;

        Assert.IsType<PlaceholderView>(host.Views[broken]);
        Assert.Contains("renderer bug", shell.StatusMessage);
    }
}
