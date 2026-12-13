# Spec 11: Internal web browser

**Status:** agreed 2026-12-09.
**Idea:** a Browser control that shows live web pages inside the world, with an optional address
bar, so a world can surf the web, embed a dashboard, or show documentation next to its data.

| Task | State |
|---|---|
| 11.1 Spike: WebView2 inside the Avalonia canvas | Done (findings in §1.1) |
| 11.2 Extension project, manifest, the Browser type and its handle | Done |
| 11.3 The view: address bar, navigation, the design-mode stand-in | Done (Clear browsing data moves to 11.4 with the profile) |
| 11.4 Trust, allowed schemes, downloads, pop-ups, profile | Done |
| 11.5 Scripts and events | Done |
| 11.6 Sample, help, UI Automation check | Done |

Deviations: the sample's bookmarks are a Radio group (a List needs a data source); "Clear browsing
data" lives in 11.4 with the profile; the airspace swap applies to Windows painted above the
browser's own window, as §3 describes, not to every overlapping object.

## 1. Which browser (11.1)

- **Engine:** Microsoft Edge **WebView2** (`Microsoft.Web.WebView2`, BSD-3-Clause; pin the exact
  version in `Directory.Packages.props` and add it to `THIRD-PARTY-NOTICES.md`). It uses the
  Evergreen WebView2 Runtime that ships with Windows 10 and 11, so nothing extra is installed or
  bundled.
- **Hosting:** Avalonia has no built-in browser in the version we use. The view hosts a WebView2
  controller in a child HWND through Avalonia's `NativeControlHost`.
- **The spike** proves, before anything else is built:
  - a page loads and is usable inside a Panel on the canvas;
  - the native window follows the control's position and size, including inside a scrolled panel,
    a Tabs page, a Window (Spec 10) and run mode's `LayoutTransformControl` scaling;
  - it's hidden when its object or an ancestor is hidden or on another tab;
  - it's disposed cleanly when the object is deleted or the world closes.

  If `LayoutTransformControl` scaling can't be matched, run-mode scaling is not applied to browsers
  (they keep their unscaled size, centered in their scaled bounds) and that's recorded as a
  deviation.
- **No WebView2 Runtime:** the control shows "Microsoft Edge WebView2 Runtime is not installed" with
  a link to Microsoft's download page (opened in the default browser, through `OpenUrl`). Nothing
  crashes.

### 1.1 Spike findings (2026-12-09)

A throw-away Avalonia 12.2.1 app (built in `%TEMP%`, deleted afterwards) hosted
`Microsoft.Web.WebView2` 1.0.3179.45 against the installed Evergreen Runtime 158.0.4370.61, with a
loopback `HttpListener` page and a user-data folder under `%TEMP%`. All checks passed:

- **Hosting:** a `NativeControlHost` subclass creates its own child HWND (a registered window class
  whose `WM_SIZE` sets `CoreWebView2Controller.Bounds` to the client rect) and creates the controller
  in it. The page loads and runs script. The extension can target plain `net10.0`: the package's
  `netcoreapp3.0` `Microsoft.Web.WebView2.Core.dll` is all it needs (the WPF/WinForms references
  the package adds must be removed to keep the build warning-free).
- **The app needs a manifest:** Avalonia refuses to create native control hosts ("Application
  manifest with supported OS list might be required"), so `ObjectWorld.Desktop` gets an
  `app.manifest` declaring Windows 10/11 support.
- **Position and size** follow the control exactly, also inside a scrolled `ScrollViewer` and a
  `LayoutTransformControl` (the HWND gets the scaled bounds). Setting `ZoomFactor` to the scale makes
  the page content match, so **run-mode scaling is applied; no deviation needed**.
- **Clipping is not done by Avalonia:** a browser scrolled partly or fully out of its viewport still
  draws over the rest of the window. The view clips the HWND with `SetWindowRgn` to the visible part
  (the intersection of its ancestors that clip), recomputed whenever the position changes; a fully
  clipped browser is hidden. Avalonia's own holder window around the HWND needs the same region,
  or it paints black where the page was cut away.
- **Hiding:** the HWND is hidden when the control or an ancestor is hidden.
- **Tabs:** switching tabs detaches the control and Avalonia calls `DestroyNativeControlCore`. To keep
  the page (and its history) the view **parks** the HWND under a hidden window instead of destroying
  it, and re-parents it on the next attach. The controller is really closed only when the object is
  deleted or the world closes.
- WebView2 prints a harmless "Failed to unregister class Chrome_WidgetWin_0" line at process exit.

## 2. The extension (11.2)

- **Project:** `extensions/ObjectWorld.Extensions.Browser`, built like the others, with tests in
  their own project. Windows only, like the app.
- **Manifest:** ID `objectworld.browser`, `"uses": ["network"]`, type `browser.browser`
  ("Browser"), category *Web*. The ribbon shows it in a **Web** group.
- It's an extension, not a built-in, because it's native, network-facing and Windows-specific; a
  world that uses it shows the usual placeholder where the extension is missing.

| Property | Kind | Notes |
|---|---|---|
| geometry | the usual, with docking (Spec 9) | default 640 × 480 |
| `url` | String | the start page; `http`, `https` or `about:blank`. Default `about:blank` |
| `showAddressBar` | Bool | default true |
| `showNavigation` | Bool | Back, Forward, Reload, Home; default true |
| `allowNavigation` | String, `OneOf("any", "same-site", "none")` | default `any`. `same-site` keeps the user on the start page's site; `none` pins the page |
| `zoom` | Double, 25–500 (%) | default 100 |
| `privateSession` | Bool | default false; true uses an in-memory profile (§4) |
| `currentUrl`, `pageTitle`, `isLoading`, `canGoBack`, `canGoForward` | runtime-only status | |

`currentUrl` is not saved. Reopening a world goes back to `url`. A "Use current page as start page"
inspector action copies it.

## 3. The view (11.3)

```
┌──────────────────────────────────────────────────────┐
│ ←  →  ⟳  ⌂ │ https://example.com/docs            │ ⋯ │  address bar (32px)
├──────────────────────────────────────────────────────┤
│                                                      │
│                    the web page                      │
│                                                      │
└──────────────────────────────────────────────────────┘
```

- The address bar takes a URL, or text without a scheme, which becomes `https://<text>` if it looks
  like a host name. Anything else is not searched for; it shows "Enter a web address". (A search
  engine choice is later.)
- **⋯ menu:** Open in default browser, Copy address, Zoom, Clear browsing data.
- **Design mode:** the live page is replaced by a stand-in (a captured snapshot of the last page if
  there is one, otherwise a globe icon and the start URL), because a native window would swallow
  the pointer and draw over the selection handles. So the browser selects, drags, resizes and
  docks like any control. Interact and run mode show the live page.
- **Airspace:** a native window always draws above the Avalonia canvas. Objects placed *over* a
  browser are hidden behind it in interact mode. The inspector warns when a visible object overlaps
  a browser ("Shown behind the browser in interact mode"). Menus, dropdowns and tooltips are
  separate pop-up windows and are not affected. A Window (Spec 10) dragged over a browser in another
  Window is the main case: while one window overlaps another's browser, that browser is swapped
  for its snapshot until the overlap ends.

## 4. Safety (11.4)

- **Trust:** in an untrusted world the browser shows "Web pages are off until you trust this world"
  with a **Load this page** button. One click loads it for this session; the URL is shown first.
  Safe mode never loads pages. The extension approval itself (E1) is the other gate.
- **Schemes:** only `http`, `https` and `about:blank` are loaded. `file:`, `javascript:` and others
  are cancelled in `NavigationStarting`. Custom protocols (`mailto:`, `ms-settings:` …) are
  refused; the status bar says so.
- **Downloads** are blocked in this version, with the message "Downloads are off in ObjectWorld's
  browser: use Open in default browser".
- **Pop-ups** (`window.open`, `target=_blank`) open in the same browser control, subject to
  `allowNavigation`.
- **Permissions** (camera, microphone, location, notifications, clipboard read) are denied without
  asking.
- **Profile:** one WebView2 user-data folder for the app, under
  `%LOCALAPPDATA%\ObjectWorld\Browser`, so sign-ins persist across worlds. `privateSession` uses an
  InPrivate profile that's dropped when the control closes. **Clear browsing data** clears the
  shared profile after confirming. The browser offers to save passwords in that profile (not in a
  private session).
- **`--browser-data <dir>`** on the command line moves the user-data folder, like `--settings`
  moves the settings file. Without it, a `--settings` file outside the default location puts the
  folder next to that file (`<settings name>.browser`), so a test instance never shares the user's
  profile. The UI Automation check passes a folder under `%TEMP%`.
- **No bridge** between pages and the world: no host objects are exposed to page script, and
  `postMessage` from pages is ignored. Scripts can't read page content (§5).
- **Tests and checks** never browse the internet. They serve pages from a local `HttpListener` on
  `127.0.0.1` (a random free port) and point a per-test user-data folder at `%TEMP%`. Any URL a test
  or check navigates to is a `127.0.0.1` URL or `about:blank`.

## 5. Scripts and events (11.5)

**Script handle `BrowserObject`:**
- properties: `Url` (the start page), `CurrentUrl`, `PageTitle`, `IsLoading`, `CanGoBack`,
  `CanGoForward`;
- methods: `Navigate(url)`, `Back()`, `Forward()`, `Reload()`, `Stop()`, `Home()`.

`Navigate` follows the same rules as the address bar and throws for refused schemes. In an untrusted
world behaviors don't run anyway.

**Slots:** `Navigated` (`Event.Data` = `{ url, title, ok, status }`), `TitleChanged`.

Running JavaScript in the page (`ExecuteScript`) is deliberately left out of this version.

## 6. Tests, sample and help (11.6)

- **Unit tests:**
  - URL normalization in the address bar;
  - scheme and `allowNavigation` rules;
  - the untrusted gate;
  - property validation.

  These run against an `IWebViewHost` abstraction with a fake, so no WebView2 is needed.
- **Integration tests** (WebView2 in a real window, local `HttpListener` pages): navigation, Back and
  Forward, `Navigated` data, a blocked `file:` URL, a blocked download, a pop-up staying in the
  control. They're skipped with a clear reason when the WebView2 Runtime is missing.
- **Sample:** a "Docs browser" world: a Browser docked fill with a list docked left of a few
  bookmark URLs; selecting one navigates.
- **Help:** a Browser reference topic and a short "What the browser won't do" topic (§4).
- **UI Automation** (`scripts/uia-check-browser.ps1`): open the sample pointed at a local
  `HttpListener` page, trust it, navigate through the address bar's `ValuePattern`, and check the
  page title appears in the control's status.

## 7. Later

- `ExecuteScript` and a page-to-world message bridge, both only in trusted worlds.
- Downloads into a chosen folder.
- A search engine for address-bar text.
- Tabs inside the browser control.
