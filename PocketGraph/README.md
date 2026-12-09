# Pocket Graph

**A mind map that turns into a graph.** Capture thoughts on your phone; Pocket Graph links them to the
`#topics`, `@people` and places they mention, and to the thought before. Because it is a graph (an embedded
[relate](https://github.com/relatedb/relate) database, queried with Cypher), it can answer what a mind map
can't: *how are these two ideas connected?*, *what's related that I haven't linked?*, *what do I keep coming back to?*

Ideas turn into **tasks**, and tasks wait for other tasks. A task is ready when nothing open blocks it:
Pocket Graph shows what you can start now, which task unblocks the most, and refuses a dependency that
would make a loop. Tick one off and the tasks it was holding up light up.

From thought to action, in one graph: an idea shows the tasks it became and how far they got;
**what's waiting on @Bo?** focuses the task graph on a person or topic; Insights lists the ideas you keep
connecting to but **never acted on**. The **Explore** tab is a Cypher console on the phone, with example
queries, tables for plain values, and relate's full error report (with a ^ under the problem) for bad Cypher.

Everything stays on the device. Nothing needs a server or a network, and the same Cypher runs on the
phone and in Neo4j: one tap exports the whole graph as a Cypher script.

## For judges: run it in two minutes

No keys, account, sign-in or network needed: download, run, and everything stays on the device.

| You have | Do this |
|---|---|
| **Windows 10/11 x64** | Download `PocketGraph-windows-x64.zip` from the [latest release](https://github.com/peter-villadsen/relate-android/releases/latest), unzip it and run `PocketGraph.exe`. Self-contained: no .NET or other installs. The app isn't code-signed, so if Windows says it "protected your PC", choose **More info → Run anyway**. It opens as a phone-sized window that behaves like the Android app; maximise it, or start it with `--desktop`, for the desktop layout. |
| **An Android phone** (arm64, Android 5+) | Install `PocketGraph-android.apk` from the [latest release](https://github.com/peter-villadsen/relate-android/releases/latest) (allow "install unknown apps"). |
| **An Android emulator** (x86_64, or arm64 on Apple Silicon) | Drag `PocketGraph-android.apk` onto the running emulator. |

Then: **Insights → Load demo ideas**, open **Mind map**, and try **Insights → How are these connected?** with
*"Plant #tomatoes along the south wall"* and *"#neo4j hackathon pitch"*: the path runs through Anna,
whom both ideas mention indirectly. Then open **Tasks**: tick off *"Add the Tasks tab"* and watch
*"Record a 30 s video"* and *"Publish the Windows zip"* become ready. In the mind map, search for *Bo* and
tap **⏳ Waiting on**. Finally, open **Explore** and try the example queries, including the syntax error.

Tested: Windows 11 x64; Galaxy S21 Ultra (arm64, Android 15); Lenovo tablet TB361FU (arm64, Android 16);
Pixel 5 emulator (x86_64, Android 14),
including a fresh install of the trimmed Release APK with location permission denied.

## The graph

```
(:Idea {id, text, created, location?})
  -[:TAGGED]->(:Topic {name})        #topic in the text
  -[:MENTIONS]->(:Person {name})     @Person in the text (@Anna_Larsen = "Anna Larsen")
  -[:CAPTURED_AT]->(:Place {name})   from GPS + reverse geocoding
  -[:RELATES_TO]->(:Idea)            "continue last thought", Link…, or a suggestion
  -[:BECAME]->(:Task {title, done})  "☑ Task" on an idea
(:Task)-[:BLOCKS]->(:Task)            the first must be done before the second can start
```

| Feature | Cypher behind it |
|---|---|
| Mind map around any node, 1–3 hops | `MATCH (c {id:$id}) OPTIONAL MATCH p=(c)-[*1..2]-() RETURN c, p` |
| How are these connected? | `MATCH p = shortestPath((a)-[*..12]-(b)) RETURN p` |
| Related, not linked yet | ideas sharing topics/people/places: `(i)--(shared)--(other:Idea) WHERE NOT (i)-[:RELATES_TO]-(other)` |
| Hubs / loose ends | degree ranking; ideas with `NOT (i)-[:RELATES_TO\|TAGGED\|MENTIONS]-()` |
| Tasks I can start now | `MATCH (t:Task {done:false}) WHERE NOT EXISTS { (:Task {done:false})-[:BLOCKS]->(t) }` |
| Do this first: unblocks most | `MATCH (t)-[:BLOCKS*1..30]->(d:Task {done:false}) RETURN t, count(DISTINCT d)` |
| What's waiting on @Bo? | `MATCH (x {id:$id})<-[:MENTIONS\|TAGGED]-(t:Task) OPTIONAL MATCH p=(t)-[:BLOCKS*1..30]->(d:Task) WHERE NOT d.done RETURN t, p` |
| Never acted on | `MATCH (i:Idea) WHERE NOT (i)-[:BECAME]->(:Task)`, most connected first |
| No loops | a new `(a)-[:BLOCKS]->(b)` is refused when `EXISTS { (b)-[:BLOCKS*1..30]->(a) }` |
| Export to Neo4j | `MERGE`-based script with uniqueness constraints (round-trip tested) |
| Explore tab | a raw Cypher console over your graph, with example queries, results as a graph or a table, and relate's error report |

## Code map

| Path | What |
|---|---|
| `Services/GraphStore.cs`, `GraphStore.Tasks.cs` | All Cypher. Writes are serialised on a writer connection; reads use their own. |
| `Services/CaptureParser.cs`, `CypherExporter.cs`, `DemoData.cs`, `AppServices.cs` | Parsing, export, demo data, location and navigation |
| `Pages/` | Capture, Mind map, Tasks, Insights, Explore |
| `Graph/` | Graph model, radial (mind map), layered (tasks) and force-directed layouts, the drawing code |
| `Controls/GraphCanvas.cs` | Pan / zoom / pinch / tap canvas used by Mind map, Tasks and Explore, with animated re-layout |
| `native/android/` | relate's native library built with the Android NDK (see below) |

## How the graph is drawn

No graph library: only `Microsoft.Maui.Graphics`, which ships with MAUI and draws through Android's native
canvas or Win2D on Windows.

1. **Extract** (`Graph/GraphModel.cs`): every `Node`, `Relationship` and `GraphPath` in a query result
   (including inside lists and maps) becomes a `VisualNode` or `VisualEdge`. Degree sets the node radius;
   parallel edges are numbered so they can bend apart.
2. **Layout**: `RadialLayout` (mind map) does a breadth-first walk from the centre; ring *k* holds nodes *k* hops
   away, and each node gets an angular wedge proportional to the leaves below it, capped at 160° so branches fan outwards.
   `ForceDirectedLayout` (Explore, paths) is Fruchterman–Reingold (repulsion k²/d, attraction d²/k, cooling),
   run per connected component, with the components packed in rows, on a background thread.
   `LayeredLayout` (Tasks) is a simple Sugiyama: a task's row is the longest chain of open tasks before it
   (Kahn's algorithm), so ready tasks are on top and every arrow points down; done tasks get a row above.
   Rows are ordered by the barycentre of their neighbours to reduce crossings and wrap to fit a phone.
3. **Draw** (`Graph/GraphDrawable.cs`, an `IDrawable`): one `Translate` + `Scale` for pan and zoom. Edges are
   quadratic Béziers clipped to the node circles (binary search for the boundary, then the sub-curve's
   control point), with triangle arrow heads and cubic self-loops; nodes are `FillCircle` + `DrawCircle` +
   `DrawString`, with a white icon per kind (bulb, checkbox, #, person, map pin) drawn from paths and a legend
   in the corner. Paths are highlighted by dimming everything else. Pages can restyle nodes: Tasks colours
   them by state and draws ▶, ✓ or the number of blockers inside as shapes. Ticking a task off animates the
   nodes to their new places and pulses the ones that became ready.
4. **Interact** (`Controls/GraphCanvas.cs`): `GraphicsView` touch events for tap (circle hit test; edges by
   sampling the curve), drag, pan and pinch-zoom, plus the mouse wheel on Windows.

## Platform status of Relate.Net 1.5.0

| Target | Result |
|---|---|
| Windows x64 | ✅ Works out of the box: `relate_ffi.dll` comes from the package's `runtimes/win-x64/native`. |
| Android arm64 / x86_64 | ✅ Works with the NDK-built `native/android/*/librelate_ffi.so` in this project. Tested on a Galaxy S21 Ultra (Android 15): in-memory and persistent databases. |
| Android with the package alone | ❌ `DllNotFoundException`. |

The package ships no `android-*` native assets. Without the project's own libraries, the Android build packs the package's
**Linux** `.so` files (glibc-linked, 4 KB pages) into the APK, and bionic can't load them:

```
dlopen failed: library "libgcc_s.so.1" not found: needed by .../lib/arm64/librelate_ffi.so
```

The csproj therefore adds `native/android/<abi>/librelate_ffi.so` as `AndroidNativeLibrary` items and removes
the package's `librelate_ffi.so` from the Android build (`RemoveGlibcRelateNative` target). How the libraries were
built, and how to rebuild them, is in [native/android/README.md](native/android/README.md). Upstream, adding the
same two builds to the Relate.Net package as `runtimes/android-arm64/native` and `runtimes/android-x64/native`
would make this workaround unnecessary.

relate's **single-file** store (`*.cl`) also works with these libraries, and a store file made on the phone
opens on Windows and the other way round; an open store is locked, so sharing it means close, copy, reopen.
See [the single-file spike](../docs/spike-single-file-store.md).

## Build and run

```powershell
dotnet build -t:Run -f net10.0-windows10.0.19041.0
dotnet build -t:Run -f net10.0-android        # deploys to the attached device or emulator
```

Judge builds (attached to each GitHub release):

```powershell
dotnet publish -f net10.0-android -c Release -p:AndroidPackageFormat=apk -o out/android
dotnet publish -f net10.0-windows10.0.19041.0 -c Release -p:WindowsPackageType=None `
  -p:SelfContained=true -p:WindowsAppSDKSelfContained=true -o out/windows
```

The APK is signed with the default debug key, which is fine for sideloading but not for the Play Store.
