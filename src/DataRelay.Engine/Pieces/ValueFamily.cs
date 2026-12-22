namespace DataRelay.Engine.Pieces;

// What kind of value a type holds, a PLC's or a procedure parameter's alike,
// which is all that decides whether a value can go from one to the other.
// Times are told apart by what they mean, since a database's own types do
// not mix them: a date or a moment on a calendar, a time of day, a duration,
// and a moment with an offset from UTC, which no PLC type has.
public enum ValueFamily
{
    Logical,
    WholeNumber,
    RealNumber,
    Text,
    Binary,
    Moment,
    TimeOfDay,
    Duration,
    MomentWithOffset
}
