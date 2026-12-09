---
id: types/image
types: image
path: Built-in types
keywords: image, picture, photo, png, jpeg
order: 170
---
# Image

Shows a local PNG, JPEG, BMP or GIF file. `path` is the file; a relative path starts at the world
file's folder. `stretch` is `uniform`, `fill` or `none`. A missing file or a web address shows a note
instead. Clicking it raises **Click**.

With the Files extension, its `file` reference can point at a File object; the image then shows that
file and reloads when it changes.

```csharp
World.Find<ImageObject>("Logo").Path = "logo.png";
```

## Layout

`x`, `y`, `width` and `height` place the object; `dock` and `margin` dock it in its container instead (see [Docking](help:shell/docking)).
