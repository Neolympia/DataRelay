using Xunit;

namespace DataRelay.Protocols.OpcUa.Tests;

public sealed class ServerTextTests
{
    // What a server says of a failure is kept by its start alone. Tried with
    // an error of a million characters. Risk: whatever answers at a PLC's
    // address writing as much as it likes to the logs, to every open page and
    // to the audit log, which cannot be trimmed, at each attempt to connect.
    [Fact]
    public void WhatAServerSays_IsCutToItsStart()
    {
        string told = ServerText.Of(new InvalidOperationException("Refused. " + new string('x', 1_000_000)));

        Assert.StartsWith("Refused. ", told, StringComparison.Ordinal);
        Assert.InRange(told.Length, 100, 600);
    }
}
