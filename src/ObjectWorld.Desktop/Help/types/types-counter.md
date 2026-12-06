---
id: types/counter
types: counter
path: Built-in types
keywords: counter, number, count, variable, state
order: 200
---
# Counter

A nonvisual whole number (`value`), handy for keeping state between behaviors. It shows only in
the explorer.

```csharp
var visits = World.Find<CounterObject>("Visits");
visits.Value++;
Print($"Visit number {visits.Value}");
```
