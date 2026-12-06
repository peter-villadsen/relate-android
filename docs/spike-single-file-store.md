# Spike: relate's single-file store on Android and Windows

Date: 2026-12-06. Code: [`spikes/single-file-store/`](../spikes/single-file-store/).

## Question

Pocket Graph keeps its graph in a relate **directory** store in the app's private data folder. relate also has a
**single-file** mode: open a path ending in `.cl` and the whole database is one file. A single file would make
"your graph is a document you own" possible: share it, back it up, or move it between the phone and the Windows
build without a cloud. Does single-file mode work with Pocket Graph's setup, on Android and on Windows, and can a
file made on one platform be opened on the other?

## Setup

- **Relate.Net 1.5.0** from nuget.org on both platforms (package sha256 `cb055f1a…`).
- **Windows:** Windows 11 x64, with the package's own `relate_ffi.dll`.
- **Android:** Galaxy S21 Ultra (SM-G998U, arm64, Android 15), with Pocket Graph's NDK-built
  `native/android/arm64-v8a/librelate_ffi.so` (relate commit `2e1b4ad`, v1.5.0), swapped in for the package's glibc
  library exactly as Pocket Graph does.
- **The same test code on both** (`Shared/SpikeTests.cs`), hosted by a console app (`Win/`) and a plain .NET Android
  app (`Droid/`, package `com.spike.relatesinglefile`, so Pocket Graph's own data is never touched).

The tests write Pocket Graph-shaped data (`MERGE … ON CREATE SET`, `datetime()`, `point()`, ideas, topics, people
and `BLOCKS` between tasks) through a writer connection and read it through a second connection, as
`GraphStore` does.

## Results

| # | Test | Windows | Android |
|---|---|---|---|
| 1 | Create `<name>.cl` and write through a writer connection | ✅ | ✅ |
| 2 | A reader connection on the same open database sees the writes ("ready" tasks query) | ✅ | ✅ |
| 3 | While open, the store is one file: no lock, WAL or other side files | ✅ | ✅ |
| 4 | Checkpoint, then copy the file while the database is open | ❌ file locked | ❌ file locked |
| 5 | Write more, copy without a checkpoint while open | ❌ file locked | ❌ file locked |
| 6 | A second `OpenReadOnly` of a file that is already open | ❌ `internal error` | ❌ `internal error` |
| 6b | Close the database, copy the file, reopen it | ✅ 61 ms | ✅ 78 ms |
| 7 | After closing, still one file per store | ✅ | ✅ |
| 8 | Reopen read-write: all nodes, the relationships, `datetime` and `point` values intact | ✅ | ✅ |
| 9 | File size for 6 nodes and 6 relationships | 45,056 bytes | 45,056 bytes |
| 10 | Open a file made on the other platform: counts, `datetime`, `point` and a `shortestPath` query | ✅ made on the phone | ✅ made on Windows |

Both files start with the same header (`MDBCLB01`); the format is the same on both platforms.

## Findings

1. **Single-file mode works on Android and Windows**, with Pocket Graph's own Android library and the package's
   Windows library, including the writer and reader connections Pocket Graph uses.
2. **The files are portable.** A store made on the phone opens on Windows and the other way round, with the same
   data, value types and query results.
3. **An open store is locked.** relate locks the file while the database is open, on both platforms: it can't be
   copied, even right after a checkpoint, and it can't be opened a second time, not even read-only.
4. **Close, copy, reopen works and is fast** (under 80 ms for this small store). The copy contains every
   committed write, including those after the last checkpoint: closing flushes them.

## What it would mean for Pocket Graph

- **Share or back up the graph as one file:** close the database (`GraphStore` owns it), copy the `.cl` file to a
  temporary file, reopen, then hand the copy to the share sheet. The writer and reader connections must be closed
  first, so the app has to pause captures for those milliseconds.
- **Open a received graph:** copy the incoming file into the app's data folder and open that copy, rather than
  opening a file still held by another app.
- **Moving existing users:** today's store is a directory (`AppDataDirectory/pocketgraph`). Switching modes needs
  a one-time migration, for example by exporting the graph and replaying it into a new `.cl` file.
- **adb can't read files the app creates** in its own folder on Android 15 ("Permission denied"); the spike used
  `run-as`. A real feature would go through the share sheet anyway.

Nothing in Pocket Graph was changed by this spike.

## Rerunning it

Windows:

```powershell
cd spikes/single-file-store/Win
dotnet run -- ../out        # writes win.cl; also opens any from-*.cl it finds in ../out
```

Android (a device or emulator on adb; from Git Bash, set `MSYS_NO_PATHCONV=1` so device paths aren't rewritten):

```sh
cd spikes/single-file-store/Droid
dotnet build                # assemblies are embedded in the APK, so a plain adb install works
adb install -r bin/Debug/net10.0-android/com.spike.relatesinglefile-Signed.apk
adb shell mkdir -p /sdcard/Android/data/com.spike.relatesinglefile/files
adb push ../out/win.cl /sdcard/Android/data/com.spike.relatesinglefile/files/from-windows.cl
adb shell monkey -p com.spike.relatesinglefile -c android.intent.category.LAUNCHER 1
adb logcat -d -s CLSPIKE:I  # results; the app also shows them on screen
adb exec-out run-as com.spike.relatesinglefile cat /storage/emulated/0/Android/data/com.spike.relatesinglefile/files/android.cl > ../out/from-android.cl
adb uninstall com.spike.relatesinglefile
```

Then run the Windows host again to open `from-android.cl`. The program exits with the number of failed checks;
tests 4, 5 and 6 fail by design: they record that an open store is locked.

The Android project sets `EmbedAssembliesIntoApk`: a Debug APK installed with plain `adb install` otherwise has no
assemblies (Fast Deployment) and aborts at start with "No assemblies found … Fast Deployment".
