namespace ObjectWorld.Extensions.Docker;

/// <summary>Spec 23 §2: every change goes through <see cref="ChangeAsync"/>.</summary>
public sealed partial class DockerObject
{
    /// <summary>
    /// The only way to change the engine: refused while read-only, confirmed by the user, and recorded
    /// whether it works or not.
    /// </summary>
    /// <returns>False if the user said no.</returns>
    private async Task<bool> ChangeAsync(string what, string container, HttpMethod method, string action, CancellationToken cancellationToken)
    {
        var name = container.Trim();
        if (name.Length == 0)
            throw new ArgumentException("Name the container.", nameof(container));
        if (ReadOnly)
            throw new InvalidOperationException($"Docker is read-only; turn its readOnly off to {what.ToLowerInvariant()} a container.");
        var api = Api;
        if (!await World.Alerts.ConfirmAsync($"{what} container {name}?", "Change Docker", cancellationToken).ConfigureAwait(false))
            return false;
        // Read-only or trust may have changed while the question was open.
        if (ReadOnly || !ReferenceEquals(api, Api))
            throw new InvalidOperationException("The Docker object changed while waiting; nothing was changed.");
        try
        {
            await api.SendAsync(method, $"/containers/{Uri.EscapeDataString(name)}{action}", cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            World.Activity.Record($"{what} container {name}", "Docker", false, ex.Message);
            throw;
        }
        World.Activity.Record($"{what} container {name}", "Docker", true);
        return true;
    }

    /// <summary>Starts a stopped container.</summary>
    public Task<bool> StartAsync(string container, CancellationToken cancellationToken = default) =>
        ChangeAsync("Start", container, HttpMethod.Post, "/start", cancellationToken);

    /// <summary>Stops a running container.</summary>
    public Task<bool> StopAsync(string container, CancellationToken cancellationToken = default) =>
        ChangeAsync("Stop", container, HttpMethod.Post, "/stop", cancellationToken);

    /// <summary>Stops a container and starts it again.</summary>
    public Task<bool> RestartAsync(string container, CancellationToken cancellationToken = default) =>
        ChangeAsync("Restart", container, HttpMethod.Post, "/restart", cancellationToken);

    /// <summary>Removes a stopped container. Its volumes and image stay.</summary>
    public Task<bool> RemoveAsync(string container, CancellationToken cancellationToken = default) =>
        ChangeAsync("Remove", container, HttpMethod.Delete, "", cancellationToken);
}
