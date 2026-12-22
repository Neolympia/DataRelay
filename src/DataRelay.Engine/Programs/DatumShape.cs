using DataRelay.Engine.Pieces;

namespace DataRelay.Engine.Programs;

// With Elements, an array of Type: of exactly that many elements on its way
// into a tag, of at most that many in a datum, where a shorter varbinary
// still fits. A procedure's output whose type was not read, in a station
// whose database names no provider, has no shape: a null DatumShape?, which
// fits anywhere until its type is read.
public readonly record struct DatumShape(PlcType Type, int? MaxLength, int? Elements = null)
{
    // What a tag holds, as a datum read from it or written into it.
    public static DatumShape Of(PlcTag tag)
    {
        ArgumentNullException.ThrowIfNull(tag);
        return new(tag.Type, tag.MaxLength, tag.Elements);
    }

    public DataKind Kind => DataTypes.KindOf(Type, Elements);

    // The shape as a person reads it in a message.
    // An output's type is the parameter's, which already says it is bytes.
    public string Text => Elements is null || Type is OutputType ? Type.Name : $"Array[{Elements}] of {Type}";
}
