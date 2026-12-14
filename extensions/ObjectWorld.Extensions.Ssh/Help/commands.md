---
id: ssh-commands
types: ssh.command
path: SSH hosts
keywords: ssh, command, run, restart, service, script, fields
order: 352
---
# Saved commands and restarting services

A host is read-only until you turn its `readOnly` off. Every change then asks first, showing exactly
what will be sent, and is recorded in `activity.log` in the data folder.

**SSH command** keeps a `command` for a `host`. Its fields are the `values` (name → value); the command
reads them as shell variables, so put them in double quotes:

```text
du -sh "$folder"
```

Each value is quoted for the remote shell and set before the command; it is never put into the command's
text. **Run** runs it and keeps what it printed in `output`. From a script:

```csharp
var command = World.Find<CommandObject>("DiskUse");
var printed = await command.RunAsync(new Dictionary<string, string> { ["folder"] = "/var/log" });
await World.Find<SshHostObject>("Server").RestartServiceAsync("nginx.service");
```

A saved command can do anything your account can, so it counts as a change even when it only reads.
Restarting uses `sudo -n` unless you sign in as root, so it needs a rule that allows it without a
password.
