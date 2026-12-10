---
id: objectworld.browser/browser
types: browser.browser
keywords: browser, web, page, url, address, webview2
order: 10
---
# Browser

Shows live web pages inside the world through Microsoft Edge WebView2.

- **Start page** (`url`): an `http` or `https` address, or `about:blank`. Reopening the world
  goes back to it.
- **allowNavigation**: `any`, `same-site` (stay on the start page's site) or `none` (pin the page).
- **zoom**: page zoom in percent, 25 to 500.
- **privateSession**: keep no cookies or sign-ins after the browser closes.

In design mode the browser shows a stand-in (a globe and the start page), so it can be selected,
moved, resized and docked like any control.

The address bar takes an address, or a host name such as `example.com`, which gets `https://`.
Nothing else is searched for. **⋯** offers Open in default browser, Copy address, Zoom and Clear
browsing data. The inspector's **Use current page as start page** copies the page shown now into
`url`.

## Scripts

`BrowserObject` has `Url` (the start page), `CurrentUrl`, `PageTitle`, `IsLoading`, `CanGoBack` and
`CanGoForward`, and the methods `Navigate(url)`, `Back()`, `Forward()`, `Reload()`, `Stop()` and
`Home()`. `Navigate` follows the address bar's rules and throws for addresses the browser won't
open. The methods need a page on show (interact or run mode, trusted world); the page loads after
the script carries on.

```csharp
var docs = World.Find<BrowserObject>("Docs");
docs.Navigate("docs.example.com/start");
```

Scripts can't read the page or run JavaScript in it.

## Navigated and TitleChanged

**Navigated** runs after each page load. `Event.Data` is a map with `url`, `title`, `ok` (whether
it loaded) and `status` (the HTTP status, or 0). **TitleChanged** gets `{ title }`.

```csharp
if (Event.Data is MapValue page && page.Entries.TryGetValue("title", out var title))
    World.Find<LabelObject>("Title").Text = title.AsString();
```

See also [What the browser won't do](help:objectworld.browser/limits).
