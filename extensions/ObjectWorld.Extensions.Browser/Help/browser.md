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
