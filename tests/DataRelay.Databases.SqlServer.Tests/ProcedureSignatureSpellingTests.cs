using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;
using Microsoft.Data.SqlClient;
using Xunit;

namespace DataRelay.Databases.SqlServer.Tests;

public sealed class ProcedureSignatureSpellingTests
{
    // Signatures are read on a few connections of a pool of their own,
    // whatever pool the connection string asks for. Risk: whoever asks for
    // signatures again and again taking the connections of the stations that
    // run on the same database, whose runs then fail.
    [Theory]
    [InlineData("")]
    [InlineData(";Min Pool Size=50;Max Pool Size=100")]
    public void Signatures_AreReadApartFromTheStationsPool(string pool)
    {
        var station = new Secret("Server=sql01;Database=Plant;User Id=dr;Password=x" + pool);

        SqlConnectionStringBuilder apart = ProcedureSignatureReader.Apart(station);

        Assert.Equal((0, 4), (apart.MinPoolSize, apart.MaxPoolSize));
        Assert.False(apart.EquivalentTo(new SqlConnectionStringBuilder(station.Reveal())));
    }

    // A connection the driver refuses, though each of its options reads well,
    // is one out of reach, said in words that quote nothing of it. Tried with
    // two ways of signing in at once. Risk: a credential saved with a value
    // the driver does not take making every apply fail with no reason given.
    [Fact]
    public async Task AConnectionTheDriverRefuses_IsUnreachable()
    {
        var connection = new Secret("Server=sql01;Integrated Security=true;Authentication=SqlPassword;User Id=dr;Password=x");
        Assert.Equal(ConnectionFault.None, new SqlConnectionFormat().FaultIn(connection));

        SignatureUnreachable unreachable = Assert.IsType<SignatureUnreachable>(
            await new ProcedureSignatureReader().ReadAsync(connection, "dbo.Any", TestContext.Current.CancellationToken));

        Assert.DoesNotContain("sql01", unreachable.Detail, StringComparison.Ordinal);
    }

    // A parameter's type is spelled from the catalog's columns as a procedure
    // writes it: byte lengths of char, varchar, binary and varbinary as they
    // are, those of nchar and nvarchar halved to characters, -1 as max,
    // decimal and numeric with precision and scale, time, datetime2 and
    // datetimeoffset with their scale unless it is 7, sysname as
    // nvarchar(128), any other name as it is. Risk: a signature that
    // disagrees with the block's type by a doubled length, or a station
    // refused over a type spelled the way no one wrote it.
    [Theory]
    [InlineData("nvarchar", 100, 0, 0, "nvarchar(50)")]
    [InlineData("nchar", 20, 0, 0, "nchar(10)")]
    [InlineData("varchar", -1, 0, 0, "varchar(max)")]
    [InlineData("nvarchar", -1, 0, 0, "nvarchar(max)")]
    [InlineData("varchar", 100, 0, 0, "varchar(100)")]
    [InlineData("char", 8, 0, 0, "char(8)")]
    [InlineData("binary", 16, 0, 0, "binary(16)")]
    [InlineData("varbinary", -1, 0, 0, "varbinary(max)")]
    [InlineData("decimal", 9, 18, 2, "decimal(18,2)")]
    [InlineData("numeric", 9, 10, 0, "numeric(10,0)")]
    [InlineData("datetime2", 8, 23, 3, "datetime2(3)")]
    [InlineData("datetimeoffset", 10, 34, 0, "datetimeoffset(0)")]
    [InlineData("time", 5, 16, 7, "time")]
    [InlineData("time", 5, 12, 3, "time(3)")]
    [InlineData("datetime2", 8, 27, 7, "datetime2")]
    [InlineData("sysname", 256, 0, 0, "nvarchar(128)")]
    [InlineData("int", 4, 10, 0, "int")]
    public void ACatalogTypeIsSpelledAsAProcedureWritesIt(string name, short maxLength, byte precision, byte scale, string spelled)
    {
        Assert.Equal(spelled, ProcedureSignatureReader.Spell(name, maxLength, precision, scale));
    }
}
