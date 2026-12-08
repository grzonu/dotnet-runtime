using System.Diagnostics;
using System.Runtime.Loader;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

// Worst case for the weak caches: a collectible type serialized with a brand new, non-equivalent options instance on every call.
var collectible = args[0] == "collectible";
var count = int.Parse(args[1]);
// "retain": keep every options instance strongly, to compare the cost of the retention itself with the weak-table variants
var retained = args.Length > 2 && args[2] == "retain" ? new List<JsonSerializerOptions>() : null;
var context = new AssemblyLoadContext("collectible", isCollectible: true);
Type type = collectible ? context.LoadFromAssemblyPath(typeof(Poco).Assembly.Location).GetType(nameof(Poco))! : typeof(Poco);
object value = Activator.CreateInstance(type)!;

for (var i = 0; i < 2000; i++) Once();
GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();

var gen0 = GC.CollectionCount(0); var gen2 = GC.CollectionCount(2);
var pause = GC.GetTotalPauseDuration();
var watch = Stopwatch.StartNew();
for (var i = 0; i < count; i++) Once();
var loop = watch.Elapsed;
GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
var total = watch.Elapsed;
using var process = Process.GetCurrentProcess();
Console.WriteLine($"{(collectible ? "collectible" : "ordinary"),-11}{(retained is null ? "" : " retain")} {count} calls: loop {loop.TotalMilliseconds / count * 1000:F1} us/call, with final GC and finalizers {total.TotalMilliseconds / count * 1000:F1} us/call, GC pause {(GC.GetTotalPauseDuration() - pause).TotalMilliseconds:F0} ms, gen0 {GC.CollectionCount(0) - gen0}, gen2 {GC.CollectionCount(2) - gen2}, private memory {process.PrivateMemorySize64 / 1024 / 1024} MB");
GC.KeepAlive(context);
GC.KeepAlive(retained);

void Once()
{
    var options = new JsonSerializerOptions { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };
    JsonSerializer.Serialize(value, type, options);
    retained?.Add(options);
}

public class Poco
{
    public string Name { get; set; } = "name";
    public int Number { get; set; } = 42;
    public double Ratio { get; set; } = 0.5;
    public bool Flag { get; set; } = true;
    public int[] Numbers { get; set; } = [1, 2, 3];
}
