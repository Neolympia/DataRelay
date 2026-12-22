using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

// A studio started afresh for each test, with its first account signed in:
// where tests of what an administrator does over HTTP begin.
public abstract class AdminSessionTest : IAsyncLifetime
{
    private StudioHost? _host;
    private HttpClient? _admin;

    private protected StudioHost Host => _host ?? throw new InvalidOperationException("Not started.");

    private protected HttpClient Admin => _admin ?? throw new InvalidOperationException("Not started.");

    private protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _host = await StudioHost.StartAsync();
        _admin = await _host.AdminAsync();
    }

    public async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        if (_host is not null)
        {
            await _host.DisposeAsync();
        }
    }
}
