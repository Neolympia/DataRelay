using System.Globalization;
using System.Security.Cryptography;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.KeyCopy;

// The key copies of this installation: the one last made, and a new one.
// Writing one costs seconds of key derivation, so one runs at a time and
// another asked meanwhile is turned away rather than queued.
public sealed class KeyCopies(DataSeal seal, KeyCopyFile file, LastKeyCopy last, TimeProvider clock) : IDisposable
{
    private readonly OneAtATime _turn = new();

    public void Dispose() => _turn.Dispose();

    // Null when a copy is being written already.
    public IDisposable? TryTakeTurn() => _turn.TryTake();

    public KeyCopyStatus Status()
    {
        LastKeyCopy.Copy? copy = last.Read();
        return new KeyCopyStatus(copy?.At, Due(copy), Environment.MachineName);
    }

    public bool Due() => Due(last.Read());

    // The key in use by DataSeal.IdOf, for the audit log; null while none opens.
    public string? KeyInUse => seal.KeyId;

    // The copy counts as made once written, before the browser has saved it:
    // the server cannot see a download finish.
    public byte[] Write(Secret password)
    {
        byte[] key = seal.KeyForCopy();
        try
        {
            byte[] written = file.Write(key, password);
            last.Remember(clock.GetUtcNow(), DataSeal.IdOf(key));
            return written;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    // Which machine and which day, so copies of several kept side by side
    // are told apart.
    public string FileName() => string.Create(CultureInfo.InvariantCulture, $"DataRelay-{Environment.MachineName}-{clock.GetUtcNow():yyyy-MM-dd}.drkey");

    private bool Due(LastKeyCopy.Copy? copy) => copy?.DataKey is null || copy.DataKey != seal.KeyId;
}
