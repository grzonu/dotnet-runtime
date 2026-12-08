// No System.Text.Json here: plain ConditionalWeakTable / DependentHandle / GC behaviour.
//   CwtLab semantics <case>          lifetime experiments, survivors per GC round
//   CwtLab cost <mode> <n>           GC cost of retaining / churning n ~9 KB graphs in various ways
using System.Diagnostics;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime;
using System.Runtime.CompilerServices;

static class Lab
{
    const int N = 1000;
    static readonly object s_longLivedKey = new();

    static int Main(string[] args)
    {
        return args[0] switch
        {
            "semantics" => Semantics(args[1]),
            "cost" => Cost(args[1], int.Parse(args[2])),
            _ => 2,
        };
    }

    // ---------------------------------------------------------------- semantics
    sealed class Owner
    {
        public ConditionalWeakTable<object, Entry>? Table;
        public DependentHandle Handle;
        public byte[] Payload = new byte[1024];
    }

    sealed class Entry
    {
        public Owner? Owner;   // like JsonTypeInfo -> Options -> CachingContext (-> table)
        public object? Key;    // like JsonTypeInfo -> Type
    }

    static ConditionalWeakTable<object, ConditionalWeakTable<Owner, Entry>> s_byKeyThenOwner = new();

    static int Semantics(string name)
    {
        var owners = new WeakReference[N];
        var entries = new WeakReference[N];
        WeakReference? keyRef = null;
        Owner? longLivedOwner = null;

        [MethodImpl(MethodImplOptions.NoInlining)]
        void Setup()
        {
            object key = name is "cwt-backref-key-dropped" ? new object() : s_longLivedKey;
            Type? collectibleType = name.StartsWith("collectible", StringComparison.Ordinal) ? CreateCollectibleType() : null;
            if (collectibleType is not null) { key = collectibleType; }
            keyRef = new WeakReference(key);

            for (int i = 0; i < N; i++)
            {
                var owner = name == "nested-longlived-owner" ? (longLivedOwner ??= new Owner()) : new Owner();
                var entry = new Entry { Key = key };
                switch (name)
                {
                    case "cwt-backref":                // B's shape: per-owner table keyed on a long-lived key, value -> owner
                    case "cwt-backref-key-dropped":    // same, but the key itself is dropped too
                    case "collectible-type-key":       // same, key is a RunAndCollect type, dropped after setup
                        entry.Owner = owner;
                        (owner.Table = new()).Add(key, entry);
                        break;
                    case "cwt-noref":                  // control: value does not reference the owner
                        (owner.Table = new()).Add(key, entry);
                        break;
                    case "cwt-backref-remove":         // value -> owner, but the key is removed explicitly before dropping
                        entry.Owner = owner;
                        (owner.Table = new()).Add(key, entry);
                        owner.Table.Remove(key);
                        break;
                    case "dh-backref":                 // raw DependentHandle(key -> entry -> owner), never disposed
                        entry.Owner = owner;
                        owner.Handle = new DependentHandle(key, entry);
                        break;
                    case "dh-backref-disposed":        // same, disposed before dropping
                        entry.Owner = owner;
                        owner.Handle = new DependentHandle(key, entry);
                        owner.Handle.Dispose();
                        break;
                    case "nested-shortlived-owner":    // reverse layout: static table keyed on the key, then on the owner
                    case "collectible-nested-shortlived-owner":
                        entry.Owner = owner;
                        s_byKeyThenOwner.GetOrAdd(key, _ => new()).Add(owner, entry);
                        break;
                    case "nested-longlived-owner":     // reverse layout with one long-lived owner (like JsonSerializerOptions.Default)
                    case "collectible-nested-longlived-owner":
                        // one entry is enough: the single long-lived owner caches the key once
                        if (i > 0) { owners[i] = owners[0]; entries[i] = entries[0]; continue; }
                        entry.Owner = owner = (longLivedOwner ??= new Owner());
                        s_byKeyThenOwner.GetOrAdd(key, _ => new()).Add(owner, entry);
                        break;
                    default: throw new ArgumentException(name);
                }
                owners[i] = new WeakReference(owner);
                entries[i] = new WeakReference(entry);
            }
        }

        Setup();
        bool keyIsLongLived = name is not ("cwt-backref-key-dropped" or "collectible-type-key" or "collectible-nested-shortlived-owner" or "collectible-nested-longlived-owner");
        Console.WriteLine($"{name}: {N} owners, key {(keyIsLongLived ? "kept alive" : "dropped after setup")}{(longLivedOwner is null ? "" : ", one owner kept alive")}");
        for (int round = 1; round <= 8; round++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            Console.WriteLine($"  after GC+finalizers round {round}: owners alive {owners.Count(w => w.IsAlive),4}, entries alive {entries.Count(w => w.IsAlive),4}, key alive {keyRef!.IsAlive}");
        }
        GC.KeepAlive(s_longLivedKey);
        GC.KeepAlive(longLivedOwner);
        return 0;
    }

    static Type CreateCollectibleType()
    {
        var ab = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("Dyn" + Guid.NewGuid().ToString("N")), AssemblyBuilderAccess.RunAndCollect);
        var tb = ab.DefineDynamicModule("m").DefineType("DynType", TypeAttributes.Public);
        Type t = tb.CreateType();
        if (!t.IsCollectible) throw new Exception("not collectible");
        return t;
    }

    // ---------------------------------------------------------------- cost
    // A graph of ~9 KB made of many small objects (STJ metadata is pointer heavy).
    sealed class Graph
    {
        public object[] Nodes = CreateNodes();
        public Graph? Self;
        public ConditionalWeakTable<object, Graph>? Table;
        static object[] CreateNodes()
        {
            var nodes = new object[60];
            for (int i = 0; i < nodes.Length; i++) nodes[i] = new Node { Name = "n" + i, Children = new object[4] };
            return nodes;
        }
    }
    sealed class Node { public string? Name; public object[]? Children; public long A, B, C, D; }

    static int Cost(string mode, int n)
    {
        var list = new List<Graph>();
        var keys = new List<object>();
        var handles = new List<DependentHandle>();
        var oneTable = new ConditionalWeakTable<object, Graph>();
        object garbageSink = null!;

        // warm up
        for (int i = 0; i < 1000; i++) garbageSink = new Graph();
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();

        var gen0 = GC.CollectionCount(0); var gen1 = GC.CollectionCount(1); var gen2 = GC.CollectionCount(2);
        var pause = GC.GetTotalPauseDuration();
        var watch = Stopwatch.StartNew();
        for (int i = 0; i < n; i++)
        {
            var g = new Graph();
            switch (mode)
            {
                case "drop":            break;                                                    // baseline: nothing retained
                case "list":            list.Add(g); break;                                       // retained strongly
                case "per-owner-table": g.Table = new(); g.Table.Add(s_longLivedKey, g); break;   // B's shape: retained by its own table's handle
                case "one-table":       var k = new object(); keys.Add(k); oneTable.Add(k, g); break; // retained by entries of one table
                case "dh-list":         handles.Add(new DependentHandle(s_longLivedKey, g)); break;   // retained by raw dependent handles
                case "per-owner-table-dropped": g.Table = new(); g.Table.Add(s_longLivedKey, new Graph()); g.Table.Remove(s_longLivedKey); break; // cap variant's cost: table allocated, emptied, dropped
                case "per-owner-table-unused": g.Table = new(); break;                           // just allocating a table (finalizable container)
                default: throw new ArgumentException(mode);
            }
            // a bit of short-lived garbage per iteration, like a serialization call
            garbageSink = new byte[2000];
        }
        var loop = watch.Elapsed;
        var loopPause = GC.GetTotalPauseDuration() - pause;
        int l0 = GC.CollectionCount(0) - gen0, l1 = GC.CollectionCount(1) - gen1, l2 = GC.CollectionCount(2) - gen2;

        // steady state: 1 GB of short-lived garbage while the retained set stays
        var p1 = GC.GetTotalPauseDuration(); var c0 = GC.CollectionCount(0); var c2 = GC.CollectionCount(2);
        var w2 = Stopwatch.StartNew();
        for (int i = 0; i < 10_000_000; i++) garbageSink = new byte[80];
        var steady = w2.Elapsed; var steadyPause = GC.GetTotalPauseDuration() - p1;
        int s0 = GC.CollectionCount(0) - c0, s2 = GC.CollectionCount(2) - c2;

        // three blocking full GCs
        var full = new List<double>();
        for (int i = 0; i < 3; i++) { var w = Stopwatch.StartNew(); GC.Collect(); GC.WaitForPendingFinalizers(); full.Add(w.Elapsed.TotalMilliseconds); }
        using var process = Process.GetCurrentProcess();
        Console.WriteLine($"{mode,-24} n={n}: loop {loop.TotalMilliseconds / n * 1000:F2} us/iter, loop GC pause {loopPause.TotalMilliseconds:F0} ms (gen0 {l0}, gen1 {l1}, gen2 {l2}) | " +
                          $"1 GB garbage after: {steady.TotalMilliseconds:F0} ms, pause {steadyPause.TotalMilliseconds:F0} ms (gen0 {s0}, gen2 {s2}) | " +
                          $"full GC+finalizers ms: {string.Join(" / ", full.Select(x => x.ToString("F0")))} | heap {GC.GetTotalMemory(false) / 1024 / 1024} MB, private {process.PrivateMemorySize64 / 1024 / 1024} MB, handles retained {(mode == "dh-list" ? handles.Count : 0)}");
        GC.KeepAlive(list); GC.KeepAlive(keys); GC.KeepAlive(oneTable); GC.KeepAlive(garbageSink);
        return 0;
    }
}
