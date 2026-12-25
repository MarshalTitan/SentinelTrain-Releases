using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;

// Link the actual public package against the current API. No plugin instances,
// IPC subscriptions, movement, game hooks or live services are invoked.
if (args.Length != 3) throw new ArgumentException("Expected ZIP stage, Dalamud API directory and release version.");
var stage = Path.GetFullPath(args[0]);
var api = Path.GetFullPath(args[1]);
var context = AssemblyLoadContext.Default;
context.Resolving += (loader, name) =>
{
    if (name.Name == null || name.Name != Path.GetFileName(name.Name)) return null;
    foreach (var root in new[] { stage, api })
    {
        var file = Path.Combine(root, name.Name + ".dll");
        if (File.Exists(file)) return loader.LoadFromAssemblyPath(file);
    }
    return null;
};

var dalamud = context.LoadFromAssemblyPath(Path.Combine(api, "Dalamud.dll"));
var plugin = context.LoadFromAssemblyPath(Path.Combine(stage, "SentinelTrain.dll"));
var ui = context.LoadFromAssemblyPath(Path.Combine(stage, "SentinelCore.UI.dll"));
if (dalamud.GetName().Version?.ToString() != "15.0.5.0" || plugin.GetName().Version?.ToString() != args[2])
    throw new InvalidDataException("Unexpected API or plugin version.");
var count = 0;
foreach (var type in new[] {
    plugin.GetType("AutoHuntTrain.Plugin", true)!,
    plugin.GetType("AutoHuntTrain.Core.Ipc.TrainNavigation", true)!,
    plugin.GetType("AutoHuntTrain.Core.Ipc.WorkflowCoordination", true)!,
    plugin.GetType("AutoHuntTrain.Core.Ipc.LifestreamIPC", true)!,
    plugin.GetType("AutoHuntTrain.Core.Tasks.AutoHuntController", true)!,
    plugin.GetType("AutoHuntTrain.Core.Tasks.MoveOp", true)!,
    plugin.GetType("AutoHuntTrain.Windows.Pages.PluginsPage", true)!,
    ui.GetType("SentinelCore.Navigation.MtrNavigation", true)!
})
{
    const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static |
        BindingFlags.Instance | BindingFlags.DeclaredOnly;
    foreach (var method in type.GetMethods(flags).Cast<MethodBase>().Concat(type.GetConstructors(flags)))
    {
        if (method.IsAbstract || method.ContainsGenericParameters || method.GetMethodBody() == null) continue;
        try { RuntimeHelpers.PrepareMethod(method.MethodHandle); }
        catch (Exception e) { throw new InvalidOperationException($"{type.Name}.{method.Name} failed to link", e); }
        ++count;
    }
}
if (count < 50) throw new InvalidDataException("Missing startup or navigation methods.");
Console.WriteLine($"Verified Train {args[2]} startup and navigation linkage against Dalamud 15.0.5.0 ({count} method bodies).");
