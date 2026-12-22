using Microsoft.Extensions.Logging;
using Opc.Ua;

namespace DataRelay.Protocols.OpcUa;

// Routes the SDK's own logging through the host's logger factory, so OPC UA
// stack messages land next to ours instead of in a second pipeline.
internal sealed class EngineTelemetry(ILoggerFactory loggerFactory) : TelemetryContextBase(loggerFactory);
