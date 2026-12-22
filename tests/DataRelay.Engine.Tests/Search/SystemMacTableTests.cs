using System.Buffers.Binary;
using System.Net.NetworkInformation;
using DataRelay.Engine.Search;
using Xunit;
using static DataRelay.Engine.Tests.Search.SearchBench;

namespace DataRelay.Engine.Tests.Search;

public sealed class SystemMacTableTests
{
    // Linux's table gives the entries whose MAC answered, and lines that do
    // not read are left out. Risk: a MAC of zeros, as an address nobody
    // answered at is listed, taken for a device's.
    [Fact]
    public void LinuxsTable_GivesWhatAnswered()
    {
        Assert.Equal([(Ip("10.0.0.1"), Mac("020000000001"))], SystemMacTable.Lines(
        [
            "IP address       HW type     Flags       HW address            Mask     Device",
            "10.0.0.1         0x1         0x2         02:00:00:00:00:01     *        eth0",
            "10.0.0.2         0x1         0x0         00:00:00:00:00:00     *        eth0",
            "10.0.0.3         0x1",
            "",
        ]));
    }

    // Windows' table gives the rows learnt or set by hand with a whole MAC,
    // and one cut short, or that counts more rows than it holds, is read as
    // far as it goes.
    [Fact]
    public void WindowsTable_GivesWhatItHolds()
    {
        byte[] table = [.. Number(5), .. Row(6, 1, 3), .. Row(6, 2, 2), .. Row(0, 3, 3), .. Row(6, 4, 4), 1, 2, 3];

        Assert.Equal([(Ip("10.0.0.1"), Mac("020000000001")), (Ip("10.0.0.4"), Mac("020000000004"))], SystemMacTable.Rows(table));
        Assert.Empty(SystemMacTable.Rows([1]));

        static byte[] Row(int length, byte host, int type) =>
            [.. Number(7), .. Number(length), 2, 0, 0, 0, 0, host, 0, 0, 10, 0, 0, host, .. Number(type)];

        static byte[] Number(int value)
        {
            byte[] bytes = new byte[sizeof(int)];
            BinaryPrimitives.WriteInt32LittleEndian(bytes, value);
            return bytes;
        }
    }

    // This system's own table is read without a fault, every MAC of it
    // whole.
    [Fact]
    public void ThisSystemsTable_IsRead() =>
        Assert.All(new SystemMacTable().Read(), entry => Assert.NotEqual(PhysicalAddress.None, entry.Mac));
}
