namespace PocketGraph.Graph;

/// <summary>
/// Layered (Sugiyama-style) layout for a dependency graph, flowing top to bottom, which suits a
/// portrait phone. A node's row is the length of the longest chain of edges leading into it, so
/// every edge points downwards and tasks nothing waits on are at the top. Within a row, nodes are ordered
/// by the average position of their neighbours (barycentre heuristic) to reduce crossings, and long
/// rows wrap so the picture stays narrow. Nodes for which <c>pinTop</c> is true (finished tasks) go on
/// rows of their own above everything, and don't push the others down.
/// </summary>
public static class LayeredLayout
{
    private const float ColumnSpacing = 160f;   // captions under the nodes are 150 wide
    private const float RowSpacing = 125f;
    private const float WrapSpacing = 95f;      // between the wrapped parts of one row

    public static void Run(GraphModel graph, int maxPerRow = 4, Func<VisualNode, bool>? pinTop = null)
    {
        bool Pinned(VisualNode n) => pinTop?.Invoke(n) == true;
        var nodes = graph.Nodes.ToList();
        if (nodes.Count == 0) return;

        var preds = nodes.ToDictionary(n => n, _ => new List<VisualNode>());
        var succs = nodes.ToDictionary(n => n, _ => new List<VisualNode>());
        foreach (var e in graph.Edges.Where(e => !ReferenceEquals(e.Source, e.Target)))
        {
            succs[e.Source].Add(e.Target);
            preds[e.Target].Add(e.Source);
        }

        // Longest-path layering (Kahn's algorithm). Nodes on a loop never reach in-degree 0;
        // they go on a row of their own below everything else.
        var layer = new Dictionary<VisualNode, int>();
        var indegree = nodes.ToDictionary(n => n, n => Pinned(n) ? 0 : preds[n].Count(p => !Pinned(p)));
        var queue = new Queue<VisualNode>(nodes.Where(n => !Pinned(n) && indegree[n] == 0));
        foreach (var n in queue) layer[n] = 0;
        foreach (var n in nodes.Where(Pinned)) layer[n] = -1;
        while (queue.Count > 0)
        {
            var v = queue.Dequeue();
            foreach (var w in succs[v].Where(w => !Pinned(w)))
            {
                layer[w] = Math.Max(layer.GetValueOrDefault(w), layer[v] + 1);
                if (--indegree[w] == 0) queue.Enqueue(w);
            }
        }
        int loopRow = layer.Count == 0 ? 0 : layer.Values.Max() + 1;
        foreach (var n in nodes.Where(n => !Pinned(n) && indegree[n] > 0)) layer[n] = loopRow;

        // Initial order: connected tasks first, loose ones after; then by caption, so it is stable.
        var rows = nodes
            .GroupBy(n => layer[n])
            .OrderBy(g => g.Key)
            .Select(g => g.OrderBy(n => preds[n].Count + succs[n].Count == 0)
                          .ThenBy(n => n.Caption, StringComparer.CurrentCulture)
                          .ToList())
            .ToList();

        // Barycentre sweeps: down using predecessors, up using successors.
        var position = new Dictionary<VisualNode, float>();
        void Number(List<VisualNode> row) { for (int i = 0; i < row.Count; i++) position[row[i]] = i - (row.Count - 1) / 2f; }
        rows.ForEach(Number);
        for (int pass = 0; pass < 4; pass++)
        {
            bool down = pass % 2 == 0;
            var order = down ? rows.Skip(1) : rows.AsEnumerable().Reverse().Skip(1);
            foreach (var row in order)
            {
                var keyed = row.Select((n, i) =>
                {
                    var adj = down ? preds[n] : succs[n];
                    return (n, key: adj.Count > 0 ? adj.Average(a => position[a]) : position[n], i);
                }).OrderBy(x => x.key).ThenBy(x => x.i).Select(x => x.n).ToList();
                row.Clear();
                row.AddRange(keyed);
                Number(row);
            }
        }

        // Place, wrapping long rows into several lines. Rows are placed top-down, and each row is
        // first re-ordered by the actual x of its predecessors, which accounts for wrapping above it.
        float y = 0;
        foreach (var unwrapped in rows)
        {
            var row = unwrapped
                .OrderBy(n => preds[n].Count > 0 && preds[n].All(p => layer[p] < layer[n]) ? preds[n].Average(p => p.X) : float.MaxValue)
                .ToList();
            // When a row wraps, nodes with edges going down take the last line, so those edges
            // don't run through the other lines. OrderBy is stable, so the order above is kept.
            if (row.Count > maxPerRow) row = row.OrderBy(n => succs[n].Count > 0).ToList();
            for (int start = 0; start < row.Count; start += maxPerRow)
            {
                var line = row.Skip(start).Take(maxPerRow).ToList();
                for (int i = 0; i < line.Count; i++)
                {
                    line[i].X = (i - (line.Count - 1) / 2f) * ColumnSpacing;
                    // Stagger wrapped lines by a quarter column so the edges between them stay visible.
                    if (start > 0 && line.Count == maxPerRow) line[i].X += ColumnSpacing / 4;
                    line[i].Y = y;
                }
                y += start + maxPerRow < row.Count ? WrapSpacing : RowSpacing;
            }
        }
    }
}
