using DataRelay.Engine.Secrets;
using Xunit;

namespace DataRelay.Engine.Hosting.Tests;

// The passwords a piece draws from the data key.
public sealed class SealedPieceSecretsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "DataRelayPieceSecrets", Guid.NewGuid().ToString("N"));

    public SealedPieceSecretsTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    // A piece's password is its own: the same use asked by two pieces gives
    // two passwords, the same piece asking again gives the same one, and it
    // is the data key's password for the use with the piece's name before
    // it. Tried with two test protocols of different names under one key.
    // Risk: one piece opening what another keeps, or a password that changes
    // between starts and leaves a piece's keys unopenable.
    [Fact]
    public void APiecesPassword_IsItsOwn()
    {
        DataSeal seal = new(Path.Combine(_root, "secrets"), new PlainKeyKeeper());
        var first = new SealedPieceSecrets(seal, new TestProtocol("first"));
        var second = new SealedPieceSecrets(seal, new TestProtocol("second"));

        string mine = first.PasswordFor("keys").Reveal();

        Assert.Equal(mine, first.PasswordFor("keys").Reveal());
        Assert.NotEqual(mine, second.PasswordFor("keys").Reveal());
        Assert.Equal(mine, seal.PasswordFor(SealedPieceSecrets.UseOf("first", "keys"))!.Reveal());
        Assert.NotEqual(mine, seal.PasswordFor("keys")!.Reveal());
    }

    // A data key that will not open gives no password but an exception that
    // says so, which the start turns into its refusal: tried with no keeper.
    // Risk: a piece making keys under no password, or failing later with a
    // stack trace instead of a reason.
    [Fact]
    public void AKeyThatWillNotOpen_GivesNoPassword()
    {
        var secrets = new SealedPieceSecrets(new DataSeal(Path.Combine(_root, "secrets"), keeper: null), new TestProtocol("first"));

        Assert.Throws<DataKeyUnavailableException>(() => secrets.PasswordFor("keys"));
    }
}
