# Spec 9: Docking

**Status:** agreed 2026-12-09.
**Idea:** an object can be docked to an edge of its container, fill it, or sit in its center, so
layouts follow the size of the container instead of fixed `x`/`y` positions. Works in every
container: the desktop, Panel, Group box, Tabs pages, and the Window container (Spec 10).

| Task | State |
|---|---|
| 9.1 The `dock` and `margin` properties and the layout rules | Done |
| 9.2 The layout in the view: every container docks its children | Done |
| 9.3 Design mode: the dock picker, resizing a docked object, no dragging | Done (one corner handle for `center`, see the log) |
| 9.4 Script handles: `Dock`, actual bounds | Done |
| 9.5 A sample, help, UI Automation check | Done (the sample uses a Panel instead of a grid, see the log) |

## 1. What can dock

- **Every visual object** gets the docking properties, like the `tab` property today (in the
  Layout section of the inspector). The parent must be a container (`IsContainer`): the desktop, a
  Panel, a Group box, Tabs, a Window, or an extension's container type.
- This is wider than "containers can dock". A docked grid or chart is as useful as a docked panel,
  and one rule for everything is simpler. Docking a Panel that holds its own docked children is how
  nested layouts are built.
- Extensions get it for free: `Geometry(…)` adds the properties, so every type with geometry has
  them.

## 2. Properties (9.1)

| Property | Kind | Notes |
|---|---|---|
| `dock` | String, `OneOf("none", "fill", "left", "right", "top", "bottom", "center")` | default `none`: today's behavior, placed by `x`/`y` |
| `margin` | Double, 0–1000 | default 0. Space kept around the object when it's docked |

The container gets `padding` (Double, 0–1000, default 0): space kept inside its edges for docked
children. Undocked children ignore it, as today.

## 3. The layout rules (9.1)

The rules are the familiar "dock panel" ones, applied in **child order** (the explorer's order,
which is z-order):

1. Start with the container's client area minus its `padding`.
2. For each docked child in order:
   - `left` / `right`: it takes its own `width` (plus margins) from that side of what's left, and
     the full remaining height.
   - `top` / `bottom`: it takes its own `height` from that side, and the full remaining width.
   - `fill`: it takes all the remaining space. Further `left`/`right`/`top`/`bottom` children after
     a `fill` get no space and are reported in the inspector ("No room left: an earlier object
     fills the container").
   - `center`: it keeps its own `width` and `height` and is centered in the remaining space, without
     taking any of it. Several centered objects stack on top of each other.
3. Undocked children are placed by `x`/`y` as today, relative to the container's top-left corner,
   and are drawn by z-order with the docked ones. They are not pushed aside by docked children.

- **Sizes never go below 0.** When the container is too small, the last docked children shrink to
  0 and are hidden.
- **Scrolling containers** (`scroll` other than `none`): docking uses the visible area, not the
  scroll extent. The scroll extent still covers the undocked children.
- **Tabs:** each page is docked separately. Only children on the page (`tab`) take part.
- **The desktop** docks against its actual size, so with `desktopSize = stretch` (Spec 8) docked
  objects follow the window.

## 4. Stored versus actual geometry (9.2)

Docking never writes `x`, `y`, `width` or `height`. Resizing a window must not make the world dirty
or flood the undo history.

- A docked object's stored values keep their meaning where they're used: `width` for
  `left`/`right`, `height` for `top`/`bottom`, both for `center`. The rest are ignored while docked
  and come back when `dock` is set to `none`.
- The **actual bounds** are computed by the container's view (a `DockLayout` helper in
  `ObjectWorld.Extensibility.Avalonia`, so extension containers can use it too) and published as
  runtime-only state: `actualX`, `actualY`, `actualWidth`, `actualHeight`. Undocked objects report
  their stored geometry.
- Setting `dock` to `none` copies the actual bounds into `x`/`y`/`width`/`height` in the same
  command, so the object stays where the user saw it.
- The `DockLayout` rules are a pure function (container size, padding, children in order → bounds),
  tested without a UI.

## 5. Design mode (9.3)

- **The dock picker:** the inspector shows `dock` as a small cross of buttons (top, left, center,
  right, bottom, with fill in the middle ring and none beside it) rather than a dropdown. The canvas
  context menu gets **Dock** with the same choices.
- **Moving:** a docked object can't be dragged; the pointer shows "docked" and the status bar says
  "Docked left: set Dock to None to move it freely". It can still be reordered in the explorer,
  which changes the docking order.
- **Resizing:** only the free edge has a handle: the right edge of a `left` object, the top edge of
  a `bottom` object, and so on. It changes the stored `width` or `height`. `fill` has no handles;
  `center` has all four, resizing symmetrically.
- **Dropping into a container** keeps `dock`. Moving a docked object to another container through
  the explorer keeps it docked there.
- Selection outlines and handles use the actual bounds.

## 6. Scripts (9.4)

- `VisualObject` gains `Dock` (string, get and set), `Margin`, and `ActualX`, `ActualY`,
  `ActualWidth`, `ActualHeight` (read only). Containers gain `Padding`.
- In-string completion (Spec 4 §7) offers the dock values.

## 7. Persistence

- New properties come with defaults, so old worlds load unchanged with `dock = none`.
- The actual bounds are not persisted.

## 8. Tests, sample and help (9.5)

- **Unit tests** for `DockLayout`:
  - each side, fill, center;
  - the order of children;
  - margins and padding;
  - a container too small;
  - children after a fill;
  - scrolled containers;
  - Tabs pages.
- **View tests (headless):** resizing a container updates its children's actual bounds without a
  command; setting `dock = none` keeps the object in place; design-mode handles are only on the free
  edge.
- **Sample:** an "App layout" world with `desktopSize = stretch` (Spec 8): a header docked top, a
  navigation list docked left, a status bar docked bottom, and a grid filling the rest.
- **Help:** a "Docking" topic and the Layout section in each reference topic.
- **UI Automation** (`scripts/uia-check-docking.ps1`): open the sample, resize the window, and check
  through the automation bounds that the docked objects follow it.

## 9. Later

- Anchors (keep a fixed distance to chosen edges) for undocked objects.
- Splitters between docked objects that the user can drag in interact mode.
- Stack and grid layouts.
