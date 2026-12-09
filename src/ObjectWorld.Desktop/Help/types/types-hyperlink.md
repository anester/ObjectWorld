---
id: types/hyperlink
types: hyperlink
path: Built-in types
keywords: hyperlink, link, url, browser, web
order: 180
---
# Hyperlink

A link with `text` and a `url`. Clicking it in interact mode raises **Click** and opens `http` and
`https` links in your browser; other kinds of link are refused.

```csharp
var link = World.Find<HyperlinkObject>("Docs");
link.Text = "Project site";
link.Url = "https://example.com";
```

## Layout

`x`, `y`, `width` and `height` place the object; `dock` and `margin` dock it in its container instead (see [Docking](help:shell/docking)).
