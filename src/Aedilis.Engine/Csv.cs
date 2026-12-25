namespace Aedilis.Engine;

internal static class Csv
{
    /// <summary>One line of CSV. A field that holds a comma, a quote or a line break is put in quotes, with each quote doubled.</summary>
    public static string Line(params string[] fields) => string.Join(",", fields.Select(Field)) + "\r\n";

    private static string Field(string text) =>
        text.IndexOfAny([',', '"', '\r', '\n']) < 0 ? text : "\"" + text.Replace("\"", "\"\"") + "\"";
}
