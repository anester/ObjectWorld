# Spec 35: Forms

**Status:** agreed 2026-12-17. Depends on Spec 34 (table documents).
**Idea:** build a form from fields, fill it in, and send what was entered somewhere: a table in the world, or a behavior.

| Task | State |
|---|---|
| 35.1 Form object and field types | Done (fields are JSON, no Fields… dialog) |
| 35.2 Validation | Done (no Validate event: a Submitted behavior answers with message or error) |
| 35.3 Submit: append or update a table row | Done |
| 35.4 Submit: the Submitted event for behaviors | Done |
| 35.5 Edit the selected row of a grid | Done (unsaved changes are kept with a message, no confirm dialog) |
| 35.6 Sample, help, checks | Done (untrusted-world message and Escape-to-reset not covered by tests or built; no UI Automation walk) |

## 1. The Form object

- A visual **Form** control. Its fields are a list kept on the object (not separate controls), so a
  form is quick to build and edit in one place, with a **Fields…** editor: add, remove, reorder, and
  set each field's properties.
- Field types: text (one line or several), number, true/false, date, choice (a fixed list, or a list
  from a `source` column), and a read-only note for instructions.
- Each field has: `name` (the key), `label`, `type`, `required`, `default`, `help` (shown under it),
  and for text, `pattern` and `maxLength`; for numbers `min`, `max` and `step`; for dates `min` and `max`.
- Buttons: **Submit** and **Reset** (names and whether Reset shows can be set). Enter in a single-line
  field moves to the next field; Enter on the last one submits. `Escape` resets after a confirmation.
- The form reads like the rest of the app: labels beside or above fields (a setting), keyboard
  navigation, and Tab order as listed.
- Values can be bound out: `form.<field>` is readable by bindings and scripts while the user types
  (so another control can show a live preview), and `Values` returns them all.

## 2. Validation

- Checked when the user leaves a field and again on Submit. Errors show under the field, in words
  ("Enter a number between 1 and 10"), and Submit doesn't go while any exist; focus moves to the first.
- A script can add its own check: a `Validate` event whose behavior returns a message for a field or
  the whole form, shown the same way.
- Required fields are marked.

## 3. Submit to a table document

- Set **Target** to a table document (Spec 34) and a **Mode**:
  - **append:** adds a row, matching fields to columns by name; a missing column gets an empty value,
    an extra field is refused when the form is saved (so it's caught at design time).
  - **update:** needs a `key` column; finds the row whose key equals the form's key field and changes
    it; if there's none it says so (or adds one, if `upsert` is on).
- On success the form shows "Saved" and, by setting, resets or keeps its values.
- If the write is refused (limits, a type that doesn't fit, a read-only document), the form says why and
  keeps what was typed.

## 4. Submit to a behavior

- Every Submit raises **Submitted** with the values as a record, after validation passes and after the
  table target (if there is one) has been written. A behavior can then call HTTP, SQL, write state, send
  an alert, or anything a behavior can do.
- The behavior can answer with a message that the form shows ("Created ticket 42") or an error that
  keeps the values and lets the user try again.
- The Activity log notes each submit with the form's name and field names, never the values.
- Submit raises one event per click; the button disables while a behavior is running, so a double click
  can't send twice.

## 5. Edit the selected row

- Set a form's **Row source** to a grid (or any control that has a selected row). Selecting a row
  loads it into the form, and Submit then updates that row (Mode `update`, key from the row).
- With nothing selected, the form works in append mode (a "New" state), and a **New** button clears the
  selection.
- Unsaved changes ask before another row replaces them.
- A row from a table document edits in place; a row from any other source (a query) can only be loaded
  and sent to a behavior, since ObjectWorld doesn't know how to write it back.

## 6. Safety

- A form never sends anything outside the world by itself: it writes to a table document, or raises an
  event for a behavior, and behaviors have the world's usual limits and trust rules.
- Untrusted worlds: the form fills and validates, and its table target can be written (it's the world's
  own data), but Submitted behaviors don't run, and the form says so.
- Passwords: a text field can be `secret` (shown as dots, never saved in the world, never copied into
  the Activity log, and never written to a table document). It reaches a behavior only.

## 7. Not included

File uploads, multi-page wizards, conditional fields (show a field when another has a value), repeating
groups, forms for external SQL tables (a behavior does that), and printing.

## 8. Checks

- Each field type enforces its own rules; messages name the field and the limit.
- Submit appends and updates, with key and upsert; a refused write keeps the typed values.
- The Submitted event gets the values; a behavior's answer shows on the form; a double click sends once.
- A secret field never lands in the world file, a table document or the Activity log (tested by reading all three).
- Selecting a grid row fills the form; Save changes that row only; unsaved changes prompt.
- UI Automation walk: fill a form, see an error, submit, see the row in a grid, edit it, submit again.
