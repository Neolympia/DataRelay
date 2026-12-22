namespace DataRelay.Engine.Secrets;

public static class DataKeyStateExtensions
{
    extension(DataKeyState state)
    {
        // Lost or out of reach: either way nothing kept can be read or saved,
        // and the key is never replaced on its own.
        public bool WillNotOpen => state is DataKeyState.Unreadable or DataKeyState.OutOfReach;

        // Whether anything can be sealed or opened now: a locked key is not
        // lost, yet opens nothing until it is unlocked.
        internal bool Opens => state is DataKeyState.Usable or DataKeyState.Absent;
    }
}
