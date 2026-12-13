using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ObjectWorld.Extensions.Kubernetes;

/// <summary>Which keys writing a secret would add, change or remove. Names only.</summary>
public sealed record SecretChanges(bool Exists, IReadOnlyList<string> Added, IReadOnlyList<string> Changed, IReadOnlyList<string> Removed)
{
    public bool Any => Added.Count + Changed.Count + Removed.Count > 0;

    public override string ToString() => !Any
        ? "No changes."
        : string.Join('\n', new[] { ("Add", Added), ("Change", Changed), ("Remove", Removed) }.Where(p => p.Item2.Count > 0).Select(p => $"{p.Item1}: {string.Join(", ", p.Item2)}"));
}

/// <summary>Spec 19 §2. Values are compared and sent, never shown, logged or kept.</summary>
public sealed partial class ClusterObject
{
    /// <summary>The key names of a secret; empty when there is none.</summary>
    public async Task<IReadOnlyList<string>> SecretKeysAsync(string @namespace, string name, CancellationToken cancellationToken = default) =>
        (await ReadSecretAsync(@namespace, name, cancellationToken).ConfigureAwait(false))?["data"] is JsonObject data ? [.. data.Select(p => p.Key)] : [];

    /// <summary>What <see cref="SetSecretAsync"/> would do.</summary>
    public async Task<SecretChanges> SecretChangesAsync(string @namespace, string name, IReadOnlyDictionary<string, string?> values, CancellationToken cancellationToken = default) =>
        Compare(await ReadSecretAsync(@namespace, name, cancellationToken).ConfigureAwait(false), values);

    /// <summary>
    /// Makes the secret hold exactly these keys, after asking. A null value keeps what the key holds
    /// now; keys left out are removed.
    /// </summary>
    public async Task<bool> SetSecretAsync(string @namespace, string name, IReadOnlyDictionary<string, string?> values, CancellationToken cancellationToken = default)
    {
        var path = ObjectPath("secrets", @namespace, name);
        var live = await ReadSecretAsync(@namespace, name, cancellationToken).ConfigureAwait(false);
        var changes = Compare(live, values);
        if (!changes.Any)
            return false;

        var data = new JsonObject();
        foreach (var (key, value) in values)
        {
            data[key] = value is not null ? Convert.ToBase64String(Encoding.UTF8.GetBytes(value))
                : (live?["data"] as JsonObject)?[key]?.GetValue<string>() ?? throw new ArgumentException($"'{key}' is new and needs a value.");
        }
        // Replacing keeps the secret's type and labels, and fails if someone else changed it meanwhile.
        var body = live?.DeepClone().AsObject() ?? new JsonObject
        {
            ["apiVersion"] = "v1",
            ["kind"] = "Secret",
            ["metadata"] = new JsonObject { ["name"] = name.Trim(), ["namespace"] = @namespace.Trim() },
        };
        body["data"] = data;
        (body["metadata"] as JsonObject)?.Remove("annotations");
        var target = live is null ? KubePaths.List("secrets", @namespace) : path;
        return await ChangeAsync(live is null ? "Create" : "Change", $"secret {@namespace}/{name}", changes.ToString(), async api =>
            (await api.SendAsync(live is null ? HttpMethod.Post : HttpMethod.Put, target, body.ToJsonString(), Json, cancellationToken).ConfigureAwait(false)).Dispose(),
            cancellationToken).ConfigureAwait(false);
    }

    // From the list, so that only a secret that isn't there reads as none.
    private async Task<JsonObject?> ReadSecretAsync(string @namespace, string name, CancellationToken cancellationToken)
    {
        _ = ObjectPath("secrets", @namespace, name);
        using var list = await Api.GetAsync($"{KubePaths.List("secrets", @namespace)}?fieldSelector={Uri.EscapeDataString("metadata.name=" + name.Trim())}", cancellationToken).ConfigureAwait(false);
        var found = KubeJson.Array(list.RootElement, "items").FirstOrDefault(i => KubeJson.Text(i, "metadata", "name") == name.Trim());
        return found.ValueKind == JsonValueKind.Object ? JsonNode.Parse(found.GetRawText())!.AsObject() : null;
    }

    private static SecretChanges Compare(JsonObject? live, IReadOnlyDictionary<string, string?> values)
    {
        var data = live?["data"] as JsonObject;
        var old = data?.ToDictionary(p => p.Key, p => p.Value?.GetValue<string>() ?? "", StringComparer.Ordinal) ?? [];
        return new(live is not null,
            [.. values.Keys.Where(k => !old.ContainsKey(k))],
            [.. values.Where(v => v.Value is not null && old.TryGetValue(v.Key, out var was) && was != Convert.ToBase64String(Encoding.UTF8.GetBytes(v.Value))).Select(v => v.Key)],
            [.. old.Keys.Where(k => !values.ContainsKey(k))]);
    }
}
