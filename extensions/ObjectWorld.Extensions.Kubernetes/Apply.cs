using System.Text;
using System.Text.Json;
using YamlDotNet.Core;
using YamlDotNet.Serialization;

namespace ObjectWorld.Extensions.Kubernetes;

/// <summary>One object of a manifest, and what applying it would change.</summary>
/// <param name="Diff">Lines starting with + and - ; empty when nothing would change.</param>
/// <param name="ArgoManaged">Argo CD looks after it, so it may undo the change.</param>
public sealed record ApplyChange(string Kind, string Namespace, string Name, bool Exists, string Diff, bool ArgoManaged)
{
    public string Summary => $"{(Exists ? Diff.Length == 0 ? "unchanged" : "change" : "create")} {Kind}/{Name} in {Namespace}" +
        (ArgoManaged ? " (managed by Argo CD, which may undo this)" : "");
}

/// <summary>Spec 19 §3: manifests are applied server-side; the preview is the server's own dry run.</summary>
public sealed partial class ClusterObject
{
    private const string ApplyType = "application/apply-patch+yaml";

    private static readonly Dictionary<string, string> Kinds = new(StringComparer.Ordinal)
    {
        ["ConfigMap"] = "configmaps", ["Secret"] = "secrets", ["Service"] = "services", ["Pod"] = "pods",
        ["Deployment"] = "deployments", ["StatefulSet"] = "statefulsets", ["DaemonSet"] = "daemonsets",
        ["Job"] = "jobs", ["Ingress"] = "ingresses",
    };

    private sealed record Manifest(string Kind, string Namespace, string Name, string Path, string Body);

    /// <summary>What applying a YAML file, or every one in a folder, would change. Changes nothing.</summary>
    public async Task<IReadOnlyList<ApplyChange>> PreviewAsync(string fileOrFolder, string @namespace, CancellationToken cancellationToken = default)
    {
        var found = new List<ApplyChange>();
        foreach (var manifest in Read(fileOrFolder, @namespace))
            found.Add(await PreviewOneAsync(manifest, cancellationToken).ConfigureAwait(false));
        return found;
    }

    /// <summary>Shows the differences in the confirmation, then applies.</summary>
    public async Task<bool> ApplyAsync(string fileOrFolder, string @namespace, CancellationToken cancellationToken = default)
    {
        var manifests = Read(fileOrFolder, @namespace);
        var preview = new List<ApplyChange>();
        foreach (var manifest in manifests)
            preview.Add(await PreviewOneAsync(manifest, cancellationToken).ConfigureAwait(false));
        var details = Shorten(string.Join("\n\n", preview.Select(p => $"{p.Summary}\n{p.Diff}".TrimEnd())), 3000);
        var where = manifests.Count == 1 ? $"{manifests[0].Kind}/{manifests[0].Name} in {manifests[0].Namespace}" : $"{manifests.Count} objects";
        return await ChangeAsync("Apply", where, details, async api =>
        {
            foreach (var manifest in manifests)
                (await api.SendAsync(HttpMethod.Patch, manifest.Path + "?fieldManager=objectworld", manifest.Body, ApplyType, cancellationToken).ConfigureAwait(false)).Dispose();
        }, cancellationToken).ConfigureAwait(false);
    }

    private static string Shorten(string text, int length) => text.Length <= length ? text : text[..length] + "\n…";

    private async Task<ApplyChange> PreviewOneAsync(Manifest manifest, CancellationToken cancellationToken)
    {
        // Looked for in the list, so "not there" isn't mistaken for any other failure.
        using var list = await Api.GetAsync($"{manifest.Path[..manifest.Path.LastIndexOf('/')]}?fieldSelector={Uri.EscapeDataString("metadata.name=" + manifest.Name)}", cancellationToken).ConfigureAwait(false);
        var live = KubeJson.Array(list.RootElement, "items").FirstOrDefault(i => KubeJson.Text(i, "metadata", "name") == manifest.Name);
        var exists = live.ValueKind == JsonValueKind.Object;
        using var next = await Api.SendAsync(HttpMethod.Patch, manifest.Path + "?fieldManager=objectworld&dryRun=All", manifest.Body, ApplyType, cancellationToken).ConfigureAwait(false);
        var secret = manifest.Kind == "Secret";
        var before = exists ? Comparable(live, secret) : "";
        var after = Comparable(next.RootElement, secret);
        var diff = Diff(before, after);
        // Hidden values all look alike, so say when a secret's data differs.
        if (secret && exists && diff.Length == 0 && KubeJson.At(live, "data")?.GetRawText() != KubeJson.At(next.RootElement, "data")?.GetRawText())
            diff = "~ secret values differ";
        var argo = exists && (KubeJson.Text(live, "metadata", "annotations", "argocd.argoproj.io/tracking-id").Length > 0 ||
            KubeJson.Text(live, "metadata", "labels", "argocd.argoproj.io/instance").Length > 0);
        return new ApplyChange(manifest.Kind, manifest.Namespace, manifest.Name, exists, diff, argo);
    }

    // Without what the server changes by itself.
    private static string Comparable(JsonElement item, bool secret) => string.Join('\n', DetailsRuntime.ToYaml(item, secret).ReplaceLineEndings("\n").Split('\n')
        .TakeWhile(l => !l.StartsWith("status:", StringComparison.Ordinal))
        .Where(l => !l.TrimStart().StartsWith("resourceVersion:", StringComparison.Ordinal) && !l.TrimStart().StartsWith("generation:", StringComparison.Ordinal) &&
            !l.TrimStart().StartsWith("uid:", StringComparison.Ordinal) && !l.TrimStart().StartsWith("creationTimestamp:", StringComparison.Ordinal) &&
            l.Length > 0 && !l.StartsWith("apiVersion:", StringComparison.Ordinal) && !l.StartsWith("kind:", StringComparison.Ordinal)));

    /// <summary>The lines that differ, from a longest common subsequence.</summary>
    public static string Diff(string before, string after)
    {
        var a = before.Length == 0 ? [] : before.Split('\n');
        var b = after.Length == 0 ? [] : after.Split('\n');
        if ((long)a.Length * b.Length > 4_000_000)
            return "(too large to compare)";
        var common = new int[a.Length + 1, b.Length + 1];
        for (var i = a.Length - 1; i >= 0; i--)
        {
            for (var j = b.Length - 1; j >= 0; j--)
                common[i, j] = a[i] == b[j] ? common[i + 1, j + 1] + 1 : Math.Max(common[i + 1, j], common[i, j + 1]);
        }
        var diff = new StringBuilder();
        for (int i = 0, j = 0; i < a.Length || j < b.Length;)
        {
            if (i < a.Length && j < b.Length && a[i] == b[j])
            {
                i++;
                j++;
            }
            else if (j >= b.Length || (i < a.Length && common[i + 1, j] >= common[i, j + 1]))
                diff.Append("- ").Append(a[i++]).Append('\n');
            else
                diff.Append("+ ").Append(b[j++]).Append('\n');
        }
        return diff.ToString().TrimEnd('\n');
    }

    private static List<Manifest> Read(string fileOrFolder, string defaultNamespace)
    {
        var files = Directory.Exists(fileOrFolder)
            ? Directory.EnumerateFiles(fileOrFolder).Where(f => f.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".yml", StringComparison.OrdinalIgnoreCase))
                .Order(StringComparer.OrdinalIgnoreCase).ToList()
            : [fileOrFolder];
        var yaml = new DeserializerBuilder().Build();
        var json = new SerializerBuilder().JsonCompatible().Build();
        var manifests = new List<Manifest>();
        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            var parser = new YamlDotNet.Core.Parser(new StringReader(text));
            parser.Consume<YamlDotNet.Core.Events.StreamStart>();
            while (parser.Accept<YamlDotNet.Core.Events.DocumentStart>(out _))
            {
                if (yaml.Deserialize<object?>(parser) is not { } document)
                    continue;
                // Read only for its names: the server gets the document as YAML types it.
                using var read = JsonDocument.Parse(json.Serialize(document));
                var (kind, name) = (KubeJson.Text(read.RootElement, "kind"), KubeJson.Text(read.RootElement, "metadata", "name"));
                if (!Kinds.TryGetValue(kind, out var plural) || name.Length == 0)
                    throw new InvalidOperationException($"{Path.GetFileName(file)}: only named {string.Join(", ", Kinds.Keys)} objects can be applied, not '{kind}'.");
                var space = KubeJson.Text(read.RootElement, "metadata", "namespace") is { Length: > 0 } own ? own : defaultNamespace;
                var body = new SerializerBuilder().WithQuotingNecessaryStrings().Build().Serialize(document);
                manifests.Add(new Manifest(kind, space, name, ObjectPath(plural, space, name), body));
            }
        }
        return manifests.Count > 0 ? manifests : throw new InvalidOperationException($"No objects found in {fileOrFolder}.");
    }
}
