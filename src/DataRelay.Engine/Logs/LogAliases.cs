using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DataRelay.Engine.Secrets;

namespace DataRelay.Engine.Logs;

// What names a plant's things in the process logs (stations, transactions,
// PLCs, SQL servers and logins, procedures, clients, the audit log's syslog
// server) is replaced there by an alias: an HMAC under a key drawn from the
// data key, so whoever reads the journal or the event log without that key
// learns nothing from it, while the same value keeps the same alias. Every
// value given an alias is kept in a dictionary sealed with the data key, so
// an alias can be told back even after its station is renamed or removed.
//
// Before Begin, or with a key that will not open, logs stay in the clear:
// nothing could ever tell an alias back, and whoever repairs the machine has
// to read what happened.
public sealed partial class LogAliases
{
    private const string Prefix = "alias-";

    public const string DictionaryName = "log-aliases";

    // In free text, a shorter value would replace every word that happens to
    // match it ("L1", "A", "10"); a value in a log's own field is replaced
    // whatever its length, since there it can be nothing else.
    private const int ShortestInText = 3;

    // What a text becomes when hiding it takes longer than MatchLimit: never
    // the text in the clear, and never an exception out of a log call.
    private const string Withheld = "[text withheld: hiding its names took too long]";

    private const string KeyUse = "log aliases";
    private const string OwnCategory = "DataRelay";
    private const string SetAsideMark = ".unreadable-";
    private const int AliasBytes = 4;

    // Client addresses remembered at most: past them a new one is still
    // hidden, but its alias can no longer be told back. A plant's clients
    // are far fewer; the limit stops a network that sends from ever new
    // addresses (an IPv6 prefix holds billions) from growing the dictionary,
    // and every write of it, without end.
    internal const int MostAddresses = 10_000;

    // Addresses of what DataRelay itself connects to (PLCs, databases, the
    // syslog server) have this much room more: whoever fills the logs with
    // addresses must not cost the plant's own their translation.
    internal const int MostOwnAddresses = 2_000;

    // The same for certificates' distinguished names, which whatever answers
    // at a PLC's address chooses. A plant's PLCs are far fewer.
    internal const int MostCertificateNames = 1_000;

    // No value longer than this is remembered, nor more names than this: both
    // are far beyond a plant's, and without them whoever may set a credential
    // or edit a station decides how long each log line takes. A name past
    // them is hidden in its field and not told back.
    internal const int LongestValue = 1_024;
    internal const int MostNames = 100_000;

    // A value longer than this is told in full at its alias's first place in
    // a text only, or a text of one alias repeated would come back
    // hundreds of times as long.
    internal const int LongestRepeated = 128;
    private static readonly TimeSpan MatchLimit = TimeSpan.FromSeconds(1);

    // The fields of DataRelay's own log messages that carry one of those
    // values, whatever logs them. A tag's address is the PLC programmer's
    // name for a data block member, left readable on purpose.
    private static readonly HashSet<string> SensitiveFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "Station", "Transaction", "File", "Endpoint", "Subject", "Procedure", "Address", "Destination",
    };

    private readonly Lock _gate = new();

    // The dictionary is written under this one, never under _gate: a log
    // line with a new value must not hold every other log line while the
    // disk answers.
    private readonly Lock _writeGate = new();
    private readonly Dictionary<string, string> _known = new(StringComparer.OrdinalIgnoreCase);
    private int _addresses;
    private int _certificateNames;
    private int _names;
    private long _version;
    private long _written;
    private volatile byte[]? _key;
    private SealedFolder? _dictionary;
    private SealedFolder? _unreadable;
    private Regex? _pattern;
    private Dictionary<string, List<string>>? _byAlias;

    public bool Active => _key is not null;

    // The aliases hide, but what they learn is kept nowhere until StartAnew.
    public bool DictionaryWillNotOpen
    {
        get
        {
            lock (_gate)
            {
                return _unreadable is not null;
            }
        }
    }

    public static SealedFolder SealedIn(string folder, DataSeal seal) => new(folder, DictionaryName, seal);

    internal static bool IsSensitive(string field) => SensitiveFields.Contains(field);

    // DataRelay's own categories, its pieces' included: only there do those
    // fields carry what their names say. A library's field of the same name
    // (ASP.NET's routing writes its endpoints as Endpoint) would teach the
    // aliases values that name nothing of the plant, and its text is hidden
    // as free text instead.
    internal static bool IsOwn(string category) =>
        category == OwnCategory || category.StartsWith(OwnCategory + ".", StringComparison.Ordinal);

    // From here on logs carry aliases. The dictionary is read first, so what
    // it already holds and what was learnt meanwhile are kept together. One
    // that will not open is never written over, since that would lose every
    // value it holds: aliases still hide, DictionaryWillNotOpen says so, and
    // the service sets it aside (StartAnew), while the terminal only reads.
    // False, with logs left in the clear, when the data key does not open.
    public bool Begin(DataSeal seal, SealedFolder dictionary)
    {
        ArgumentNullException.ThrowIfNull(seal);
        ArgumentNullException.ThrowIfNull(dictionary);
        byte[]? key = seal.KeyFor(KeyUse);
        if (key is null)
        {
            return false;
        }

        Snapshot? learnt;
        lock (_gate)
        {
            (SealedState state, byte[]? content) = dictionary.Open(DictionaryName);
            bool readable = state != SealedState.Unreadable;
            bool news = false;
            if (readable)
            {
                // Kept whole, even past the limits: a value already
                // remembered is never forgotten.
                HashSet<string> stored = new(ValuesIn(content).Where(value => !NamesThisMachine(value)), StringComparer.OrdinalIgnoreCase);
                news = _known.Keys.Any(value => !stored.Contains(value));
                foreach (string value in stored)
                {
                    if (_known.TryAdd(value, value))
                    {
                        Count(value);
                    }
                }
            }

            _dictionary = readable ? dictionary : null;
            _unreadable = readable ? null : dictionary;
            Changed();
            _key = key;
            // Only what was learnt is written: a reader, such as the
            // terminal beside a running service, never writes over it.
            learnt = news ? TakeSnapshot() : null;
        }

        Write(learnt);
        return true;
    }

    // A dictionary that is read but will not unseal (damaged, or sealed
    // under another key) is moved beside itself under a dated name, kept as
    // it was, and a new one begins with what is known. One that cannot be
    // read at all, locked by a backup or out of reach, may be sound and stays
    // where it is. The path it went to; null when nothing was moved, and then
    // nothing is written over it.
    public string? StartAnew(TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        Snapshot? all;
        string aside;
        lock (_gate)
        {
            if (_unreadable is not { } dictionary)
            {
                return null;
            }

            string file = dictionary.PathOf(DictionaryName);
            aside = file + SetAsideMark + clock.GetUtcNow().ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
            try
            {
                if (dictionary.Unseal(DictionaryName, File.ReadAllBytes(file)) is not null)
                {
                    return null;
                }

                File.Move(file, aside);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return null;
            }

            _dictionary = dictionary;
            _unreadable = null;
            all = TakeSnapshot();
        }

        Write(all);
        return aside;
    }

    // What DataRelay itself connects to or runs: hidden wherever it appears,
    // before any log names it.
    public void Know(IEnumerable<string?> values) => Learn(values, met: false);

    public void Know(string? value) => Know([value]);

    // What a log line brought, which others than the plant may have chosen.
    internal void Meet(string? value) => Learn([value], met: true);

    private void Learn(IEnumerable<string?> values, bool met)
    {
        ArgumentNullException.ThrowIfNull(values);
        Snapshot? learnt;
        lock (_gate)
        {
            bool added = false;
            foreach (string? value in values)
            {
                added |= Add(value, met);
            }

            learnt = added ? TakeSnapshot() : null;
        }

        Write(learnt);
    }

    // The same for any spelling of the value, since a station's name is one
    // whatever its case.
    public string AliasOf(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        byte[] key = _key ?? throw new InvalidOperationException("Log aliases have not begun.");
        byte[] mac = HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(value.Trim().ToUpperInvariant()));
        return Prefix + Convert.ToHexStringLower(mac, 0, AliasBytes);
    }

    // A value logged in one of the sensitive fields: known from now on, and
    // hidden whatever its length.
    public string HideField(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (!Active || string.IsNullOrWhiteSpace(value) || NamesThisMachine(value))
        {
            return value;
        }

        Meet(value);
        return AliasOf(value);
    }

    // Free text, such as an exception's: every known value as a whole word,
    // the longest first so a PLC's URL is not cut by its host, then every
    // certificate's distinguished name and every IP address, which become
    // known as they are met.
    public string Hide(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!Active || text.Length == 0)
        {
            return text;
        }

        List<string> met = [];
        string hidden;
        try
        {
            hidden = PatternOfKnown() is { } pattern ? pattern.Replace(text, match =>
            {
                if (match.Groups["domain"].Success)
                {
                    met.Add(match.Value);
                }

                return AliasOf(match.Value);
            }) : text;
            hidden = AnyDistinguishedName().Replace(hidden, match =>
            {
                if (!match.Groups["common"].Success)
                {
                    return match.Value;
                }

                met.Add(match.Value);
                return AliasOf(match.Value);
            });
            hidden = AnyAddress().Replace(hidden, match =>
            {
                if (!IsAddress(match.Value))
                {
                    return match.Value;
                }

                met.Add(match.Value);
                return AliasOf(match.Value);
            });
        }
        catch (RegexMatchTimeoutException)
        {
            return Withheld;
        }

        if (met.Count > 0)
        {
            Learn(met, met: true);
        }

        return hidden;
    }

    // Every alias in the text followed by the value it stands for, and each
    // alias told back named once: what a reader learned, which the studio
    // records without the values. One the dictionary does not hold stays as
    // it is, and one two values share (a chance of one in four billion for
    // each pair) names both. One of a long value is followed by it once. What
    // would act unseen in a value is written as its code: whatever answers at
    // a PLC's address chooses its certificate's name, and a line's end in it
    // would make up an entry of the log.
    public LogTranslation Tell(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!Active)
        {
            return new LogTranslation(text, []);
        }

        Dictionary<string, List<string>> values = ByAlias();
        var told = new SortedSet<string>(StringComparer.Ordinal);
        string translated = AnyAlias().Replace(text, match =>
        {
            if (!values.TryGetValue(match.Value, out List<string>? named))
            {
                return match.Value;
            }

            string value = string.Join(" | ", named.Select(VisibleText.Of));
            return told.Add(match.Value) || value.Length <= LongestRepeated ? $"{match.Value} ({value})" : match.Value;
        });
        return new LogTranslation(translated, [.. told]);
    }

    private bool Add(string? value, bool met)
    {
        if (string.IsNullOrWhiteSpace(value) || value.StartsWith(Prefix, StringComparison.Ordinal) || NamesThisMachine(value))
        {
            return false;
        }

        string trimmed = value.Trim();
        if (!HasRoomFor(trimmed, met) || !_known.TryAdd(trimmed, trimmed))
        {
            return false;
        }

        Count(trimmed);
        Changed();
        return true;
    }

    // Past a limit the value is still hidden in its field, and its alias can
    // no longer be told back.
    private bool HasRoomFor(string value, bool met) =>
        value.Length <= LongestValue
        && (IsCertificateName(value) ? _certificateNames < MostCertificateNames
            : IsAnyAddress(value) ? _addresses < (met ? MostAddresses : MostAddresses + MostOwnAddresses)
            : _names < MostNames);

    private void Count(string value)
    {
        if (IsCertificateName(value))
        {
            _certificateNames++;
        }
        else if (IsAnyAddress(value))
        {
            _addresses++;
        }
        else
        {
            _names++;
        }
    }

    private void Changed()
    {
        _pattern = null;
        _byAlias = null;
    }

    // Built once for all the lines a terminal translates: an HMAC for every
    // known value on every line would take minutes over a long journal.
    private Dictionary<string, List<string>> ByAlias()
    {
        lock (_gate)
        {
            if (_byAlias is null)
            {
                _byAlias = [];
                foreach (string value in _known.Values.Order(StringComparer.Ordinal))
                {
                    string alias = AliasOf(value);
                    if (!_byAlias.TryGetValue(alias, out List<string>? named))
                    {
                        _byAlias[alias] = named = [];
                    }

                    named.Add(value);
                }
            }

            return _byAlias;
        }
    }

    // What is known now, to be written outside the lock; null when there is
    // no dictionary to write it to. Called under _gate.
    private Snapshot? TakeSnapshot()
    {
        _version++;
        return _dictionary is null ? null : new Snapshot(_dictionary, [.. _known.Values], _version);
    }

    // A snapshot older than the one already written is dropped, since two
    // log lines may reach here in either order. A dictionary that cannot be
    // written now is written with the next value: a log line must never fail
    // for it, and nothing could report it but the log itself.
    private void Write(Snapshot? snapshot)
    {
        if (snapshot is null)
        {
            return;
        }

        lock (_writeGate)
        {
            if (snapshot.Version <= _written)
            {
                return;
            }

            try
            {
                snapshot.Folder.Write(DictionaryName, JsonSerializer.SerializeToUtf8Bytes(snapshot.Values.Order(StringComparer.Ordinal).ToArray()));
                _written = snapshot.Version;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException or InvalidOperationException)
            {
            }
        }
    }

    private Regex? PatternOfKnown()
    {
        lock (_gate)
        {
            if (_pattern is null)
            {
                // Addresses are left to AnyAddress and certificates' names to
                // AnyDistinguishedName, which find every one: those met would
                // otherwise grow this pattern without end.
                string[] words = [.. _known.Values.Where(value => value.Length >= ShortestInText && !IsAddress(value) && !IsCertificateName(value)).OrderByDescending(value => value.Length).Select(InText)];
                _pattern = words.Length == 0
                    ? null
                    : new Regex(
                        string.Create(CultureInfo.InvariantCulture, $@"(?<![\p{{L}}\p{{N}}_])(?:{string.Join('|', words)})(?![\p{{L}}\p{{N}}_])"),
                        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
                        MatchLimit);
            }

            return _pattern;
        }
    }

    // A computer's account, its name and "$", is written by a server behind
    // the domain it is of, which DataRelay learns nowhere else and names the
    // plant too: both are one value. A domain's short name has at most fifteen
    // characters.
    private static string InText(string value) =>
        value.EndsWith('$') && !value.Contains('\\', StringComparison.Ordinal) ? @"(?<domain>[\p{L}\p{N}_.-]{1,15}\\)?" + Regex.Escape(value) : Regex.Escape(value);

    private static string[] ValuesIn(byte[]? content)
    {
        if (content is null)
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<string[]>(content) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    // A candidate is an address only if it parses as one: a time such as
    // 12:30:45 has the shape of an IPv6 address and does not. A string of
    // colons alone parses as one and names nothing.
    private static bool IsAddress(string candidate) =>
        candidate.Any(char.IsAsciiHexDigit) && IPAddress.TryParse(candidate, out IPAddress? address) && !NamesThisMachine(address);

    // An address in any spelling, also one IPAddress reads and would write
    // otherwise (010.0.0.1): each spelling met is remembered as a value apart.
    private static bool IsAnyAddress(string value) =>
        AddressIn(value) is not null || (IsAddress(value) && AnyAddress().Match(value) is { Success: true, Index: 0 } match && match.Length == value.Length);

    // Whole and with a common name, as Hide takes it.
    private static bool IsCertificateName(string value) =>
        AnyDistinguishedName().Match(value) is { Success: true, Index: 0 } match && match.Length == value.Length && match.Groups["common"].Success;

    // localhost, a loopback address or every interface names the machine
    // DataRelay runs on, the same in every installation, and nothing of the
    // plant. Hidden, they would turn the process's own lines unreadable
    // (a port taken on 0.0.0.0, the studio at localhost) whenever a station
    // happens to reach its PLC or database on this machine, and reading them
    // back needs a studio that may be the very thing that failed to start.
    private static bool NamesThisMachine(string value) =>
        value.Trim().Equals("localhost", StringComparison.OrdinalIgnoreCase) || (AddressIn(value) is { } address && NamesThisMachine(address));

    // The address a value is, alone or with its port; null for anything
    // else. It must be written out as such: IPAddress also reads "0" as
    // 0.0.0.0 and "2130706433" as 127.0.0.1, which a name may well be.
    private static IPAddress? AddressIn(string value)
    {
        string trimmed = value.Trim();
        return IPAddress.TryParse(trimmed.Trim('[', ']'), out IPAddress? address) && WrittenOut(address) ? address
            : IPEndPoint.TryParse(trimmed, out IPEndPoint? endpoint) && WrittenOut(endpoint.Address) ? endpoint.Address
            : null;

        bool WrittenOut(IPAddress parsed) => trimmed.Contains(parsed.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    private static bool NamesThisMachine(IPAddress address) =>
        IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any);

    // IPv6 with an IPv4 tail first (::ffff:192.168.1.10, as Kestrel reports a
    // client on a dual-stack socket), or the IPv6 branch would stop at the
    // first dot and leave three octets in the clear. An IPv4 address may
    // follow a colon ("Remote:10.1.2.3"), an IPv6 one may not.
    [GeneratedRegex(@"(?<![\w.:])(?:[0-9A-Fa-f]{0,4}(?::[0-9A-Fa-f]{0,4}){1,6}:(?:\d{1,3}\.){3}\d{1,3}(?!\w|\.\d)|[0-9A-Fa-f]{0,4}(?::[0-9A-Fa-f]{0,4}){2,7}(?![\w:]))|(?<![\w.])(?:\d{1,3}\.){3}\d{1,3}(?!\w|\.\d)", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex AnyAddress();

    // A certificate's subject or issuer as .NET writes it ("CN=Press4,
    // DC=plc1"): the protocol's library logs every certificate it checks or
    // refuses this way, before DataRelay sees the certificate, and a PLC's
    // certificate names the PLC and its host. Only a run holding a common
    // name counts, so a lone "C=5" in some message stays as it is. Bare in a
    // sentence, a value may hold spaces and runs to a comma, a semicolon, a
    // bracket or the line's end: more hidden than meant, never less. Nothing
    // is given back once taken ((?>...)): a certificate's name is as long as
    // whoever made it likes, and trying every shorter one would take a time
    // that grows with its square.
    [GeneratedRegex(@"(?<![\w.=-])" + Attribute + @"(?>,\s*" + Attribute + ")*", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex AnyDistinguishedName();

    private const string Attribute = @"(?>(?:(?<common>CN)|O|OU|DC|L|S|ST|C|E|SERIALNUMBER|STREET|T|G|SN|I)=(?:""[^""\r\n]*""(?!\w)|[^,;\[\]\r\n""]*[^,;\[\]\r\n""\s]))";

    private sealed record Snapshot(SealedFolder Folder, string[] Values, long Version);

    // No match timeout, unlike the patterns above: nothing in this one repeats
    // without a bound, so its time only follows the text's length. A timeout
    // counts the clock, and on a busy computer it would refuse a whole text.
    [GeneratedRegex(@"alias-[0-9a-f]{8}(?![0-9a-f])", RegexOptions.CultureInvariant)]
    private static partial Regex AnyAlias();
}
