namespace DataRelay.Engine.Pieces;

// A procedure parameter's type as its database provider reads it from the
// station file. The engine sees the kind of value it holds, its form (for
// bytes, each byte's) and, for text and bytes, how long it runs (null for no
// limit, and for a type that takes no length); the rest is the provider's,
// which also says how a value moves into it. Two types are equal only when
// the provider's own parts are too, so a comparison with a procedure's
// signature tells apart two text types of the same length.
public abstract record ParameterType(ValueFamily Family, int? Length)
{
    // What its values are, the form a datum it fills takes.
    public abstract ValueForm Form { get; }

    // A datum on its way into the parameter, as the database takes it. The
    // engine hands it in the CLR type of the datum's form, but a time of day
    // as a TimeSpan; null stays null, the database's own.
    public abstract object? ToDatabase(object? value);

    // Whether a value, as ToDatabase gives it or Literal reads it, goes into
    // the parameter as it is; one that does not would be refused inside the
    // database's client, or cut short. The engine asks it of every value
    // before a run sends it, and of the extremes of a datum's type when it
    // reads a station, to warn of a datum that may not fit.
    public abstract bool Holds(object value);

    // The two values farthest apart an output of the type gives back, in
    // the CLR type of its form: a datum it fills holds no other. None for a
    // text or bytes, whose size is the datum's length.
    public abstract IReadOnlyList<object> Ends { get; }

    // A fixed value written for the parameter, as the parameter reads it, or
    // null when the text is no value of the type.
    public abstract object? Literal(string text);
}
