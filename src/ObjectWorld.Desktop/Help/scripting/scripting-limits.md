---
id: scripting/limits
path: Scripting
keywords: limits, queue, failures, disabled, chain, capacity, quotas
order: 80
---
# Limits

| Limit | Value | What happens |
|---|---|---|
| Behavior budget | 5 s | `CancellationToken` is signalled; code that ignores it keeps running. |
| Failures in a row | 3 | The slot is turned off, with the error in Diagnostics. |
| Code that no longer compiles | 1 | The slot is turned off right away. |
| Chain of behaviors | 8 hops | The chain stops with a warning. |
| Script queue | 256 | More events are dropped with a warning. |
| Clock ticks | 1 at a time | Extra ticks are skipped; a Tick behavior never overlaps itself. |
| Text value | 1,000,000 characters | The write is refused. |
| List or map | 10,000 entries, 32 deep | The write is refused. |

Exceptions are logged in Diagnostics with the object and slot. Turn a slot back on with its check
box in the inspector once it's fixed.
