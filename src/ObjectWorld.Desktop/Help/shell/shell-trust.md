---
id: shell/trust
path: The shell
keywords: trust, untrusted, safe mode, security, permissions, banner
order: 70
---
# Trust and safe mode

Behaviors are C# and run with **your full user permissions**: they can read files, use the network
and start programs. Only trust worlds you would run as a program.

- Worlds you create, duplicate or open as samples are **trusted**.
- **Imported** worlds start **untrusted**: their behaviors, clocks, data sources and file watchers
  don't run, and a banner offers **Trust this world**. Trust is remembered for that world.
- If a world's behavior code is changed outside ObjectWorld, it becomes untrusted again.

**Safe mode** stops every authored behavior and pauses clocks and auto-refresh, in any world. Turn it
on with **Safe mode** in the ribbon's Mode group (or ☰ in run mode), or start with `--safe-mode`. Use it to rescue a world whose behaviors
misbehave: open it, fix or turn off the behavior, then leave safe mode. Workspace runs still work.
