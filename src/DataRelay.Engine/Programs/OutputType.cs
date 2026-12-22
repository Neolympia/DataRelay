using DataRelay.Engine.Pieces;

namespace DataRelay.Engine.Programs;

// The type of a datum a procedure's output makes: no type of a controller,
// whose limits belong where a controller is, in a tag or a variable, but what
// the parameter holds, named as the station writes the parameter's type.
// Every value of the form is one it admits; bytes are an array that is one
// binary value. It keeps the parameter's type, which says what it gives back.
public sealed record OutputType : PlcType
{
    public OutputType(string name, ParameterType parameter)
        : base(name, (parameter ?? throw new ArgumentNullException(nameof(parameter))).Form)
    {
        Parameter = parameter;
        ArrayIsBinary = parameter.Family == ValueFamily.Binary;
    }

    public ParameterType Parameter { get; }
}
