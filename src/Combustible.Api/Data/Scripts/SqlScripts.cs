namespace Combustible.Api.Data.Scripts;

/// <summary>SQL scripts embedded in the assembly, split into batches so migrations can run them.</summary>
public static class SqlScripts
{
    /// <summary>
    /// The batches of an embedded script, one per <c>GO</c> separator. Each script belongs to one migration
    /// and is never edited after it is merged.
    /// </summary>
    public static IReadOnlyList<string> Batches(string fileName)
    {
        var assembly = typeof(SqlScripts).Assembly;
        using var stream = assembly.GetManifestResourceStream($"{typeof(SqlScripts).Namespace}.{fileName}")
            ?? throw new InvalidOperationException($"The embedded script '{fileName}' was not found.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd()
            .Split(["\r\nGO\r\n", "\nGO\n"], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToArray();
    }
}