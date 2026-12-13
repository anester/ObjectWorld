---
id: types/statuslight
types: statuslight
path: Built-in types
keywords: status, light, indicator, health, traffic light, colour, color, green, red
order: 167
---
# Status light

A round light with a text beside it, so the state doesn't rest on colour alone.

- `text`: what the light is about, or its state.
- `color`: a name such as `green`, `orange`, `red` or `gray`, or `#RRGGBB`.

Bind the colour to what it shows, for example:

```
{Shop.restarts > 3 ? "red" : "green"}
```

Clicking it (in interact mode) raises **Click**.

## Layout

`x`, `y`, `width` and `height` place the object; `dock` and `margin` dock it in its container instead (see [Docking](help:shell/docking)).

`enabled` greys it out and `tooltip` adds a hover text, as for every object.
