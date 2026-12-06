using System.Reflection;
using System.Text;
using ObjectWorld.Core.Handles;

namespace ObjectWorld.Hosting.Documentation;

/// <summary>The public members a script handle adds to <see cref="ObjectHandle"/>, with C# signatures and XML summaries.</summary>
public static class HandleMembers
{
    private const BindingFlags Declared = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    /// <summary>Members declared on <paramref name="handleType"/> and its bases below <see cref="ObjectHandle"/>, most derived first.</summary>
    public static IReadOnlyList<MemberInfo> Of(Type handleType)
    {
        var members = new List<MemberInfo>();
        for (var t = handleType; t is not null && t != typeof(ObjectHandle) && t != typeof(object); t = t.BaseType)
        {
            members.AddRange(t.GetProperties(Declared).Where(p => p.GetMethod?.IsPublic == true || p.SetMethod?.IsPublic == true).OrderBy(p => p.Name, StringComparer.Ordinal));
            members.AddRange(t.GetEvents(Declared).OrderBy(e => e.Name, StringComparer.Ordinal));
            members.AddRange(t.GetFields(Declared).Where(f => !f.IsSpecialName).OrderBy(f => f.Name, StringComparer.Ordinal));
            members.AddRange(t.GetMethods(Declared)
                .Where(m => !m.IsSpecialName && m.GetBaseDefinition().DeclaringType is var root && root != typeof(object) && root != typeof(ObjectHandle))
                .OrderBy(m => m.Name, StringComparer.Ordinal).ThenBy(m => m.GetParameters().Length));
        }
        return members;
    }

    /// <summary>A "Script handle" section: the class, its bases and a member table.</summary>
    public static string Markdown(Type handleType)
    {
        var sb = new StringBuilder($"### Script handle: `{handleType.Name}`\n\n");
        if (XmlDocs.Summary(handleType) is { } summary)
            sb.Append(summary).Append("\n\n");
        var chain = new List<string>();
        for (var t = handleType.BaseType; t is not null && t != typeof(object); t = t.BaseType)
            chain.Add($"`{t.Name}`");
        if (chain.Count > 0)
            sb.Append("Inherits ").Append(string.Join(" → ", chain)).Append(", so the members every object has are there too.\n\n");
        sb.Append($"Get it with `World.Get<{handleType.Name}>(\"name\")`.\n\n");
        var members = Of(handleType);
        if (members.Count > 0)
        {
            sb.Append("| Member | Description |\n|---|---|\n");
            foreach (var member in members)
                sb.Append($"| `{Signature(member).Replace("|", "\\|")}` | {(XmlDocs.Summary(member) ?? "").ReplaceLineEndings(" ").Replace("|", "\\|")} |\n");
        }
        return sb.ToString();
    }

    /// <summary>A C# signature, e.g. <c>string Text { get; set; }</c> or <c>Task&lt;string&gt; ReadTextAsync(CancellationToken ct = default)</c>.</summary>
    public static string Signature(MemberInfo member) => member switch
    {
        PropertyInfo p => $"{(IsStatic(p) ? "static " : "")}{Name(p.PropertyType, NullableFor(p))} {p.Name} {{ {(p.GetMethod?.IsPublic == true ? "get; " : "")}{(p.SetMethod?.IsPublic == true ? (p.SetMethod.ReturnParameter.GetRequiredCustomModifiers().Any(m => m.Name == "IsExternalInit") ? "init; " : "set; ") : "")}}}",
        EventInfo e => $"event {Name(e.EventHandlerType!)} {e.Name}",
        FieldInfo f => $"{(f.IsLiteral ? "const " : f.IsStatic ? "static " : "")}{Name(f.FieldType, new NullabilityInfoContext().Create(f))} {f.Name}",
        MethodInfo m => $"{(m.IsStatic ? "static " : "")}{Name(m.ReturnType, new NullabilityInfoContext().Create(m.ReturnParameter))} {m.Name}{(m.IsGenericMethodDefinition ? $"<{string.Join(", ", m.GetGenericArguments().Select(a => a.Name))}>" : "")}({string.Join(", ", m.GetParameters().Select(Parameter))})",
        _ => member.Name,
    };

    private static bool IsStatic(PropertyInfo p) => (p.GetMethod ?? p.SetMethod)?.IsStatic == true;

    private static NullabilityInfo? NullableFor(PropertyInfo p)
    {
        try { return new NullabilityInfoContext().Create(p); }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException) { return null; }
    }

    private static string Parameter(ParameterInfo p)
    {
        var text = $"{(p.ParameterType.IsByRef ? p.IsOut ? "out " : "ref " : "")}{(p.GetCustomAttribute<ParamArrayAttribute>() is not null ? "params " : "")}{Name(p.ParameterType.IsByRef ? p.ParameterType.GetElementType()! : p.ParameterType, new NullabilityInfoContext().Create(p))} {p.Name}";
        if (p.HasDefaultValue)
            text += " = " + (p.DefaultValue switch
            {
                null => p.ParameterType.IsValueType && Nullable.GetUnderlyingType(p.ParameterType) is null ? "default" : "null",
                string s => $"\"{s}\"",
                bool b => b ? "true" : "false",
                var v => Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture),
            });
        return text;
    }

    private static readonly Dictionary<Type, string> Keywords = new()
    {
        [typeof(void)] = "void", [typeof(object)] = "object", [typeof(string)] = "string", [typeof(bool)] = "bool",
        [typeof(int)] = "int", [typeof(long)] = "long", [typeof(double)] = "double", [typeof(float)] = "float",
        [typeof(decimal)] = "decimal", [typeof(byte)] = "byte", [typeof(char)] = "char", [typeof(short)] = "short",
    };

    /// <summary>The C# name of a type, with <c>?</c> where the nullability information says so.</summary>
    public static string Name(Type type, NullabilityInfo? nullability = null)
    {
        if (Nullable.GetUnderlyingType(type) is { } inner)
            return Name(inner) + "?";
        var suffix = !type.IsValueType && nullability?.ReadState == NullabilityState.Nullable ? "?" : "";
        if (Keywords.TryGetValue(type, out var keyword))
            return keyword + suffix;
        if (type.IsArray)
            return Name(type.GetElementType()!, nullability?.ElementType) + "[]" + suffix;
        if (type.IsGenericType)
        {
            var name = type.Name[..type.Name.IndexOf('`')];
            var arguments = type.GetGenericArguments();
            var argumentNullability = nullability?.GenericTypeArguments;
            return $"{name}<{string.Join(", ", arguments.Select((a, i) => Name(a, argumentNullability is { Length: var n } && i < n ? argumentNullability[i] : null)))}>{suffix}";
        }
        return type.Name + suffix;
    }
}
