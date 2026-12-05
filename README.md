# Pocket Graph: relate on Android

![Pocket Graph: from thought to action, in a graph that lives on your phone](docs/thumbnail.png)

> Your notes are a graph, but every notes app treats them as a list or a tree. **Pocket Graph** puts a real graph
> database on your phone. Capture a thought, and its #topics, @people and the place you're in become a graph.
> It answers questions a mind map can't: *how are these two ideas connected?*, *what can I start now?*,
> *what's waiting on Bo?* Ideas turn into tasks with dependencies, and Cypher works out what's ready, what
> unblocks the most, and refuses a plan that loops. It all runs on relate, an embedded Cypher database, offline
> and private, on Android phones and tablets. We built the Android version of relate's native library ourselves,
> because none existed. The same Cypher runs on the phone and in Neo4j.

**In one line:** an embedded Cypher graph database on your phone that turns scattered thoughts into connected ideas,
and ideas into a plan that knows what you can do next.

## About

**From thought to action, in a graph that lives on your phone.** A .NET MAUI app for Android and Windows that
captures ideas, links them to the topics, people and places they mention, and turns them into tasks with
dependencies. It all runs on [relate](https://github.com/relatedb/relate), an embedded Cypher graph database,
on the device.

- **Try it:** the APK and a self-contained Windows build are attached to the [latest release](https://github.com/peter-villadsen/relate-android/releases/latest).
- **The app:** [PocketGraph/README.md](PocketGraph/README.md) (features, graph model, Cypher, code map, build steps).
- **Hackathon submission:** [PocketGraph/SUBMISSION.md](PocketGraph/SUBMISSION.md).
- **relate for Android:** the NuGet package has no Android library, so this repo includes one built with the
  Android NDK; see [PocketGraph/native/android/](PocketGraph/native/android/README.md).

## Products, tools and AI used

- **Relate** (embedded graph database), through **Relate.Net 1.5.0**: a labelled property graph stored on the
  device; Cypher with `MERGE … ON CREATE SET`, `shortestPath`, variable-length paths (also inside `EXISTS { }`
  for the loop check), `COUNT { }`, `point()` and `point.distance`, `datetime()` and temporal accessors;
  multi-statement transactions; checkpoints; read-only opening in Explore; and relate's structured errors
  (Neo4j status code, GQLSTATUS, stage and a caret under the problem).
- **relate's native library for Android**, built by us from relate's source (Rust) with the Android NDK r28c and
  cargo-ndk; see `PocketGraph/native/android/`.
- **Third-party tools and libraries:** .NET 10, .NET MAUI, Microsoft.Maui.Graphics, the Android SDK and NDK,
  Rust, cargo-ndk, the Open Sans and Cascadia Mono fonts (SIL OFL), and Neo4j as the target of the Cypher export.
- **AI in the product:** none. Everything runs on the device without a model or a network.
- **AI used to build it:** Claude Code (Anthropic's Claude Opus models) wrote most of the code and
  documentation, to the author's design, decisions and review. The demo video's narration is the author's own
  voice, cloned with ElevenLabs.

MIT licensed, except the relate binaries, which are Apache 2.0 (see [LICENSE](LICENSE)).
