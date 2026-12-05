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

MIT licensed, except the relate binaries, which are Apache 2.0 (see [LICENSE](LICENSE)).
