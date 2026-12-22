using System.Text;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Snapshot;
using DataRelay.WebStudio.Tests.Access;
using Xunit;

namespace DataRelay.WebStudio.Tests.Common;

public sealed class PasswordFileTest
{
    private static readonly byte[] Content = Encoding.UTF8.GetBytes("La password SQL della linea 3");
    private static readonly Secret Password = new("Forno linea 3: pressa ferma!");

    private static PasswordFile File => CheapHashing.Snapshot;

    // What goes in comes out under the same password, and the file shows none
    // of it; two files of the same content share no bytes past the header, since
    // a repeated salt and nonce would give two files the same key and keystream.
    [Fact]
    public void AWrittenFile_OpensUnderItsPassword_AndShowsNothing()
    {
        byte[] first = File.Write(Content, Password);
        byte[] second = File.Write(Content, Password);

        Assert.Equal(Content, File.Read(first, Password));
        Assert.DoesNotContain("password SQL", Encoding.UTF8.GetString(first), StringComparison.Ordinal);
        Assert.NotEqual(first[^Content.Length..], second[^Content.Length..]);
    }

    // Each file draws its own salt and its own nonce, so two files of the same
    // content under the same password differ in both. A fixed salt would give
    // every file the same key, and a fixed nonce would repeat under one key,
    // which gives away the XOR of two contents; a test of the whole file cannot
    // tell the two apart, since either one alone changes the ciphertext.
    [Fact]
    public void TwoFilesOfTheSameContent_DifferInTheirSaltAndInTheirNonce()
    {
        byte[] first = File.Write(Content, Password);
        byte[] second = File.Write(Content, Password);
        int header = Encoding.ASCII.GetByteCount(SnapshotFile.PasswordHeader);

        Assert.NotEqual(first[header..(header + 16)], second[header..(header + 16)]);
        Assert.NotEqual(first[(header + 16)..(header + 28)], second[(header + 16)..(header + 28)]);
    }

    // A file weighs exactly its content plus the overhead it states: a file
    // cut by even one byte of that overhead is taken for one cut short. A
    // wrong overhead would read past the file's end or refuse whole files.
    [Fact]
    public void AFile_WeighsItsContentPlusItsOverhead()
    {
        Assert.Equal(Content.Length + File.Overhead, File.Write(Content, Password).Length);
    }

    // A change anywhere is refused and nothing is handed back: every byte of a
    // file is flipped in turn. In the header it reads as another format, past it
    // as what a wrong password also gives, which nothing can tell apart. Content
    // let through altered would put a changed credential or account in place.
    [Fact]
    public void AnyByteChanged_IsRefused()
    {
        byte[] file = File.Write(Content, Password);
        int header = Encoding.ASCII.GetByteCount(SnapshotFile.PasswordHeader);

        for (int at = 0; at < file.Length; at++)
        {
            byte[] altered = [.. file];
            altered[at] ^= 0x40;

            PasswordFileException refused = Assert.Throws<PasswordFileException>(() => File.Read(altered, Password));
            Assert.Equal(at < header ? PasswordFileRefusal.Damaged : PasswordFileRefusal.PasswordMismatch, refused.Refusal);
        }
    }

    // Another password opens nothing, one letter of difference included: the
    // maker's password is all that protects what the file holds.
    [Fact]
    public void AnotherPassword_IsRefused()
    {
        byte[] file = File.Write(Content, Password);

        PasswordFileException refused = Assert.Throws<PasswordFileException>(() => File.Read(file, new Secret("Forno linea 3: pressa ferma?")));

        Assert.Equal(PasswordFileRefusal.PasswordMismatch, refused.Refusal);
    }

    // What is not such a file is told apart from a wrong password, so nobody
    // keeps retrying passwords on the wrong file: tried with nothing, a file of
    // something else, and a real one cut before its tag ends.
    [Fact]
    public void WhatIsNotSuchAFile_IsDamaged()
    {
        byte[] file = File.Write(Content, Password);
        int shortOfContent = file.Length - Content.Length - 1;
        byte[][] others = [[], Encoding.UTF8.GetBytes("{\"not\":\"such a file\"}"), file[..shortOfContent]];

        foreach (byte[] other in others)
        {
            PasswordFileException refused = Assert.Throws<PasswordFileException>(() => File.Read(other, Password));
            Assert.Equal(PasswordFileRefusal.Damaged, refused.Refusal);
        }
    }

    // The same password typed on another keyboard reaches DataRelay as other
    // code points for the same letter (é composed, and e with its accent apart)
    // and opens the file all the same: without it, a file could not be opened
    // from the computer next to the one that made it.
    [Fact]
    public void ThePasswordTypedInAnotherForm_OpensTheFile()
    {
        byte[] file = File.Write(Content, new Secret("Caffè è pronto: 12 tazze!"));

        Assert.Equal(Content, File.Read(file, new Secret("Caffè è pronto: 12 tazze!")));
    }
}
