using System.Runtime.Versioning;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Hosting;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Hosting.WindowsServices;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

public sealed class ServiceOwnerTest
{
    // Rule: the exit code is handed to the lifetime that answers the Windows
    // service manager, which reports it with the service's stop, and a host
    // without one is left alone; tried with 0, the refusal's 2 and the first
    // start restore's 3, and with no lifetime at all. Risk: the service
    // manager reads 0 whatever DataRelay ends with, so failureflag never
    // starts it again, and a restore at the first start stays undone until
    // somebody starts the service by hand.
    [Theory]
    [InlineData(0)]
    [InlineData(ExitCode.Refused)]
    [InlineData(ExitCode.StartAgain)]
    [SupportedOSPlatform("windows")]
    public void TheExitCode_ReachesTheServiceManagersLifetime(int code)
    {
        Assert.SkipWhen(!OperatingSystem.IsWindows(), "The Windows service manager exists on Windows only.");
        using var lifetime = new WindowsServiceLifetime(
            new HostingEnvironment(),
            new ApplicationLifetime(NullLogger<ApplicationLifetime>.Instance),
            NullLoggerFactory.Instance,
            Options.Create(new HostOptions()),
            Options.Create(new WindowsServiceLifetimeOptions()));
        lifetime.ExitCode = -1;

        ServiceOwner.PassOn(lifetime, code);
        ServiceOwner.PassOn(null, code);

        Assert.Equal(code, lifetime.ExitCode);
    }
}
