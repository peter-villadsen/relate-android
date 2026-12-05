using System.Globalization;
using System.Text;
using Relate.Net;

namespace PocketGraph.Services;

/// <summary>
/// Writes the whole graph as a Cypher script that recreates it in Neo4j (or another relate
/// database): one MERGE per node keyed on its <c>id</c>, then one statement per relationship.
/// Lines always end in "\n", whatever the platform, so the script is portable.
/// </summary>
public static class CypherExporter
{
    public static async Task<string> ExportAsync(GraphStore store)
    {
        var conn = store.Connection;
        var nodes = await conn.QueryAsync("MATCH (n) RETURN n ORDER BY labels(n)[0], n.id");
        var rels = await conn.QueryAsync("MATCH (a)-[r]->(b) RETURN a, r, b");

        var sb = new StringBuilder();
        void Line(string text = "") => sb.Append(text).Append('\n');

        Line("// Pocket Graph export, " + DateTimeOffset.Now.ToString("u", CultureInfo.InvariantCulture));
        Line($"// {nodes.Count} nodes, {rels.Count} relationships. Run in Neo4j Browser or cypher-shell.");
        Line();

        var labels = nodes.Select(r => r.Get<Node>("n")!).SelectMany(n => n.Labels).Distinct().OrderBy(l => l);
        foreach (var label in labels)
        {
            Line($"CREATE CONSTRAINT {Ident(label.ToLowerInvariant() + "_id")} IF NOT EXISTS FOR (n:{Ident(label)}) REQUIRE n.id IS UNIQUE;");
        }
        Line();

        foreach (var record in nodes)
        {
            var node = record.Get<Node>("n")!;
            var labelText = string.Concat(node.Labels.Select(l => ":" + Ident(l)));
            var props = node.Properties.Where(p => p.Key != "id").ToList();
            var statement = $"MERGE (n{labelText} {{id: {Literal(IdOf(node))}}})";
            if (props.Count > 0)
            {
                statement += " SET " + string.Join(", ", props.Select(p => $"n.{Ident(p.Key)} = {Literal(p.Value)}"));
            }
            Line(statement + ";");
        }
        Line();

        foreach (var record in rels)
        {
            var a = record.Get<Node>("a")!;
            var b = record.Get<Node>("b")!;
            var r = record.Get<Relationship>("r")!;
            var statement =
                $"MATCH (a{FirstLabel(a)} {{id: {Literal(IdOf(a))}}}), (b{FirstLabel(b)} {{id: {Literal(IdOf(b))}}}) " +
                $"MERGE (a)-[r:{Ident(r.Type)}]->(b)";
            if (r.Properties.Count > 0)
            {
                statement += " SET " + string.Join(", ", r.Properties.Select(p => $"r.{Ident(p.Key)} = {Literal(p.Value)}"));
            }
            Line(statement + ";");
        }

        return sb.ToString();
    }

    private static object IdOf(Node n) => n.Properties.GetValueOrDefault("id") ?? n.ElementId;

    private static string FirstLabel(Node n) => n.Labels.Count > 0 ? ":" + Ident(n.Labels[0]) : "";

    private static string Ident(string name) =>
        name.Length > 0 && !char.IsDigit(name[0]) && name.All(c => char.IsLetterOrDigit(c) || c == '_')
            ? name
            : "`" + name.Replace("`", "``") + "`";

    public static string Literal(object? value) => value switch
    {
        null => "null",
        string s => "'" + s.Replace("\\", "\\\\").Replace("'", "\\'").Replace("\n", "\\n").Replace("\r", "\\r") + "'",
        bool b => b ? "true" : "false",
        double d => double.IsFinite(d) ? d.ToString("R", CultureInfo.InvariantCulture) : "null",
        float f => ((double)f).ToString("R", CultureInfo.InvariantCulture),
        long or int or short or byte => Convert.ToString(value, CultureInfo.InvariantCulture)!,
        CypherZonedDateTime z => $"datetime('{((DateTimeOffset)z).ToString("o", CultureInfo.InvariantCulture)}')",
        DateTimeOffset dto => $"datetime('{dto.ToString("o", CultureInfo.InvariantCulture)}')",
        DateTime dt => $"localdatetime('{dt.ToString("yyyy-MM-ddTHH:mm:ss.fffffff", CultureInfo.InvariantCulture)}')",
        DateOnly d => $"date('{d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}')",
        CypherPoint p when p.Srid == 4326 =>
            string.Create(CultureInfo.InvariantCulture, $"point({{longitude: {p.X:R}, latitude: {p.Y:R}}})"),
        CypherPoint p => string.Create(CultureInfo.InvariantCulture, $"point({{x: {p.X:R}, y: {p.Y:R}, srid: {p.Srid}}})"),
        IReadOnlyDictionary<string, object?> map => "{" + string.Join(", ", map.Select(kv => $"{Ident(kv.Key)}: {Literal(kv.Value)}")) + "}",
        IEnumerable<object?> list => "[" + string.Join(", ", list.Select(Literal)) + "]",
        _ => Literal(value.ToString()),
    };
}
