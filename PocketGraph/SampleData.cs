namespace PocketGraph;

/// <summary>A small sample graph used by the "Sample" button.</summary>
internal static class SampleData
{
    public const string Cypher = """
        CREATE
          (ada:Person {name: 'Ada Lovelace', born: 1815}),
          (charles:Person {name: 'Charles Babbage', born: 1791}),
          (alan:Person {name: 'Alan Turing', born: 1912}),
          (grace:Person {name: 'Grace Hopper', born: 1906}),
          (john:Person {name: 'John von Neumann', born: 1903}),
          (edsger:Person {name: 'Edsger Dijkstra', born: 1930}),
          (ae:Machine {name: 'Analytical Engine', year: 1837}),
          (de:Machine {name: 'Difference Engine', year: 1822}),
          (mark1:Machine {name: 'Harvard Mark I', year: 1944}),
          (edvac:Machine {name: 'EDVAC', year: 1949}),
          (cobol:Language {name: 'COBOL', year: 1959}),
          (algol:Language {name: 'ALGOL 60', year: 1960}),
          (london:City {name: 'London'}),
          (ny:City {name: 'New York'}),
          (ada)-[:WORKED_WITH {topic: 'Notes'}]->(charles),
          (charles)-[:DESIGNED]->(ae),
          (charles)-[:DESIGNED]->(de),
          (ada)-[:PROGRAMMED]->(ae),
          (grace)-[:PROGRAMMED]->(mark1),
          (grace)-[:CREATED]->(cobol),
          (john)-[:DESIGNED]->(edvac),
          (alan)-[:INFLUENCED]->(john),
          (edsger)-[:CREATED]->(algol),
          (algol)-[:INFLUENCED]->(cobol),
          (ada)-[:BORN_IN]->(london),
          (charles)-[:BORN_IN]->(london),
          (alan)-[:BORN_IN]->(london),
          (grace)-[:BORN_IN]->(ny),
          (alan)-[:ADMIRED]->(ada),
          (ada)-[:CORRESPONDED_WITH]->(charles),
          (edsger)-[:CRITICISED]->(cobol),
          (edsger)-[:CRITICISED]->(edsger)
        """;
}
