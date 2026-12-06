---
id: types/label
types: label
path: Built-in types
keywords: label, text, caption
order: 40
---
# Label

Shows a line of text. `text` is what it says and `fontSize` how big (1 to 200).

```csharp
var label = World.Find<LabelObject>("Status");
label.Text = "Saved";
label.FontSize = 16;
```
