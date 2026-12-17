using Avalonia.Headless.XUnit;
using ObjectWorld.Core.Schema;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Desktop.Views;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Spec 33 §3: sections the user makes on the ribbon.</summary>
public sealed class RibbonSectionTests
{
    private static readonly string Button = RibbonViewModel.CreateId(TypeKeys.Button);
    private static readonly string Label = RibbonViewModel.CreateId(TypeKeys.Label);
    private static readonly string Slider = RibbonViewModel.CreateId(TypeKeys.Slider);

    private static (RibbonTests.Setup Setup, RibbonViewModel Ribbon) Create(UserSettingsStore? settings = null)
    {
        var s = RibbonTests.Create(settings ?? new UserSettingsStore(null, []));
        s.Ribbon.Reset();
        for (var i = s.Ribbon.Items.Count - 1; i >= 0; i--)
            s.Ribbon.RemoveItem(i); // an empty ribbon to work on
        return (s, s.Ribbon);
    }

    [AvaloniaFact]
    public void AddSection_PutsAnEmptySectionOnTheRibbon_AndRefusesBadNames()
    {
        var (s, ribbon) = Create();

        Assert.Null(ribbon.AddSection("  Daily  "));

        var item = Assert.Single(ribbon.Items);
        Assert.Equal(RibbonItemKind.Section, item.Kind);
        Assert.Equal("Daily", item.Key);
        Assert.Empty(item.Group!.Commands);
        Assert.Equal(["sec:Daily"], ribbon.Entries);
        Assert.NotNull(ribbon.AddSection(""));
        Assert.NotNull(ribbon.AddSection("   "));
        Assert.Contains("already", ribbon.AddSection("daily"));
        Assert.Single(ribbon.Items);
        s.Window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void ToolsInASection_KeepTheirOrder_AndOneToolCanBeInSeveralSections()
    {
        var (s, ribbon) = Create();
        ribbon.AddSection("A");
        ribbon.AddSection("B");

        Assert.True(ribbon.AddToSection("A", Button));
        Assert.True(ribbon.AddToSection("A", Label));
        Assert.True(ribbon.AddToSection("A", Slider, 1)); // between them
        Assert.False(ribbon.AddToSection("A", Button)); // once per section
        Assert.True(ribbon.AddToSection("B", Button));
        Assert.False(ribbon.AddToSection("A", "create:nothing"));
        Assert.Equal([Button, Slider, Label], ribbon.Sections["A"].Tools);

        Assert.True(ribbon.MoveInSection("A", 2, 0));
        Assert.Equal([Label, Button, Slider], ribbon.Sections["A"].Tools);
        Assert.True(ribbon.RemoveFromSection("A", Button));
        Assert.Equal([Label, Slider], ribbon.Sections["A"].Tools);
        Assert.Equal([Button], ribbon.Sections["B"].Tools);
        s.Window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void RenameAndIcon_AndReorderAlongTheRibbon()
    {
        var (s, ribbon) = Create();
        ribbon.AddSection("A");
        ribbon.AddSection("B");
        ribbon.AddToSection("A", Button);

        Assert.Contains("already", ribbon.RenameSection("A", "b"));
        Assert.Null(ribbon.RenameSection("A", "First"));
        Assert.Null(ribbon.RenameSection("First", "First")); // the same name is fine
        Assert.True(ribbon.SetSectionIcon("First", "Database"));
        Assert.False(ribbon.SetSectionIcon("First", "no-such-icon"));
        ribbon.MoveItem(1, 0);

        Assert.Equal(["B", "First"], ribbon.Items.Select(i => i.Key));
        Assert.Equal("Database", ribbon.Items[1].Icon);
        Assert.Equal([Button], ribbon.Sections["First"].Tools);
        Assert.False(ribbon.Sections.ContainsKey("A"));
        s.Window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void Delete_KeepsTheTools_OnTheRibbonWhereItWas_OrRemovesThemWithIt()
    {
        var (s, ribbon) = Create();
        ribbon.AddTool(Slider);
        ribbon.AddSection("A");
        ribbon.AddSection("B");
        ribbon.AddToSection("A", Button);
        ribbon.AddToSection("A", Slider); // already on the ribbon as a tool: not repeated
        ribbon.AddToSection("B", Label);

        ribbon.DeleteSection("A", keepTools: true);
        Assert.Equal(["tool:" + Slider, "tool:" + Button, "sec:B"], ribbon.Entries);

        ribbon.DeleteSection("B", keepTools: false);
        Assert.Equal(["tool:" + Slider, "tool:" + Button], ribbon.Entries);
        Assert.Empty(ribbon.Sections);
        s.Window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void CopyingACategory_MakesAnEditableSectionWithItsTools_AndACategoryCanBeDroppedIn()
    {
        var (s, ribbon) = Create();
        var controls = ribbon.Groups.Single(g => g.Name == RibbonGroups.Controls).Commands.Select(c => c.Id).ToList();

        Assert.Null(ribbon.CopyCategoryToSection(RibbonGroups.Controls));
        Assert.Null(ribbon.CopyCategoryToSection(RibbonGroups.Controls)); // a second copy gets a new name

        Assert.Equal([RibbonGroups.Controls, RibbonGroups.Controls + " 2"], ribbon.Items.Select(i => i.Key));
        Assert.Equal(controls, ribbon.Sections[RibbonGroups.Controls].Tools);
        ribbon.AddSection("Mine");
        Assert.Equal(controls.Count, ribbon.AddCategoryToSection("Mine", RibbonGroups.Controls));
        Assert.Equal(0, ribbon.AddCategoryToSection("Mine", RibbonGroups.Controls));
        s.Window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void SectionsSurviveARestart_AndAMissingToolIsHiddenButKept()
    {
        var path = Path.Combine(Path.GetTempPath(), "objectworld-tests", "ribbon", Guid.NewGuid().ToString("N"), "settings.json");
        try
        {
            var (s, ribbon) = Create(new UserSettingsStore(path, []));
            ribbon.AddSection("Keep");
            ribbon.AddToSection("Keep", Button);
            s.Window.CloseAndFlush();

            var again = RibbonTests.Create(new UserSettingsStore(path, []));
            var item = Assert.Single(again.Ribbon.Items);
            Assert.Equal("Keep", item.Key);
            Assert.Equal([Button], item.Group!.Commands.Select(c => c.Id));

            // A tool saved from an extension that is off now: hidden, but still in the settings.
            again.Ribbon.AddToSection("Keep", "create:gone.type"); // refused: unknown now
            Assert.Equal([Button], again.Ribbon.Sections["Keep"].Tools);
            again.Window.CloseAndFlush();

            File.WriteAllText(path, File.ReadAllText(path).Replace(Button, Button + "\",\"create:gone.type"));
            var third = RibbonTests.Create(new UserSettingsStore(path, []));
            Assert.Equal([Button], third.Ribbon.Items.Single().Group!.Commands.Select(c => c.Id));
            Assert.Equal([Button, "create:gone.type"], third.Ribbon.Sections["Keep"].Tools);

            third.Ribbon.Reset(); // back to the default ribbon: no sections
            Assert.Empty(third.Ribbon.Sections);
            third.Window.CloseAndFlush();
        }
        finally
        {
            try { Directory.Delete(Path.GetDirectoryName(path)!, recursive: true); } catch (DirectoryNotFoundException) { }
        }
    }

    private static (RibbonTests.Setup Setup, RibbonViewModel Ribbon, RibbonView View, FakeDialogs Dialogs) CreateWithView()
    {
        var (s, ribbon) = Create();
        var dialogs = new FakeDialogs();
        var view = new RibbonView(ribbon, dialogs);
        var window = new Avalonia.Controls.Window { Content = view, Width = 900, Height = 120 };
        window.Show();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        return (s, ribbon, view, dialogs);
    }

    [AvaloniaFact]
    public async Task TheViewAsksForNames_AndRefusesEmptyAndDuplicateOnes()
    {
        var (s, ribbon, view, dialogs) = CreateWithView();

        dialogs.Prompts.Enqueue("Daily");
        Assert.True(await view.AddSectionAsync());
        dialogs.Prompts.Enqueue("");
        Assert.False(await view.AddSectionAsync());
        dialogs.Prompts.Enqueue("DAILY");
        Assert.False(await view.AddSectionAsync());

        Assert.Equal(2, dialogs.Errors.Count);
        Assert.Contains("needs a name", dialogs.Errors[0]);
        Assert.Contains("already", dialogs.Errors[1]);
        Assert.Equal(["Daily"], ribbon.Items.Select(i => i.Key));
        var button = Assert.Single(view.GroupButtons);
        Assert.Equal("Daily", button.Tag);
        Assert.Contains("Drag tools here", ((Avalonia.Controls.MenuFlyout)button.Flyout!).Items.OfType<Avalonia.Controls.MenuItem>().Select(i => i.Header));
        s.Window.CloseAndFlush();
    }

    [AvaloniaFact]
    public async Task DroppingOnASectionsButton_PutsTheToolInside_BetweenEntriesPutsItOnTheRibbon()
    {
        var (s, ribbon, view, dialogs) = CreateWithView();
        ribbon.AddTool(Label);
        dialogs.Prompts.Enqueue("Box");
        await view.AddSectionAsync();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        view.UpdateLayout();
        var sectionBounds = view.ItemControls[1].Bounds;

        // On the section's button: inside it.
        Assert.True(view.DropPayload(ToolDrag.TypePrefix + TypeKeys.Button, sectionBounds.X + sectionBounds.Width / 2));
        Assert.Equal([Button], ribbon.Sections["Box"].Tools);
        Assert.Equal(["tool:" + Label, "sec:Box"], ribbon.Entries);

        // Left of everything: beside, on the ribbon.
        Assert.True(view.DropPayload(ToolDrag.TypePrefix + TypeKeys.Slider, -5));
        Assert.Equal(["tool:" + Slider, "tool:" + Label, "sec:Box"], ribbon.Entries);

        // A ribbon tool dragged onto the section moves in; a category adds all of its tools.
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        view.UpdateLayout();
        var box = view.ItemControls[2].Bounds;
        Assert.True(view.DropPayload(ToolDrag.RibbonPrefix + "1", box.X + 2));
        Assert.Equal([Button, Label], ribbon.Sections["Box"].Tools);
        Assert.Equal(["tool:" + Slider, "sec:Box"], ribbon.Entries);
        s.Window.CloseAndFlush();
    }

    [AvaloniaFact]
    public async Task ToolsInASection_ReorderAndMoveOut()
    {
        var (s, ribbon, view, dialogs) = CreateWithView();
        dialogs.Prompts.Enqueue("Box");
        await view.AddSectionAsync();
        ribbon.AddToSection("Box", Button);
        ribbon.AddToSection("Box", Label);
        ribbon.AddToSection("Box", Slider);

        Assert.True(view.DropIntoSection(ToolDrag.SectionToolPrefix + "Box|2", "Box", 0));
        Assert.Equal([Slider, Button, Label], ribbon.Sections["Box"].Tools);

        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        view.UpdateLayout();
        Assert.True(view.DropPayload(ToolDrag.SectionToolPrefix + "Box|0", -5)); // out onto the ribbon: moved
        Assert.Equal([Button, Label], ribbon.Sections["Box"].Tools);
        Assert.Contains("tool:" + Slider, ribbon.Entries);
        s.Window.CloseAndFlush();
    }

    [AvaloniaFact]
    public async Task DeleteAsksWhetherToKeepTheTools()
    {
        var (s, ribbon, view, dialogs) = CreateWithView();
        dialogs.Prompts.Enqueue("Box");
        await view.AddSectionAsync();
        ribbon.AddToSection("Box", Button);

        dialogs.Choices.Enqueue(null); // closed: nothing happens
        Assert.False(await view.DeleteSectionAsync("Box"));
        Assert.Single(ribbon.Sections);

        dialogs.Choices.Enqueue("Keep its tools on the ribbon");
        Assert.True(await view.DeleteSectionAsync("Box"));
        Assert.Equal(["tool:" + Button], ribbon.Entries);
        s.Window.CloseAndFlush();
    }

    [AvaloniaFact]
    public async Task ToolsPanelRowMenu_CreatesHere_AndAddsToTheRibbonOrASection()
    {
        var (s, ribbon) = Create();
        ribbon.AddSection("Mine");
        var tools = new ToolsTreeViewModel(ribbon);
        var button = ribbon.Find(Button)!;

        var menu = tools.RowMenu(button);
        Assert.Equal(["Create here", "Add to ribbon"], menu.Select(e => e.Header));
        Assert.Equal(["Ribbon", "Section: Mine"], menu[1].Children!.Select(e => e.Header));

        await menu[1].Children![1].Run!();
        await menu[1].Children![0].Run!();
        Assert.Equal([Button], ribbon.Sections["Mine"].Tools);
        Assert.Contains("tool:" + Button, ribbon.Entries);

        await menu[0].Run!(); // Create here: the same as double click
        Assert.Contains(s.Shell.World.CaptureSnapshot().Objects.Values, o => o.TypeKey == TypeKeys.Button);

        var category = tools.RowMenu(null, RibbonGroups.Controls);
        Assert.Equal(["Add to ribbon"], category.Select(e => e.Header));
        await category[0].Children![1].Run!();
        Assert.True(ribbon.Sections["Mine"].Tools.Count > 1);
        s.Window.CloseAndFlush();
    }
}
