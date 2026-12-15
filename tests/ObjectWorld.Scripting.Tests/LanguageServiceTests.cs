using ObjectWorld.Scripting.Language;

namespace ObjectWorld.Scripting.Tests;

public class LanguageServiceTests
{
    private readonly ScriptCompiler _compiler = new();

    [Theory]
    [InlineData("Print(Self.Name);")]                  // behavior globals
    [InlineData("var n = 1; n.Foo();")]                // an error
    [InlineData("Selected.Count();")]                  // workspace-only global: an error in a behavior
    [InlineData("int x = 1; await Task.Delay(1);")]   // a warning-free script with await
    public async Task BehaviorDiagnostics_MatchTheCompiler(string source)
    {
        using var service = new ScriptLanguageService(_compiler);
        var document = service.Open<BehaviorGlobals>();
        var expected = _compiler.Compile<BehaviorGlobals>(source).Diagnostics.Select(d => (d.Id, d.Line, d.Column));
        var actual = (await service.GetDiagnosticsAsync(document, source)).Select(d => (d.Id, d.Line, d.Column));
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData("Selected.Count()")]
    [InlineData("Self.Name")]                          // behavior-only global: an error in the workspace
    [InlineData("World.Objects.Where(o => o.Name.Length > 2).Select(o => o.Id)")]
    public async Task WorkspaceDiagnostics_MatchTheCompiler(string source)
    {
        using var service = new ScriptLanguageService(_compiler);
        var document = service.Open<WorkspaceGlobals>();
        var expected = _compiler.Compile<WorkspaceGlobals>(source).Diagnostics.Select(d => (d.Id, d.Line, d.Column));
        var actual = (await service.GetDiagnosticsAsync(document, source)).Select(d => (d.Id, d.Line, d.Column));
        Assert.Equal(expected, actual);
    }

    [Fact]
    public async Task EachEditor_HasItsOwnDocument_AndClosingRemovesIt()
    {
        using var service = new ScriptLanguageService(_compiler);
        var a = service.Open<BehaviorGlobals>();
        var b = service.Open<BehaviorGlobals>();
        Assert.NotEqual(a.Id, b.Id);
        Assert.Equal(2, service.OpenCount);

        // Requests don't change the workspace, so they can run side by side.
        var results = await Task.WhenAll(
            service.GetDiagnosticsAsync(a, "Self.Nope();"),
            service.GetDiagnosticsAsync(b, "Print(1);"));
        Assert.Contains(results[0], d => d.IsError);
        Assert.Empty(results[1]);

        service.Close(a);
        Assert.Equal(1, service.OpenCount);
        Assert.Throws<InvalidOperationException>(() => service.WithText(a, ""));
    }

    [Fact]
    public async Task WarmUp_LeavesNothingOpen_AndHonorsCancellation()
    {
        using var service = new ScriptLanguageService(_compiler);
        await service.WarmUpAsync();
        Assert.Equal(0, service.OpenCount);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.WarmUpAsync(new CancellationToken(canceled: true)));
    }

    [Fact]
    public async Task Completion_AfterDot_ListsMembers_WithKindsAndADescription()
    {
        using var service = new ScriptLanguageService(_compiler);
        var document = service.Open<BehaviorGlobals>();
        const string text = "Self.";
        Assert.True(service.ShouldTrigger(document, text, text.Length, '.'));

        var list = await service.GetCompletionsAsync(document, text, text.Length, '.');
        var name = Assert.Single(list.Items, i => i.DisplayText == "Name");
        Assert.Equal(CompletionKind.Property, name.Kind);
        Assert.Contains(list.Items, i => i.Kind == CompletionKind.Method);
        Assert.Equal(text.Length, list.SpanStart);

        var description = await service.GetDescriptionAsync(document, text, name);
        Assert.Contains("Name", description);
        var change = await service.GetChangeAsync(document, text, name);
        Assert.Equal((5, 0, "Name"), change);
    }

    [Theory]
    [InlineData("World.", "Find")]
    [InlineData("World.", "ListObjects")]
    [InlineData("Self.", "SetProperty")]
    [InlineData("Event.", "Slot")]
    [InlineData("Event.", "SourceId")]
    public async Task Completion_AfterABehaviorGlobal_ListsItsMembers(string text, string member)
    {
        using var service = new ScriptLanguageService(_compiler);
        var document = service.Open<BehaviorGlobals>();
        var list = await service.GetCompletionsAsync(document, text, text.Length, '.');
        Assert.Contains(list.Items, i => i.DisplayText == member);
    }

    [Theory]
    [InlineData("Self.")]
    [InlineData("Event.")]
    public async Task Completion_PropertiesItOffers_Compile(string receiver)
    {
        using var service = new ScriptLanguageService(_compiler);
        var document = service.Open<BehaviorGlobals>();
        var list = await service.GetCompletionsAsync(document, receiver, receiver.Length, '.');
        var properties = list.Items.Where(i => i.Kind == CompletionKind.Property).ToList();
        Assert.NotEmpty(properties);
        foreach (var item in properties)
        {
            var change = await service.GetChangeAsync(document, receiver, item);
            var source = $"var value = {receiver.Remove(change.Start, change.Length).Insert(change.Start, change.NewText)};";
            Assert.DoesNotContain(_compiler.Compile<BehaviorGlobals>(source).Diagnostics, d => d.IsError);
        }
    }

    [Fact]
    public async Task Completion_HonorsCancellation()
    {
        using var service = new ScriptLanguageService(_compiler);
        var document = service.Open<WorkspaceGlobals>();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.GetCompletionsAsync(document, "World.", 6, '.', new CancellationToken(canceled: true)));
    }

    [Fact]
    public async Task Completion_OnAWarmWorkspace_IsQuick()
    {
        using var service = new ScriptLanguageService(_compiler);
        await service.WarmUpAsync();
        var document = service.Open<WorkspaceGlobals>();
        await service.GetCompletionsAsync(document, "Print(1);\nWorld.", 16, '.'); // this document's first request

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var list = await service.GetCompletionsAsync(document, "Print(2);\nWorld.", 16, '.');
        watch.Stop();
        TestContext.Current.TestOutputHelper?.WriteLine($"Warm completion took {watch.ElapsedMilliseconds} ms.");
        Assert.NotEmpty(list.Items);
        // GitHub's runners (which set CI) have few, shared cores: there this only catches something badly slow.
        var limit = Environment.GetEnvironmentVariable("CI") is null ? 500 : 5000;
        Assert.True(watch.ElapsedMilliseconds < limit, $"Warm completion took {watch.ElapsedMilliseconds} ms (limit {limit}).");
    }

    [Fact]
    public async Task Completion_OnCtrlSpace_ListsGlobalsAndKeywords_AndCoversTheWord()
    {
        using var service = new ScriptLanguageService(_compiler);
        var document = service.Open<WorkspaceGlobals>();
        const string text = "var x = Sel";
        var list = await service.GetCompletionsAsync(document, text, text.Length);
        Assert.Contains(list.Items, i => i.DisplayText == "Selected");
        Assert.Contains(list.Items, i => i.DisplayText == "World");
        Assert.Contains(list.Items, i => i.Kind == CompletionKind.Keyword);
        Assert.Equal((8, 3), (list.SpanStart, list.SpanLength));
        Assert.False(service.ShouldTrigger(document, "x = 1;", 6, ';'));
    }

    [Fact]
    public async Task SignatureHelp_ListsOverloads_AndTracksTheArgument()
    {
        using var service = new ScriptLanguageService(_compiler);
        var document = service.Open<BehaviorGlobals>();

        const string text = "Math.Max(1, ";
        var help = await service.GetSignatureHelpAsync(document, text, text.Length);
        Assert.NotNull(help);
        Assert.True(help.Signatures.Length > 1);
        Assert.Equal(1, help.ArgumentIndex);
        Assert.Equal(8, help.ListStart);
        Assert.All(help.Signatures, s => Assert.Equal(2, s.Parameters.Length));
        Assert.Contains(help.Signatures, s => s.Prefix == "int Math.Max(" && s.Parameters[0] == "int val1");

        var print = await service.GetSignatureHelpAsync(document, "Print(", 6);
        var signature = Assert.Single(print!.Signatures);
        Assert.Equal(0, print.ArgumentIndex);
        Assert.StartsWith("void BehaviorGlobals.Print(", signature.Prefix);

        Assert.Null(await service.GetSignatureHelpAsync(document, "Print(1);", 9)); // past the list
        Assert.Null(await service.GetSignatureHelpAsync(document, "var x = 1;", 5));
    }

    [Fact]
    public async Task Markers_PlaceErrorsAndWarnings_InTheText()
    {
        using var service = new ScriptLanguageService(_compiler);
        var document = service.Open<BehaviorGlobals>();

        var error = Assert.Single(await service.GetMarkersAsync(document, "Self.Nope();"));
        Assert.Equal((5, 4, true), (error.Start, error.Length, error.IsError));
        Assert.Contains("Nope", error.Message);

        var warning = Assert.Single(await service.GetMarkersAsync(document, "#warning look" + Environment.NewLine + "Print(1);"));
        Assert.False(warning.IsError);
        Assert.Equal("CS1030", warning.Id);

        var missing = Assert.Single(await service.GetMarkersAsync(document, "var x = 1"), m => m.Id == "CS1002"); // ; expected, at the end
        Assert.Equal((8, 1), (missing.Start, missing.Length));
        Assert.Empty(await service.GetMarkersAsync(document, "Print(1);"));
    }

    [Fact]
    public async Task QuickInfo_DescribesTheIdentifierUnderTheOffset()
    {
        using var service = new ScriptLanguageService(_compiler);
        var document = service.Open<BehaviorGlobals>();
        const string text = "var n = Self.Name; Math.Max(1, 2);";

        var name = await service.GetQuickInfoAsync(document, text, 14);
        Assert.NotNull(name);
        Assert.Equal("Name", name.Name);
        Assert.Contains("Name", name.Signature);
        Assert.Equal("ObjectWorld.Core.Handles.ObjectHandle", name.ContainingType);

        var max = await service.GetQuickInfoAsync(document, text, 25);
        Assert.Equal("Max", max!.Name);
        Assert.StartsWith("int Math.Max(int", max.Signature);

        Assert.Null(await service.GetQuickInfoAsync(document, text, 6)); // "=" is not an identifier
    }

    [Fact]
    public async Task QuickInfo_HelpTypes_PreferTheReceiverAndTheSymbolsOwnType()
    {
        using var service = new ScriptLanguageService(_compiler);
        var document = service.Open<WorkspaceGlobals>();
        const string text = "var l = World.Find<LabelObject>(\"x\"); var t = l.Name; var u = l.Text;";
        const string label = "ObjectWorld.Core.Handles.LabelObject";

        var name = await service.GetQuickInfoAsync(document, text, text.IndexOf("Name", StringComparison.Ordinal));
        Assert.Equal(label, name!.HelpTypes[0]); // the receiver first, though ObjectHandle declares Name
        Assert.Contains("ObjectWorld.Core.Handles.ObjectHandle", name.HelpTypes);
        var textProperty = await service.GetQuickInfoAsync(document, text, text.IndexOf("Text", StringComparison.Ordinal));
        Assert.Equal(label, textProperty!.HelpTypes[0]);
        var local = await service.GetQuickInfoAsync(document, text, text.IndexOf("l.Name", StringComparison.Ordinal));
        Assert.Equal(label, local!.HelpTypes[0]);
        var type = await service.GetQuickInfoAsync(document, text, text.IndexOf("LabelObject", StringComparison.Ordinal));
        Assert.Equal(label, type!.HelpTypes[0]);
    }
}
