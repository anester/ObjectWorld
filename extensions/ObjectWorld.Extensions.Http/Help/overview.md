---
id: objectworld.http/overview
keywords: http, rest, api, web, json, endpoint, request
order: 0
---
# HTTP / REST

Call web APIs and use their JSON as data. Two types, in the ribbon's **Web** group:

- an [HTTP endpoint](help:objectworld.http/endpoint) holds the base URL and credentials;
- an [HTTP request](help:objectworld.http/request) is one call under an endpoint. Its JSON becomes a
  table for grids, charts and lists.

**Permissions:** `uses: network`. Requests are sent only in trusted worlds.

## Setting up

1. Store the API key under **Tools → Secrets**, e.g. as `Bearer abc123` for an Authorization header.
2. Add an **HTTP endpoint**: set `baseUrl` (e.g. `https://api.example.com/v1/`) and pick the secret in
   `authSecret`. Change `authHeader` if the API expects e.g. `X-Api-Key`.
3. Add an **HTTP request**, pick the endpoint, set `path`, and click **Send** in the inspector.

Endpoints are **read-only** by default: only GET and HEAD are sent. Turn off `readOnly` to allow POST,
PUT, PATCH and DELETE.

## Troubleshooting

- **401 or 403:** the secret is missing, wrong, or sent in the wrong header. Check `authHeader` and
  that the secret's value includes any prefix such as `Bearer `.
- **The path leaves the endpoint's host:** a request can't point at another server. Make another
  endpoint for it.
- **No rows:** set `itemsPath` to where the list is in the response, e.g. `data.items`.
