using System.Globalization;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;
using Microsoft.Data.SqlClient;

namespace DataRelay.Databases.SqlServer;

// Reads a stored procedure's parameters from SQL Server's catalog, so a
// signature is taken from the database instead of typed by hand.
internal sealed class ProcedureSignatureReader : IProcedureSignatureReader
{
    // The name travels as a parameter of the query, never inside its text.
    // OBJECT_ID resolves a name without a schema against the login's default
    // schema, as calling the procedure does. A user-defined type is named
    // with its schema, as a procedure declares it, and a name with a dot is
    // never one SqlType reads, so such a type is always unsupported.
    private const string Query = """
        DECLARE @id int = OBJECT_ID(@name);
        SELECT COUNT(*) FROM sys.objects WHERE object_id = @id AND type IN ('P', 'PC');
        SELECT p.name,
               CASE WHEN t.is_user_defined = 1 THEN SCHEMA_NAME(t.schema_id) + '.' + t.name ELSE t.name END,
               p.max_length, p.precision, p.scale, p.is_output
        FROM sys.parameters AS p
        JOIN sys.types AS t ON t.user_type_id = p.user_type_id
        WHERE p.object_id = @id AND p.parameter_id > 0
        ORDER BY p.parameter_id;
        """;

    public async Task<SignatureLookup> ReadAsync(Secret connectionString, string procedure, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(connectionString);

        try
        {
            await using var connection = new SqlConnection(Apart(connectionString).ConnectionString);
            if (await SqlCancellation.OpenAsync(connection, ct) is { } failed)
            {
                return SqlConnectionFailure.StandingOf(failed) is ConnectionStanding.LoginRefused or ConnectionStanding.DatabaseRefused
                    ? new SignatureLoginRefused(failed.Message)
                    : new SignatureUnreachable(failed.Message);
            }

            return await ReadAsync(connection, procedure, ct);
        }
        catch (Exception ex) when (SqlCancellation.Is(ex, ct))
        {
            throw new OperationCanceledException(ct);
        }
        catch (SqlException ex)
        {
            return new SignatureUnreachable(ex.Message);
        }
        catch (ArgumentException)
        {
            // The driver may refuse, as it connects, options that read well
            // each on its own. Its reason may quote the connection.
            return new SignatureUnreachable("the driver does not take the credential's connection as it is written");
        }
    }

    // SqlClient keeps one pool for each text of a connection string, so this
    // one has its own, of a few connections: whoever asks for signatures must
    // not take the connections of the stations running on that database.
    internal static SqlConnectionStringBuilder Apart(Secret connection) =>
        new(connection.Reveal()) { MinPoolSize = 0, MaxPoolSize = MostConnections };

    private const int MostConnections = 4;

    // SQL Server's own limit for a procedure: what lists more is no SQL
    // Server, and could go on without end.
    private const int MostParameters = 2_100;

    // On a connection already open, which lets a test read as a user with
    // fewer rights than the connection's login.
    internal static async Task<SignatureLookup> ReadAsync(SqlConnection connection, string procedure, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentException.ThrowIfNullOrWhiteSpace(procedure);

        await using var command = new SqlCommand(Query, connection);
        command.Parameters.Add(new SqlParameter("@name", System.Data.SqlDbType.NVarChar, 776) { Value = procedure });

        await using SqlDataReader reader = await command.ExecuteReaderAsync(ct);
        await reader.ReadAsync(ct);
        if (reader.GetInt32(0) == 0)
        {
            return new SignatureNotFound();
        }

        await reader.NextResultAsync(ct);
        List<ProcedureParameter> parameters = [];
        while (await reader.ReadAsync(ct))
        {
            if (parameters.Count == MostParameters)
            {
                // Closing the reader would read the rest first.
                command.Cancel();
                break;
            }

            string spelled = Spell(reader.GetString(1), reader.GetInt16(2), reader.GetByte(3), reader.GetByte(4));
            SqlType? type = SqlType.TryParse(spelled, out SqlType? parsed) ? parsed : null;
            parameters.Add(new ProcedureParameter(reader.GetString(0).TrimStart('@'), spelled, type, reader.GetBoolean(5)));
        }

        return new SignatureFound(parameters);
    }

    // The catalog gives lengths in bytes, -1 for "max"; the file, like a
    // procedure's own text, gives nchar and nvarchar lengths in characters.
    // sysname is SQL Server's alias for nvarchar(128).
    internal static string Spell(string name, short maxLength, byte precision, byte scale)
    {
        string Length(int bytesPerCharacter) =>
            maxLength == -1 ? "max" : (maxLength / bytesPerCharacter).ToString(CultureInfo.InvariantCulture);

        return name switch
        {
            "sysname" => "nvarchar(128)",
            "char" or "varchar" or "binary" or "varbinary" => $"{name}({Length(1)})",
            "nchar" or "nvarchar" => $"{name}({Length(2)})",
            "decimal" or "numeric" => string.Create(CultureInfo.InvariantCulture, $"{name}({precision},{scale})"),
            // Seven digits of fraction is what these types have when a
            // procedure writes none.
            "time" or "datetime2" or "datetimeoffset" when scale != 7 => string.Create(CultureInfo.InvariantCulture, $"{name}({scale})"),
            _ => name
        };
    }
}
