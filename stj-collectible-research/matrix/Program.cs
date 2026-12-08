using System.Diagnostics;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

string[] scenarios =
[
    "unload: ALC, explicit Unload(), default options",
    "unload: ALC dropped without Unload(), default options",
    "unload: ALC, type first serialized after Unload() was requested",
    "unload: ALC, type serialized again after Unload() was requested",
    "unload: RunAndCollect dynamic assembly, default options",
    "unload: RunAndCollect dynamic assembly, long-lived options with IncludeFields",
    "unload: ALC, explicit Unload(), long-lived options with own resolver",
    "retention: 1000 dropped non-equivalent options, type still loaded",
    "retention: 1000 dropped equivalent options, type still loaded",
    "sharing: 200 equivalent options after 1000 dropped non-equivalent ones",
    "identity: long-lived options keep their JsonTypeInfo while another context unloads",
    "identity: long-lived options in use, churn of 1000 other options",
    "identity: long-lived idle options, churn of 1000 other options",
    "identity: 100 long-lived non-equivalent options used in rotation, 10 rounds",
];

if (args.Length == 0)
{
    foreach (var scenario in scenarios)
    {
        using var child = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, [typeof(Poco).Assembly.Location, scenario]))!;
        child.WaitForExit();
    }
    return;
}

Console.WriteLine($"{args[0],-84}| {Run(args[0])}");
GC.KeepAlive(Kept.OwnResolver); GC.KeepAlive(Kept.Fields);

static string Run(string scenario)
{
    switch (scenario)
    {
        case "unload: ALC, explicit Unload(), default options":
            return Unloaded(Alc(unload: true, afterUnload: false, JsonSerializerOptions.Default));
        case "unload: ALC dropped without Unload(), default options":
            return Unloaded(Alc(unload: false, afterUnload: false, JsonSerializerOptions.Default));
        case "unload: ALC, type first serialized after Unload() was requested":
            return Unloaded(Alc(unload: true, afterUnload: true, JsonSerializerOptions.Default, before: false));
        case "unload: ALC, type serialized again after Unload() was requested":
            return Unloaded(Alc(unload: true, afterUnload: true, JsonSerializerOptions.Default));
        case "unload: RunAndCollect dynamic assembly, default options":
            return Unloaded(Dynamic(JsonSerializerOptions.Default));
        case "unload: RunAndCollect dynamic assembly, long-lived options with IncludeFields":
            return Unloaded(Dynamic(Kept.Fields));
        case "unload: ALC, explicit Unload(), long-lived options with own resolver":
            return Unloaded(Alc(unload: true, afterUnload: false, Kept.OwnResolver));
        case "retention: 1000 dropped non-equivalent options, type still loaded":
        case "retention: 1000 dropped equivalent options, type still loaded":
        {
            var (context, type) = Load();
            var dropped = Churn(type, 1000, equivalent: scenario.Contains("dropped equivalent"));
            Collect();
            var result = $"options alive after a full GC: {dropped.Count(o => o.IsAlive)}";
            Thread.Sleep(1300);
            JsonSerializer.Serialize(Activator.CreateInstance(type), type, Kept.OwnResolver);
            Collect();
            result += $"; 1.3 s, one more serialization of the type and a GC later: {dropped.Count(o => o.IsAlive)}";
            GC.KeepAlive(context);
            return result;
        }
        case "sharing: 200 equivalent options after 1000 dropped non-equivalent ones":
        {
            var (context, type) = Load();
            Churn(type, 1000, equivalent: false);
            Collect();
            JsonSerializer.Serialize(new Poco(), new JsonSerializerOptions { MaxDepth = 34 });
            var result = "caching contexts " + Sharing(33);
            Thread.Sleep(1300);
            JsonSerializer.Serialize(Activator.CreateInstance(type), type, Kept.OwnResolver);
            Collect();
            result += "; 1.3 s, one more serialization of the type and a GC later: " + Sharing(35);
            GC.KeepAlive(context);
            return result;

            static string Sharing(int maxDepth)
            {
                var field = typeof(JsonSerializerOptions).GetField("_cachingContext", BindingFlags.NonPublic | BindingFlags.Instance)!;
                var contexts = new HashSet<object>(ReferenceEqualityComparer.Instance);
                var kept = new List<JsonSerializerOptions>();
                var watch = Stopwatch.StartNew();
                for (var i = 0; i < 200; i++)
                {
                    var options = new JsonSerializerOptions { MaxDepth = maxDepth };
                    JsonSerializer.Serialize(new Poco(), options);
                    contexts.Add(field.GetValue(options)!);
                    kept.Add(options);
                }
                return $"{contexts.Count} ({watch.Elapsed.TotalMilliseconds * 1000 / 200:F0} us/call)";
            }
        }
        case "identity: long-lived options keep their JsonTypeInfo while another context unloads":
        {
            var (context, type) = Load();
            var before = Kept.OwnResolver.GetTypeInfo(type);
            var unloaded = Unloaded(Alc(unload: true, afterUnload: false, Kept.OwnResolver));
            var result = $"same instance: {ReferenceEquals(before, Kept.OwnResolver.GetTypeInfo(type))} (other context {unloaded})";
            GC.KeepAlive(context);
            return result;
        }
        case "identity: long-lived options in use, churn of 1000 other options":
        case "identity: long-lived idle options, churn of 1000 other options":
        {
            var inUse = scenario.Contains("in use");
            var (context, type) = Load();
            var value = Activator.CreateInstance(type)!;
            var before = Kept.OwnResolver.GetTypeInfo(type);
            var rebuilt = 0;
            for (var i = 0; i < 1000; i++)
            {
                JsonSerializer.Serialize(value, type, new JsonSerializerOptions { TypeInfoResolver = new DefaultJsonTypeInfoResolver() });
                if (inUse && !ReferenceEquals(before, Kept.OwnResolver.GetTypeInfo(type)))
                {
                    rebuilt++;
                    before = Kept.OwnResolver.GetTypeInfo(type);
                }
            }
            if (!inUse && !ReferenceEquals(before, Kept.OwnResolver.GetTypeInfo(type))) rebuilt++;
            GC.KeepAlive(context);
            return $"metadata of the long-lived options rebuilt {rebuilt} time(s)";
        }
        case "identity: 100 long-lived non-equivalent options used in rotation, 10 rounds":
        {
            var (context, type) = Load();
            var value = Activator.CreateInstance(type)!;
            var all = Enumerable.Range(0, 100).Select(_ => Kept.ReadOnly(new JsonSerializerOptions { TypeInfoResolver = new DefaultJsonTypeInfoResolver() })).ToArray();
            var infos = all.Select(o => o.GetTypeInfo(type)).ToArray();
            var rebuilt = 0;
            var watch = Stopwatch.StartNew();
            for (var round = 0; round < 10; round++)
            {
                for (var i = 0; i < all.Length; i++)
                {
                    JsonSerializer.Serialize(value, type, all[i]);
                    var info = all[i].GetTypeInfo(type);
                    if (!ReferenceEquals(info, infos[i])) { rebuilt++; infos[i] = info; }
                }
            }
            GC.KeepAlive(context);
            return $"metadata rebuilt {rebuilt} time(s) in 1000 calls, {watch.Elapsed.TotalMilliseconds * 1000 / 1000:F1} us per call";
        }
        default:
            throw new ArgumentException(scenario);
    }
}

static string Unloaded(WeakReference target)
{
    for (var i = 0; i < 20 && target.IsAlive; i++) Collect();
    return target.IsAlive ? "STILL LOADED" : "unloaded";
}

static void Collect() { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }

[MethodImpl(MethodImplOptions.NoInlining)]
static (AssemblyLoadContext, Type) Load()
{
    var context = new AssemblyLoadContext("kept", isCollectible: true);
    return (context, context.LoadFromAssemblyPath(typeof(Poco).Assembly.Location).GetType(nameof(Poco))!);
}

[MethodImpl(MethodImplOptions.NoInlining)]
static List<WeakReference> Churn(Type type, int count, bool equivalent)
{
    var value = Activator.CreateInstance(type)!;
    var dropped = new List<WeakReference>();
    for (var i = 0; i < count; i++)
    {
        var options = equivalent
            ? new JsonSerializerOptions { IncludeFields = true, MaxDepth = 21 }
            : new JsonSerializerOptions { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };
        JsonSerializer.Serialize(value, type, options);
        dropped.Add(new WeakReference(options));
    }
    return dropped;
}

[MethodImpl(MethodImplOptions.NoInlining)]
static WeakReference Alc(bool unload, bool afterUnload, JsonSerializerOptions options, bool before = true)
{
    var context = new AssemblyLoadContext("collectible", isCollectible: true);
    var type = context.LoadFromAssemblyPath(typeof(Poco).Assembly.Location).GetType(nameof(Poco))!;
    var value = Activator.CreateInstance(type)!;
    if (before) JsonSerializer.Deserialize(JsonSerializer.Serialize(value, type, options), type, options);
    if (unload) context.Unload();
    if (afterUnload) JsonSerializer.Deserialize(JsonSerializer.Serialize(value, type, options), type, options);
    return new WeakReference(type);
}

[MethodImpl(MethodImplOptions.NoInlining)]
static WeakReference Dynamic(JsonSerializerOptions options)
{
    var assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("Dynamic"), AssemblyBuilderAccess.RunAndCollect);
    var builder = assembly.DefineDynamicModule("Dynamic").DefineType("DynamicPayload", TypeAttributes.Public | TypeAttributes.Class);
    builder.DefineField("Value", typeof(int), FieldAttributes.Public);
    Type type = builder.CreateType();
    JsonSerializer.Deserialize(JsonSerializer.Serialize(Activator.CreateInstance(type), type, options), type, options);
    return new WeakReference(type);
}

public static class Kept
{
    public static readonly JsonSerializerOptions OwnResolver = ReadOnly(new() { TypeInfoResolver = new DefaultJsonTypeInfoResolver() });
    public static readonly JsonSerializerOptions Fields = ReadOnly(new() { IncludeFields = true });

    public static JsonSerializerOptions ReadOnly(JsonSerializerOptions options)
    {
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }
}

public class Poco
{
    public string Name { get; set; } = "name";
    public int Number { get; set; } = 42;
    public double Ratio { get; set; } = 0.5;
    public bool Flag { get; set; } = true;
    public int[] Numbers { get; set; } = [1, 2, 3];
}
