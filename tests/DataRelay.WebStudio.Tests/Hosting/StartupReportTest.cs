using System.Net;
using System.Security.Cryptography.X509Certificates;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Hosting;
using DataRelay.WebStudio.StartOver;
using DataRelay.WebStudio.Tests.Access;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

public sealed class StartupReportTest
{
    private const int ProvidedCertificate = 6004;
    private const int ProvidedCertificateExpired = 6005;
    private const int KeyUnreadable = 6010;
    private const int KeeperOutOfReach = 6014;
    private const int KeyOutOfReach = 6016;
    private const int KeyLocked = 6020;
    private const int KeyPagesProvidedCertificate = 6023;
    private const int KeyPagesTemporaryCertificate = 6024;
    private const int SetupWithCode = 6002;
    private const int SetupOnChannel = 6026;
    private const int AccountsMissing = 6030;

    // With nothing to keep the data key, nothing could be kept at all, so the
    // start is refused, saying where systemd or a container hands the key
    // over. A key that is kept is not refused here, whatever its state: one
    // that will not open is met by the routes that put it back or start
    // over, on the local channel with or without the web. Tried with no
    // keeper and with one.
    [Fact]
    public void WithNothingToKeepTheKey_TheStartIsRefused()
    {
        var none = new DataSeal(Path.Combine(Path.GetTempPath(), "nowhere"), keeper: null);
        var kept = new DataSeal(Path.Combine(Path.GetTempPath(), "nowhere"), new PlainKeyKeeper());

        Assert.Contains("$CREDENTIALS_DIRECTORY", StudioApp.WhyNoStart(none), StringComparison.Ordinal);
        Assert.Null(StudioApp.WhyNoStart(kept));
    }

    // A fresh installation's log says where to make the first account: with
    // the web, the page's address and the one-time code for another
    // computer; without it, the local channel, and no code, since nothing
    // but this computer can reach DataRelay then. With stations and no
    // accounts it only says, as an error, that the accounts are missing: read
    // as a new installation, that would hide somebody at work on the data
    // folder, and on Windows anybody at the computer reads the log and would
    // find a code there. Without the line nobody
    // would know where to begin; a code printed for nobody would only sit in
    // the log.
    [Fact]
    public async Task AFreshInstallation_SaysWhereToMakeTheFirstAccount()
    {
        DirectoryInfo directory = Directory.CreateTempSubdirectory("datarelay-setup-");
        try
        {
            using var audit = new AuditLog(Path.Combine(directory.FullName, "audit"), TestSeal.In(directory.FullName), TimeProvider.System);
            using UserStore users = await UserStore.OpenAsync(AccessSetup.FolderIn(directory.FullName, TestSeal.In(directory.FullName)), audit, CheapHashing.Iterations, TestContext.Current.CancellationToken);
            var gate = new SetupGate(users);
            LocalChannel channel = LocalChannel.Of(directory.FullName);
            var logger = new RecordingLogger();

            StartupReport.WriteSetup(logger, gate, LocalListening.Default.Url, channel);
            StartupReport.WriteSetup(logger, gate, url: null, channel);

            Assert.Equal([SetupWithCode, SetupOnChannel], logger.Events);
            Assert.Contains(LocalListening.Default.Url, logger.Messages[0], StringComparison.Ordinal);
            Assert.Contains(gate.Code!, logger.Messages[0], StringComparison.Ordinal);
            Assert.Contains(channel.Description, logger.Messages[1], StringComparison.Ordinal);
            Assert.DoesNotContain(gate.Code!, logger.Messages[1], StringComparison.Ordinal);

            var missing = new RecordingLogger();
            StartupReport.WriteSetup(missing, new SetupGate(users, stationsKept: true), LocalListening.Default.Url, channel);
            Assert.Equal([AccountsMissing], missing.Events);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    // A data key that will not open is reported at every start, once, naming
    // the file with the code to start over; a working one and none at all are
    // not; one out of reach has its own event, naming the key's file and the
    // account that cannot read it; one whose handed-over key is not there has
    // its own, saying why and sending to the installation, with no start over
    // offered. Every station and account is
    // then out, and only this line names the cause they share and what can be
    // done.
    [Fact]
    public void AnUnreadableKey_IsReported_WithWhatCanBeDone()
    {
        DirectoryInfo root = Directory.CreateTempSubdirectory("datarelay-report-");
        string secrets = Path.Combine(root.FullName, "secrets");
        try
        {
            var seal = new DataSeal(secrets, new PlainKeyKeeper(), root.FullName);
            var code = new StartOverCode(root.FullName);
            Assert.Empty(Report(seal, code).Events);

            new SealedSecrets(secrets, seal).Save("ReportKey", TestCredential.Of("Server=sealed"));
            Assert.Empty(Report(seal, code).Events);

            File.WriteAllBytes(Path.Combine(secrets, "data.key"), [1, 2, 3]);
            RecordingLogger broken = Report(seal, code);
            Assert.Equal([KeyUnreadable], broken.Events);
            Assert.Contains(code.Location, Assert.Single(broken.Messages), StringComparison.Ordinal);

            File.Delete(Path.Combine(secrets, "data.key"));
            Directory.CreateDirectory(Path.Combine(secrets, "data.key"));
            RecordingLogger outOfReach = Report(seal, code);
            Assert.Equal([KeyOutOfReach], outOfReach.Events);
            string said = Assert.Single(outOfReach.Messages);
            Assert.Contains(Path.Combine(secrets, "data.key"), said, StringComparison.Ordinal);
            Assert.Contains(LostKey.RunningAs, said, StringComparison.Ordinal);
            Assert.Contains(code.Location, said, StringComparison.Ordinal);

            Directory.CreateDirectory(Path.Combine(root.FullName, "handed"));
            var handed = new DataSeal(secrets, new HandedOverKeyKeeper(Path.Combine(root.FullName, "handed")), root.FullName);
            RecordingLogger noKeeper = Report(handed, code);
            Assert.Equal([KeeperOutOfReach], noKeeper.Events);
            Assert.Contains(HandedOverKeyKeeper.CredentialName, Assert.Single(noKeeper.Messages), StringComparison.Ordinal);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    private static RecordingLogger Report(DataSeal seal, StartOverCode code)
    {
        var logger = new RecordingLogger();
        StartupReport.WriteKey(logger, seal.KeyState, seal, code);
        return logger;
    }

    // A certificate the company provided that is past its end date is only a
    // warning, from the first second after its end, and the report goes on;
    // up to its last second it is no warning at all. A nightly restart must
    // not stop the engine because nobody renewed the studio's certificate,
    // and a warning that comes too early is one people learn to ignore.
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public void ProvidedCertificatePastItsEnd_IsOnlyAWarning(int secondsAfterEnd, bool warned)
    {
        using X509Certificate2 company = TestCertificates.Company();
        using var certificate = new HttpsCertificate(company, provided: true, created: false);
        var network = new HttpsEndpoint(new NetworkListening(new IPEndPoint(IPAddress.Loopback, NetworkListening.DefaultPort)), certificate);
        var clock = new ManualClock();
        clock.Advance(new DateTimeOffset(company.NotAfter.ToUniversalTime()) - clock.GetUtcNow() + TimeSpan.FromSeconds(secondsAfterEnd));
        var logger = new RecordingLogger();

        StartupReport.WriteNetwork(logger, LocalListening.Default.Url, network, clock);

        Assert.Equal(warned ? [ProvidedCertificate, ProvidedCertificateExpired] : [ProvidedCertificate], logger.Events);
    }

    // Where the key's pages answer the network, the log says at which address
    // and with which certificate's fingerprint, telling the plant's from one
    // made for this start; the locked key's event names the command that
    // unlocks with the data folder it must be given, the local channel, the
    // local page and the network's. Without those lines nobody would know
    // where to unlock, or which certificate to accept; without the folder, a
    // terminal under another account than the service's would look for
    // DataRelay in its own default folder and not find it.
    [Fact]
    public void TheKeysPagesOnTheNetwork_AreReported_WithTheirFingerprint()
    {
        using X509Certificate2 company = TestCertificates.Company();
        using var provided = new HttpsCertificate(company, provided: true, created: false);
        using HttpsCertificate temporary = HttpsCertificate.Temporary(TimeProvider.System);
        var listening = new NetworkListening(new IPEndPoint(IPAddress.Loopback, NetworkListening.DefaultPort));
        var logger = new RecordingLogger();

        StartupReport.WriteKeyPagesOnNetwork(logger, new HttpsEndpoint(listening, provided));
        var network = new HttpsEndpoint(listening, temporary);
        StartupReport.WriteKeyPagesOnNetwork(logger, network);
        LocalChannel channel = LocalChannel.Of(Path.GetTempPath());
        string data = Path.Combine(Path.GetTempPath(), "plant-data");
        StartupReport.WriteLocked(logger, channel, data, LocalListening.Default.Url, network, new StartOverCode(Path.GetTempPath()));

        Assert.Equal([KeyPagesProvidedCertificate, KeyPagesTemporaryCertificate, KeyLocked], logger.Events);
        Assert.Contains(provided.Fingerprint, logger.Messages[0], StringComparison.Ordinal);
        Assert.Contains(temporary.Fingerprint, logger.Messages[1], StringComparison.Ordinal);
        Assert.Contains(network.Url, logger.Messages[2], StringComparison.Ordinal);
        Assert.Contains(LocalListening.Default.Url, logger.Messages[2], StringComparison.Ordinal);
        Assert.Contains(channel.Description, logger.Messages[2], StringComparison.Ordinal);
        Assert.Contains($"DataRelay unlock and {CommandLine.DataVariable} naming {data}", logger.Messages[2], StringComparison.Ordinal);
    }
}
