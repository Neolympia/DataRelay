namespace DataRelay.Engine.Pieces;

// Why a string's declared length could not be found.
public enum PlcLengthFailure
{
    // The node is not a single text with a length.
    NotAString,

    // The variable cannot be written through the protocol, and only a write
    // the PLC refuses tells the length.
    NotWritable,

    // The PLC answered in a way that does not tell the length, such as
    // taking a value longer than any string can be without complaint.
    Unanswered,

    // The PLC took a probe as a write: the variable now holds the probe's
    // value, and nothing more was sent.
    Written
}
