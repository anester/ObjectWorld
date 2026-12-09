using System.Reflection;
using System.Xml.Linq;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Schema;
using ObjectWorld.Hosting.Documentation;
using ObjectWorld.Hosting.Help;

namespace ObjectWorld.Hosting.Tests;

/// <summary>Spec 5 §3: XML documentation for the help reference and hover info.</summary>
public class XmlDocsTests
{
    [Fact]
    public void Summary_OfAMethod_ComesFromTheXmlFile()
    {
        Assert.Equal(
            "Scrolls so (x, y) of the content is at the top left, as far as the content allows.",
            XmlDocs.Summary(typeof(PanelObject).GetMethod(nameof(PanelObject.ScrollTo))!));
    }

    [Fact]
    public void Crefs_BecomeCode()
    {
        var summary = XmlDocs.Summary(typeof(TabsObject))!;
        Assert.Contains("`VisualObject.Tab`", summary);
        Assert.Contains("`TabsObject.SelectedIndex`", summary);
        Assert.DoesNotContain("\n", summary);
    }

    [Fact]
    public void Text_HandlesCodeParamrefsAndParagraphs()
    {
        var element = XElement.Parse("""
            <summary>
              Uses <c>a | b</c> with <paramref name="value"/> and <see langword="null"/>.
              <para>Second   paragraph, <see cref="T:System.String">a string</see>.</para>
            </summary>
            """);
        Assert.Equal("Uses `a | b` with `value` and `null`.\n\nSecond paragraph, a string.", XmlDocs.Text(element));
    }

    [Fact]
    public void Ids_MatchTheCompilers_ForEveryDocumentedMember()
    {
        // Every name the compiler wrote must be reproducible from reflection, or lookups would silently miss.
        foreach (var assembly in new[] { typeof(PanelObject).Assembly, typeof(Extensibility.IObjectWorldExtension).Assembly })
        {
            var path = Path.ChangeExtension(assembly.Location, ".xml");
            Assert.True(File.Exists(path), $"{path} is missing; GenerateDocumentationFile must be on.");
            var written = XDocument.Load(path).Descendants("member").Select(m => m.Attribute("name")!.Value).ToHashSet();

            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            var reflected = assembly.GetTypes()
                .SelectMany(t => t.GetMembers(all).Append(t))
                .Select(XmlDocs.Id).OfType<string>().ToHashSet();

            var missing = written.Where(n => !reflected.Contains(n) && !n.Contains('#') /* explicit interface implementations */ && !n.Contains("RegularExpressions.Generated") /* file-local generated types */).ToList();
            Assert.True(missing.Count == 0, $"{assembly.GetName().Name}: {string.Join(", ", missing.Take(10))}");
        }
    }

    [Fact]
    public void Signatures_ReadLikeCSharp()
    {
        Assert.Equal("void ScrollTo(double x, double y)", HandleMembers.Signature(typeof(PanelObject).GetMethod(nameof(PanelObject.ScrollTo))!));
        Assert.Equal("string Title { get; set; }", HandleMembers.Signature(typeof(PanelObject).GetProperty(nameof(PanelObject.Title))!));
        Assert.Equal("double ScrollX { get; }", HandleMembers.Signature(typeof(PanelObject).GetProperty(nameof(PanelObject.ScrollX))!));
        Assert.Equal("IReadOnlyList<int?>", HandleMembers.Name(typeof(IReadOnlyList<int?>)));
    }

    [Fact]
    public void Members_IncludeBases_ButNotObjectHandle()
    {
        var names = HandleMembers.Of(typeof(PanelObject)).Select(m => m.Name).ToList();
        Assert.Contains("ScrollTo", names);
        Assert.Contains("X", names); // from VisualObject
        Assert.DoesNotContain("SetProperty", names); // every object has it; documented once in scripting
        Assert.DoesNotContain("ToString", names);
        Assert.True(names.IndexOf("Title") < names.IndexOf("X"), "the handle's own members come first");
    }

    [Fact]
    public void TypeReference_ListsTheScriptHandle()
    {
        var help = new HelpCatalog(ExtensionCatalog.Build([BuiltInTypesExtension.Source]));
        var panel = help.ForType(TypeKeys.Panel)!.Markdown;
        Assert.Contains("### Script handle: `PanelObject`", panel);
        Assert.Contains("| `void ScrollTo(double x, double y)` | Scrolls so (x, y)", panel);
        Assert.Contains("Inherits `ContainerObject` → `VisualObject` → `ObjectHandle`", panel);
    }
}
