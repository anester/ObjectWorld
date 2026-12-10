using System.Net;
using System.Text.RegularExpressions;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Extensions.Browser;

/// <summary>
/// The browser's URL rules (Spec 11 §3 and §4), pure so they're tested without WebView2: what the
/// address bar turns text into, which schemes load, and what <c>allowNavigation</c> lets through.
/// </summary>
public static partial class BrowserUrls
{
    public const string Blank = "about:blank";

    public const string EnterAddress = "Enter a web address";

    /// <summary>The <c>allowNavigation</c> values.</summary>
    public static readonly string[] NavigationModes = ["any", "same-site", "none"];

    /// <summary>Validator for the <c>url</c> property: an http or https address, or about:blank.</summary>
    public static string? ValidateStartUrl(WorldValue value) =>
        IsLoadable(value.AsString()) ? null : "Use an http or https address, or about:blank.";

    /// <summary>True for about:blank and absolute http or https URLs with a host.</summary>
    public static bool IsLoadable(string? url) =>
        url is not null && (IsBlank(url) || (Uri.TryCreate(url, UriKind.Absolute, out var uri) && IsWebScheme(uri) && uri.Host.Length > 0));

    public static bool IsBlank(string url) => string.Equals(url.Trim(), Blank, StringComparison.OrdinalIgnoreCase);

    private static bool IsWebScheme(Uri uri) => uri.Scheme is "http" or "https";

    /// <summary>
    /// Turns address-bar or script text into a URL to load. Text without a scheme becomes
    /// <c>https://text</c> when it looks like a host name (with an optional port and path); nothing is
    /// searched for.
    /// </summary>
    /// <param name="error">Why the text was refused: <see cref="EnterAddress"/>, or that its scheme isn't opened.</param>
    public static bool TryNormalize(string? text, out string url, out string? error)
    {
        url = "";
        error = null;
        var trimmed = (text ?? "").Trim();
        if (trimmed.Length == 0)
        {
            error = EnterAddress;
            return false;
        }
        if (IsBlank(trimmed))
        {
            url = Blank;
            return true;
        }
        if (SchemePrefix().Match(trimmed) is { Success: true } scheme && !LooksLikeHostAndPort(trimmed))
        {
            var name = scheme.Groups[1].Value.ToLowerInvariant();
            if (name is "http" or "https" && Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) && uri.Host.Length > 0)
            {
                url = uri.AbsoluteUri;
                return true;
            }
            error = name is "http" or "https" ? EnterAddress : RefusedScheme(name);
            return false;
        }
        if (HostLike().IsMatch(trimmed) && Uri.TryCreate("https://" + trimmed, UriKind.Absolute, out var guessed) && LooksLikeHost(guessed.Host))
        {
            url = guessed.AbsoluteUri;
            return true;
        }
        error = EnterAddress;
        return false;
    }

    /// <summary>The message shown when a scheme such as <c>file</c> or <c>mailto</c> is refused.</summary>
    public static string RefusedScheme(string scheme) => $"{scheme}: addresses are not opened in ObjectWorld's browser.";

    /// <summary>"localhost:8080/x" matches the scheme pattern but is a host and port.</summary>
    private static bool LooksLikeHostAndPort(string text) => HostPort().IsMatch(text);

    private static bool LooksLikeHost(string host) =>
        host == "localhost" || IPAddress.TryParse(host.Trim('[', ']'), out _) || (host.Contains('.') && !host.StartsWith('.') && !host.EndsWith('.'));

    /// <summary>
    /// Whether the browser may go from its start page to <paramref name="target"/> under
    /// <paramref name="mode"/> (any, same-site or none). Schemes are checked separately
    /// (<see cref="IsLoadable"/>); about:blank is always allowed.
    /// </summary>
    /// <remarks>
    /// "Same site" compares the last two labels of the host name (or the whole host for IP addresses
    /// and single-label hosts), so <c>docs.example.com</c> and <c>www.example.com</c> are one site and
    /// http and https of it count as the same. It doesn't know public suffixes such as <c>co.uk</c>.
    /// </remarks>
    public static bool AllowsNavigation(string mode, string startUrl, string target)
    {
        if (IsBlank(target))
            return true;
        if (!Uri.TryCreate(target, UriKind.Absolute, out var to))
            return false;
        switch (mode)
        {
            case "none":
                return Uri.TryCreate(startUrl, UriKind.Absolute, out var start)
                    && Uri.Compare(start, to, UriComponents.HttpRequestUrl, UriFormat.SafeUnescaped, StringComparison.OrdinalIgnoreCase) == 0;
            case "same-site":
                return Uri.TryCreate(startUrl, UriKind.Absolute, out var home) && home.Host.Length > 0
                    && string.Equals(Site(home.Host), Site(to.Host), StringComparison.OrdinalIgnoreCase);
            default:
                return true;
        }
    }

    /// <summary>The site part of a host: its last two labels, or the whole host for IPs and single labels.</summary>
    public static string Site(string host)
    {
        if (IPAddress.TryParse(host.Trim('[', ']'), out _))
            return host;
        var labels = host.TrimEnd('.').Split('.');
        return labels.Length <= 2 ? host.TrimEnd('.') : string.Join('.', labels[^2..]);
    }

    [GeneratedRegex(@"^([a-zA-Z][a-zA-Z0-9+.\-]*):")]
    private static partial Regex SchemePrefix();

    [GeneratedRegex(@"^[a-zA-Z0-9.\-]+:\d{1,5}(/.*)?$")]
    private static partial Regex HostPort();

    [GeneratedRegex(@"^(\[[0-9a-fA-F:]+\]|[a-zA-Z0-9\-]+(\.[a-zA-Z0-9\-]+)*)(:\d{1,5})?([/?#].*)?$")]
    private static partial Regex HostLike();
}
