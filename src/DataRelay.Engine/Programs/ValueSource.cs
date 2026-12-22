namespace DataRelay.Engine.Programs;

// Where a set or a written tag takes a value from: a datum given a value
// higher up the stack, or a fixed value already converted to the type it is
// going to.
public abstract record ValueSource;

public sealed record FromData(string Name) : ValueSource;

// A fixed value goes anywhere a value goes, procedure inputs included.
public sealed record Constant(object Value) : ValueSource, IInputSource;
