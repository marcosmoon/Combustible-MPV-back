using System.Reflection;

namespace Combustible.Api.Modules.AuditLog;

/// <summary>The fields that differ between two versions of a record: their old and new values, by property name.</summary>
public sealed record AuditChanges(IReadOnlyDictionary<string, object?> Before, IReadOnlyDictionary<string, object?> After);

/// <summary>
/// Compares two versions of the same record. Only public properties of simple types (numbers, text, dates, enums, ids) are compared.
/// Pass a snapshot with just the business fields, never an entity with passwords, tokens or other secrets: whatever is compared ends up in the log.
/// </summary>
public static class AuditDiff
{
    /// <summary>The properties whose value changed, or null when nothing changed (so no entry should be recorded).</summary>
    public static AuditChanges? Changes<T>(T before, T after)
        where T : notnull
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);

        var oldValues = new Dictionary<string, object?>();
        var newValues = new Dictionary<string, object?>();
        foreach (var property in ComparableProperties(typeof(T)))
        {
            var oldValue = property.GetValue(before);
            var newValue = property.GetValue(after);
            if (!Equals(oldValue, newValue))
            {
                oldValues[property.Name] = oldValue;
                newValues[property.Name] = newValue;
            }
        }

        return oldValues.Count == 0 ? null : new AuditChanges(oldValues, newValues);
    }

    private static IEnumerable<PropertyInfo> ComparableProperties(Type type) =>
        type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.GetIndexParameters().Length == 0 && IsSimple(p.PropertyType));

    private static bool IsSimple(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        return type.IsPrimitive
            || type.IsEnum
            || type == typeof(string)
            || type == typeof(decimal)
            || type == typeof(Guid)
            || type == typeof(DateTime)
            || type == typeof(DateTimeOffset)
            || type == typeof(DateOnly)
            || type == typeof(TimeOnly)
            || type == typeof(TimeSpan);
    }
}