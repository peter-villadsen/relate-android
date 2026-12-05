using Relate.Net;
using PocketGraph.Graph;

namespace PocketGraph.Services;

public enum TaskState { Ready, Blocked, Done }

/// <summary>A task with what the graph knows about it.</summary>
/// <param name="Blockers">Titles of the open tasks that must be done first.</param>
/// <param name="Unblocks">How many open tasks wait on this one, directly or further down the chain.</param>
public sealed record TaskItem(string Id, string Title, bool Done, IReadOnlyList<string> Blockers, long Unblocks)
{
    public TaskState State => Done ? TaskState.Done : Blockers.Count == 0 ? TaskState.Ready : TaskState.Blocked;

    public string Detail => State switch
    {
        TaskState.Done => "Done",
        TaskState.Ready when Unblocks > 0 => $"Ready · unblocks {Unblocks} task{(Unblocks == 1 ? "" : "s")}",
        TaskState.Ready => "Ready",
        _ => "Waiting for " + string.Join(", ", Blockers.Select(b => $"“{b}”")),
    };
}

/// <summary>All tasks, and the dependency graph to draw.</summary>
public sealed record TaskBoard(IReadOnlyList<TaskItem> Tasks, GraphModel Graph)
{
    /// <summary>Ready tasks, the ones that unblock the most work first.</summary>
    public IEnumerable<TaskItem> DoNext => Tasks.Where(t => t.State == TaskState.Ready).OrderByDescending(t => t.Unblocks);
    public int Count(TaskState state) => Tasks.Count(t => t.State == state);
}

public enum BlockResult { Added, AlreadyThere, WouldLoop, Same }

/// <summary>A person or topic that open tasks involve, to focus the task graph on.</summary>
public sealed record FocusOption(NodeSummary Node, long OpenTasks)
{
    public string Display => (Node.Label == "Person" ? "@" : "") + Node.Caption + $" ({OpenTasks})";
}

/// <summary>The tasks an idea became, and how far along they are.</summary>
public sealed record IdeaProgress(IReadOnlyList<TaskItem> Tasks)
{
    public string Summary
    {
        get
        {
            int done = Tasks.Count(t => t.Done), blocked = Tasks.Count(t => t.State == TaskState.Blocked);
            var text = $"{done} of {Tasks.Count} task{(Tasks.Count == 1 ? "" : "s")} done";
            return blocked > 0 ? text + $", {blocked} blocked" : text;
        }
    }
}

/// <summary>
/// Tasks and their dependencies: <c>(a:Task)-[:BLOCKS]->(b:Task)</c> means a must be done before b.
/// A task is ready when no open task blocks it. The graph is kept free of loops, so every open task
/// can eventually be done.
/// </summary>
public sealed partial class GraphStore
{
    // Variable-length bound: far longer than any real to-do chain, and keeps a hand-made loop
    // (created in the Explore console) from making queries expensive.
    private const int MaxChain = 30;

    private const string ReadyQuery = """
        MATCH (t:Task {done: false})
        WHERE NOT EXISTS { (:Task {done: false})-[:BLOCKS]->(t) }
        RETURN t.id AS id
        """;

    // ------------------------------------------------------------------ writes

    /// <summary>Adds a task. <paramref name="afterTaskId"/> blocks it; <paramref name="fromIdeaId"/> is the idea it came from.</summary>
    public async Task<string> AddTaskAsync(string title, string? afterTaskId = null, string? fromIdeaId = null)
    {
        title = title.Trim();
        if (title.Length == 0) throw new ArgumentException("A task needs a title.", nameof(title));
        var parsed = CaptureParser.Parse(title);
        var id = NewId("task");

        await WriteAsync(async writer =>
        {
            await using var tx = await writer.BeginTransactionAsync();
            await tx.QueryAsync(
                "CREATE (:Task {id: $id, title: $title, done: false, created: datetime($created)})",
                new { id, title, created = DateTimeOffset.Now });

            if (parsed.Topics.Count > 0)
            {
                await tx.QueryAsync("""
                    MATCH (t:Task {id: $id})
                    UNWIND $names AS name
                    MERGE (x:Topic {name: name}) ON CREATE SET x.id = 'topic-' + randomUUID()
                    MERGE (t)-[:TAGGED]->(x)
                    """, new { id, names = parsed.Topics });
            }
            if (parsed.People.Count > 0)
            {
                await tx.QueryAsync("""
                    MATCH (t:Task {id: $id})
                    UNWIND $names AS name
                    MERGE (p:Person {name: name}) ON CREATE SET p.id = 'person-' + randomUUID()
                    MERGE (t)-[:MENTIONS]->(p)
                    """, new { id, names = parsed.People });
            }
            if (afterTaskId is not null)
            {
                // A brand-new task can't close a loop, so no check is needed here.
                await tx.QueryAsync("MATCH (a:Task {id: $afterTaskId}), (t:Task {id: $id}) CREATE (a)-[:BLOCKS]->(t)",
                    new { afterTaskId, id });
            }
            if (fromIdeaId is not null)
            {
                await tx.QueryAsync("MATCH (i:Idea {id: $fromIdeaId}), (t:Task {id: $id}) CREATE (i)-[:BECAME]->(t)",
                    new { fromIdeaId, id });
            }
            await tx.CommitAsync();
        });
        return id;
    }

    /// <summary>Records that <paramref name="blockerId"/> must be done before <paramref name="blockedId"/>, unless that would make a loop.</summary>
    public async Task<BlockResult> AddBlockAsync(string blockerId, string blockedId)
    {
        if (blockerId == blockedId) return BlockResult.Same;
        var outcome = BlockResult.Added;
        await WriteAsync(async writer =>
        {
            var check = await writer.QueryAsync($$"""
                MATCH (a:Task {id: $blockerId}), (b:Task {id: $blockedId})
                RETURN EXISTS { (a)-[:BLOCKS]->(b) } AS there,
                       EXISTS { (b)-[:BLOCKS*1..{{MaxChain}}]->(a) } AS loop
                """, new { blockerId, blockedId });
            if (check.Count == 0) throw new InvalidOperationException("That task no longer exists.");
            if (check[0].Get<bool>("there")) { outcome = BlockResult.AlreadyThere; return; }
            if (check[0].Get<bool>("loop")) { outcome = BlockResult.WouldLoop; return; }
            await writer.QueryAsync("MATCH (a:Task {id: $blockerId}), (b:Task {id: $blockedId}) CREATE (a)-[:BLOCKS]->(b)",
                new { blockerId, blockedId });
        });
        return outcome;
    }

    public Task RemoveBlockAsync(string blockerId, string blockedId) =>
        WriteAsync(writer => writer.QueryAsync(
            "MATCH (:Task {id: $blockerId})-[r:BLOCKS]->(:Task {id: $blockedId}) DELETE r",
            new { blockerId, blockedId }));

    /// <summary>Ticks a task off (or reopens it) and returns the ids of tasks that became ready.</summary>
    public async Task<IReadOnlyList<string>> SetDoneAsync(string id, bool done)
    {
        var unlocked = new List<string>();
        await WriteAsync(async writer =>
        {
            var before = (await writer.QueryAsync(ReadyQuery)).Select(r => r.Get<string>("id")!).ToHashSet();
            await writer.QueryAsync(done
                ? "MATCH (t:Task {id: $id}) SET t.done = true, t.doneAt = datetime()"
                : "MATCH (t:Task {id: $id}) SET t.done = false REMOVE t.doneAt", new { id });
            var after = await writer.QueryAsync(ReadyQuery);
            unlocked.AddRange(after.Select(r => r.Get<string>("id")!).Where(x => !before.Contains(x) && x != id));
        });
        return unlocked;
    }

    // ------------------------------------------------------------------ reads

    /// <param name="focusId">
    /// A person or topic: draw only the tasks that involve it and the open tasks waiting on those
    /// ("what's waiting on @Bo?"). The task list always has every task.
    /// </param>
    public async Task<TaskBoard> TaskBoardAsync(bool includeDone, string? focusId = null)
    {
        var items = await Connection.QueryAsync($$"""
            MATCH (t:Task)
            OPTIONAL MATCH (b:Task {done: false})-[:BLOCKS]->(t)
            WITH t, collect(b.title) AS blockers
            OPTIONAL MATCH (t)-[:BLOCKS*1..{{MaxChain}}]->(d:Task {done: false})
            RETURN t, blockers, count(DISTINCT d) AS unblocks
            ORDER BY t.created
            """);
        var tasks = items.Select(r => ToTaskItem(r.Get<Node>("t")!, r.Get<List<string>>("blockers"), r.Get<long>("unblocks"))).ToList();

        var graph = focusId is null
            ? await Connection.QueryAsync("""
                MATCH (t:Task) WHERE $includeDone OR NOT t.done
                OPTIONAL MATCH (t)-[r:BLOCKS]->(u:Task) WHERE $includeDone OR NOT u.done
                RETURN t, r
                """, new { includeDone })
            : await Connection.QueryAsync($$"""
                MATCH (x {id: $focusId})<-[:MENTIONS|TAGGED]-(t:Task) WHERE $includeDone OR NOT t.done
                OPTIONAL MATCH p = (t)-[:BLOCKS*1..{{MaxChain}}]->(d:Task) WHERE NOT d.done
                RETURN t, p
                """, new { focusId, includeDone });
        return new TaskBoard(tasks, GraphModel.FromResult(graph, Connection));
    }

    /// <summary>People and topics that open tasks involve, the most involved first.</summary>
    public async Task<IReadOnlyList<FocusOption>> FocusOptionsAsync()
    {
        var result = await Connection.QueryAsync("""
            MATCH (t:Task {done: false})-[:MENTIONS|TAGGED]->(x)
            RETURN x, count(t) AS n
            ORDER BY n DESC, coalesce(x.name, '')
            """);
        return result.Select(r => new FocusOption(Summarize(r.Get<Node>("x")!), r.Get<long>("n"))).ToList();
    }

    /// <summary>The tasks an idea became (with "☑ Task"), or null when it has none.</summary>
    public async Task<IdeaProgress?> IdeaProgressAsync(string ideaId)
    {
        var result = await Connection.QueryAsync("""
            MATCH (:Idea {id: $ideaId})-[:BECAME]->(t:Task)
            OPTIONAL MATCH (b:Task {done: false})-[:BLOCKS]->(t)
            WITH t, collect(b.title) AS blockers
            RETURN t, blockers
            ORDER BY t.created
            """, new { ideaId });
        if (result.Count == 0) return null;
        return new IdeaProgress(result.Select(r => ToTaskItem(r.Get<Node>("t")!, r.Get<List<string>>("blockers"), 0)).ToList());
    }

    /// <summary>
    /// Ideas that never became a task, the most connected first: what you keep coming back to
    /// without acting on it.
    /// </summary>
    public async Task<IReadOnlyList<NodeSummary>> NeverActedOnAsync(int limit = 5)
    {
        var result = await Connection.QueryAsync("""
            MATCH (i:Idea) WHERE NOT (i)-[:BECAME]->(:Task)
            OPTIONAL MATCH (i)--(n)
            WITH i, count(n) AS degree
            WHERE degree > 0
            RETURN i, degree
            ORDER BY degree DESC, i.created DESC
            LIMIT $limit
            """, new { limit });
        return result.Select(r =>
        {
            var d = r.Get<long>("degree");
            return Summarize(r.Get<Node>("i")!, d == 1 ? "1 connection, no task yet" : $"{d} connections, no task yet");
        }).ToList();
    }

    private static TaskItem ToTaskItem(Node t, IReadOnlyList<string>? blockers, long unblocks) => new(
        t.Properties.GetValueOrDefault("id") as string ?? t.ElementId,
        t.Properties.GetValueOrDefault("title") as string ?? "",
        t.Properties.GetValueOrDefault("done") is true,
        blockers ?? [],
        unblocks);
}
