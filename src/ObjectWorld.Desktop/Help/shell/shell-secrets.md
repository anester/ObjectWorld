---
id: shell/secrets
path: The shell
keywords: secrets, password, connection string, api key, dpapi
order: 80
---
# Secrets

**Tools → Secrets** keeps connection strings and API keys encrypted for your Windows account. A world
stores only a secret's **name**: properties that take a secret show a picker, and the value is never
displayed again.

Values are masked (`••••••`) in Diagnostics and workspace output, even if code prints them by
mistake. Scripts can read a secret in a trusted world:

```csharp
var key = Secrets.Has("weather-api") ? Secrets.Get("weather-api") : "";
```
