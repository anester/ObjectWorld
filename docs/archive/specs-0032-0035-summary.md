# Specs 32 to 35: done

## What was built
- **Spec 32 (state finish):** `{state:Object.key}` bindings, a State table data source, export and import of state with a world, a World state page (clear, open folder), and explorer memory kept in state.
- **Spec 33 (ribbon sections and menus):** right-click on the canvas in both modes with Add here, ribbon sections (create, rename, icon, drop tools in, delete), more object-menu actions, and a Tools panel row menu.
- **Spec 34 (documents):** Document and Document editor types (text, Markdown, HTML, XML, table), limits (2 MB each, 20 MB per world, tables 50,000 rows by 100 columns), a typed table grid, CSV export, `Docs` for scripts, `{doc:Name.content}` bindings, table documents as data sources, and a secret-looking-text warning.
- **Spec 35 (forms):** a Form control with six field types, validation, submit to a table document (append, update, upsert) and to a behavior, a live `values` map, and editing the selected grid row.
- Samples: `samples/documents.oworld.json` and `samples/forms.oworld.json`. Help topics for the new types.

## Deferred
- Spec 33: browser actions, chart copy-as-image and clear selection, behaviors' Run now, a "caused by menu" label, drop-target highlight.
- Spec 34: CSV import dialog (the import logic and type guessing exist and are tested), cell copy/paste, column rename and reorder UI, frozen column, a draggable split.
- Spec 35: a Fields… editor dialog, a `Validate` event, Escape to reset, a confirm prompt for unsaved changes.

## Deviations (simplest choice taken)
- A table document stores `columns` as `name:type` lines and its rows as header-less CSV in `content`.
- The HTML preview is a safe subset converted to Markdown (scripts, styles and frames dropped, images shown as alt text, only http/https links).
- No world-format version bump for documents; older builds keep them as read-only placeholders.
- The string value ceiling rose to 4 MiB; per-property limits keep the lower caps.
- Explorer double-click to open a document is replaced by the object menu item "Open in editor".
- Form fields are JSON in the inspector; a Submitted behavior answers through `message` or `error`; unsaved changes are kept with a message.

## Check by hand
- Everything was tested headless or against fakes. No UI Automation walk was run for Specs 33 to 35.
- Visual: ribbon sections and real drag and drop into them, the right-click menus on the canvas, the Document editor (split preview, grid editing, filter and sort), and the Form layout, error text and button states.
- A real click on a Form's Submit with a Submitted behavior that sets `message` (the headless tests use set values).
- The untrusted-world message on a Form (built, not tested).
- Opening both new samples from File → Import.
