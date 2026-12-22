using System.ComponentModel;
using DataRelay.Engine.Observability;
using DataRelay.WebStudio.Common;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol.Server;

namespace DataRelay.WebStudio.Mcp;

[McpServerToolType]
public static class StateTools
{
    [McpServerTool(Name = "read_state", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("The live state of every station: whether it is connected to its PLC, and each transaction's runs, last answer and failures.")]
    [Authorize(Policy = nameof(Capability.ViewState))]
    [Mirrors("GET", "/api/state")]
    public static EngineSnapshot ReadState(EngineState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return state.Snapshot();
    }
}
