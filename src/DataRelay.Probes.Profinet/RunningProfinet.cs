using System.Net.NetworkInformation;
using System.Security.Cryptography;
using DataRelay.Engine.Pieces;

namespace DataRelay.Probes.Profinet;

// The probe at work: at an address, the lookup of CmLookup; on a cable, one
// Identify, and the answers that come within the time devices were told to
// spread them over.
internal sealed class RunningProfinet : IRunningProbe, ILinkProbing
{
    // The devices answer within the delay the request allows, and the rest
    // is room for a slow one.
    public static readonly TimeSpan ListenTime = TimeSpan.FromMilliseconds(DcpFrame.ResponseDelayFactor * 10) + TimeSpan.FromSeconds(1);

    // More than a PROFINET network holds; past it, what answers is making
    // devices up.
    internal const int MostDevices = 1024;

    private readonly ProfinetProbe _probe;
    private readonly IProfinetBridge[] _bridges;
    private readonly IFrameAccess _frames;
    private readonly TimeSpan _listen;

    public RunningProfinet(ProfinetProbe probe, IReadOnlyList<IProbeBridge> bridges, IFrameAccess frames, TimeSpan listen)
    {
        _probe = probe;
        _frames = frames;
        _listen = listen;

        // A bridge that is no PROFINET bridge could not read what devices say.
        _bridges = [.. bridges.Select(bridge => bridge as IProfinetBridge
            ?? throw new ArgumentException($"The bridge of controller '{bridge.Controller}' is no PROFINET bridge.", nameof(bridges)))];
        Addresses = new CmLookup(_bridges, CmMessage.Port);
    }

    public IDeviceProbe Probe => _probe;

    public IAddressProbing? Addresses { get; }

    public ILinkProbing? Links => this;

    public TimeSpan Wait => _listen + TimeSpan.FromSeconds(2);

    public ProbeObstacle? Obstacle() => _frames.Obstacle();

    public async Task<IReadOnlyList<FoundDevice>> OnAsync(ProbeLink link, IReadOnlyDictionary<string, string> fields, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(link);

        List<FoundDevice> found = [];
        foreach (DcpAnswer answer in await AnswersAsync(link, ct))
        {
            if (Recognise(_bridges, answer.Device) is { } device)
            {
                found.Add(device with { Address = answer.Address, Mac = answer.Mac });
            }
        }

        return found;
    }

    // The device as the first bridge that recognises it reads it.
    internal static FoundDevice? Recognise(IReadOnlyList<IProfinetBridge> bridges, ProfinetDevice device) =>
        bridges.Select(bridge => bridge.Recognise(device)).FirstOrDefault(found => found is not null);

    private async Task<IReadOnlyCollection<DcpAnswer>> AnswersAsync(ProbeLink link, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (link.Own.GetAddressBytes().Length != DcpFrame.MacBytes)
        {
            // A tunnel or another network with no Ethernet below it.
            return [];
        }

        Dictionary<PhysicalAddress, DcpAnswer> answers = [];
        using IFrameChannel? channel = _frames.Open(link);
        if (channel is null)
        {
            return [];
        }

        // Drawn for each search, so an answer to another program's Identify
        // is not taken for one to this.
        uint id = BitConverter.ToUInt32(RandomNumberGenerator.GetBytes(sizeof(uint)));
        byte[] buffer = new byte[DcpFrame.MostBytes];
        using var listening = CancellationTokenSource.CreateLinkedTokenSource(ct);
        listening.CancelAfter(_listen);
        try
        {
            channel.Send(DcpFrame.IdentifyAll(link.Own, id));
            while (answers.Count < MostDevices)
            {
                int received = await channel.ReceiveAsync(buffer, listening.Token);
                if (DcpFrame.Answer(buffer.AsSpan(0, received), link.Own, id) is { } answer)
                {
                    answers.TryAdd(answer.Mac, answer);
                }
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // The time devices had to answer is over.
        }
        catch (IOException)
        {
            // The network went down meanwhile: what answered stands.
        }

        // A network that failed as the search was stopped is still a stop.
        ct.ThrowIfCancellationRequested();
        return answers.Values;
    }
}
