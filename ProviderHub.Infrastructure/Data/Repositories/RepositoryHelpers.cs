using Microsoft.Data.Sqlite;
using ProviderHub.Core.Shared;

namespace ProviderHub.Infrastructure.Data.Repositories;

internal static class RepositoryHelpers
{
    public static string SafeLike(string value)
    {
        if (string.IsNullOrEmpty(value)) return "%";
        return "%" + value.Replace("!", "!!").Replace("%", "!%").Replace("_", "!_") + "%";
    }

    public static DateTimeOffset ReadDateTimeOffset(object? value)
    {
        if (value == null || value is DBNull) return DateTimeOffset.MinValue;
        string s = value.ToString()!;
        return DateTimeOffset.TryParse(s, out DateTimeOffset dto) ? dto : DateTimeOffset.MinValue;
    }

    public static string ToDb(this DateTimeOffset dto) => dto.ToString("O");

    public static string ToDb(Guid g) => g.ToString("N");

    public static Guid ReadGuid(object? value)
    {
        if (value == null || value is DBNull) return Guid.Empty;
        string s = value.ToString()!;
        return Guid.TryParse(s, out Guid g) ? g : Guid.Empty;
    }

    public static Guid? ReadGuidOrNull(object? value)
    {
        if (value == null || value is DBNull) return null;
        string s = value.ToString()!;
        return Guid.TryParse(s, out Guid g) ? g : null;
    }

    public static string? ReadString(object? value) => value is null or DBNull ? null : value.ToString();

    /// <summary>True when the reader has the column (for columns added by later migrations).</summary>
    public static bool HasColumn(SqliteDataReader reader, string columnName)
    {
        for (int i = 0; i < reader.FieldCount; i++)
        {
            if (string.Equals(reader.GetName(i), columnName, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public static int ReadInt(object? value, int fallback = 0)
    {
        if (value == null || value is DBNull) return fallback;
        try { return Convert.ToInt32(value); } catch { return fallback; }
    }

    public static int? ReadIntOrNull(object? value)
    {
        if (value == null || value is DBNull) return null;
        try { return Convert.ToInt32(value); } catch { return null; }
    }

    public static double ReadDouble(object? value, double fallback = 0)
    {
        if (value == null || value is DBNull) return fallback;
        try { return Convert.ToDouble(value); } catch { return fallback; }
    }

    public static long ReadLong(object? value, long fallback = 0)
    {
        if (value == null || value is DBNull) return fallback;
        try { return Convert.ToInt64(value); } catch { return fallback; }
    }

    public static long? ReadLongOrNull(object? value)
    {
        if (value == null || value is DBNull) return null;
        try { return Convert.ToInt64(value); } catch { return null; }
    }

    public static bool ReadBool(object? value)
    {
        if (value == null || value is DBNull) return false;
        if (value is bool b) return b;
        try { return Convert.ToInt32(value) != 0; } catch { return false; }
    }

    public static TEnum ReadEnum<TEnum>(object? value, TEnum fallback = default) where TEnum : struct, Enum
    {
        if (value == null || value is DBNull) return fallback;
        // NOTE: never (TEnum)(object)intValue — unboxing int to an enum throws
        // InvalidCastException for non-int underlying types. Enum.ToObject is
        // the only safe path.
        try { int v = Convert.ToInt32(value); return Enum.IsDefined(typeof(TEnum), v) ? (TEnum)Enum.ToObject(typeof(TEnum), v) : fallback; }
        catch { return fallback; }
    }

    public static TEnum? ReadEnumOrNull<TEnum>(object? value) where TEnum : struct, Enum
    {
        if (value == null || value is DBNull) return null;
        // NOTE: (TEnum?)(object)intValue ALWAYS throws InvalidCastException
        // (.NET forbids unboxing int directly to Nullable<enum>) — the catch
        // swallowed it and every nullable-enum column (LastTestStatus!)
        // silently read back as null. Enum.ToObject is the safe path.
        try { int v = Convert.ToInt32(value); return Enum.IsDefined(typeof(TEnum), v) ? (TEnum)Enum.ToObject(typeof(TEnum), v) : null; }
        catch { return null; }
    }
}
