using Relate.Net;
using PocketGraph.Graph;

namespace PocketGraph.Services;

public readonly record struct GeoPoint(double Latitude, double Longitude);

/// <summary>One captured thought, plus the context the phone adds.</summary>
public sealed record CaptureInput(
    string Text,
    GeoPoint? Location = null,
    string? PlaceName = null,
    DateTimeOffset? Created = null,
    string? LinkFromIdeaId = null);

/// <summary>A node as shown in lists.</summary>
public sealed record NodeSummary(string Id, string Label, string Caption, string? Detail)
{
    public string Glyph => Label switch
    {
        "Idea" => "💡",
        "Topic" => "🏷",
        "Person" => "👤",
        "Place" => "📍",
        "Task" => "☑",
        _ => "•",
    };
}

public sealed record Suggestion(NodeSummary Idea, long Score, IReadOnlyList<string> Via)
{
    public string ViaText => "via " + string.Join(", ", Via);
}

public sealed record GraphStats(long Ideas, long Topics, long People, long Places, long Links, long Tasks);

/// <summary>A neighbourhood or path, ready to lay out and draw.</summary>
public sealed record GraphView(GraphModel Graph, string? CentreElementId, IReadOnlySet<string> Highlighted);

/// <summary>
/// The pocket knowledge graph, stored in an embedded relate database.
/// <code>
/// (:Idea {id, text, created, location?})
///   -[:TAGGED]->(:Topic {id, name})
///   -[:MENTIONS]->(:Person {id, name})
///   -[:CAPTURED_AT]->(:Place {id, name, location})
///   -[:RELATES_TO]->(:Idea)
///   -[:BECAME]->(:Task {id, title, done, created, doneAt?})-[:BLOCKS]->(:Task)
/// </code>
/// Every node has a stable string <c>id</c>; element ids are only used for drawing.
/// </summary>
public sealed partial class GraphStore : IDisposable
{
    private readonly RelateDatabase _db;

    private GraphStore(RelateDatabase db)
    {
        _db = db;
        _writer = db.Connect();
        Connection = db.Connect();
    }

    // Writes go through their own connection, one at a time; reads use Connection. Reads therefore
    // never land inside a write transaction (relate rejects that), and only see committed data.
    private readonly RelateConnection _writer;
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    /// <summary>The read connection: for queries, the exporter and the Cypher console.</summary>
    public RelateConnection Connection { get; }
    public string Location => _db.Location;

    /// <summary>Raised after any write, so pages can refresh.</summary>
    public event EventHandler? Changed;

    public static GraphStore Open(string folder)
    {
        Directory.CreateDirectory(folder);
        return new GraphStore(RelateDatabase.Open(folder));
    }

    public static GraphStore OpenInMemory() => new(RelateDatabase.OpenInMemory());

    public void Checkpoint() => _db.Checkpoint();

    public void Dispose() => _db.Dispose();

    private static string NewId(string prefix) => $"{prefix}-{Guid.NewGuid():N}";

    private void OnChanged() => Changed?.Invoke(this, EventArgs.Empty);

    /// <summary>Runs one write on the writer connection, after any write already in progress.</summary>
    private async Task WriteAsync(Func<RelateConnection, Task> write)
    {
        await _writeLock.WaitAsync();
        try
        {
            await write(_writer);
        }
        finally
        {
            _writeLock.Release();
        }
        OnChanged();
    }

    // ------------------------------------------------------------------ writes

    public async Task<string> CaptureAsync(CaptureInput input)
    {
        var text = input.Text.Trim();
        if (text.Length == 0) throw new ArgumentException("Nothing to capture.", nameof(input));

        var parsed = CaptureParser.Parse(text);
        var id = NewId("idea");

        await WriteAsync(async writer =>
        {
            await using var tx = await writer.BeginTransactionAsync();
            await tx.QueryAsync(
                "CREATE (:Idea {id: $id, text: $text, created: datetime($created)})",
                new { id, text, created = input.Created ?? DateTimeOffset.Now });

            if (input.Location is { } loc)
            {
                var place = string.IsNullOrWhiteSpace(input.PlaceName)
                    ? $"{loc.Latitude:0.00}, {loc.Longitude:0.00}"
                    : input.PlaceName.Trim();
                await tx.QueryAsync("""
                    MATCH (i:Idea {id: $id})
                    SET i.location = point({latitude: $lat, longitude: $lon})
                    MERGE (p:Place {name: $place})
                      ON CREATE SET p.id = $placeId, p.location = point({latitude: $lat, longitude: $lon})
                    MERGE (i)-[:CAPTURED_AT]->(p)
                    """,
                    new { id, lat = loc.Latitude, lon = loc.Longitude, place, placeId = NewId("place") });
            }

            if (parsed.Topics.Count > 0)
            {
                await tx.QueryAsync("""
                    MATCH (i:Idea {id: $id})
                    UNWIND $names AS name
                    MERGE (t:Topic {name: name}) ON CREATE SET t.id = 'topic-' + randomUUID()
                    MERGE (i)-[:TAGGED]->(t)
                    """, new { id, names = parsed.Topics });
            }

            if (parsed.People.Count > 0)
            {
                await tx.QueryAsync("""
                    MATCH (i:Idea {id: $id})
                    UNWIND $names AS name
                    MERGE (p:Person {name: name}) ON CREATE SET p.id = 'person-' + randomUUID()
                    MERGE (i)-[:MENTIONS]->(p)
                    """, new { id, names = parsed.People });
            }

            if (input.LinkFromIdeaId is { } previous)
            {
                await tx.QueryAsync("""
                    MATCH (a:Idea {id: $previous}), (b:Idea {id: $id})
                    MERGE (a)-[:RELATES_TO]->(b)
                    """, new { previous, id });
            }

            await tx.CommitAsync();
        });
        return id;
    }

    /// <summary>Links any two nodes. Linking a node to itself, or twice, does nothing.</summary>
    public async Task LinkAsync(string fromId, string toId)
    {
        if (fromId == toId) return;
        await WriteAsync(writer => writer.QueryAsync("""
            MATCH (a {id: $fromId}), (b {id: $toId})
            WHERE NOT (a)-[:RELATES_TO]-(b)
            CREATE (a)-[:RELATES_TO]->(b)
            """, new { fromId, toId }));
    }

    public async Task UnlinkAsync(string aId, string bId)
    {
        await WriteAsync(writer => writer.QueryAsync(
            "MATCH (a {id: $aId})-[r:RELATES_TO]-(b {id: $bId}) DELETE r", new { aId, bId }));
    }

    /// <summary>Deletes a node and its relationships, then any topic, person or place left unused.</summary>
    public async Task DeleteAsync(string id)
    {
        await WriteAsync(async writer =>
        {
            await using var tx = await writer.BeginTransactionAsync();
            await tx.QueryAsync("MATCH (n {id: $id}) DETACH DELETE n", new { id });
            await tx.QueryAsync("""
                MATCH (n) WHERE (n:Topic OR n:Person OR n:Place) AND NOT (n)--()
                DELETE n
                """);
            await tx.CommitAsync();
        });
    }

    public Task DeleteAllAsync() => WriteAsync(writer => writer.QueryAsync("MATCH (n) DETACH DELETE n"));

    // ------------------------------------------------------------------ reads: lists

    public async Task<IReadOnlyList<NodeSummary>> RecentIdeasAsync(int limit = 50)
    {
        var result = await Connection.QueryAsync("""
            MATCH (i:Idea)
            OPTIONAL MATCH (i)-[:CAPTURED_AT]->(p:Place)
            RETURN i, p.name AS place
            ORDER BY i.created DESC
            LIMIT $limit
            """, new { limit });
        return result.Select(r => Summarize(r.Get<Node>("i")!, IdeaDetail(r.Get<Node>("i")!, r.Get<string?>("place")))).ToList();
    }

    public async Task<IReadOnlyList<NodeSummary>> SearchAsync(string text, int limit = 30)
    {
        var result = await Connection.QueryAsync("""
            MATCH (n)
            WHERE toLower(coalesce(n.text, n.title, n.name, '')) CONTAINS toLower($text)
            RETURN n
            LIMIT $limit
            """, new { text, limit });
        return result.Select(r => Summarize(r.Get<Node>("n")!)).ToList();
    }

    /// <summary>Ideas that share topics, people or places with this one but aren't linked to it yet.</summary>
    public async Task<IReadOnlyList<Suggestion>> SuggestAsync(string id, int limit = 5)
    {
        var result = await Connection.QueryAsync("""
            MATCH (i {id: $id})--(shared)--(other:Idea)
            WHERE other <> i AND NOT (shared:Idea) AND NOT (shared:Task) AND NOT (i)-[:RELATES_TO]-(other)
            WITH other, collect(DISTINCT shared) AS via
            RETURN other, size(via) AS score, [s IN via | coalesce(s.name, s.text)] AS names
            ORDER BY score DESC, other.created DESC
            LIMIT $limit
            """, new { id, limit });
        return result.Select(r => new Suggestion(
                Summarize(r.Get<Node>("other")!),
                r.Get<long>("score"),
                r.Get<List<string>>("names")!))
            .ToList();
    }

    /// <summary>Ideas with no topics, people or links: candidates for the weekly review.</summary>
    public async Task<IReadOnlyList<NodeSummary>> OrphansAsync(int limit = 30)
    {
        var result = await Connection.QueryAsync("""
            MATCH (i:Idea)
            WHERE NOT (i)-[:RELATES_TO|TAGGED|MENTIONS|BECAME]-()
            RETURN i ORDER BY i.created DESC LIMIT $limit
            """, new { limit });
        return result.Select(r => Summarize(r.Get<Node>("i")!)).ToList();
    }

    /// <summary>The most connected nodes of any kind.</summary>
    public async Task<IReadOnlyList<NodeSummary>> HubsAsync(int limit = 10)
    {
        var result = await Connection.QueryAsync("""
            MATCH (n)-[r]-()
            WITH n, count(r) AS degree
            RETURN n, degree ORDER BY degree DESC LIMIT $limit
            """, new { limit });
        return result.Select(r => Summarize(r.Get<Node>("n")!, r.Get<long>("degree") is var d && d == 1 ? "1 connection" : $"{d} connections")).ToList();
    }

    public async Task<GraphStats> StatsAsync()
    {
        var labels = await Connection.QueryAsync("MATCH (n) UNWIND labels(n) AS l RETURN l, count(*) AS c");
        var counts = labels.ToDictionary(r => r.Get<string>("l")!, r => r.Get<long>("c"));
        var links = (await Connection.QueryAsync("MATCH ()-[r:RELATES_TO]->() RETURN count(r)")).Scalar<long>();
        long Get(string l) => counts.TryGetValue(l, out var c) ? c : 0;
        return new GraphStats(Get("Idea"), Get("Topic"), Get("Person"), Get("Place"), links, Get("Task"));
    }

    // ------------------------------------------------------------------ reads: graphs

    /// <summary>Everything within <paramref name="hops"/> (1–3) of a node.</summary>
    public async Task<GraphView?> NeighbourhoodAsync(string id, int hops)
    {
        hops = Math.Clamp(hops, 1, 3);   // inlined: Cypher doesn't take parameters as path bounds
        var result = await Connection.QueryAsync($$"""
            MATCH (c {id: $id})
            OPTIONAL MATCH p = (c)-[*1..{{hops}}]-()
            RETURN c, p
            LIMIT 500
            """, new { id });
        if (result.Count == 0) return null;

        var centre = result[0].Get<Node>("c")!;
        var graph = GraphModel.FromResult(result, Connection);
        return new GraphView(graph, centre.ElementId, new HashSet<string>());
    }

    /// <summary>The shortest chain between two nodes, or null when they aren't connected.</summary>
    public async Task<GraphView?> PathAsync(string fromId, string toId)
    {
        var result = await Connection.QueryAsync("""
            MATCH (a {id: $fromId}), (b {id: $toId})
            MATCH p = shortestPath((a)-[*..12]-(b))
            RETURN a, p
            """, new { fromId, toId });
        if (result.Count == 0) return null;

        var path = result[0].Get<GraphPath>("p")!;
        var graph = GraphModel.FromResult(result, Connection);
        var highlighted = path.Nodes.Select(n => n.ElementId)
            .Concat(path.Relationships.Select(r => r.ElementId))
            .ToHashSet();
        return new GraphView(graph, result[0].Get<Node>("a")!.ElementId, highlighted);
    }

    // ------------------------------------------------------------------ helpers

    private static string IdeaDetail(Node idea, string? place)
    {
        var when = idea.Properties.GetValueOrDefault("created") switch
        {
            DateTimeOffset d => d.ToLocalTime().ToString("g"),
            CypherZonedDateTime z => ((DateTimeOffset)z).ToLocalTime().ToString("g"),
            _ => null,
        };
        return string.Join(" · ", new[] { when, place }.Where(s => !string.IsNullOrEmpty(s)));
    }

    public static NodeSummary Summarize(Node node, string? detail = null)
    {
        var label = node.Labels.Count > 0 ? node.Labels[0] : "Node";
        var props = node.Properties;
        var id = props.GetValueOrDefault("id") as string ?? node.ElementId;
        var caption = label switch
        {
            "Idea" => props.GetValueOrDefault("text") as string,
            "Topic" => "#" + props.GetValueOrDefault("name"),
            "Task" => props.GetValueOrDefault("title") as string,
            _ => props.GetValueOrDefault("name") as string,
        } ?? id;
        detail ??= label == "Idea" ? IdeaDetail(node, null) : label;
        return new NodeSummary(id, label, caption, detail);
    }
}
