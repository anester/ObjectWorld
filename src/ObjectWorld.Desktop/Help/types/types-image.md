---
id: types/image
types: image
path: Built-in types
keywords: image, picture, photo, png, jpeg
order: 170
---
# Image

Shows a picture: PNG, JPEG, BMP or GIF. It comes from one of these, the first that is set:

- `worldFile`: a picture in the **world's files**. It travels with the world. Pick it with **Choose…**, or drag a picture from the
  **Files** pane to the desktop to make an Image. In an app it can be one of the app's files, or the world's as far as the app's
  `filesAccess` allows.
- `file`: a File object of the Files extension; the image reloads when that file changes.
- `path`: a file on this computer; a relative path starts at the world file's folder. Right-click the image and choose **Copy into
  world** to make it one of the world's files (in `/Images`). That never happens by itself.
 `stretch` is `uniform`, `fill` or `none`. A missing file or a web address shows a note
instead. Clicking it raises **Click**.

```csharp
World.Find<ImageObject>("Logo").Path = "logo.png";
```

## Layout

`x`, `y`, `width` and `height` place the object; `dock` and `margin` dock it in its container instead (see [Docking](help:shell/docking)).
