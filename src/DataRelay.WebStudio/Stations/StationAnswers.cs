using DataRelay.Engine.Configuration;
using DataRelay.Engine.Dispatch;
using DataRelay.Engine.Hosting;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Runtime;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Stations;

// What the stations' routes answer where it is more than a service's own
// value, for the route and for its MCP tool alike.
public static class StationAnswers
{
    // The pieces compiled in, as the page needs them to make and edit a
    // station: each controller's label and PLC types, whether a type takes a
    // length and the longest it may be; each protocol's label, the path of
    // its section, the controllers it speaks to, the most elements of an
    // array it carries, the intervals an Overclock reads at, what it offers
    // at work beyond its sessions, and the fields of its section, each with
    // the path its problems carry; each provider's label, the path of its
    // section and the label of its parameters' type; each probe's label and
    // what it asks for a search.
    public static object Catalog(PieceCatalog catalog, PlcProtocols running)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(running);
        return new
        {
            controllers = catalog.Controllers.Select(controller => new
            {
                name = controller.Name,
                label = controller.Label,
                page = HasPage(controller),
                types = controller.Types.All.Select(type => new
                {
                    name = type.Name,
                    takesLength = type.TakesLength,
                    longestText = type.LongestText
                })
            }),
            protocols = catalog.Protocols.Select(protocol => Protocol(catalog, protocol, running.Of(protocol))),
            providers = catalog.Providers.Select(provider => new
            {
                name = provider.Name,
                label = provider.Label,
                path = DatabaseLinkParser.SectionPath(provider),
                parameterType = provider.Types.Label
            }),
            probes = catalog.Probes.Select(probe => new
            {
                name = probe.Name,
                label = probe.Label,
                fields = probe.Fields.Select(field => new { key = field.Key, label = field.Label, hint = field.Hint, choices = field.Choices, unset = field.Unset })
            })
        };
    }

    private static bool HasPage(IController controller)
    {
        using Stream? page = controller.OpenPage();
        return page is not null;
    }

    // A controller's script for the page, unread: what it holds is the
    // controller's business.
    public static IResult Page(PieceCatalog catalog, string name)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        return catalog.Controllers.FirstOrDefault(controller => controller.Name == name)?.OpenPage() is { } page
            ? Results.Stream(page, "text/javascript; charset=utf-8")
            : Results.NotFound();
    }

    private static object Protocol(PieceCatalog catalog, IPlcProtocol protocol, IRunningProtocol? atWork) => new
    {
        name = protocol.Name,
        label = protocol.Label,
        path = PlcLinkParser.SectionPath(protocol),
        controllers = catalog.Controllers.Where(controller => catalog.Connects(protocol, controller)).Select(controller => controller.Name),
        mostArrayElements = protocol.MostArrayElements,
        overclockIntervals = protocol.OverclockIntervals,
        findsLength = atWork?.LengthProbe is not null,
        keepsCertificates = atWork?.Certificates is not null,
        address = Field(protocol, protocol.Address),
        fields = protocol.Fields.Select(field => Field(protocol, field)),
        advised = PlcLinkParser.Advised(protocol)
    };

    private static object Field(IPlcProtocol protocol, SectionField field) => new
    {
        key = field.Key,
        path = PlcLinkParser.FieldPath(protocol, field),
        label = field.Label,
        hint = field.Hint,
        choices = field.Choices,
        unset = field.Unset,
        protection = field.Protection
    };

    public static async Task<object> ListAsync(StationOverview overview, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(overview);
        return new { stations = await overview.ListAsync(ct) };
    }

    public static Reply Versions(StationVersions versions, string id)
    {
        ArgumentNullException.ThrowIfNull(versions);
        return Reply.OkOrNotFound(versions.ListOf(id) is { } list ? new { versions = list } : null);
    }

    public static async Task<object> PlcsAsync(PlcBrowsing browsing, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(browsing);
        return new
        {
            plcs = (await browsing.ListAsync(ct)).Select(plc => new { id = plc.Id, name = plc.Name, endpoint = plc.Endpoint, state = plc.State })
        };
    }

    // What was read from disk and what could not run: the start of every
    // conversation about a station that is not doing what it should.
    public static object Configuration(EngineStartup configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return new
        {
            path = configuration.ConfigurationPath,

            // What stayed out when the process started. The stations list
            // says what is wrong with each file now.
            problems = configuration.Problems.Select(problem => new
            {
                file = Path.GetFileName(problem.File),
                field = problem.Error.Path,
                message = problem.Error.Message
            })
        };
    }

    // A node whose type DataRelay cannot read or write is still listed with
    // the PLC's name for it, so the page can say why it cannot be inserted.
    public static Reply Children(BrowseAnswer answer)
    {
        return answer.Status switch
        {
            BrowseStatus.Found => Reply.Ok(new
            {
                truncated = answer.Children!.Truncated,
                nodes = answer.Children.Nodes.Select(node => new
                {
                    name = node.Name,
                    address = node.Address,
                    kind = node.Kind,
                    typeName = node.TypeName,
                    type = node.Type?.Name,
                    maxLength = node.MaxLength,
                    elements = node.Elements,
                    expandable = node.Expandable
                })
            }),
            _ => Refuse(answer.Status, answer.Detail)
        };
    }

    // More than any protocol's address takes (4,096 characters for OPC UA's):
    // the audit log keeps what was asked whole.
    private const int LongestAddress = 4096;

    // No address named, or one no PLC could have, is a node the PLC does not
    // have, before any probe is sent or any entry written.
    public static async Task<Reply> LengthAsync(PlcBrowsing browsing, string id, string? address, AuditActor actor, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(browsing);
        if (string.IsNullOrWhiteSpace(address) || address.Length > LongestAddress)
        {
            return Refuse(BrowseStatus.NodeUnknown, null);
        }

        LengthAnswer answer = await browsing.StringLengthAsync(id, address, actor, ct);
        return answer.Status == BrowseStatus.Found
            ? Reply.Ok(new { length = answer.Length, probes = answer.Probes })
            : Refuse(answer.Status, answer.Detail);
    }

    // A running station waiting to reach its PLC tries again now, for its
    // route and its MCP tool alike; only when it tries changes, never what it
    // does, so nothing goes into the audit log.
    public static Reply Retry(StationSupervisor supervisor, string name)
    {
        ArgumentNullException.ThrowIfNull(supervisor);
        return Edit(supervisor.RetryNow(name) ? EditOutcome.Done() : EditRefusals.NotRunning(name));
    }

    // The body is the same shape whatever happened, so the page reads the
    // errors from one place and the status says what kind of answer it is.
    public static Reply Edit(EditOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        int status = outcome.Status switch
        {
            EditStatus.Done => StatusCodes.Status200OK,
            EditStatus.NotFound => StatusCodes.Status404NotFound,
            EditStatus.Rejected => StatusCodes.Status400BadRequest,
            EditStatus.Invalid => StatusCodes.Status422UnprocessableEntity,
            EditStatus.Conflict => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status500InternalServerError
        };

        return Reply.Answer(new { id = outcome.Id, stamp = outcome.Stamp, version = outcome.Version, errors = outcome.Errors, warnings = outcome.Warnings }, status);
    }

    private static Reply Refuse(BrowseStatus status, string? detail)
    {
        var details = new Dictionary<string, object> { ["detail"] = detail ?? string.Empty };
        return status switch
        {
            BrowseStatus.NoStation => Reply.No(new Refusal("browse.noStation", "The station has no saved file."), StatusCodes.Status404NotFound),
            BrowseStatus.NoLink => Reply.No(new Refusal("browse.noPlcLink", "The station's saved file does not say how to reach its PLC."), StatusCodes.Status422UnprocessableEntity),
            BrowseStatus.NotBrowsable => Reply.No(new Refusal("browse.notBrowsable", "The protocol the station reaches its PLC with cannot browse it."), StatusCodes.Status422UnprocessableEntity),
            BrowseStatus.LengthNotOffered => Reply.No(new Refusal("browse.lengthNotOffered", "The protocol the station reaches its PLC with cannot find a text's length."), StatusCodes.Status422UnprocessableEntity),
            BrowseStatus.NodeUnknown => Reply.No(new Refusal("browse.nodeUnknown", "The PLC has no such node."), StatusCodes.Status404NotFound),
            BrowseStatus.Unreachable => Reply.No(new Refusal("browse.unreachable", $"The PLC could not be reached: {detail}", details), StatusCodes.Status502BadGateway),
            BrowseStatus.NotAString => Reply.No(new Refusal("browse.notAString", $"The node is not a single variable of a type that takes a length: {detail}", details), StatusCodes.Status422UnprocessableEntity),
            BrowseStatus.NotWritable => Reply.No(new Refusal("browse.notWritable", "The PLC does not let the variable be written, which finding its length needs."), StatusCodes.Status422UnprocessableEntity),
            BrowseStatus.LengthUnanswered => Reply.No(new Refusal("browse.lengthUnanswered", $"The PLC's answers do not tell the length: {detail}", details), StatusCodes.Status502BadGateway),
            BrowseStatus.Written => Reply.No(new Refusal("browse.written", $"The PLC took a probe as a write and the variable changed: {detail}", details), StatusCodes.Status502BadGateway),
            _ => Reply.No(new Refusal("browse.timedOut", "The PLC did not answer in time."), StatusCodes.Status504GatewayTimeout)
        };
    }

    // A type the engine cannot pass is still named, so the page can say which.
    public static Reply Signature(SignatureAnswer answer, string? procedure)
    {
        return answer.Status switch
        {
            SignatureStatus.Found => Reply.Ok(new
            {
                parameters = answer.Parameters.Select(parameter => new
                {
                    name = parameter.Name,
                    type = parameter.TypeName,
                    supported = parameter.Type is not null,
                    output = parameter.IsOutput
                })
            }),
            SignatureStatus.NoProcedureName => Reply.No(new Refusal("signature.noProcedureName", "Name the stored procedure."), StatusCodes.Status400BadRequest),
            SignatureStatus.NoStation => Reply.No(new Refusal("signature.noStation", "The station has no saved file."), StatusCodes.Status404NotFound),
            SignatureStatus.NoCredential => Reply.No(new Refusal(
                "signature.noCredential",
                $"The station's credential '{answer.Detail}' is not set, so the database cannot be asked.",
                new Dictionary<string, object> { ["name"] = answer.Detail ?? string.Empty }), StatusCodes.Status422UnprocessableEntity),
            SignatureStatus.CredentialUnreadable => Reply.No(new Refusal(
                "signature.credentialUnreadable",
                $"The station's credential '{answer.Detail}' cannot be read on this computer or by this account; set it again.",
                new Dictionary<string, object> { ["name"] = answer.Detail ?? string.Empty }), StatusCodes.Status422UnprocessableEntity),
            SignatureStatus.OtherProvider => Reply.No(new Refusal(
                "signature.otherProvider",
                $"The station's credential '{answer.Detail}' was set for another database provider, so the database cannot be asked.",
                new Dictionary<string, object> { ["name"] = answer.Detail ?? string.Empty }), StatusCodes.Status422UnprocessableEntity),
            SignatureStatus.NotOffered => Reply.No(new Refusal(
                "signature.notOffered",
                $"DataRelay cannot read a procedure's signature from {answer.Provider}.",
                Provider(answer)), StatusCodes.Status422UnprocessableEntity),
            SignatureStatus.NotFound => Reply.No(new Refusal(
                "signature.notFound",
                $"No stored procedure '{procedure}' that the station's login can see: it does not exist, or the login has no permission on it.",
                new Dictionary<string, object> { ["procedure"] = procedure?.Trim() ?? string.Empty }), StatusCodes.Status404NotFound),
            SignatureStatus.Unreachable => Reply.No(new Refusal(
                "signature.unreachable",
                $"{answer.Provider} could not be reached: {answer.Detail}",
                new Dictionary<string, object>(Provider(answer)) { ["detail"] = answer.Detail ?? string.Empty }), StatusCodes.Status502BadGateway),
            SignatureStatus.LoginRefused => Reply.No(new Refusal(
                "signature.loginRefused",
                $"{answer.Provider} refused the station's login: {answer.Detail}",
                new Dictionary<string, object>(Provider(answer)) { ["detail"] = answer.Detail ?? string.Empty }), StatusCodes.Status502BadGateway),
            _ => Reply.No(new Refusal("signature.timedOut", $"{answer.Provider} did not answer in time.", Provider(answer)), StatusCodes.Status504GatewayTimeout)
        };
    }

    private static Dictionary<string, object> Provider(SignatureAnswer answer) => new() { ["provider"] = answer.Provider ?? string.Empty };
}
