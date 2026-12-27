using System.Net;
using System.Runtime.Versioning;
using System.Security.Authentication;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Hosting;
using DataRelay.Engine.Logs;
using DataRelay.Engine.Observability;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Aliases;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.AuditCopy;
using DataRelay.WebStudio.Certificates;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Credentials;
using DataRelay.WebStudio.FirstStart;
using DataRelay.WebStudio.FourEyes;
using DataRelay.WebStudio.KeyCopy;
using DataRelay.WebStudio.Live;
using DataRelay.WebStudio.Mcp;
using DataRelay.WebStudio.Search;
using DataRelay.WebStudio.Snapshot;
using DataRelay.WebStudio.StartOver;
using DataRelay.WebStudio.Stations;
using DataRelay.WebStudio.Unlock;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using Microsoft.Extensions.Hosting.WindowsServices;
using Microsoft.Extensions.Logging.EventLog;

namespace DataRelay.WebStudio.Hosting;

// The two shapes the product runs in. With its web interface, the engine plus
// the page onto it; without (--no-web), for a site whose IT allows no
// listening port, the same routes on the local channel alone, for the
// terminal's commands. Both run the very same engine.
public static class StudioApp
{
    // The accounts, the stations and the protocols' own keys are kept under
    // the data key, and never in the clear: with nothing to keep the key,
    // nobody could ever be given an account and no station could be read. A
    // key that is kept but will not open is met by the routes that put it
    // back or start over, never by this.
    public static string? WhyNoStart(DataSeal seal)
    {
        ArgumentNullException.ThrowIfNull(seal);
        return seal.Available
            ? null
            : "Nothing on this computer keeps the key that encrypts what DataRelay keeps, so no account, station or protocol's own key could be kept: on Linux, systemd or the container has to hand over the key that protects it in $CREDENTIALS_DIRECTORY (docs/linux-service.md, docs/container.md).";
    }

    public const string KeyGone = "The data key stopped opening while DataRelay started; start it again once the fault is put right.";

    // The name the event log shows beside what DataRelay writes there.
    public const string EventLogSource = "DataRelay";

    public static WebApplication BuildWeb(
        EngineStartup startup,
        UserStore users,
        AuditLog audit,
        string dataDirectory,
        Secret httpsKeyPassword,
        Listening listening,
        string protocolsRoot,
        SlotKeeper keeper,
        PasswordFiles files,
        TrustedProxies? proxies = null,
        bool keyPasswordsFromNetwork = false)
    {
        ArgumentNullException.ThrowIfNull(startup);
        ArgumentNullException.ThrowIfNull(users);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(listening);
        ArgumentNullException.ThrowIfNull(keeper);
        ArgumentNullException.ThrowIfNull(files);
        if (WhyNoStart(startup.Seal) is { } noStart)
        {
            throw new InvalidOperationException(noStart);
        }

        ArgumentNullException.ThrowIfNull(httpsKeyPassword);
        proxies ??= TrustedProxies.None;

        WebApplicationBuilder builder = WebApplication.CreateBuilder(HostOptions());
        builder.Logging.QuietPieces(startup.Catalog);
        Listen(builder, listening);

        builder.Services.AddEngine(startup);
        builder.Services.NameEventLogEntries();
        builder.Services.ThrowOnMalformed();
        builder.Services.AnswerSystemd();
        builder.Services.ConfigureHttpJsonOptions(options => StateJson.Configure(options.SerializerOptions));
        builder.Services.AddLive(services => principal =>
            AccessSetup.StillValid(principal, users, services.GetRequiredService<ClosedSessions>())?.Capabilities.Contains(Capability.ViewState) == true);
        bool stationsKept = StationFile.SealedIn(startup.ConfigurationPath, startup.Seal).Names().Count > 0
            || StationFile.OnlineSealedIn(startup.ConfigurationPath, startup.Seal).Names().Count > 0;
        builder.Services.AddAccess(users, dataDirectory, startup.Seal, stationsKept);
        builder.Services.AddMcp();

        // Telling browsers to come back only over HTTPS is right with a
        // certificate they trust. With DataRelay's own it would take away
        // the button that accepts the warning, and with it the studio.
        bool hsts = listening.Network?.Certificate.Provided == true;
        if (hsts)
        {
            builder.Services.AddHsts(options => options.MaxAge = TimeSpan.FromDays(365));
        }

        Believe(builder.Services, proxies);
        builder.Services.AddSingleton(audit);
        builder.Services.AddKeyPasswords(startup.Seal, keeper, files.Slots, keyPasswordsFromNetwork);
        builder.Services.AddAuditCopy(dataDirectory, startup.Seal);
        builder.Services.AddStations(dataDirectory);
        builder.Services.AddSearch();
        builder.Services.AddCredentials();
        builder.Services.AddKeyCopy(startup.Seal, files.KeyCopy, dataDirectory);
        builder.Services.AddCertificates(new OwnHttpsCertificateFile(dataDirectory, HttpsCertificate.PlantProvides(), httpsKeyPassword));
        builder.Services.AddSnapshot(new SnapshotPlace(dataDirectory, startup.ConfigurationPath, protocolsRoot, startup.Seal), startup.Seal, files.Snapshot);
        builder.Services.AddFirstStart(startup.Seal, dataDirectory);
        builder.Services.AddAliases();
        builder.Services.HideLogsBehind(startup.Aliases);

        // Outside the aliases, which fold an entry's exception into its
        // hidden text: within, the link's exception would no longer be seen.
        builder.Services.AddQuietLogs();
        builder.Services.AddRequestLogs();

        WebApplication app = builder.Build();
        app.Use(BrowserSafeguards.ApplyAsync);

        RefusePlainHttpFromOutside(app, proxies);
        app.UseMiddleware<AuditGuard>();
        app.UseMiddleware<MalformedGuard>();
        app.UseMiddleware<StudioRequestsOnly>();
        app.UseMiddleware<BeforeTheBody>();
        if (hsts)
        {
            app.UseHsts();
        }

        app.UseAuthentication();
        app.UseAuthorization();

        // After the session is asked for, so a channel without one is still
        // told to sign in.
        app.UseMiddleware<LiveChannelGuard>();

        AccessEndpoints.Map(app);
        FirstStartEndpoints.Map(app);
        UserEndpoints.Map(app);

        // The state snapshot a page fetches before the live channel is up, and
        // what any other tool would poll.
        app.MapGet("/api/state", (EngineState state) => state.Snapshot()).Requires(Capability.ViewState);

        StationEndpoints.Map(app);
        FourEyesEndpoints.Map(app);
        SearchEndpoints.Map(app);
        CertificateEndpoints.Map(app);
        KeyCopyEndpoints.Map(app);
        KeyPasswordEndpoints.Map(app);
        SnapshotEndpoints.Map(app);
        CredentialEndpoints.Map(app);
        AuditEndpoints.Map(app);
        AuditCopyEndpoints.Map(app);
        AliasesEndpoints.Map(app);
        McpEndpoints.Map(app);

        // Where no WebSocket gets through, the channel is a request after
        // another, for as long as the page is open.
        app.MapHub<LiveHub>(LiveChannelGuard.Path).Requires(Capability.ViewState).WithMetadata(AskedByThePageItself.Mark);
        ServePage(app, listening);

        return app;
    }

    // While the data key will not open nothing can be read, accounts included:
    // only the page that says so, with the routes that put the key back from a
    // key copy or start over, on this computer, and on the network too when
    // whoever installs asked for it (KeyPages); with --no-web, its routes on
    // the local channel alone. kept names every sealed file's place, from
    // StudioSeal.KeptIn.
    public static WebApplication BuildLostKey(
        DataSeal seal,
        IReadOnlyList<SealedFolder> kept,
        AuditLog audit,
        string dataDirectory,
        Listening listening,
        PasswordFile keyCopyFile,
        TrustedProxies? proxies = null)
    {
        ArgumentNullException.ThrowIfNull(seal);
        return BuildKeyPage(seal, kept, audit, dataDirectory, listening, keyCopyFile, proxies ?? TrustedProxies.None, services => services.AnswerSystemd(), LostKeyEndpoints.Map);
    }

    // While the data key waits for an administrator's password: only the page
    // that unlocks it, or puts it back from a key copy, on this computer, and
    // on the network too when whoever installs asked for it (KeyPages); with
    // --no-web, its routes on the local channel alone. kept names every
    // sealed file's place, from StudioSeal.KeptIn.
    // It never answers systemd: the studio follows it in the same process,
    // and a page that told systemd it stopped would stop the service.
    public static WebApplication BuildLocked(
        KeyUnlock unlock,
        IReadOnlyList<SealedFolder> kept,
        AuditLog audit,
        string dataDirectory,
        Listening listening,
        PasswordFile keyCopyFile,
        TrustedProxies? proxies = null)
    {
        ArgumentNullException.ThrowIfNull(unlock);
        return BuildKeyPage(unlock.Seal, kept, audit, dataDirectory, listening, keyCopyFile, proxies ?? TrustedProxies.None, services => services.AddSingleton(unlock), UnlockEndpoints.Map);
    }

    // A page served while nothing can be read, and what a key copy needs to
    // put the key back. Without the network: the local port and the channel,
    // and requests from this computer alone. With it: HTTPS there too, plain
    // HTTP refused from outside as the studio refuses it, and the code or the
    // password is what holds.
    private static WebApplication BuildKeyPage(
        DataSeal seal,
        IReadOnlyList<SealedFolder> kept,
        AuditLog audit,
        string dataDirectory,
        Listening listening,
        PasswordFile keyCopyFile,
        TrustedProxies proxies,
        Action<IServiceCollection> addServices,
        Action<WebApplication> mapEndpoints)
    {
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(listening);
        ArgumentNullException.ThrowIfNull(keyCopyFile);

        WebApplicationBuilder builder = WebApplication.CreateBuilder(HostOptions());
        Listen(builder, listening);
        builder.Services.NameEventLogEntries();
        builder.Services.ThrowOnMalformed();
        builder.Services.AddRequestLogs();
        addServices(builder.Services);
        Believe(builder.Services, proxies);
        builder.Services.AddSingleton(audit);
        builder.Services.AddSingleton(provider => new LostKey(
            seal,
            dataDirectory,
            TimeProvider.System,
            kept,
            new KeyCopyFile(keyCopyFile),
            LastKeyCopy.In(dataDirectory)));

        WebApplication app = builder.Build();
        app.Use(BrowserSafeguards.ApplyAsync);
        if (listening.Network is null)
        {
            app.Use(FromThisComputerOnlyAsync);
        }
        else
        {
            RefusePlainHttpFromOutside(app, proxies);
        }

        // No AuditGuard: every route here that records catches the log's
        // fault and says so in its answer, since the key is back or set aside
        // by then whatever the log does.
        app.UseMiddleware<MalformedGuard>();
        app.UseMiddleware<StudioRequestsOnly>();
        mapEndpoints(app);
        ServePage(app, listening);
        return app;
    }

    // Only the listed proxies are believed, and only for the client's address
    // and scheme. The framework's own defaults trust loopback; they are
    // cleared, so a proxy on this machine is trusted only when somebody says
    // so.
    private static void Believe(IServiceCollection services, TrustedProxies proxies)
    {
        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.KnownProxies.Clear();
            options.KnownIPNetworks.Clear();
            foreach (System.Net.IPNetwork network in proxies.Networks)
            {
                options.KnownIPNetworks.Add(network);
            }

            // A chain of trusted proxies is followed to its first untrusted
            // hop, however long it is.
            options.ForwardLimit = null;
        });
    }

    // After Believe, and before anything that answers.
    private static void RefusePlainHttpFromOutside(WebApplication app, TrustedProxies proxies)
    {
        if (proxies.Any)
        {
            app.Use(ThisComputer.MarkElsewhereAsync);
            app.UseForwardedHeaders();
        }

        app.UseMiddleware<ForwardingGuard>();
        app.UseMiddleware<EncryptedFromOutside>();
    }

    // The page's files, where the page is served at all: without the web
    // (--no-web) the channel serves the routes alone. They are public, since
    // the page is what asks for a name and password, and they come from the
    // list the build wrote of them, compressed there once and each with its
    // ETag (BrowserSafeguards says how long a browser keeps them).
    //
    // Any other path that names no file is the page's own, which routes it in
    // the browser, so an address typed by hand or kept from before still
    // opens it. One under the API, the live channel or MCP is a route that
    // does not exist, or a call its route turned down before any filter ran
    // (a POST without a body's type): answered with the page and 200, a
    // command or a script would read HTML as if the call had worked.
    private static void ServePage(WebApplication app, Listening listening)
    {
        if (listening.Page)
        {
            app.MapStaticAssets();
            // The page's own address, apart: the pattern after it has no path
            // there to test, and a constraint with nothing to test refuses.
            app.MapFallbackToFile("/", "index.html");
            app.MapFallbackToFile("{*path:nonfile:regex(^(?!(api|hub|mcp)(/|$)))}", "index.html");
        }
    }

    // The page ships next to the executable. Left to the default, it would
    // be looked for in whatever directory the process was started from,
    // which for a service is not ours; and the list of its files is named
    // after this program, whichever process hosts it, a test's included.
    private static WebApplicationOptions HostOptions() => new()
    {
        ContentRootPath = AppContext.BaseDirectory,
        ApplicationName = typeof(StudioApp).Assembly.GetName().Name,
    };

    // Without the network, the page and the data folder's paths it names stay
    // on this computer; a bare port forward still passes (ThisComputer), and
    // the code or the password is what holds then. With it, those paths are
    // shown to whoever reaches the page: they are the ones the installation's
    // guide gives, and the page needs them to say where the code is.
    private static Task FromThisComputerOnlyAsync(HttpContext context, Func<Task> next)
    {
        if (ThisComputer.Asked(context))
        {
            return next();
        }

        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    }

    // Far more than a plant's panels and tools hold open; past it a port
    // closes the new ones. The stations run in this same process, and whoever
    // reaches the page, signed in or not, must not take its memory and
    // sockets from them. Each port counts its own, so the network's never
    // keep out whoever is at this computer.
    private const int MostConnections = 1024;

    // Everything Kestrel listens on is set here, so that nothing else - an
    // ASPNETCORE_URLS or a Kestrel__Endpoints__… left in the environment,
    // say - can open a port.
    private static void Listen(WebApplicationBuilder builder, Listening listening)
    {
        listening.Channel.Prepare(builder.WebHost);
        builder.Services.AddSingleton<IConnectionListenerFactory, PatientPorts>();
        builder.WebHost.ConfigureKestrel(kestrel => Listen(kestrel, listening));
    }

    private static void Listen(KestrelServerOptions kestrel, Listening listening)
    {
        // In place of the environment's own settings for Kestrel: none.
        kestrel.Configure();
        kestrel.Limits.MaxConcurrentConnections = MostConnections;
        kestrel.Limits.MaxConcurrentUpgradedConnections = MostConnections;

        listening.Channel.ListenOn(kestrel);
        if (listening.LocalUrl is null)
        {
            return;
        }

        var local = new Uri(listening.LocalUrl);
        if (local.IsLoopback && local.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
        {
            kestrel.ListenLocalhost(local.Port);
        }
        else
        {
            kestrel.Listen(IPAddress.Parse(local.Host), local.Port);
        }

        if (listening.Network is not { } network)
        {
            return;
        }

        void Https(ListenOptions listen) => listen.UseHttps(HttpsOptions(network.Certificate));

        if (network.Listening.OnEveryInterface)
        {
            kestrel.ListenAnyIP(network.Listening.EndPoint.Port, Https);
        }
        else
        {
            kestrel.Listen(network.Listening.EndPoint, Https);
        }
    }

    public static HttpsConnectionAdapterOptions HttpsOptions(HttpsCertificate certificate)
    {
        ArgumentNullException.ThrowIfNull(certificate);

        return new HttpsConnectionAdapterOptions
        {
            ServerCertificate = certificate.Certificate,
            // Named rather than left to the operating system: an older system
            // would still agree to TLS 1.0 or 1.1, and the studio must not.
#pragma warning disable CA5398 // Deliberate: see the comment above
            SslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13
#pragma warning restore CA5398
        };
    }

    // Started by systemd, the program has to tell it that it is running and
    // when it has stopped, or systemd gives up on it; under systemd the
    // console already goes to the journal, each line carrying its severity.
    // The call registers nothing outside systemd. The Windows service is
    // answered for the whole process by ServiceOwner, never by a host.
    private static void AnswerSystemd(this IServiceCollection services) => services.AddSystemd();

    // As a Windows service, a host's warnings and errors go to the event log,
    // since a service has no console. They carry DataRelay's name there, as
    // the start's own lines do, rather than the framework's default; the name
    // is registered only as a service, so nothing changes outside one.
    private static void NameEventLogEntries(this IServiceCollection services)
    {
        if (OperatingSystem.IsWindows() && WindowsServiceHelpers.IsWindowsService())
        {
            services.Configure<EventLogSettings>(NameAsDataRelay);
        }
    }

    [SupportedOSPlatform("windows")]
    private static void NameAsDataRelay(EventLogSettings settings) => settings.SourceName = EventLogSource;
}
