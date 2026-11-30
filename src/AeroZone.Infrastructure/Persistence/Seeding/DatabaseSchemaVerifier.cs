using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace AeroZone.Infrastructure.Persistence.Seeding;

internal static class DatabaseSchemaVerifier
{
    public static async Task<IReadOnlyDictionary<string, long>> VerifyAsync(
        AppDbContext db, TextWriter output, CancellationToken cancellationToken)
    {
        var tables = db.GetService<IDesignTimeModel>().Model.GetRelationalModel().Tables.OrderBy(x => x.Name).ToList();
        await db.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            var connection = (SqlConnection)db.Database.GetDbConnection();
            await using var command = connection.CreateCommand();
            command.CommandText =
                """
                SELECT t.name,c.name,ty.name,c.max_length,c.precision,c.scale,c.is_nullable,
                    c.is_identity,c.collation_name,TRY_CONVERT(int,id.seed_value),TRY_CONVERT(int,id.increment_value)
                FROM sys.tables t JOIN sys.columns c ON c.object_id=t.object_id
                JOIN sys.types ty ON ty.user_type_id=c.user_type_id
                LEFT JOIN sys.identity_columns id ON t.object_id=id.object_id AND c.column_id=id.column_id
                WHERE SCHEMA_NAME(t.schema_id)='dbo' AND t.name<>'__EFMigrationsHistory';

                SELECT t.name,fk.name,tc.name,p.name,pc.name,CAST(fk.delete_referential_action AS int)
                FROM sys.foreign_keys fk JOIN sys.foreign_key_columns fc ON fc.constraint_object_id=fk.object_id
                JOIN sys.tables t ON t.object_id=fc.parent_object_id
                JOIN sys.tables p ON p.object_id=fc.referenced_object_id
                JOIN sys.columns tc ON tc.object_id=t.object_id AND tc.column_id=fc.parent_column_id
                JOIN sys.columns pc ON pc.object_id=p.object_id AND pc.column_id=fc.referenced_column_id
                WHERE SCHEMA_NAME(t.schema_id)='dbo' AND SCHEMA_NAME(p.schema_id)='dbo'
                    AND fk.is_disabled=0 AND fk.is_not_trusted=0;

                SELECT t.name,i.name,i.is_unique,i.is_primary_key,i.filter_definition,c.name,ic.is_included_column
                FROM sys.tables t JOIN sys.indexes i ON i.object_id=t.object_id
                JOIN sys.index_columns ic ON ic.object_id=i.object_id AND ic.index_id=i.index_id
                JOIN sys.columns c ON c.object_id=t.object_id AND c.column_id=ic.column_id
                WHERE SCHEMA_NAME(t.schema_id)='dbo' AND t.name<>'__EFMigrationsHistory' AND i.is_disabled=0
                  AND (ic.key_ordinal>0 OR ic.is_included_column=1)
                ORDER BY t.name,i.name,ic.is_included_column,ic.key_ordinal,ic.index_column_id;

                SELECT t.name,cc.name
                FROM sys.check_constraints cc JOIN sys.tables t ON t.object_id=cc.parent_object_id
                WHERE SCHEMA_NAME(t.schema_id)='dbo' AND cc.is_disabled=0 AND cc.is_not_trusted=0;

                SELECT COUNT(*) FROM sys.tables WHERE name='__EFMigrationsHistory' AND SCHEMA_NAME(schema_id)='dbo';
                """;

            await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
            {
                var columns = new Dictionary<(string Table, string Name), (string StoreType, bool Nullable, bool Identity, string? Collation)>();
                while (await reader.ReadAsync(cancellationToken))
                {
                    var identity = reader.GetBoolean(7);
                    Require(!identity || (reader.GetInt32(9) == 1 && reader.GetInt32(10) == 1), "Unexpected identity seed or step.");
                    columns.Add((reader.GetString(0), reader.GetString(1)),
                        (StoreType(reader), reader.GetBoolean(6), identity, reader.IsDBNull(8) ? null : reader.GetString(8)));
                }
                var expectedColumns = tables.SelectMany(t => t.Columns.Select(c => (t, c))).ToList();
                Require(columns.Count == 230 && columns.Count == expectedColumns.Count &&
                    columns.Keys.Select(x => x.Table).Distinct().Count() == 19, "Unexpected application table or column count.");
                foreach (var (table, column) in expectedColumns)
                {
                    var id = column.Name == "Id" && table.PrimaryKey!.Columns.Contains(column);
                    var collation = column.PropertyMappings.Single().Property.GetCollation();
                    Require(columns.TryGetValue((table.Name, column.Name), out var actual) &&
                        actual.StoreType == column.StoreType && actual.Nullable == column.IsNullable &&
                        actual.Identity == id && (collation is null || actual.Collation == collation),
                        $"Column differs from the model: {table.Name}.{column.Name}.");
                }

                await reader.NextResultAsync(cancellationToken);
                var foreignKeys = new HashSet<string>(StringComparer.Ordinal);
                while (await reader.ReadAsync(cancellationToken))
                {
                    Require(reader.GetInt32(5) == 0, "A database foreign key does not use NO ACTION.");
                    foreignKeys.Add($"{reader.GetString(0)}.{reader.GetString(1)}:{reader.GetString(2)}->{reader.GetString(3)}.{reader.GetString(4)}");
                }
                var expectedForeignKeys = tables.SelectMany(t => t.ForeignKeyConstraints.Select(fk =>
                    $"{t.Name}.{fk.Name}:{fk.Columns.Single().Name}->{fk.PrincipalTable.Name}.{fk.PrincipalColumns.Single().Name}"));
                Require(foreignKeys.Count == 34 && foreignKeys.SetEquals(expectedForeignKeys), "Physical foreign keys differ from the model.");

                await reader.NextResultAsync(cancellationToken);
                var indexes = new Dictionary<(string Table, string Name), (bool Unique, bool Primary, string Filter, List<string> Keys, List<string> Includes)>();
                while (await reader.ReadAsync(cancellationToken))
                {
                    var key = (reader.GetString(0), reader.GetString(1));
                    if (!indexes.TryGetValue(key, out var index))
                    {
                        index = (reader.GetBoolean(2), reader.GetBoolean(3), Filter(reader.IsDBNull(4) ? null : reader.GetString(4)), [], []);
                        indexes.Add(key, index);
                    }
                    (reader.GetBoolean(6) ? index.Includes : index.Keys).Add(reader.GetString(5));
                }
                Require(indexes.Count == tables.Sum(t => t.Indexes.Count() + 1), "Unexpected index count.");
                foreach (var table in tables)
                {
                    var primary = table.PrimaryKey!;
                    Require(indexes.TryGetValue((table.Name, primary.Name), out var key) && key.Primary && key.Unique &&
                        key.Keys.SequenceEqual(primary.Columns.Select(c => c.Name)), $"Invalid primary key on {table.Name}.");
                    foreach (var expected in table.Indexes)
                    {
                        var includes = expected.MappedIndexes.Single().GetIncludeProperties() ?? [];
                        Require(indexes.TryGetValue((table.Name, expected.Name), out var index) && !index.Primary &&
                            index.Unique == expected.IsUnique && index.Filter == Filter(expected.Filter) &&
                            index.Keys.SequenceEqual(expected.Columns.Select(c => c.Name)) && index.Includes.SequenceEqual(includes),
                            $"Index differs from the model: {expected.Name}.");
                    }
                }

                await reader.NextResultAsync(cancellationToken);
                var checks = new HashSet<(string Table, string Name)>();
                while (await reader.ReadAsync(cancellationToken))
                    checks.Add((reader.GetString(0), reader.GetString(1)));
                Require(checks.SetEquals(tables.SelectMany(t => t.CheckConstraints.Select(c => (t.Name, c.Name!)))),
                    "A model CHECK constraint is missing, disabled, or untrusted.");

                await reader.NextResultAsync(cancellationToken);
                Require(await reader.ReadAsync(cancellationToken) && reader.GetInt32(0) == 1, "EF migration history table is missing.");
            }

            await output.WriteLineAsync("Physical schema: 19 application tables, 230 columns, 34 NO ACTION FKs, 1 EF history table.");
            var counts = new Dictionary<string, long>(StringComparer.Ordinal);
            foreach (var table in tables)
            {
                // Identifiers come from the verified EF relational model.
                command.CommandText = $"SELECT COUNT_BIG(*) FROM [dbo].[{table.Name.Replace("]", "]]", StringComparison.Ordinal)}];";
                var count = (long)(await command.ExecuteScalarAsync(cancellationToken))!;
                counts.Add(table.Name, count);
                await output.WriteLineAsync($"{table.Name}: {count}");
            }
            return counts;
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    private static string StoreType(SqlDataReader reader)
    {
        var name = reader.GetString(2);
        var length = reader.GetInt16(3);
        return name switch
        {
            "varchar" or "nvarchar" => $"{name}({(length == -1 ? "max" : (length / (name == "nvarchar" ? 2 : 1)).ToString(System.Globalization.CultureInfo.InvariantCulture))})",
            "decimal" => $"decimal({reader.GetByte(4)},{reader.GetByte(5)})",
            "datetime2" => $"datetime2({reader.GetByte(5)})",
            "timestamp" => "rowversion",
            _ => name
        };
    }

    private static string Filter(string? filter) =>
        string.Concat((filter ?? "").Where(c => !char.IsWhiteSpace(c) && c is not '(' and not ')'));

    internal static void Require(bool condition, string error)
    {
        if (!condition)
            throw new InvalidOperationException(error);
    }
}
