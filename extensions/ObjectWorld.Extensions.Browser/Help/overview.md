---
id: objectworld.browser/overview
keywords: browser, web, internet, webview2, page
order: 0
---
# Browser

Show live web pages inside the world with a [Browser](help:objectworld.browser/browser) control,
optionally with an address bar and Back, Forward, Reload and Home buttons. It uses Microsoft Edge
WebView2, which ships with Windows 10 and 11.

- Only `http`, `https` and `about:blank` pages load; `file:` and other addresses are refused.
- Nothing is downloaded, and pages can't reach the world's objects or scripts.

**Permissions:** `uses: network`. No page loads until the world is trusted.

Try **File → Open sample world → Docs browser sample**, and read
[What the browser won't do](help:objectworld.browser/limits).
