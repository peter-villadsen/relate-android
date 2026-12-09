# Pocket Graph

**From thought to action, in a graph that lives on your phone.**
A mind map that turns into a graph, and a to-do list that knows what you can start now, both running on
[relate](https://github.com/relatedb/relate), an embedded Cypher database, on an ordinary Android phone or tablet.

## Elevator pitch

A graph database on your phone: capture ideas, link #topics, @people and places, and turn them into tasks that know what you can start now. Offline Cypher on Android, powered by relate.

## Inspiration

Mind maps are trees, but thoughts aren't. An idea about tomatoes involves Mette (who has the seeds), Anna
(who waters them) and Hellerup (where they grow), and the same people turn up in ideas about other things
entirely. Ideas then turn into plans, and plans have dependencies: you can't plant before you have the seeds.

That is a graph, and the questions people actually ask about their notes are graph questions:
*How are these two ideas connected? What can I start now? What's waiting on Bo?*
We wanted to show that a graph database belongs on the phone itself: offline, private, instant, and
queried with the same Cypher you'd use against Neo4j.

## What it does

- **Capture** a thought in one line. `#topics`, `@people` and the place you're at become nodes and
  relationships automatically. "Continue last thought" links it to the previous one.
- **Mind map** around any node, 1–3 hops out. Each kind of node has its own colour and icon, every
  relationship is labelled, and the card suggests related ideas you haven't linked yet (ideas that share
  topics, people or places).
- **How are these connected?** Pick two ideas and see the shortest path through your topics, people and places.
- **Tasks** are a dependency graph: `(:Task)-[:BLOCKS]->(:Task)`. A task is ready when nothing open blocks it.
  Pocket Graph shows what you can start now, ranks it by how much work it unblocks, and refuses a dependency
  that would create a loop. Tick a task off and the graph re-lays itself out, with the tasks it was holding up
  pulsing as they become ready.
- **Ideas and tasks are one graph.** An idea shows the tasks it became and how far they got. *Waiting on @Bo*
  focuses the task graph on a person or topic. Insights lists the ideas you keep connecting to but never acted on.
- **Insights**: hubs, loose ends, and a one-tap export of the whole graph as a Cypher script for Neo4j.
- **Explore** is a Cypher console on the phone: example queries over your graph, a graph view or a table of
  results, and relate's full error report (with a `^` under the problem) when the Cypher is wrong.

Everything stays on the device. No server, no account, no network needed.

## How we built it

- **.NET 10 MAUI in C#**, one codebase for Android and Windows.
- **relate through the Relate.Net 1.5.0 NuGet package.** The package ships native libraries for Windows,
  Linux and macOS, but not Android. Its Linux arm64 library is built against glibc and fails to load on
  Android (`libgcc_s.so.1 not found`). So we built relate's C FFI library ourselves with the **Android NDK**
  (r28c, via cargo-ndk) for arm64-v8a and x86_64, targeting API 21 and aligned for Android's 16 KB memory pages.
  A small MSBuild target swaps it in for the package's glibc library. Relate.Net's managed API then works
  unchanged on Android.
- **All data access is Cypher**, including `MERGE … ON CREATE SET`, `shortestPath`, variable-length patterns
  inside `EXISTS { }` (for the loop check), `COUNT { }`, `point()` and `point.distance`, temporal values, and
  multi-statement transactions. For example, "what can I start now" is:
  ```cypher
  MATCH (t:Task {done: false})
  WHERE NOT EXISTS { (:Task {done: false})-[:BLOCKS]->(t) }
  RETURN t
  ```
- **No graph rendering library.** The drawing is our own code on `Microsoft.Maui.Graphics`: curved edges clipped to the node
  circles, arrowheads, labels along the edges, and icons drawn as vector shapes. It uses three layouts written for
  the app: radial for the mind map, layered (Sugiyama-style) for tasks, and force-directed for the console.
- **A writer connection and a reader connection** to the same database, with writes serialised, so the UI can
  keep reading while a capture is being saved.

## Challenges we ran into

- **Getting relate onto Android at all**: diagnosing the glibc dependency, cross-compiling the Rust FFI with
  the NDK, and making the NuGet package pick up our libraries instead of its own. We verified it with the app's full set of queries on a real phone and the x86_64 Android emulator.
- **Concurrent access:** relate rejects a read that lands inside another operation's transaction on the same
  connection. That only showed up in Release builds on the emulator. Separate reader and writer connections fixed it.
- **Making a graph readable on a 6-inch screen**: a minimum zoom with the ready tasks anchored at the top,
  relationship labels that run along the edges so they don't pile up around a hub, and icons so you can tell
  a person from a place at a glance. There is a lot of information, and showing it in the limited screen real estate available 
  on a phone is difficult. The UI works much better on a tablet; to see the wider layout without one, maximise or resize the Windows app.

## Accomplishments that we're proud of

- relate running natively on a real phone (Galaxy S21 Ultra, Android 15), a tablet (Lenovo TB361FU, Android 16)
  and the x86_64 Android emulator,
  including the trimmed Release build.
- The app runs Cypher queries that go beyond simple lookups on the device: loop detection, transitive "unblocks"
  counts and shortest paths, all instant and offline. That is the promise of the embedded database.
- The same graph and the same Cypher work on the phone and in Neo4j: the export is a plain Cypher script.

## What we learned

- relate's Cypher coverage is broad enough for a real app: subqueries, variable-length paths, spatial and
  temporal functions all just worked. Its errors come with Neo4j status codes, GQLSTATUS and a pointer to
  the problem, which made them good enough to show to users as they are.
- With a graph model, features that cut across parts of the app (ideas ↔ tasks ↔ people) are a query, not a schema change.

## What's next

- Contribute the Android native libraries (`android-arm64`, `android-x64`) back to the Relate.Net package,
  so any .NET mobile app can use relate without a custom build.
- Build iOS support as well as Android support.
- Route long edges around nodes in the task layout, add due dates and the critical path, and add voice capture.
- Optional sync of the graph to a Neo4j instance.

## Try it

| Run on | Do this |
|---|---|
| Windows 10/11 x64 | Download `PocketGraph-windows-x64.zip` from the [latest release](https://github.com/peter-villadsen/relate-android/releases/latest), unzip it, run `PocketGraph.exe`. The app isn't code-signed, so if Windows says it "protected your PC", choose **More info → Run anyway**. It opens as a phone-sized window. |
| An Android phone or tablet | Install `PocketGraph-android.apk` from the [latest release](https://github.com/peter-villadsen/relate-android/releases/latest). |
| An Android emulator | Drag the APK onto it (x86_64 and arm64 builds are included). |

Then: **Insights → Load demo ideas**, explore the **Mind map**, open **Tasks** and tick off
*"Add the Tasks tab"*, search for *Bo* and tap **⏳ Waiting on**, and try the example queries in **Explore**.
In any graph, pinch with two fingers (or use the mouse wheel or the **+** button on Windows) to zoom: when you
zoom out far, the names on the nodes and relationships are hidden, and they come back as you zoom in.

The Windows build runs the same app and the same relate engine, using the package's Windows library. Only the
Android builds use the Android library we built.

## Products, tools and AI used

- **Relate** (embedded graph database), through **Relate.Net 1.5.0**: a labelled property graph stored on the
  device; Cypher with `MERGE … ON CREATE SET`, `shortestPath`, variable-length paths (also inside `EXISTS { }`
  for the loop check), `COUNT { }`, `point()` and `point.distance`, `datetime()` and temporal accessors;
  multi-statement transactions; checkpoints; and relate's structured errors
  (Neo4j status code, GQLSTATUS, stage and a caret under the problem).
- **relate's native library for Android**, built by us from relate's source (Rust) with the Android NDK r28c and
  cargo-ndk; see `PocketGraph/native/android/`.
- **Third-party tools and libraries:** .NET 10, .NET MAUI, Microsoft.Maui.Graphics, the Android SDK and NDK,
  Rust, cargo-ndk, the Open Sans and Cascadia Mono fonts (SIL OFL), and Neo4j as the target of the Cypher export.
- **AI in the product:** none. Everything runs on the device without a model or a network.
- **AI used to build it:** Claude Code (Anthropic's Claude Opus models) wrote most of the code and
  documentation, to the author's design, decisions and review. The demo video's narration is the author's own
  voice, cloned with ElevenLabs.

## Built with

relate · Relate.Net · Cypher · C# · .NET MAUI · Microsoft.Maui.Graphics · Rust · Android NDK · cargo-ndk
