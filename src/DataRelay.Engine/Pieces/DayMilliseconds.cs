namespace DataRelay.Engine.Pieces;

// A time of day as the engine and every piece carry it: the milliseconds
// since midnight, from 0 to one short of a day.
public static class DayMilliseconds
{
    public const uint Last = 86_399_999;
}
