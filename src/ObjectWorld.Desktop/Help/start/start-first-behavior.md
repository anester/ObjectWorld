---
id: start/first-behavior
path: Getting started
keywords: behavior, script, click, c#, first, counter, tutorial
order: 30
---
# Your first behavior

A **behavior** is a short piece of C# that runs when something happens to an object, such as a
button's **Click** or a text box's **Changed**.

## In the inspector

1. Add a **Label** and name it `Greeting`.
2. Add a **Button**, select it, and open **Behaviors** in the inspector.
3. In the **Click** editor, type:

   ```csharp
   World.Find<LabelObject>("Greeting").Text = "Hello at " + DateTime.Now.ToShortTimeString();
   ```

4. Click **Apply**. If the code doesn't compile, the errors show with line and column, and the old
   behavior keeps working.
5. Switch on **Interact mode** and click the button.

## From the workspace

The workspace (View → Developer tools, then the Workspace tab) runs C# against the open world. This
builds a counter with a button, then wires the button up:

```csharp workspace
var count = World.Create<CounterObject>("Count");
var label = World.Create<LabelObject>("CountLabel");
label.Text = "0";
label.X = 40;
label.Y = 40;

var button = World.Create<ButtonObject>("Increment");
button.Text = "Click me";
button.X = 40;
button.Y = 90;
button.SetReference("counter", count.Id);
button.SetReference("label", label.Id);
button.SetBehavior("Click", """
    var counter = World.Get<CounterObject>(Self.GetReference("counter"));
    var label = World.Get<LabelObject>(Self.GetReference("label"));
    counter.Value++;
    label.Text = counter.Value.ToString();
    """);
```

Press **Ctrl+Enter** to run it, then use the button in Interact mode.

Next: [Scripting](help:scripting/overview).
