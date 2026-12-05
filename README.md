# Pocket Graph: relate on Android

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
