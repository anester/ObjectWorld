using ObjectWorld.Core.Handles;
using ObjectWorld.Extensibility;

namespace ObjectWorld.Scripting;

/// <summary>
/// The <c>Secrets</c> script global. Values are available only while the world is trusted, because a
/// world's scripts could otherwise send them anywhere. Names can always be listed.
/// </summary>
public sealed class ScriptSecrets(ISecretStore store, Func<bool> isTrusted)
{
    public IReadOnlyList<string> Names => store.Names;

    /// <exception cref="InvalidOperationException">The world is not trusted, or the secret is not set.</exception>
    public string Get([SecretName] string name)
    {
        if (!isTrusted())
            throw new InvalidOperationException("Secrets are only available to scripts in a trusted world.");
        return store.GetRequired(name, "this script");
    }

    public bool Has([SecretName] string name) => store.TryGet(name, out _);

    public override string ToString() => $"{Names.Count} secret(s)";
}
