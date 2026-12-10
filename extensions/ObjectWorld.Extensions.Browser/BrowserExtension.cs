using ObjectWorld.Core;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Avalonia;
using ObjectWorld.Extensibility.Help;
using static ObjectWorld.Core.Schema.PropertyDefinition;

[assembly: ObjectWorldExtension(typeof(ObjectWorld.Extensions.Browser.BrowserExtension))]

namespace ObjectWorld.Extensions.Browser;

/// <summary>
/// The Browser control (Spec 11): live web pages in the world through Microsoft Edge WebView2. An
/// extension rather than a built-in because it is native, network-facing and Windows-only.
/// </summary>
public sealed class BrowserExtension : IObjectWorldExtension
{
    public const string TypeKey = "browser.browser";
    public const string Category = "Web";

    /// <summary>Runs after each page load; <c>Event.Data</c> is <c>{ url, title, ok, status }</c>.</summary>
    public const string NavigatedSlot = "Navigated";

    /// <summary>Runs when the page title changes; <c>Event.Data</c> is <c>{ title }</c>.</summary>
    public const string TitleChangedSlot = "TitleChanged";

    public static class Keys
    {
        public const string Url = "url";
        public const string ShowAddressBar = "showAddressBar";
        public const string ShowNavigation = "showNavigation";
        public const string AllowNavigation = "allowNavigation";
        public const string Zoom = "zoom";
        public const string PrivateSession = "privateSession";
        public const string CurrentUrl = "currentUrl";
        public const string PageTitle = "pageTitle";
        public const string IsLoading = "isLoading";
        public const string CanGoBack = "canGoBack";
        public const string CanGoForward = "canGoForward";
    }

    public static ObjectTypeDefinition Definition { get; } = new(TypeKey, "Browser", isVisual: true, isUserCreatable: true, ContainmentKind.None,
        [
            .. BuiltInTypes.GeometryProperties(640, 480),
            new PropertyDefinition(Keys.Url, ValueKind.String, WorldValue.Of(BrowserUrls.Blank), validator: BrowserUrls.ValidateStartUrl)
            {
                DisplayName = "Start page",
                Description = "The page shown when the world opens and by Home: an http or https address, or about:blank.",
            },
            new PropertyDefinition(Keys.ShowAddressBar, ValueKind.Bool, WorldValue.Of(true)) { Description = "Show the address bar above the page." },
            new PropertyDefinition(Keys.ShowNavigation, ValueKind.Bool, WorldValue.Of(true)) { Description = "Show the Back, Forward, Reload and Home buttons." },
            new PropertyDefinition(Keys.AllowNavigation, ValueKind.String, WorldValue.Of("any"), validator: OneOf(BrowserUrls.NavigationModes))
            {
                Description = "any lets the user go anywhere; same-site keeps them on the start page's site; none pins the start page.",
            },
            new PropertyDefinition(Keys.Zoom, ValueKind.Double, WorldValue.Of(100.0), validator: Range(25, 500)) { Description = "Page zoom in percent, 25 to 500." },
            new PropertyDefinition(Keys.PrivateSession, ValueKind.Bool, WorldValue.Of(false))
            {
                Description = "Use a private profile that keeps no cookies or sign-ins after the browser closes.",
            },
            new PropertyDefinition(Keys.CurrentUrl, ValueKind.String, WorldValue.Of(""), persisted: false) { Description = "The page shown now; not saved." },
            new PropertyDefinition(Keys.PageTitle, ValueKind.String, WorldValue.Of(""), persisted: false) { Description = "The title of the page shown now; not saved." },
            new PropertyDefinition(Keys.IsLoading, ValueKind.Bool, WorldValue.Of(false), persisted: false) { Description = "Whether a page is loading; not saved." },
            new PropertyDefinition(Keys.CanGoBack, ValueKind.Bool, WorldValue.Of(false), persisted: false) { Description = "Whether Back has somewhere to go; not saved." },
            new PropertyDefinition(Keys.CanGoForward, ValueKind.Bool, WorldValue.Of(false), persisted: false) { Description = "Whether Forward has somewhere to go; not saved." },
        ],
        [NavigatedSlot, TitleChangedSlot])
    {
        Category = Category,
        Icon = "Globe",
    };

    public void Register(IExtensionBuilder builder)
    {
        builder.AddType(Definition)
            .WithHandle((world, id) => new BrowserObject(world, id))
            .WithAction<BrowserObject>("useCurrentPage", "Use current page as start page", (browser, _) => Task.FromResult<object?>(browser.UseCurrentPageAsStart()));
        builder.AddRenderer(TypeKey, (context, id) => new BrowserView(context, id));
        builder.AddScriptImport("ObjectWorld.Extensions.Browser");
        builder.AddHelpResources(typeof(BrowserExtension).Assembly);
    }
}

/// <summary>Script handle for a Browser. The page itself can't be read from scripts.</summary>
public sealed class BrowserObject(WorldRuntime world, ObjectId id) : VisualObject(world, id)
{
    /// <summary>The start page: an http or https address, or about:blank. Reopening the world goes back to it.</summary>
    public string Url
    {
        get => GetString(BrowserExtension.Keys.Url);
        set => Set(BrowserExtension.Keys.Url, WorldValue.Of(value));
    }

    /// <summary>Whether the address bar is shown.</summary>
    public bool ShowAddressBar
    {
        get => GetBool(BrowserExtension.Keys.ShowAddressBar);
        set => Set(BrowserExtension.Keys.ShowAddressBar, WorldValue.Of(value));
    }

    /// <summary>Whether the Back, Forward, Reload and Home buttons are shown.</summary>
    public bool ShowNavigation
    {
        get => GetBool(BrowserExtension.Keys.ShowNavigation);
        set => Set(BrowserExtension.Keys.ShowNavigation, WorldValue.Of(value));
    }

    /// <summary>"any", "same-site" or "none".</summary>
    public string AllowNavigation
    {
        get => GetString(BrowserExtension.Keys.AllowNavigation);
        set => Set(BrowserExtension.Keys.AllowNavigation, WorldValue.Of(value));
    }

    /// <summary>Page zoom in percent, 25 to 500.</summary>
    public double Zoom
    {
        get => GetDouble(BrowserExtension.Keys.Zoom);
        set => Set(BrowserExtension.Keys.Zoom, WorldValue.Of(value));
    }

    /// <summary>Whether the browser uses a private profile that keeps nothing after it closes.</summary>
    public bool PrivateSession
    {
        get => GetBool(BrowserExtension.Keys.PrivateSession);
        set => Set(BrowserExtension.Keys.PrivateSession, WorldValue.Of(value));
    }

    /// <summary>The address of the page shown now, or "" before the first page loads.</summary>
    public string CurrentUrl => GetString(BrowserExtension.Keys.CurrentUrl);

    /// <summary>The title of the page shown now.</summary>
    public string PageTitle => GetString(BrowserExtension.Keys.PageTitle);

    /// <summary>Whether a page is loading.</summary>
    public bool IsLoading => GetBool(BrowserExtension.Keys.IsLoading);

    /// <summary>Whether Back has somewhere to go.</summary>
    public bool CanGoBack => GetBool(BrowserExtension.Keys.CanGoBack);

    /// <summary>Whether Forward has somewhere to go.</summary>
    public bool CanGoForward => GetBool(BrowserExtension.Keys.CanGoForward);

    /// <summary>What the methods throw while no page is shown.</summary>
    public const string NotLive = "The browser shows no page now: pages show in interact and run mode, once the world is trusted.";

    /// <summary>
    /// Goes to <paramref name="url"/>, by the address bar's rules: text without a scheme becomes
    /// https when it looks like a host name. Throws for other schemes and for sites
    /// <see cref="AllowNavigation"/> keeps out. The page loads after the script carries on; handle
    /// the <c>Navigated</c> slot to act on it.
    /// </summary>
    public void Navigate(string url)
    {
        if (!BrowserUrls.TryNormalize(url, out var target, out var error))
            throw new ArgumentException(error, nameof(url));
        if (BrowserController.Refusal(new BrowserSettings(Url, AllowNavigation, Zoom), target) is { } refused)
            throw new InvalidOperationException(refused);
        Send(c => c.Go(target));
    }

    /// <summary>Goes back a page, if there is one.</summary>
    public void Back() => Send(c => c.Back());

    /// <summary>Goes forward a page, if there is one.</summary>
    public void Forward() => Send(c => c.Forward());

    /// <summary>Loads the page again.</summary>
    public void Reload() => Send(c => c.Reload());

    /// <summary>Stops loading the page.</summary>
    public void Stop() => Send(c => c.Stop());

    /// <summary>Goes to the start page (<see cref="Url"/>).</summary>
    public void Home() => Send(c => c.Home());

    private void Send(Action<BrowserController> action)
    {
        if (!LiveBrowsers.IsLive(World, Id))
            throw new InvalidOperationException(NotLive);
        LiveBrowsers.Post(World, Id, action);
    }

    /// <summary>Copies <see cref="CurrentUrl"/> to <see cref="Url"/>; returns what happened, in words.</summary>
    public string UseCurrentPageAsStart()
    {
        var current = CurrentUrl;
        if (!BrowserUrls.IsLoadable(current))
            return "No page is shown yet.";
        Url = current;
        return $"Start page set to {current}.";
    }
}
