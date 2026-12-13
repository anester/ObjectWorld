---
id: types/scriptrunner
types: scriptrunner
path: Built-in types
keywords: script, powershell, run, parameters, folder, ps1, output
order: 166
---
# Script runner

Set `folder` to the full path of a folder of PowerShell scripts. In interact mode, pick a script, fill in
the fields made from its `param` block and press **Run**. The whole command is shown first; nothing runs
until you agree. Parameters named like secrets (password, token, secret) are masked and not logged.

Scripts run with your full permissions, so they only run in a **trusted** world. Downloaded scripts
still need a signature (`RemoteSigned`). Each run is recorded in `activity.log`.

To see the output, add a **Log viewer** and set its `source` to the script runner.

```csharp
var runner = World.Find<ScriptRunnerObject>("Scripts");
var code = await runner.RunAsync("greet.ps1", new Dictionary<string, string> { ["Name"] = "Ada" });
```
