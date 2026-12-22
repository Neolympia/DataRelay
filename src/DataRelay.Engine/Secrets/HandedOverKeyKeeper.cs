using System.Security.Cryptography;

namespace DataRelay.Engine.Secrets;

// The key handed over at each start in the folder named by
// $CREDENTIALS_DIRECTORY plays DPAPI's part: it protects the data key, which
// DataRelay makes and keeps in its own folder like everywhere else. systemd
// decrypts it there, with the machine's TPM or its own key, for the service
// alone and in memory; a container gets it from its orchestrator's secret, or
// from a systemd unit that mounts its credentials. It is made when installing,
// with rights the program does not have, so here it is only ever read.
//
// Neither half reads anything alone: the data folder without the handed-over
// key, or the key without the folder. It is read at every use, as the data
// key is, and zeroed after.
public sealed class HandedOverKeyKeeper(string credentialsDirectory) : IDataKeyKeeper
{
    public const string DirectoryVariable = "CREDENTIALS_DIRECTORY";

    public const string CredentialName = "datarelay-key-protector";

    // Ties the protected key to this use, so no other file sealed under the
    // same handed-over key can stand in for it.
    private const string Purpose = "DataRelay data key";

    private readonly string _file = Path.Combine(credentialsDirectory, CredentialName);

    public string? Unreachable
    {
        get
        {
            try
            {
                CryptographicOperations.ZeroMemory(Read());
                return null;
            }
            catch (IOException e)
            {
                return e.Message;
            }
        }
    }

    public byte[] Protect(byte[] key) => With(protector => DataSeal.SealWith(protector, key, Purpose));

    public byte[] Unprotect(byte[] protectedKey) =>
        With(protector => DataSeal.UnsealWith(protector, protectedKey, Purpose))
        ?? throw new CryptographicException("The data key was not protected by the key handed over now, or was altered.");

    private T With<T>(Func<byte[], T> use)
    {
        byte[] protector = Read();
        try
        {
            return use(protector);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(protector);
        }
    }

    // A key missing, refused or of another size is out of reach, never lost:
    // an IOException of its own, so a missing file here is not taken for a
    // missing data key, which would let a new one be made.
    private byte[] Read()
    {
        byte[] protector;
        try
        {
            protector = File.ReadAllBytes(_file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new IOException($"The key handed over at {_file} cannot be read ({e.Message}).", e);
        }

        if (protector.Length != DataSeal.KeySize)
        {
            CryptographicOperations.ZeroMemory(protector);
            throw new IOException($"The key handed over at {_file} holds {protector.Length} bytes instead of {DataSeal.KeySize}.");
        }

        return protector;
    }
}
