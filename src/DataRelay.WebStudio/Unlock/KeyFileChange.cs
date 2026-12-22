namespace DataRelay.WebStudio.Unlock;

// The data key's file before and after a change, so the change can be
// undone when what it went with fails: only while the file is still the one
// it wrote, or a change made since would be lost. A class, not a record: a
// record prints its fields.
public sealed class KeyFileChange(byte[] before, byte[] after)
{
    public byte[] Before { get; } = before;

    public byte[] After { get; } = after;
}
