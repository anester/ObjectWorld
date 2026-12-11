namespace ObjectWorld.Core.Runtime;

/// <summary>A named file of shared C# code (Spec 13): ordinary types, usable from every script.</summary>
public sealed record CodeFile(string Name, string Source);
