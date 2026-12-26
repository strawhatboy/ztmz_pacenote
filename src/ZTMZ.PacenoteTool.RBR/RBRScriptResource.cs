// load jannemod_v3.zdb for pacenote id mapping

using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;

namespace ZTMZ.PacenoteTool.RBR;

public class RBRPacenote
{
    public int id;
    public string name = string.Empty;
    public string description = string.Empty;
    public string category = string.Empty;
}

public class RBRPacenote2ZTMZ
{
    public int id;
    public int ztmz_id;
    public int order_id;

}

public class RBRModifier2ZTMZ
{
    public int id;
    public int ztmz_id;
    public int order_id;
}

public class RBRScriptResource
{
    public static RBRScriptResource Instance { get; } = new();

    private static readonly NLog.Logger logger = NLog.LogManager.GetCurrentClassLogger();
    public List<RBRPacenote> Pacenotes { get; private set; } = new();
    public List<RBRPacenote2ZTMZ> Pacenote2ZTMZs { get; private set; } = new();
    public List<RBRModifier2ZTMZ> Modifier2ZTMZs { get; private set; } = new();
    public Dictionary<int, List<RBRPacenote>> PacenotesDict { get; private set; } = new();
    public Dictionary<int, List<int>> PacenoteId2ZTMZIds { get; private set; } = new();
    public Dictionary<int, List<int>> ModiferId2ZTMZids { get; private set; } = new();

    public string? DBPath { get; private set; }

    internal RBRScriptResource() { }

    public async Task<bool> LoadData(string? dbPath)
    {
        logger.Info("Loading RBR pacenote data from {0}", dbPath);
        try
        {
            if (string.IsNullOrWhiteSpace(dbPath) || !File.Exists(dbPath))
                throw new FileNotFoundException("RBR pacenote definition file is missing.", dbPath);

            // Never create a database or keep a file handle after reading the mappings.
            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = dbPath,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false
            }.ToString());
            await connection.OpenAsync().ConfigureAwait(false);
            var pacenotes = await ReadRowsAsync(connection,
                """
                SELECT id,
                       COALESCE(name, '') AS name,
                       COALESCE(description, '') AS description,
                       COALESCE(category, '') AS category
                FROM pacenote
                """, row => new RBRPacenote
                {
                    id = ReadInteger(row, 0),
                    name = row.GetString(1),
                    description = row.GetString(2),
                    category = row.GetString(3)
                }).ConfigureAwait(false);
            var pacenoteMappings = await ReadRowsAsync(connection,
                """
                SELECT id, ztmz_id, COALESCE(order_id, 0) AS order_id
                FROM pacenote_ztmz
                WHERE id IS NOT NULL AND ztmz_id IS NOT NULL
                """, row => new RBRPacenote2ZTMZ
                {
                    id = ReadInteger(row, 0),
                    ztmz_id = ReadInteger(row, 1),
                    order_id = ReadInteger(row, 2)
                }).ConfigureAwait(false);
            var modifierMappings = await ReadRowsAsync(connection,
                """
                SELECT id, ztmz_id, COALESCE(order_id, 0) AS order_id
                FROM modifier_ztmz
                WHERE id IS NOT NULL AND ztmz_id IS NOT NULL
                """, row => new RBRModifier2ZTMZ
                {
                    id = ReadInteger(row, 0),
                    ztmz_id = ReadInteger(row, 1),
                    order_id = ReadInteger(row, 2)
                }).ConfigureAwait(false);
            if (pacenoteMappings.Count == 0)
                throw new InvalidDataException("RBR pacenote definition contains no pacenote mappings.");

            // Publish only after every table has been read successfully.
            var pacenotesById = pacenotes.GroupBy(x => x.id).ToDictionary(x => x.Key, x => x.ToList());
            var pacenoteIds = pacenoteMappings.GroupBy(x => x.id).ToDictionary(x => x.Key, x => x.OrderBy(y => y.order_id).Select(y => y.ztmz_id).ToList());
            var modifierIds = modifierMappings.GroupBy(x => x.id).ToDictionary(x => x.Key, x => x.OrderBy(y => y.order_id).Select(y => y.ztmz_id).ToList());
            Pacenotes = pacenotes;
            Pacenote2ZTMZs = pacenoteMappings;
            Modifier2ZTMZs = modifierMappings;
            PacenotesDict = pacenotesById;
            PacenoteId2ZTMZIds = pacenoteIds;
            ModiferId2ZTMZids = modifierIds;
            DBPath = dbPath;
            logger.Info("RBR pacenote data loaded.");
            return true;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException
            or SqliteException or DataException or ArgumentException or NotSupportedException)
        {
            // A previous definition can mean different calls: never keep stale mappings.
            DBPath = null;
            Pacenotes = new();
            Pacenote2ZTMZs = new();
            Modifier2ZTMZs = new();
            PacenotesDict = new();
            PacenoteId2ZTMZIds = new();
            ModiferId2ZTMZids = new();
            logger.Warn(exception,
                "Unable to load RBR pacenote definition '{0}'. Calls requiring this definition are unavailable; check the RBR pacenote definition setting. ZTMZ can continue running.", dbPath);
            return false;
        }
    }

    // SQLite's GetInt32 can coerce invalid text to zero or truncate fractions.
    // Keep compatible custom definitions that store integer values as text.
    private static int ReadInteger(SqliteDataReader row, int ordinal) => row.GetValue(ordinal) switch
    {
        long value and >= int.MinValue and <= int.MaxValue => (int)value,
        double value and >= int.MinValue and <= int.MaxValue when value == Math.Truncate(value) => (int)value,
        string text when int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) => value,
        _ => throw new InvalidDataException($"Invalid integer in RBR definition column '{row.GetName(ordinal)}'.")
    };

    private static async Task<List<T>> ReadRowsAsync<T>(
        SqliteConnection connection, string query, Func<SqliteDataReader, T> readRow)
    {
        using var command = connection.CreateCommand();
        command.CommandText = query;
        using var reader = await command.ExecuteReaderAsync().ConfigureAwait(false);
        var rows = new List<T>();
        while (await reader.ReadAsync().ConfigureAwait(false))
            rows.Add(readRow(reader));

        return rows;
    }
}
