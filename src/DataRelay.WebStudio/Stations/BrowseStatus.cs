namespace DataRelay.WebStudio.Stations;

public enum BrowseStatus
{
    Found,
    NoStation,
    NoLink,
    NotBrowsable,

    // The protocol the PLC is reached with cannot find a text's length,
    // though it may browse it.
    LengthNotOffered,
    NodeUnknown,
    Unreachable,
    TimedOut,

    // A string's length was not found: the node is no single string, the
    // PLC does not let it be written, the PLC's answers did not tell, or the
    // PLC took a probe as a write.
    NotAString,
    NotWritable,
    LengthUnanswered,
    Written
}
