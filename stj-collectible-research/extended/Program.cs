using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

string[] scenarios =
[
    "record: serialize", "record: deserialize", "record: both, twice in two contexts",
    "object root", "wrapper with object property", "List<T> of collectible T", "Dictionary<string,T>", "T[]",
    "polymorphic hierarchy inside the context", "enum and nullable struct",
    "kept options with own resolver", "kept options, IncludeFields",
    "non-collectible polymorphic base, collectible runtime type (nearest ancestor)",
    "non-collectible polymorphic base, collectible runtime type (base type fallback)",
    "source-generated context inside", "JsonSerializer.SerializeToElement Web",
    "collectible type derived from a non-collectible base, as itself", "non-collectible generic over collectible argument",
];

if (args.Length == 0)
{
    Console.WriteLine($"System.Text.Json {typeof(JsonSerializer).Assembly.GetName().Version}; patched: {typeof(JsonSerializerOptions).GetNestedType("CachingContext", BindingFlags.NonPublic)!.GetField("_containsCollectibleTypes", BindingFlags.NonPublic | BindingFlags.Instance) is not null}");
    foreach (var scenario in scenarios)
    {
        using var child = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, [typeof(Rec).Assembly.Location, scenario]))!;
        child.WaitForExit();
    }
    return;
}

var (context, output) = Run(args[0]);
var collected = Collected(context);
Console.WriteLine($"{args[0],-78} collected: {collected,-5}  {output}");
GC.KeepAlive(Kept.OwnResolver); GC.KeepAlive(Kept.Fields); GC.KeepAlive(Kept.NearestAncestor); GC.KeepAlive(Kept.BaseFallback);

static bool Collected(WeakReference context)
{
    for (var i = 0; i < 20 && context.IsAlive; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); }
    return !context.IsAlive;
}

[MethodImpl(MethodImplOptions.NoInlining)]
static (WeakReference, string) Run(string scenario)
{
    var (context, output) = RunOnce(scenario);
    if (scenario == "record: both, twice in two contexts")
    {
        var (second, secondOutput) = RunOnce(scenario);
        output += " | " + secondOutput + $" | first collected: {Collected(context)}";
        return (second, output);
    }
    return (context, output);
}

[MethodImpl(MethodImplOptions.NoInlining)]
static (WeakReference, string) RunOnce(string scenario)
{
    var context = new AssemblyLoadContext("collectible", isCollectible: true);
    var copy = context.LoadFromAssemblyPath(typeof(Rec).Assembly.Location);
    Type T(string name) => copy.GetType(name)!;
    var recType = T(nameof(Rec));
    var rec = T(nameof(Samples)).GetMethod(nameof(Samples.NewRec))!.Invoke(null, null)!;
    string output;
    const string RecJson = """{"Name":"a","Count":1,"Mode":1,"Inner":{"Values":[1,2],"Map":{"k":{"X":3}},"Maybe":{"X":4}}}""";

    switch (scenario)
    {
        case "record: serialize":
            output = JsonSerializer.Serialize(rec, recType);
            break;
        case "record: deserialize":
            output = JsonSerializer.Deserialize(RecJson, recType)!.ToString()!.Length > 0 ? "ok" : "bad";
            break;
        case "record: both, twice in two contexts":
            output = JsonSerializer.Serialize(JsonSerializer.Deserialize(JsonSerializer.Serialize(rec, recType), recType), recType) == RecJson ? "roundtrip ok" : "roundtrip BAD";
            break;
        case "object root":
            output = JsonSerializer.Serialize<object>(rec);
            break;
        case "wrapper with object property":
            output = JsonSerializer.Serialize(new Wrapper("t", rec));
            break;
        case "List<T> of collectible T":
            var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(recType))!;
            list.Add(rec);
            output = JsonSerializer.Serialize(list, list.GetType());
            output = JsonSerializer.Deserialize(output, list.GetType()) is IList { Count: 1 } ? "ok" : "bad";
            break;
        case "Dictionary<string,T>":
            var map = (IDictionary)Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(typeof(string), recType))!;
            map["k"] = rec;
            output = JsonSerializer.Serialize(map, map.GetType());
            output = JsonSerializer.Deserialize(output, map.GetType()) is IDictionary { Count: 1 } ? "ok" : "bad";
            break;
        case "T[]":
            var array = Array.CreateInstance(recType, 1);
            array.SetValue(rec, 0);
            output = JsonSerializer.Deserialize(JsonSerializer.Serialize(array, array.GetType()), array.GetType()) is Array { Length: 1 } ? "ok" : "bad";
            break;
        case "polymorphic hierarchy inside the context":
            output = (string)T(nameof(Samples)).GetMethod(nameof(Samples.Polymorphic))!.Invoke(null, null)!;
            break;
        case "enum and nullable struct":
            output = JsonSerializer.Serialize(T(nameof(Samples)).GetMethod(nameof(Samples.NewEnums))!.Invoke(null, null), T(nameof(Enums)), new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } });
            break;
        case "kept options with own resolver":
            output = JsonSerializer.Serialize(rec, recType, Kept.OwnResolver).Length.ToString();
            break;
        case "kept options, IncludeFields":
            output = JsonSerializer.Serialize(JsonSerializer.Deserialize("""{"X":1,"Field":2}""", T(nameof(Leaf)), Kept.Fields), T(nameof(Leaf)), Kept.Fields);
            break;
        case "non-collectible polymorphic base, collectible runtime type (nearest ancestor)":
            output = JsonSerializer.Serialize((EventArgs)Activator.CreateInstance(T(nameof(MyArgs)))!, Kept.NearestAncestor);
            break;
        case "non-collectible polymorphic base, collectible runtime type (base type fallback)":
            output = JsonSerializer.Serialize((EventArgs)Activator.CreateInstance(T(nameof(MyArgs)))!, Kept.BaseFallback);
            break;
        case "source-generated context inside":
            output = (string)T(nameof(Samples)).GetMethod(nameof(Samples.SourceGenerated))!.Invoke(null, null)!;
            break;
        case "JsonSerializer.SerializeToElement Web":
            output = JsonSerializer.SerializeToElement(rec, recType, JsonSerializerOptions.Web).GetProperty("name").GetString()!;
            break;
        case "collectible type derived from a non-collectible base, as itself":
            var myArgs = Activator.CreateInstance(T(nameof(MyArgs)))!;
            output = JsonSerializer.Serialize(JsonSerializer.Deserialize(JsonSerializer.Serialize(myArgs, myArgs.GetType()), myArgs.GetType()), myArgs.GetType());
            break;
        case "non-collectible generic over collectible argument":
            var pair = Activator.CreateInstance(typeof(KeyValuePair<,>).MakeGenericType(typeof(string), recType), "k", rec)!;
            var tuple = Activator.CreateInstance(typeof(Tuple<,>).MakeGenericType(typeof(int), recType), 1, rec)!;
            output = JsonSerializer.Deserialize(JsonSerializer.Serialize(pair, pair.GetType()), pair.GetType())!.GetType().Name
                + " " + JsonSerializer.Deserialize(JsonSerializer.Serialize(tuple, tuple.GetType()), tuple.GetType())!.GetType().Name;
            break;
        default:
            throw new ArgumentException(scenario);
    }

    context.Unload();
    return (new WeakReference(context), output);
}

public static class Kept
{
    public static readonly JsonSerializerOptions OwnResolver = new() { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };
    public static readonly JsonSerializerOptions Fields = new() { IncludeFields = true };
    public static readonly JsonSerializerOptions NearestAncestor = Polymorphic(JsonUnknownDerivedTypeHandling.FallBackToNearestAncestor);
    public static readonly JsonSerializerOptions BaseFallback = Polymorphic(JsonUnknownDerivedTypeHandling.FallBackToBaseType);

    private static JsonSerializerOptions Polymorphic(JsonUnknownDerivedTypeHandling handling) => new()
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver
        {
            Modifiers =
            {
                info =>
                {
                    if (info.Type == typeof(EventArgs))
                    {
                        info.PolymorphismOptions = new JsonPolymorphismOptions
                        {
                            UnknownDerivedTypeHandling = handling,
                            DerivedTypes = { new JsonDerivedType(typeof(CancelEventArgs), "cancel") },
                        };
                    }
                },
            },
        },
    };
}

public sealed record Wrapper(string Action, object? Data);
public enum Mode { Idle, Busy }
public struct Leaf { public int X { get; set; } public int Field; }
public sealed class Inner
{
    public int[] Values { get; set; } = [1, 2];
    public Dictionary<string, Leaf> Map { get; set; } = new() { ["k"] = new Leaf { X = 3 } };
    public Leaf? Maybe { get; set; } = new Leaf { X = 4 };
}
public sealed record Rec(string Name, int Count, Mode Mode, Inner Inner);
public sealed class Enums { public Mode Mode { get; set; } = Mode.Busy; public Mode? Maybe { get; set; } = Mode.Idle; public Leaf? Leaf { get; set; } }
[JsonDerivedType(typeof(Circle), "circle")]
[JsonDerivedType(typeof(Square), "square")]
public abstract class Shape { public string Name { get; set; } = "s"; }
public sealed class Circle : Shape { public double Radius { get; set; } = 2; }
public sealed class Square : Shape { public double Side { get; set; } = 3; }
public sealed class MyArgs : CancelEventArgs { public int Extra { get; set; } = 5; }

[JsonSerializable(typeof(Rec))]
public sealed partial class RecJsonContext : JsonSerializerContext;

public static class Samples
{
    public static object NewRec() => new Rec("a", 1, Mode.Busy, new Inner());
    public static object NewEnums() => new Enums();
    public static string Polymorphic()
    {
        var json = JsonSerializer.Serialize<Shape[]>([new Circle(), new Square()]);
        var back = JsonSerializer.Deserialize<Shape[]>(json)!;
        return back[0] is Circle && back[1] is Square ? json : "BAD " + json;
    }
    public static string SourceGenerated() => JsonSerializer.Serialize((Rec)NewRec(), RecJsonContext.Default.Rec);
}
