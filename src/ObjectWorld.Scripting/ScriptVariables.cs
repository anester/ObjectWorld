using ObjectWorld.Core;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;

namespace ObjectWorld.Scripting;

/// <summary>The <c>Vars</c> global: the world's Variable objects by name (Spec 13 §4).</summary>
public sealed class ScriptVariables(IWorldRuntime world)
{
    /// <summary>The variable with this name. Other objects may share the name.</summary>
    public VariableObject this[string name] =>
        world.FindAll(name).OfType<VariableObject>().ToList() switch
        {
            [var variable] => variable,
            [] => throw new ObjectNotFoundException($"No variable is named '{name}'."),
            var several => throw new AmbiguousNameException(name, [.. several.Select(v => v.Id)]),
        };
}
