# Harness for comparing the collectible-type cache variants

Scratch tooling, not part of the change. Every program references a locally built `System.Text.Json.dll`
(net11.0, Release) and runs on an installed .NET 11 runtime, so variants can be compared side by side.

- `builds/<name>/` holds `System.Text.Json.dll`, `System.Text.Encodings.Web.dll` and `System.IO.Pipelines.dll` of one variant
  (copied from `artifacts/bin/<library>/Release/net11.0/`). Not committed.
- `run.sh matrix <name>` runs every scenario in a process of its own: which kinds of unloading work, how many dropped
  options instances stay alive, whether equivalent options still share a caching context, whether metadata gets rebuilt.
- `run.sh churn <name> collectible|ordinary <calls>` serializes with a new, non-equivalent options instance per call
  and prints time per call, GC pause, collection counts and private memory.
- `run.sh extended <name>` runs 18 unload scenarios (collections, polymorphism, source generation, ...).
- `bench/` is a BenchmarkDotNet project (`TypicalTypes`, `CollectibleTypes`); build it with `-p:StjDir=<builds/name>` and an
  output directory outside the project folder, run it with `--inProcess`. `compare.py <results dir> <variant>...` prints medians.
