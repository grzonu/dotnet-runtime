# Findings (linux-x64, 4 cores, .NET 11.0.0, Release net11.0 STJ builds; raw runs by a separate runner)

## E2 – ConditionalWeakTable / DependentHandle semantics, no STJ (`cwt`, `CwtLab semantics`), two identical runs
1000 owners, 8 rounds of GC + finalizers. Owners alive after round 8:
- per-owner CWT keyed on a long-lived key, value -> owner (B's shape): 1000
- same with a raw DependentHandle, never disposed: 1000
- value does not reference the owner: 0 (entries freed in round 3, after the container's two finalizer passes)
- key removed explicitly / DependentHandle disposed: 0
- key dropped too (object or RunAndCollect type): 0 in round 1, key collected
- reverse layout (static CWT keyed on the key, then on the owner) with one long-lived owner: collectible key never collected
Known upstream: dotnet/runtime#12255 (open since 2017), #44683 (GC cost of CWT entries).

## E1 – any other root in our STJ change? (`retention`, 2000 churned options)
- B, after the churn: 2000/2000 options alive; after `Remove(type)` from each context's table by reflection: 0 alive.
- B, `Unload()` of the type's ALC: options 0, type collected round 1, ALC gone round 3.
- A: options 0 after the churn; `Unload()` -> ALC gone round 3. main: type and ALC stay alive.
- gcroot (B): LoaderAllocator/RuntimeType -> (dependent handle) CacheEntry -> JsonTypeInfo<Poco> -> JsonSerializerOptions. No other chain.

## E3 – GC cost of the retention, STJ churn 50,000 calls, three alternating rounds
| run | GC pause ms | private MB |
|---|---|---|
| main collectible | 44 / 45 / 51 | 312-315 |
| main collectible, options kept in a List | 1924 / 1993 / 2015 | 609-649 |
| main ordinary, options kept in a List | 1799 / 1878 / 2062 | 611-649 |
| B collectible | 2539 / 1984 / 2119 | 619-658 |
Synthetic, 50,000 graphs of ~9 KB, three runs (pause in 1 GB of garbage after / blocking full GC):
list 577-605 / 236-347 ms; per-owner CWT 593-1001 / 233-361; one CWT 615-780 / 237-350; raw DependentHandles 721-928 / 248-331.

## E4 – cost of a CWT per options instance, no retention, 50,000 iterations
drop: 5.9-6.1 us/iter, 0 ms pause; new CWT + Add + Remove + drop: 14.0-16.4 us/iter, 246-321 ms pause; new CWT only: 6.9-9.2 us/iter, 79-91 ms.
