using Relate.Net;

namespace ClSpike;

/// <summary>Single-file (*.cl) Relate stores, the way Pocket Graph would use them. Same code on Windows and Android.</summary>
public static class SpikeTests
{
    public static int Failures;

    public static void Run(string dir, string tag, Action<string> log)
    {
        Failures = 0;
        void Check(string what, Func<string> test)
        {
            try { log($"PASS {what}: {test()}"); }
            catch (Exception e) { Failures++; log($"FAIL {what}: {e.GetType().Name}: {Oneline(e.Message)}"); }
        }

        log($"== {tag}: {System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier}, dir {dir}");
        var path = Path.Combine(dir, $"{tag}.cl");
        foreach (var f in Directory.EnumerateFiles(dir, $"{tag}*")) File.Delete(f);

        // 1. Create, write Pocket Graph-shaped data through a writer connection, read through a reader connection.
        var db = RelateDatabase.Open(path);
        var writer = db.Connect();
        var reader = db.Connect();
        Check("1 create + MERGE/datetime/point writes", () =>
        {
            writer.Query("""
                MERGE (i:Idea {id: 'i1'}) ON CREATE SET i.text = 'Plant #tomatoes', i.created = datetime('2026-12-06T10:00:00Z'),
                      i.location = point({latitude: 55.73, longitude: 12.57})
                MERGE (t:Topic {name: 'tomatoes'}) MERGE (i)-[:TAGGED]->(t)
                MERGE (p:Person {name: 'Anna'}) MERGE (i)-[:MENTIONS]->(p)
                MERGE (a:Task {id: 't1', title: 'Get seeds', done: false}) MERGE (b:Task {id: 't2', title: 'Plant', done: false})
                MERGE (a)-[:BLOCKS]->(b) MERGE (i)-[:BECAME]->(a)
                """);
            return "ok";
        });
        Check("2 reader connection sees writer's data (open db)", () =>
            $"{reader.Query("MATCH (n) RETURN count(n)").Scalar<long>()} nodes; ready = " +
            string.Join(",", reader.Query("MATCH (t:Task {done:false}) WHERE NOT EXISTS { (:Task {done:false})-[:BLOCKS]->(t) } RETURN t.title").Select(r => r.Get<string>(0))));
        Check("3 entries while open", () => Entries(dir, tag));

        // 2. Share while open: checkpoint, then copy the file and open the copy.
        Check("4 checkpoint, copy while open, open copy", () =>
        {
            db.Checkpoint();
            var copy = Path.Combine(dir, $"{tag}-shared.cl");
            File.Copy(path, copy, overwrite: true);
            using var c = RelateDatabase.OpenReadOnly(copy);
            using var cc = c.Connect();
            return $"copy has {cc.Query("MATCH (n) RETURN count(n)").Scalar<long>()} nodes";
        });
        Check("5 write more, copy WITHOUT checkpoint, open copy", () =>
        {
            writer.Query("CREATE (:Idea {id: 'i2', text: 'after checkpoint'})");
            var copy = Path.Combine(dir, $"{tag}-nocheckpoint.cl");
            File.Copy(path, copy, overwrite: true);
            using var c = RelateDatabase.OpenReadOnly(copy);
            using var cc = c.Connect();
            return $"copy has {cc.Query("MATCH (n) RETURN count(n)").Scalar<long>()} nodes (live db has {reader.Query("MATCH (n) RETURN count(n)").Scalar<long>()})";
        });
        Check("6 second read-only open of the live file", () =>
        {
            using var ro = RelateDatabase.OpenReadOnly(path);
            using var rc = ro.Connect();
            return $"{rc.Query("MATCH (n) RETURN count(n)").Scalar<long>()} nodes";
        });

        // The share pattern if the open file can't be copied: close, copy, reopen.
        Check("6b close, copy, reopen (share pattern)", () =>
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            reader.Dispose(); writer.Dispose(); db.Dispose();
            var copy = Path.Combine(dir, $"{tag}-closed-copy.cl");
            File.Copy(path, copy, overwrite: true);
            db = RelateDatabase.Open(path); writer = db.Connect(); reader = db.Connect();
            var ms = sw.ElapsedMilliseconds;
            using var c = RelateDatabase.OpenReadOnly(copy);
            using var cc = c.Connect();
            return $"{ms} ms; copy has {cc.Query("MATCH (n) RETURN count(n)").Scalar<long>()} nodes, reopened live db has {reader.Query("MATCH (n) RETURN count(n)").Scalar<long>()}";
        });

        // 3. Close and reopen: everything persisted, no side files.
        reader.Dispose(); writer.Dispose(); db.Dispose();
        Check("7 entries after close", () => Entries(dir, tag));
        Check("8 reopen read-write, data and types intact", () =>
        {
            using var d = RelateDatabase.Open(path);
            using var c = d.Connect();
            var r = c.Query("MATCH (i:Idea {id:'i1'}) RETURN count{ (i)--() }, toString(i.created), i.location.latitude").Single();
            return $"{c.Query("MATCH (n) RETURN count(n)").Scalar<long>()} nodes; i1 degree {r.Get<long>(0)}, created {r.Get<string>(1)}, lat {r.Get<double>(2)}";
        });
        Check("9 file size", () => $"{new FileInfo(path).Length:N0} bytes");

        // 4. A file made on the other platform, if one was put here.
        foreach (var foreign in Directory.EnumerateFiles(dir, "from-*.cl"))
            Check($"10 open foreign file {Path.GetFileName(foreign)}", () =>
            {
                using var d = RelateDatabase.OpenReadOnly(foreign);
                using var c = d.Connect();
                var r = c.Query("MATCH (i:Idea {id:'i1'}) RETURN toString(i.created), i.location.latitude").Single();
                var path = c.Query("MATCH p = shortestPath((:Topic {name:'tomatoes'})-[*..5]-(:Task {id:'t2'})) RETURN length(p)").Scalar<long>();
                return $"{c.Query("MATCH (n) RETURN count(n)").Scalar<long>()} nodes; created {r.Get<string>(0)}, lat {r.Get<double>(1)}, path length {path}";
            });

        log($"== {tag}: {Failures} failure(s)");
    }

    private static string Entries(string dir, string tag) =>
        string.Join(", ", Directory.EnumerateFileSystemEntries(dir).Select(Path.GetFileName).Where(n => n!.StartsWith(tag)).Order());

    private static string Oneline(string s)
    {
        var line = s.ReplaceLineEndings(" ").Trim();
        return line.Length > 160 ? line[..160] : line;
    }
}
