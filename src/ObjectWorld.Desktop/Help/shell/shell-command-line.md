---
id: shell/command-line
path: The shell
keywords: command line, arguments, safe-mode, no-extensions, library, settings, run, trust, locked, fullscreen
order: 100
---
# The command line

```text
ObjectWorld.Desktop [options] [world.oworld.json]
```

| Option | What it does |
|---|---|
| `world.oworld.json` | Imports the file into the library (untrusted) and opens it. |
| `--run <world>` | Starts in run mode. `<world>` is a library world's title or ID, or a file to import. |
| `--trust` | With `--run`: trusts that world. Only for your own worlds. |
| `--locked` | With `--run`: hides *Edit this world* and *Open…* and turns Esc/F5 off. Not a security feature. |
| `--fullscreen` | With `--run`: starts in full screen. |
| `--safe-mode` | Starts with behaviors off and clocks paused. |
| `--no-extensions` | Loads no extensions, e.g. when one breaks startup. |
| `--extensions <dir>` | Also looks for extensions in this folder. |
| `--trust-extension-folder <dir>` | Loads extensions from this folder without asking (for your own builds). |
| `--library <dir>` | Uses another library folder instead of `Documents\ObjectWorld`. |
| `--settings <file>` | Keeps favorites and layout in this file instead of your own settings. |
| `--secrets <file>` | Keeps secrets in this file instead of your own, e.g. for a test run. |
