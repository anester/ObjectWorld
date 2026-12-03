namespace ObjectWorld.TestExtension.Dependency;

public static class Shouter
{
    public static string Shout(string text) => text.ToUpperInvariant() + "!";
}
