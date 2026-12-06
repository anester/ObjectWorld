---
id: objectworld.http/request
types: http.request
keywords: request, get, post, path, query, parameters, body, json, itemspath, completed, failed
order: 20
---
# HTTP request

One call under an endpoint. Its response becomes a table for grids, charts and lists.

- `method`: `GET` by default.
- `path`: under the endpoint's base URL, e.g. `orders/{{id}}`. `{{name}}` placeholders take their
  values from `parameters`, URL-encoded.
- `query`: query-string values. `body` and `contentType`: what to send; placeholders in the body are
  JSON-escaped.
- `itemsPath`: where the rows are in the JSON response, e.g. `data.items`. Empty uses the whole
  response.
- `maxRows`, and `autoRun` / `refreshSec` to send it automatically.
- Status (not saved): `lastStatus`, `rowCount`, `elapsedMs`, `lastError`.

**Completed** fires after a successful send, **Failed** after an error.

```csharp
// On a dropdown's Changed: fetch the orders with that status.
var orders = World.Find<HttpRequestObject>("Orders");
orders.SetQuery("status", Event.Data?.AsStringOrNull() ?? "");
var table = await orders.RunAsync(CancellationToken);
Print($"{table.RowCount} orders");
```
