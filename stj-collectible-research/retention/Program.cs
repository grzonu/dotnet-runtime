using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

// Who keeps dropped options instances alive after they serialized a collectible type?
//   remove <n>  : churn n new non-equivalent options, then remove the type from each survivor's collectible table by reflection
//   unload <n>  : churn n new non-equivalent options, then drop the type and unload its AssemblyLoadContext
//   hold <n>    : churn, then print READY and sleep (for a dump / gcroot)
var mode = args[0];
var count = int.Parse(args[1]);
var weak = new WeakReference[count];
var state = Churn(count, weak);

Report("after churn");
if (mode == "remove")
{
    Type type = (Type)state.Type.Target!;
    int removed = 0, noField = 0;
    foreach (var w in weak)
    {
        if (w.Target is not JsonSerializerOptions options) continue;
        object? context = typeof(JsonSerializerOptions).GetField("_cachingContext", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(options);
        FieldInfo? tableField = context?.GetType().GetField("_collectibleTypeCache", BindingFlags.Instance | BindingFlags.NonPublic);
        object? table = tableField?.GetValue(context);
        if (table is null) { noField++; continue; }
        if ((bool)table.GetType().GetMethod("Remove")!.Invoke(table, [type])!) removed++;
    }
    Console.WriteLine($"removed the type from {removed} collectible tables ({noField} survivors without a table)");
    Report("after removing the table entries");
    GC.KeepAlive(type);
}
else if (mode == "unload")
{
    ((AssemblyLoadContext)state.Context.Target!).Unload();
    Report("after Unload() of the type's context");
}
else if (mode == "hold")
{
    Console.WriteLine($"READY pid={Environment.ProcessId}");
    Thread.Sleep(TimeSpan.FromMinutes(10));
}

void Report(string label)
{
    for (int round = 1; round <= 4; round++)
    {
        GC.Collect(); GC.WaitForPendingFinalizers();
        Console.WriteLine($"{label}, GC round {round}: options alive {weak.Count(w => w.IsAlive)} of {count}, type alive {state.Type.IsAlive}, ALC alive {state.Context.IsAlive}");
    }
}

[MethodImpl(MethodImplOptions.NoInlining)]
static (WeakReference Type, WeakReference Context) Churn(int count, WeakReference[] weak)
{
    var context = new AssemblyLoadContext("collectible", isCollectible: true);
    Type type = context.LoadFromAssemblyPath(typeof(Poco).Assembly.Location).GetType(nameof(Poco))!;
    object value = Activator.CreateInstance(type)!;
    for (int i = 0; i < count; i++)
    {
        var options = new JsonSerializerOptions { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };
        JsonSerializer.Serialize(value, type, options);
        weak[i] = new WeakReference(options);
    }
    s_keepType = type; s_keepContext = context;
    return (new WeakReference(type), new WeakReference(context));
}

static partial class Program
{
    // Kept until the experiment decides to drop them (unload mode clears both).
    public static Type? s_keepType;
    public static AssemblyLoadContext? s_keepContext;
}

public class Poco
{
    public string Name { get; set; } = "name";
    public int Number { get; set; } = 42;
    public int[] Numbers { get; set; } = [1, 2, 3];
}
