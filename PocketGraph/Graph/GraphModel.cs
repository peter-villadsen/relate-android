using System.Globalization;
using Relate.Net;

namespace PocketGraph.Graph;

/// <summary>A node as drawn on screen.</summary>
public sealed class VisualNode
{
    public required string ElementId { get; init; }
    public required IReadOnlyList<string> Labels { get; init; }
    public required IReadOnlyDictionary<string, object?> Properties { get; init; }
    public required string Caption { get; init; }
    public required string LongCaption { get; init; }

    public float X { get; set; }
    public float Y { get; set; }
    internal float Dx;
    internal float Dy;
    public int Degree { get; set; }

    /// <summary>The application's stable <c>id</c> property, if the node has one.</summary>
    public string? AppId => Properties.GetValueOrDefault("id") as string;

    public float Radius => 18f + MathF.Min(14f, Degree * 1.5f);
}

/// <summary>A relationship as drawn on screen.</summary>
public sealed class VisualEdge
{
    public required string ElementId { get; init; }
    public required string Type { get; init; }
    public required VisualNode Source { get; init; }
    public required VisualNode Target { get; init; }
    public required IReadOnlyDictionary<string, object?> Properties { get; init; }

    /// <summary>Index of this edge among parallel edges between the same pair, for curving.</summary>
    public int ParallelIndex { get; set; }
    public int ParallelCount { get; set; } = 1;
}

/// <summary>The graph extracted from one or more query results.</summary>
public sealed class GraphModel
{
    private readonly Dictionary<string, VisualNode> _nodes = new();
    private readonly Dictionary<string, VisualEdge> _edges = new();
    private readonly List<Relationship> _pendingRelationships = new();

    public IReadOnlyCollection<VisualNode> Nodes => _nodes.Values;
    public IReadOnlyCollection<VisualEdge> Edges => _edges.Values;
    public bool IsEmpty => _nodes.Count == 0;

    /// <summary>Scalar (non-graph) values seen while extracting, so the user sees why nothing is drawn.</summary>
    public int ScalarValueCount { get; private set; }

    /// <summary>
    /// Builds a graph from every Node, Relationship and Path in the result, wherever it occurs
    /// (columns, lists, maps). Relationships whose end nodes were not returned are fetched from
    /// the database so that every edge has both endpoints.
    /// </summary>
    public static GraphModel FromResult(QueryResult result, RelateConnection connection)
    {
        var model = new GraphModel();
        foreach (var record in result)
        {
            foreach (var value in record.Values)
            {
                model.Collect(value, depth: 0);
            }
        }

        var missing = model._pendingRelationships
            .SelectMany(r => new[] { r.StartNodeElementId, r.EndNodeElementId })
            .Where(id => !model._nodes.ContainsKey(id))
            .Distinct()
            .ToList();

        if (missing.Count > 0)
        {
            var endpoints = connection.Query(
                "MATCH (n) WHERE elementId(n) IN $ids RETURN n", new { ids = missing });
            foreach (var record in endpoints)
            {
                model.AddNode(record.Get<Node>("n")!);
            }
        }

        foreach (var rel in model._pendingRelationships)
        {
            model.AddRelationship(rel);
        }

        model._pendingRelationships.Clear();
        model.ComputeDegreesAndParallels();
        return model;
    }

    private void Collect(object? value, int depth)
    {
        if (depth > 32)
        {
            return;
        }

        switch (value)
        {
            case null:
                return;
            case Node node:
                AddNode(node);
                break;
            case Relationship rel:
                _pendingRelationships.Add(rel);
                break;
            case GraphPath path:
                foreach (var n in path.Nodes) AddNode(n);
                _pendingRelationships.AddRange(path.Relationships);
                break;
            case string:
                ScalarValueCount++;
                break;
            case IReadOnlyDictionary<string, object?> map:
                foreach (var v in map.Values) Collect(v, depth + 1);
                break;
            case IEnumerable<object?> list:
                foreach (var v in list) Collect(v, depth + 1);
                break;
            default:
                ScalarValueCount++;
                break;
        }
    }

    private void AddNode(Node node)
    {
        if (_nodes.ContainsKey(node.ElementId))
        {
            return;
        }

        _nodes[node.ElementId] = new VisualNode
        {
            ElementId = node.ElementId,
            Labels = node.Labels,
            Properties = node.Properties,
            Caption = CaptionFor(node, 18),
            LongCaption = CaptionFor(node, 48),
        };
    }

    private void AddRelationship(Relationship rel)
    {
        if (_edges.ContainsKey(rel.ElementId)
            || !_nodes.TryGetValue(rel.StartNodeElementId, out var source)
            || !_nodes.TryGetValue(rel.EndNodeElementId, out var target))
        {
            return;
        }

        _edges[rel.ElementId] = new VisualEdge
        {
            ElementId = rel.ElementId,
            Type = rel.Type,
            Source = source,
            Target = target,
            Properties = rel.Properties,
        };
    }

    private void ComputeDegreesAndParallels()
    {
        foreach (var group in _edges.Values.GroupBy(e => PairKey(e.Source, e.Target)))
        {
            var list = group.ToList();
            for (int i = 0; i < list.Count; i++)
            {
                list[i].ParallelIndex = i;
                list[i].ParallelCount = list.Count;
            }
        }

        foreach (var e in _edges.Values)
        {
            e.Source.Degree++;
            if (!ReferenceEquals(e.Source, e.Target)) e.Target.Degree++;
        }
    }

    private static string PairKey(VisualNode a, VisualNode b) =>
        string.CompareOrdinal(a.ElementId, b.ElementId) <= 0
            ? a.ElementId + "|" + b.ElementId
            : b.ElementId + "|" + a.ElementId;

    private static readonly string[] CaptionKeys = ["name", "title", "text", "caption", "label", "id", "key", "code"];

    private static string CaptionFor(Node node, int max)
    {
        if (node.HasLabel("Topic") && node.Properties.GetValueOrDefault("name") is string topic)
        {
            return Shorten("#" + topic, max);
        }

        foreach (var key in CaptionKeys)
        {
            foreach (var (k, v) in node.Properties)
            {
                if (v is not null && string.Equals(k, key, StringComparison.OrdinalIgnoreCase))
                {
                    return Shorten(FormatValue(v), max);
                }
            }
        }

        var firstString = node.Properties.Values.OfType<string>().FirstOrDefault();
        if (firstString is not null) return Shorten(firstString, max);
        return node.Labels.Count > 0 ? node.Labels[0] : node.ElementId;
    }

    private static string Shorten(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";

    public static string FormatValue(object? value) => value switch
    {
        null => "null",
        string s => s,
        bool b => b ? "true" : "false",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        IReadOnlyDictionary<string, object?> map =>
            "{" + string.Join(", ", map.Select(kv => $"{kv.Key}: {FormatValue(kv.Value)}")) + "}",
        IEnumerable<object?> list => "[" + string.Join(", ", list.Select(FormatValue)) + "]",
        _ => value.ToString() ?? "",
    };
}
