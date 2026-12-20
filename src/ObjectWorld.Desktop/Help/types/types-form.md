---
id: types/form
types: form
path: Built-in types
keywords: form, fields, validation, submit, table, document, row, required, secret
order: 172
---
# Form

A form built from a list of **fields**. Fill it in, and Submit writes the values to a table document and
raises **Submitted** for a behavior. Nothing leaves the world by itself.

The fields are JSON in the `fields` property (a **Fields…** editor is not built yet):

```json
[
  {"name": "name", "label": "Name", "required": true, "maxLength": 40},
  {"name": "qty", "type": "number", "min": "1", "max": "10", "default": "1"},
  {"name": "due", "type": "date", "min": "2026-01-01"},
  {"name": "kind", "type": "choice", "choices": "retail|trade"},
  {"name": "pin", "type": "text", "secret": true},
  {"name": "intro", "type": "note", "label": "Fill this in."}
]
```

| Field property | Meaning |
|---|---|
| `name` | The key (letters, digits, underscores). Matches a table column by name. |
| `label`, `help` | The text above or beside the field, and a line under it. |
| `type` | `text` (default), `number`, `bool`, `date`, `choice` or `note` (instructions only). |
| `required`, `default` | A required field is marked `*`. |
| `pattern`, `maxLength`, `multiline` | Text: a regular expression the whole value must match, a length limit, several lines. |
| `min`, `max`, `step` | Numbers (`step` counts from `min`) and dates (`yyyy-MM-dd`). |
| `choices` | A choice's values, separated by `\|`. |
| `secret` | Shown as dots; never saved in the world, never written to a table, never in the Activity log. It reaches a Submitted behavior only. |

**Checking.** A field is checked when you leave it and again on Submit; errors show under the field in
words, Submit doesn't go while any exist, and focus moves to the first. Enter in a one-line field moves to
the next field, and on the last one submits.

**Submit to a table.** Set the `target` reference to a table document. `mode` `append` adds a row (fields
match columns by name; the form tells you at design time about fields without a column). `update` finds the
row whose `key` column equals the form's `key` field and changes it, or says there is none (`upsert` adds
one). If the write is refused (a limit, a type that doesn't fit, a read-only document) the form says why and
keeps what was typed.

**Editing the fields.** Right-click the form and choose **Fields…**: add, remove and reorder fields, and set each one's name, label, type, whether it is required, its default and its choices (a|b|c). Settings the dialog doesn't show (pattern, limits and so on) are kept; edit those in the `fields` property.

**Your own check.** Bind a behavior to **Validate** for rules the field settings can't say. It is raised when a field is left (and passes) and when Submit is pressed, with `field` (the field just left, empty on Submit) and `values` (all but the secret ones). Answer by setting the form's `invalid` property to a message, which refuses Submit and shows as an error, or to an empty text when all is well. The behavior runs apart from the form, so Submit uses its answer to the values it last saw. **Escape** puts every field back to its default.

**Submit to a behavior.** Every Submit raises **Submitted** with the values as a record, after the table
write. The behavior can answer: set `message` (shown under the form) or `error` (shown as an error, values
kept). Submit stays off until it answers, or two seconds pass, so a double click sends once. The Activity log
notes each submit with the form's name and the field names, never the values. In an untrusted world the
behavior doesn't run and the form says so; the table is still written.

```csharp
var order = World.Find<FormObject>("Order");
var values = (MapValue)Event.Data!;
var qty = values.Entries["qty"].AsDouble();
order.Message = qty > 5 ? "Big order" : "Thanks";
```

**Live values.** While typing, `values` holds the fields (secrets left out): a label can show
`{Order.values.name}`.

**Edit the selected row.** Set `rowSource` to a data grid. Selecting a row loads it, and Submit updates it
(set `key`). **New** clears the selection so the next Submit adds a row. Unsaved changes aren't replaced by
another row: Submit or Reset first. A row from a query can only be loaded and sent to a behavior.
