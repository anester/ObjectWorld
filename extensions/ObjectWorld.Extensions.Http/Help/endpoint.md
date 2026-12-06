---
id: objectworld.http/endpoint
types: http.endpoint
keywords: endpoint, base url, auth, header, secret, timeout
order: 10
---
# HTTP endpoint

Where requests go and how they log in. Nonvisual: it shows only in the explorer.

- `baseUrl`: every request's path is resolved under it, and may not leave its host.
- `authHeader` and `authSecret`: the header that carries the secret, and the secret's name.
- `headers`: extra headers sent with every request. Not for secrets.
- `timeoutSec`: how long to wait, 1 to 600 seconds.
- `readOnly`: only send GET and HEAD (the default).

Scripts can call the endpoint directly:

```csharp
var api = World.Find<HttpEndpointObject>("Weather API");
var today = await api.GetJsonAsync("forecast/today", CancellationToken);
World.Find<LabelObject>("Forecast").Text = today.ToString();
```
