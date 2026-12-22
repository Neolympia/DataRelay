using DataRelay.WebStudio.Access;
using Xunit;

namespace DataRelay.WebStudio.Tests.Access;

public sealed class PasswordHasherTest
{
    // A stored hash accepts the password it was made from and rejects any
    // other, even one differing by a single letter. A hasher that is lax here
    // lets people in with the wrong password or locks out the right one.
    [Fact]
    public void RightPassword_Verifies_WrongOneDoesNot()
    {
        string stored = PasswordHasher.Hash("correct horse battery", PasswordHasher.Iterations);

        Assert.True(PasswordHasher.Verify("correct horse battery", stored));
        Assert.False(PasswordHasher.Verify("correct horse batterY", stored));
    }

    // The salt makes every hash different, so two people with the same
    // password cannot be spotted in the file.
    [Fact]
    public void SamePasswordTwice_HashesDifferently()
    {
        Assert.NotEqual(PasswordHasher.Hash("same password here", PasswordHasher.Iterations), PasswordHasher.Hash("same password here", PasswordHasher.Iterations));
    }

    // The stored form says which algorithm and cost made it, so it can be
    // checked later with the same settings, and never contains the password.
    // Without that the cost could not be raised safely and the file would
    // leak what it protects.
    [Fact]
    public void StoredForm_NamesItsAlgorithmAndCostAndHoldsNoPassword()
    {
        string stored = PasswordHasher.Hash("visible password", PasswordHasher.Iterations);

        Assert.StartsWith($"pbkdf2-sha256${PasswordHasher.Iterations}$", stored, StringComparison.Ordinal);
        Assert.DoesNotContain("visible", stored, StringComparison.Ordinal);
    }

    // The decoy, checked when a name does not exist, has the shape of a real
    // hash of the same cost (algorithm, cost, salt and digest of the same
    // lengths), so checking it takes as long and an unknown name cannot be
    // told from a wrong password; and no password verifies against it.
    [Fact]
    public void Decoy_HasTheShapeOfARealHash_AndAcceptsNoPassword()
    {
        string decoy = PasswordHasher.Decoy(1_000);
        string real = PasswordHasher.Hash("a password of mine", 1_000);

        Assert.Equal(real.Split('$').Select(part => part.Length), decoy.Split('$').Select(part => part.Length));
        Assert.Equal(real.Split('$')[..2], decoy.Split('$')[..2]);
        Assert.False(PasswordHasher.Verify("a password of mine", decoy));
        Assert.False(PasswordHasher.Verify(string.Empty, decoy));
    }

    // A hash written with a lower cost still verifies, so raising the cost
    // later locks nobody out.
    [Fact]
    public void OlderCost_StillVerifies()
    {
        string stored = PasswordHasher.Hash("a password of mine", PasswordHasher.Iterations);
        string[] parts = stored.Split('$');
        byte[] salt = Convert.FromBase64String(parts[2]);
        byte[] hash = System.Security.Cryptography.Rfc2898DeriveBytes.Pbkdf2(
            "a password of mine", salt, 1_000, System.Security.Cryptography.HashAlgorithmName.SHA256, 32);

        Assert.True(PasswordHasher.Verify("a password of mine", $"pbkdf2-sha256$1000${parts[2]}${Convert.ToBase64String(hash)}"));
    }

    // A stored hash that is damaged or in a shape the hasher does not know
    // verifies nothing, whatever password is tried, rather than letting
    // somebody in or throwing. Tried with each part of the shape wrong alone:
    // an unknown scheme, a cost that is no number, a cost of zero, a part
    // missing, and a part that is no base64.
    [Theory]
    [InlineData("")]
    [InlineData("plain")]
    [InlineData("md5$1$abc$def")]
    [InlineData("pbkdf2-sha256$x$abc$def")]
    [InlineData("pbkdf2-sha256$1000$not base64$def")]
    [InlineData("pbkdf2-sha256$1000$AAAA")]
    [InlineData("pbkdf2-sha256$0$AAAA$AAAA")]
    public void Garbage_NeverVerifies(string stored)
    {
        Assert.False(PasswordHasher.Verify("anything", stored));
    }

    // A real hash whose scheme is renamed verifies nothing, with the right
    // password: only the scheme this hasher writes is read. Risk: a hash made
    // by another algorithm read as PBKDF2 SHA-256 would let in the wrong
    // password or none.
    [Fact]
    public void ARealHashUnderAnotherSchemeName_NeverVerifies()
    {
        string stored = PasswordHasher.Hash("correct horse battery", 1_000);

        Assert.True(PasswordHasher.Verify("correct horse battery", stored));
        Assert.False(PasswordHasher.Verify("correct horse battery", "md5" + stored["pbkdf2-sha256".Length..]));
    }
}
