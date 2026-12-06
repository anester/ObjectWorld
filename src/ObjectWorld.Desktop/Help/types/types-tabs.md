---
id: types/tabs
types: tabs
path: Built-in types
keywords: tabs, pages, tab control, container
order: 30
---
# Tabs

A container with pages. `tabs` lists the page titles and `selectedIndex` is the page shown (0 is the
first). Each child's `tab` property, in the inspector's Layout section, says which page it's on; new
and pasted objects go on the page being shown.

In interact mode, clicking a page header raises **SelectionChanged** with the new index in
`Event.Data`. A script setting `SelectedIndex` doesn't. Pages scroll like panels.

```csharp
// On SelectionChanged: show which page is open.
World.Find<LabelObject>("Page").Text = $"Page {Event.Data!.AsInt() + 1}";
```
