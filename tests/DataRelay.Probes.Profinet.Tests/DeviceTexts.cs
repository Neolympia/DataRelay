using Xunit;

namespace DataRelay.Probes.Profinet.Tests;

// What a device's text may be once read: absent, or visible ASCII no longer
// than a name of station may be (IEC 61158-6-10: 240 characters).
internal static class DeviceTexts
{
    public static void AssertShown(string? text)
    {
        if (text is not null)
        {
            Assert.InRange(text.Length, 1, 240);
            Assert.All(text, letter => Assert.InRange(letter, ' ', '~'));
        }
    }
}
