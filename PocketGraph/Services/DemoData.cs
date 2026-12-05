namespace PocketGraph.Services;

/// <summary>A believable week of captured thoughts, for demos and first runs.</summary>
public static class DemoData
{
    private static readonly (string Name, GeoPoint Point) Copenhagen = ("Copenhagen", new(55.6761, 12.5683));
    private static readonly (string Name, GeoPoint Point) Aarhus = ("Aarhus", new(56.1629, 10.2039));
    private static readonly (string Name, GeoPoint Point) Malmo = ("Malmö", new(55.6050, 13.0038));
    private static readonly (string Name, GeoPoint Point) Hellerup = ("Hellerup", new(55.7317, 12.5704));

    // text, place, hours ago, continues the previous thought
    private static readonly (string Text, (string Name, GeoPoint Point) Place, double HoursAgo, bool Continue)[] Ideas =
    [
        ("Use #relate as an embedded #graph store on the phone. Ask @Anna if the FFI is stable", Copenhagen, 160, false),
        ("Mind maps are trees, but my thoughts are a #graph", Copenhagen, 159.5, true),
        ("Offline first: nothing leaves the device unless I export it #privacy", Copenhagen, 158, true),
        ("Export as #cypher so the same graph loads straight into #neo4j. Check with @Bo", Aarhus, 120, false),
        ("\"How are these two ideas connected?\" = shortestPath. Great #demo moment", Aarhus, 119, true),
        ("Talk with @Anna about #ada code graphs on mobile", Malmo, 96, false),
        ("#ada analysis results as a #graph you can browse offline on site", Malmo, 95.5, true),
        ("Plant #tomatoes along the south wall this year", Hellerup, 72, false),
        ("Ask @Mette for her #tomatoes seeds", Hellerup, 71, true),
        ("Ask @Anna to water the #tomatoes while I'm at the hackathon", Hellerup, 50, false),
        ("Weekly review: list orphan ideas and the biggest hubs #review #demo", Copenhagen, 48, false),
        ("#neo4j hackathon pitch: Cypher everywhere, on the phone and on the server. @Bo likes it", Copenhagen, 30, false),
        ("Keep the layout off the UI thread or the phone stutters #performance", Copenhagen, 20, false),
        ("Keyboard dictation is good enough for voice capture in v1 #ux", Aarhus, 8, false),
        ("Photo nodes for whiteboard snapshots #ux #later", Aarhus, 2, true),
        ("Bring the S21 to the meetup for a live demo", Copenhagen, 1, false),
    ];

    public static async Task<int> LoadAsync(GraphStore store)
    {
        string? previous = null;
        var now = DateTimeOffset.Now;
        foreach (var (text, place, hoursAgo, cont) in Ideas)
        {
            previous = await store.CaptureAsync(new CaptureInput(
                text,
                place.Point,
                place.Name,
                now.AddHours(-hoursAgo),
                cont ? previous : null));
        }
        return Ideas.Length;
    }

    // title, indexes of the tasks it waits for, already done
    private static readonly (string Title, int[] After, bool Done)[] Tasks =
    [
        ("Build relate for Android with the NDK #relate", [], true),
        ("Pocket Graph MVP: capture and mind map #relate", [0], true),
        ("Add the Tasks tab #demo", [1], false),
        ("Record a 30 s video of the S21 #demo", [2], false),
        ("Publish the Windows zip for the judges #neo4j", [2], false),
        ("Write the hackathon README #neo4j", [1], false),
        ("Submit to the #neo4j hackathon", [3, 4, 5], false),
        ("Book the train to the meetup with @Bo", [], false),
        ("Charge the S21", [], false),
        ("Live demo at the meetup #demo", [7, 8], false),
        ("Ask @Mette for #tomatoes seeds", [], false),
        ("Plant #tomatoes along the south wall", [10], false),
        ("Ask @Anna to water the #tomatoes", [11], false),
    ];

    // task title prefix → text of the demo idea it came from
    private static readonly (string Task, string Idea)[] FromIdeas =
    [
        ("Live demo", "Bring the S21 to the meetup"),
        ("Ask @Mette", "Ask @Mette for her #tomatoes seeds"),
    ];

    /// <summary>A small hackathon plan with dependencies; two tasks come from demo ideas, if those are loaded.</summary>
    public static async Task<int> LoadTasksAsync(GraphStore store)
    {
        var ideas = new Dictionary<string, string>();
        foreach (var (task, idea) in FromIdeas)
        {
            var hit = (await store.SearchAsync(idea)).FirstOrDefault(n => n.Label == "Idea");
            if (hit is not null) ideas[task] = hit.Id;
        }
        var ids = new List<string>();
        foreach (var (title, after, _) in Tasks)
        {
            var from = ideas.FirstOrDefault(kv => title.StartsWith(kv.Key, StringComparison.Ordinal)).Value;
            var id = await store.AddTaskAsync(title, fromIdeaId: from);
            foreach (var a in after) await store.AddBlockAsync(ids[a], id);
            ids.Add(id);
        }
        for (int i = 0; i < Tasks.Length; i++)
        {
            if (Tasks[i].Done) await store.SetDoneAsync(ids[i], true);
        }
        return Tasks.Length;
    }
}
