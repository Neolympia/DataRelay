using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;
using Microsoft.Data.SqlClient;
using Xunit;

namespace DataRelay.Databases.SqlServer.Tests;

public sealed class SqlConnectionFormatTests
{
    // Only what SQL Server's driver can read as a connection string passes;
    // tried with a login and password, Windows authentication and a password
    // holding a quoted semicolon, against plain words, an unknown keyword, a key
    // with no value, blanks, a lone semicolon, no server, and a number too large
    // to read. A mistyped value kept would surface only when a
    // station is next applied, by someone else, far from the mistake.
    [Theory]
    [InlineData("Server=sql01;Database=Plant;User Id=dr;Password=x", true)]
    [InlineData("Server=sql01;Database=Plant;Integrated Security=true;TrustServerCertificate=true", true)]
    [InlineData("Server=sql01;Password='a;b'", true)]
    [InlineData("not a connection string", false)]
    [InlineData("Server=sql01;Bogus=1", false)]
    [InlineData("Server", false)]
    [InlineData("   ", false)]
    [InlineData(";", false)]
    [InlineData("Database=Plant;Integrated Security=true", false)]
    [InlineData("Server=sql01;Connect Timeout=99999999999", false)]
    public void OnlyAReadableConnectionString_IsWellFormed(string value, bool wellFormed)
    {
        Assert.Equal(wellFormed, new SqlConnectionFormat().FaultIn(new Secret(value)) != ConnectionFault.Malformed);
    }

    // A connection string that turns encryption off, in any of the words the
    // driver takes for it, is refused; encryption asked for, strict, or left
    // to the driver's default passes, and so does a server certificate
    // trusted without a signature. Kept, the login's password and the
    // plant's data would cross the network in clear.
    [Theory]
    [InlineData("Server=sql01;Encrypt=False", ConnectionFault.Unencrypted)]
    [InlineData("Server=sql01;Encrypt=no", ConnectionFault.Unencrypted)]
    [InlineData("Server=sql01;Encrypt=Optional", ConnectionFault.Unencrypted)]
    [InlineData("Server=sql01;Encrypt=True", ConnectionFault.None)]
    [InlineData("Server=sql01;Encrypt=Mandatory", ConnectionFault.None)]
    [InlineData("Server=sql01;Encrypt=Strict", ConnectionFault.None)]
    [InlineData("Server=sql01;TrustServerCertificate=true", ConnectionFault.None)]
    [InlineData("Server=sql01", ConnectionFault.None)]
    public void AConnectionStringThatTurnsEncryptionOff_IsRefused(string value, ConnectionFault fault)
    {
        Assert.Equal(fault, new SqlConnectionFormat().FaultIn(new Secret(value)));
    }

    // A connection string that has SQL Server start as the account DataRelay
    // runs as, or open a database file, is refused, whatever the spelling:
    // LocalDB, as the server or its failover partner, a user instance, a
    // file attached. A named instance and a server reached by its pipe pass.
    // Kept, it would let whoever sets a credential run commands as that
    // account, which opens the data key and with it everything DataRelay keeps.
    [Theory]
    [InlineData(@"Server=(localdb)\MSSQLLocalDB;Integrated Security=true", ConnectionFault.RunsAsDataRelay)]
    [InlineData(@"Server= (LocalDB)\.\shared;Integrated Security=true", ConnectionFault.RunsAsDataRelay)]
    [InlineData(@"Server=sql01;Failover Partner=(localdb)\x;Database=Plant", ConnectionFault.RunsAsDataRelay)]
    [InlineData("Server=.;User Instance=true;Integrated Security=true", ConnectionFault.RunsAsDataRelay)]
    [InlineData(@"Server=.;AttachDbFilename=\\elsewhere\share\x.mdf", ConnectionFault.RunsAsDataRelay)]
    [InlineData(@"Server=.;Initial File Name=C:\x.mdf", ConnectionFault.RunsAsDataRelay)]
    [InlineData(@"Server=.\SQLEXPRESS;Database=Plant", ConnectionFault.None)]
    [InlineData("Server=np:.;Database=Plant", ConnectionFault.None)]
    public void AConnectionStringThatRunsSqlServerAsDataRelay_IsRefused(string value, ConnectionFault fault)
    {
        Assert.Equal(fault, new SqlConnectionFormat().FaultIn(new Secret(value)));
    }

    // A connection string names its server as written and by its host
    // alone, the database and the login, never the password; one that does
    // not read names nothing. Tried with a protocol, an instance and a port
    // around the host. A password among the names would sit in the
    // dictionary, and a host missed would stay in SqlClient's errors.
    [Fact]
    public void AConnectionStringsNames_AreServerHostDatabaseAndLogin_NeverThePassword()
    {
        var format = new SqlConnectionFormat();

        IReadOnlyList<string> names = format.NamesIn(new Secret(@"Server=tcp:sql01\PLANT,1433;Database=Plant;User Id=dr_writer;Password=s3cret"));

        Assert.Equal([@"tcp:sql01\PLANT,1433", "sql01", "Plant", "dr_writer"], names);
        Assert.Empty(format.NamesIn(new Secret("not a connection string")));
    }

    // With integrated security the login SQL Server's errors name is the
    // account DataRelay runs as, or its computer's for a service, so both are
    // among the names. Risk: the plant's domain, account or computer left in
    // the clear in the process logs by "Login failed for user".
    [Fact]
    public void WithIntegratedSecurity_TheLoginNamedIsDataRelaysOwn()
    {
        IReadOnlyList<string> names = new SqlConnectionFormat().NamesIn(new Secret("Server=sql01;Integrated Security=true"));

        Assert.Equal(["sql01", $@"{Environment.UserDomainName}\{Environment.UserName}", $"{Environment.MachineName}$"], names);
    }

    // A protocol written before the server, a word of up to five letters and
    // a colon, is dropped to name the host alone, while a host followed by a
    // port is no protocol and stays as written. Tried with "admin:", "np:",
    // "db01:1433", whose first part holds digits, and "sqlsrv:1433", whose
    // first part is longer than any protocol. Risk: a host name left
    // in SqlClient's errors in the clear, or a port cut off a name and the
    // wrong word taken for the host.
    [Theory]
    [InlineData("Server=admin:sql01", "admin:sql01", "sql01")]
    [InlineData("Server=np:sql01", "np:sql01", "sql01")]
    [InlineData("Server=db01:1433", "db01:1433", null)]
    [InlineData("Server=sqlsrv:1433", "sqlsrv:1433", null)]
    public void AServersProtocolIsLeftOutOfItsHost_ButAPortIsNot(string value, string server, string? host)
    {
        Assert.Equal(host is null ? [server] : [server, host], new SqlConnectionFormat().NamesIn(new Secret(value)));
    }

    // The parts a person fills in make a connection string that reads back as
    // the same parts, encrypted, and whatever a field holds stays in its own
    // keyword. Tried with a login, with the account DataRelay runs as, and
    // with a password and a database that try to write keywords of their own.
    // Risk: a password with a semicolon that turns encryption off or changes
    // the server.
    [Theory]
    [InlineData(@"sql01\PLANT", "Plant", "dr", "s3cret", false)]
    [InlineData("sql01,1433", "Plant", null, null, true)]
    [InlineData("sql01", "Plant;Encrypt=False", "dr", "a;Server=elsewhere;Encrypt='no\"", true)]
    public void PartsMakeAConnection_ThatReadsBackAsTheSameParts(string server, string database, string? login, string? password, bool trust)
    {
        IConnectionFormat format = new SqlConnectionFormat();
        var parts = new ConnectionParts(server, database, login, trust);

        Secret connection = format.Compose(parts, password is null ? null : new Secret(password));

        Assert.Equal(ConnectionFault.None, format.FaultIn(connection));
        Assert.Equal(new ConnectionReading(parts, HoldsMore: false), format.Read(connection));
        Assert.Equal(password ?? "", new SqlConnectionStringBuilder(connection.Reveal()).Password);
    }

    // A connection string with more than the parts says so, one with the
    // parts alone does not, whatever the spelling of its keywords, and one
    // that does not read has none; a failover partner is told by its name.
    // Risk: a timeout or a failover partner lost without a word when the
    // connection is filled in again by its fields, or a server the login goes
    // to that nobody is told of.
    [Theory]
    [InlineData("Data Source=sql01;Initial Catalog=Plant;UID=dr;PWD=x", false, null)]
    [InlineData("Server=sql01;Database=Plant;User Id=dr;Password=x;Connect Timeout=3", true, null)]
    [InlineData("Server=sql01;Database=Plant;User Id=dr;Password=x;Failover Partner=sql02", true, "sql02")]
    public void AConnectionWithMoreThanItsParts_SaysSo(string value, bool more, string? standby)
    {
        IConnectionFormat format = new SqlConnectionFormat();

        Assert.Equal(new ConnectionReading(new ConnectionParts("sql01", "Plant", "dr", false), more, standby), format.Read(new Secret(value)));
        Assert.Null(format.Read(new Secret("not a connection string")));
    }

    // Two connections hold the same options when nothing differs but the
    // parts, the failover partner and the password, which are told apart from
    // them, however the keywords are written; any other keyword makes them
    // different, a login beside integrated security included. Risk: an option
    // changed on a credential with no trace in the audit log, or a new
    // password recorded as something else.
    [Theory]
    [InlineData("Server=sql01;User Id=dr;Password=x;Connect Timeout=3", "Data Source=sql02;Database=B;UID=b;PWD=y;TrustServerCertificate=true;Timeout=3;Failover Partner=sql03", true)]
    [InlineData("Server=sql01;User Id=dr;Password=x;Connect Timeout=3", "Server=sql01;User Id=dr;Password=x;Connect Timeout=4", false)]
    [InlineData("Server=sql01;User Id=dr;Password=x;Server SPN=a", "Server=sql01;User Id=dr;Password=x;Server SPN=b", false)]
    [InlineData("Server=sql01;Integrated Security=true;User Id=a", "Server=sql01;Integrated Security=true;User Id=b", false)]
    [InlineData("Server=sql01", "not a connection string", false)]
    public void OptionsAreCompared_ApartFromThePartsAndThePassword(string one, string other, bool same) =>
        Assert.Equal(same, new SqlConnectionFormat().SameOptions(new Secret(one), new Secret(other)));
}
