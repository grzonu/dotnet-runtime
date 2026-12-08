using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Running;

BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args);

public static class ReadOnlyOptions
{
    public static JsonSerializerOptions Create()
    {
        var options = new JsonSerializerOptions();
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

public class OtherPoco
{
    public string Title { get; set; } = "title";
    public long Id { get; set; } = 7;
}

public class Wrapper
{
    public string Action { get; set; } = "a";
    public object? Data { get; set; }
}

[JsonDerivedType(typeof(Circle), "circle")]
[JsonDerivedType(typeof(Square), "square")]
public class Shape { public string Name { get; set; } = "s"; }
public class Circle : Shape { public double Radius { get; set; } = 2; }
public class Square : Shape { public double Side { get; set; } = 3; }
public class RoundedSquare : Square { public double Corner { get; set; } = 1; }

[MemoryDiagnoser]
public class TypicalTypes
{
    private static readonly JsonSerializerOptions s_options = ReadOnlyOptions.Create();
    private static readonly JsonSerializerOptions s_nearestAncestor = new()
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver
        {
            Modifiers =
            {
                info =>
                {
                    if (info.Type == typeof(Shape))
                    {
                        info.PolymorphismOptions!.UnknownDerivedTypeHandling = JsonUnknownDerivedTypeHandling.FallBackToNearestAncestor;
                    }
                },
            },
        },
    };

    private readonly Poco _poco = new();
    private readonly OtherPoco _other = new();
    private readonly Wrapper _wrapper = new() { Data = new Poco() };
    private readonly Shape _circle = new Circle();
    private readonly Shape _baseShape = new Shape();
    private readonly Shape _unknownDerived = new RoundedSquare();
    private readonly byte[] _pocoJson = JsonSerializer.SerializeToUtf8Bytes(new Poco());

    [Benchmark(Description = "Serialize POCO, default options")]
    public string SerializePoco() => JsonSerializer.Serialize(_poco);

    [Benchmark(Description = "Deserialize POCO, default options")]
    public Poco? DeserializePoco() => JsonSerializer.Deserialize<Poco>(_pocoJson);

    [Benchmark(Description = "Serialize two root types in turn (last-type miss)")]
    public int SerializeAlternatingRoots() => JsonSerializer.Serialize(_poco, s_options).Length + JsonSerializer.Serialize(_other, s_options).Length;

    [Benchmark(Description = "options.GetTypeInfo(type), cached")]
    public JsonTypeInfo GetTypeInfoCached() => s_options.GetTypeInfo(typeof(Poco));

    [Benchmark(Description = "Serialize object-typed property (runtime type lookup)")]
    public string SerializeObjectProperty() => JsonSerializer.Serialize(_wrapper, s_options);

    [Benchmark(Description = "Serialize<object>(poco)")]
    public string SerializeObjectRoot() => JsonSerializer.Serialize<object>(_poco, s_options);

    [Benchmark(Description = "Polymorphic: registered derived type")]
    public string SerializePolymorphicRegistered() => JsonSerializer.Serialize(_circle, s_options);

    [Benchmark(Description = "Polymorphic: base type itself (unregistered)")]
    public string SerializePolymorphicBase() => JsonSerializer.Serialize(_baseShape, s_options);

    [Benchmark(Description = "Polymorphic: unknown derived, nearest ancestor (cached)")]
    public string SerializePolymorphicNearestAncestor() => JsonSerializer.Serialize(_unknownDerived, s_nearestAncestor);

    [Benchmark(Description = "Cold: new options + new resolver, first serialization")]
    public string ColdMetadataBuild() =>
        JsonSerializer.Serialize(_poco, new JsonSerializerOptions { TypeInfoResolver = new DefaultJsonTypeInfoResolver() });
}

[MemoryDiagnoser]
public class CollectibleTypes
{
    private static readonly JsonSerializerOptions s_options = ReadOnlyOptions.Create();
    private AssemblyLoadContext _context = null!;
    private Type _pocoType = null!;
    private object _poco = null!;
    private Wrapper _wrapper = null!;
    private byte[] _pocoJson = null!;

    [GlobalSetup]
    public void Setup()
    {
        _context = new AssemblyLoadContext("collectible", isCollectible: true);
        Assembly copy = _context.LoadFromAssemblyPath(typeof(Poco).Assembly.Location);
        _pocoType = copy.GetType(nameof(Poco))!;
        if (!_pocoType.IsCollectible) throw new InvalidOperationException("The type is not collectible.");
        _poco = Activator.CreateInstance(_pocoType)!;
        _wrapper = new Wrapper { Data = _poco };
        _pocoJson = JsonSerializer.SerializeToUtf8Bytes(new Poco());
    }

    [Benchmark(Description = "Collectible: serialize POCO by Type, default options")]
    public string SerializePoco() => JsonSerializer.Serialize(_poco, _pocoType);

    [Benchmark(Description = "Collectible: deserialize POCO by Type")]
    public object? DeserializePoco() => JsonSerializer.Deserialize(_pocoJson, _pocoType);

    [Benchmark(Description = "Collectible: serialize as object-typed property")]
    public string SerializeObjectProperty() => JsonSerializer.Serialize(_wrapper, s_options);

    [Benchmark(Description = "Collectible: options.GetTypeInfo(type), cached")]
    public JsonTypeInfo GetTypeInfoCached() => s_options.GetTypeInfo(_pocoType);

    [Benchmark(Description = "Collectible: cold, new options + new resolver")]
    public string ColdMetadataBuild() =>
        JsonSerializer.Serialize(_poco, _pocoType, new JsonSerializerOptions { TypeInfoResolver = new DefaultJsonTypeInfoResolver() });
}
