using System.Text;
using Microsoft.EntityFrameworkCore;

namespace HUB.Core.Extensions;

public static class ModelBuilderExtensions
{
    /// <summary>
    /// Globally enforces the AlstarHUB &lt;modulename&gt;_&lt;tablename&gt; snake_case table naming convention
    /// across all entities registered in the <see cref="ModelBuilder"/>.
    /// </summary>
    public static void ApplyModuleTableNamingConvention(this ModelBuilder modelBuilder, string modulePrefix)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        if (string.IsNullOrWhiteSpace(modulePrefix))
        {
            throw new ArgumentException("Module prefix cannot be null or whitespace.", nameof(modulePrefix));
        }

        string normalizedPrefix = ToSnakeCase(modulePrefix.Trim()).Trim('_');

        foreach (var entity in modelBuilder.Model.GetEntityTypes())
        {
            if (entity.BaseType != null || entity.IsOwned())
            {
                continue;
            }

            string currentTableName = entity.GetTableName() ?? entity.ClrType.Name;
            string snakeTable = ToSnakeCase(currentTableName).Trim('_');

            string expectedPrefix = normalizedPrefix + "_";
            string finalTableName = snakeTable.StartsWith(expectedPrefix, StringComparison.OrdinalIgnoreCase)
                ? snakeTable.ToLowerInvariant()
                : $"{normalizedPrefix}_{snakeTable}";

            entity.SetTableName(finalTableName);
        }
    }

    public static string ToSnakeCase(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(input.Length + 8);
        for (int i = 0; i < input.Length; i++)
        {
            char c = input[i];
            if (c == ' ' || c == '-' || c == '.')
            {
                if (sb.Length > 0 && sb[^1] != '_')
                {
                    sb.Append('_');
                }
                continue;
            }

            if (char.IsUpper(c))
            {
                if (i > 0 && sb.Length > 0 && sb[^1] != '_')
                {
                    bool prevIsLowerOrDigit = char.IsLower(input[i - 1]) || char.IsDigit(input[i - 1]);
                    bool nextIsLower = (i + 1 < input.Length) && char.IsLower(input[i + 1]);
                    if (prevIsLowerOrDigit || nextIsLower)
                    {
                        sb.Append('_');
                    }
                }
                sb.Append(char.ToLowerInvariant(c));
            }
            else
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
    }
}
