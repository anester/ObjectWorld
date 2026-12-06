using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Completion;
using Microsoft.CodeAnalysis.Tags;
using Microsoft.CodeAnalysis.Text;

namespace ObjectWorld.Scripting.Language;

/// <summary>What a completion item is, for its icon.</summary>
public enum CompletionKind { Other, Method, Property, Field, Event, Type, Namespace, Keyword, Local, Snippet }

/// <summary>One completion item. <see cref="Inline"/> is the type or detail shown on the right.</summary>
public sealed record ScriptCompletionItem(string DisplayText, string FilterText, string SortText, CompletionKind Kind, string Inline, CompletionItem Item);

/// <summary>A completion list and the text span it replaces (the word being typed).</summary>
public sealed record ScriptCompletionList(int SpanStart, int SpanLength, ImmutableArray<ScriptCompletionItem> Items)
{
    public static readonly ScriptCompletionList Empty = new(0, 0, []);
}

public static class ScriptCompletionKinds
{
    /// <summary>Maps Roslyn's well-known tags to a <see cref="CompletionKind"/>.</summary>
    public static CompletionKind From(ImmutableArray<string> tags)
    {
        foreach (var tag in tags)
        {
            switch (tag)
            {
                case WellKnownTags.Method or WellKnownTags.ExtensionMethod: return CompletionKind.Method;
                case WellKnownTags.Property: return CompletionKind.Property;
                case WellKnownTags.Field or WellKnownTags.Constant or WellKnownTags.EnumMember: return CompletionKind.Field;
                case WellKnownTags.Event: return CompletionKind.Event;
                case WellKnownTags.Class or WellKnownTags.Structure or WellKnownTags.Interface or WellKnownTags.Enum
                    or WellKnownTags.Delegate or WellKnownTags.TypeParameter: return CompletionKind.Type;
                case WellKnownTags.Namespace: return CompletionKind.Namespace;
                case WellKnownTags.Keyword: return CompletionKind.Keyword;
                case WellKnownTags.Local or WellKnownTags.Parameter or WellKnownTags.RangeVariable: return CompletionKind.Local;
                case WellKnownTags.Snippet: return CompletionKind.Snippet;
            }
        }
        return CompletionKind.Other;
    }

    internal static CompletionTrigger Trigger(char? typed) =>
        typed is { } c ? CompletionTrigger.CreateInsertionTrigger(c) : CompletionTrigger.Invoke;

    internal static TextSpan Clamp(TextSpan span, int length) =>
        TextSpan.FromBounds(Math.Min(span.Start, length), Math.Min(span.End, length));
}
