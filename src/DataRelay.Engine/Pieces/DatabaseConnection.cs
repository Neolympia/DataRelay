namespace DataRelay.Engine.Pieces;

// Which database a station's procedures run on, validated, as its provider's
// section says. Each provider has its own; which provider it is and the
// credential it connects with DatabaseLink holds beside it.
public abstract record DatabaseConnection;
