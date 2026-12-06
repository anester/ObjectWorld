using System.Collections.Concurrent;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace ObjectWorld.Hosting.Documentation;

/// <summary>A member's XML documentation as Markdown: <c>&lt;see cref&gt;</c> and <c>&lt;c&gt;</c> become code.</summary>
public sealed record XmlDoc(string Summary, IReadOnlyDictionary<string, string> Params, string? Returns);

/// <summary>
/// Reads the <c>.xml</c> documentation files next to assemblies (spec 5 §3). Shared by the help
/// reference and the code editor's hover info. Missing or broken files simply give no docs.
/// </summary>
public static partial class XmlDocs
{
    private static readonly ConcurrentDictionary<Assembly, IReadOnlyDictionary<string, XElement>> Files = new();

    /// <summary>The documentation of a type, property, method, field or event, or null.</summary>
    public static XmlDoc? For(MemberInfo member)
    {
        var assembly = (member as Type ?? member.DeclaringType)?.Assembly;
        if (assembly is null || Id(member) is not { } id)
            return null;
        return Load(assembly).TryGetValue(id, out var element) ? Parse(element) : null;
    }

    /// <summary>The summary alone, or null.</summary>
    public static string? Summary(MemberInfo member) => For(member)?.Summary is { Length: > 0 } s ? s : null;

    private static IReadOnlyDictionary<string, XElement> Load(Assembly assembly) => Files.GetOrAdd(assembly, a =>
    {
        try
        {
            if (string.IsNullOrEmpty(a.Location))
                return new Dictionary<string, XElement>();
            var path = Path.ChangeExtension(a.Location, ".xml");
            if (!File.Exists(path))
                return new Dictionary<string, XElement>();
            var members = new Dictionary<string, XElement>(StringComparer.Ordinal);
            foreach (var element in XDocument.Load(path).Descendants("member"))
                if (element.Attribute("name")?.Value is { } name)
                    members[name] = element;
            return members;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            return new Dictionary<string, XElement>();
        }
    });

    private static XmlDoc Parse(XElement member) => new(
        Text(member.Element("summary")),
        member.Elements("param").Where(p => p.Attribute("name") is not null).ToDictionary(p => p.Attribute("name")!.Value, Text),
        member.Element("returns") is { } returns ? Text(returns) : null);

    /// <summary>Flattens a doc element to one Markdown paragraph (or several, for <c>&lt;para&gt;</c>).</summary>
    public static string Text(XElement? element)
    {
        if (element is null)
            return "";
        var sb = new StringBuilder();
        void Walk(XNode node)
        {
            switch (node)
            {
                case XText text:
                    sb.Append(text.Value);
                    break;
                case XElement e when e.Name.LocalName is "see" or "seealso":
                    var cref = e.Attribute("cref")?.Value ?? e.Attribute("langword")?.Value ?? e.Attribute("href")?.Value ?? "";
                    sb.Append(e.Value.Length > 0 ? e.Value : $"`{ShortName(cref)}`");
                    break;
                case XElement e when e.Name.LocalName is "paramref" or "typeparamref":
                    sb.Append('`').Append(e.Attribute("name")?.Value).Append('`');
                    break;
                case XElement e when e.Name.LocalName == "c":
                    sb.Append('`').Append(e.Value).Append('`');
                    break;
                case XElement e when e.Name.LocalName == "para":
                    sb.Append("\n\n");
                    foreach (var child in e.Nodes()) Walk(child);
                    sb.Append("\n\n");
                    break;
                case XElement e:
                    foreach (var child in e.Nodes()) Walk(child);
                    break;
            }
        }
        foreach (var node in element.Nodes())
            Walk(node);
        var paragraphs = sb.ToString().Split("\n\n").Select(p => Spaces().Replace(p, " ").Trim()).Where(p => p.Length > 0);
        return string.Join("\n\n", paragraphs);
    }

    /// <summary><c>M:A.B.C.Run(System.String)</c> → <c>C.Run</c>; <c>T:A.B.C`1</c> → <c>C</c>.</summary>
    internal static string ShortName(string cref)
    {
        var name = cref.Length > 2 && cref[1] == ':' ? cref[2..] : cref;
        var paren = name.IndexOf('(');
        if (paren >= 0)
            name = name[..paren];
        name = Arity().Replace(name, "");
        var parts = name.Split('.');
        return cref.StartsWith("T:", StringComparison.Ordinal) || parts.Length < 2 ? parts[^1] : $"{parts[^2]}.{parts[^1]}";
    }

    /// <summary>The documentation ID of a member, as the compiler writes it in the <c>.xml</c> file.</summary>
    public static string? Id(MemberInfo member) => member switch
    {
        Type t => "T:" + TypeName(t),
        PropertyInfo p => $"P:{TypeName(p.DeclaringType!)}.{p.Name}{Parameters(p.GetIndexParameters())}",
        FieldInfo f => $"F:{TypeName(f.DeclaringType!)}.{f.Name}",
        EventInfo e => $"E:{TypeName(e.DeclaringType!)}.{e.Name}",
        ConstructorInfo c => $"M:{TypeName(c.DeclaringType!)}.{(c.IsStatic ? "#cctor" : "#ctor")}{Parameters(c.GetParameters())}",
        MethodInfo m => $"M:{TypeName(m.DeclaringType!)}.{m.Name}{(m.IsGenericMethodDefinition ? $"``{m.GetGenericArguments().Length}" : "")}{Parameters(m.GetParameters(), m)}",
        _ => null,
    };

    private static string TypeName(Type t) =>
        (t.IsNested ? TypeName(t.DeclaringType!) + "." + t.Name : $"{t.Namespace}{(t.Namespace is null ? "" : ".")}{t.Name}");

    private static string Parameters(ParameterInfo[] parameters, MethodInfo? method = null) =>
        parameters.Length == 0 ? "" : "(" + string.Join(",", parameters.Select(p => ParameterType(p.ParameterType, method))) + ")";

    private static string ParameterType(Type t, MethodInfo? method)
    {
        if (t.IsByRef)
            return ParameterType(t.GetElementType()!, method) + "@";
        if (t.IsArray)
            return ParameterType(t.GetElementType()!, method) + "[" + new string(',', t.GetArrayRank() - 1) + "]";
        if (t.IsGenericParameter)
            return t.DeclaringMethod is not null ? $"``{t.GenericParameterPosition}" : $"`{t.GenericParameterPosition}";
        if (t.IsGenericType)
        {
            var definition = t.GetGenericTypeDefinition();
            var name = TypeName(definition);
            name = name[..name.IndexOf('`')];
            return $"{name}{{{string.Join(",", t.GetGenericArguments().Select(a => ParameterType(a, method)))}}}";
        }
        return TypeName(t);
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"`+\d+")]
    private static partial Regex Arity();
}
