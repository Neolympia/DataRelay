namespace DataRelay.WebStudio.Common;

// Every exit code of the program, for the studio and for the terminal's
// commands alike: a contract with service managers and with scripts, so a
// code keeps its meaning once given. Init systems restart DataRelay on 1 and
// on anything but 0 and 2. A station that cannot run is reported and left
// out rather than stopping the process, so there is no code for it.
public static class ExitCode
{
    public const int Done = 0;

    // A fault nothing foresaw, or one the system put in the way of what a
    // command had done: a station imported whose file could not be deleted.
    public const int Fault = 1;

    // What DataRelay or a command was given was wrong: the command line, an
    // answer to a command's question, its key file or a file it was to read
    // or write; or the start was refused: the proxies, the local port, the
    // network address or the HTTPS certificate were wrong, a snapshot waiting
    // to be restored could not be put in place, the code to start over could
    // not be written or removed, another process holds the data folder, or
    // the local channel cannot be opened (its socket's path too long, or
    // another process answering on it).
    public const int Refused = 2;

    // A restore at the first start is in place and wants the start that puts
    // it to use.
    public const int StartAgain = 3;

    // A command found no DataRelay on the local channel of its data folder,
    // or what answers there is not DataRelay's account nor an administrator.
    public const int Unreachable = 4;

    // A command could not sign in: a wrong name, password or key, or too many
    // wrong answers.
    public const int NotSignedIn = 5;

    // The account's role and permissions do not allow what the command asked.
    public const int Forbidden = 6;

    // DataRelay refused what the command asked, and said why; or a station
    // was imported under a name another station already uses, which keeps
    // both out at the next start.
    public const int Declined = 7;

    // The audit log was verified and is not intact: an entry unreadable,
    // altered or out of the chain. A check run on a schedule reads it.
    public const int NotIntact = 8;

    // A command was stopped with Ctrl+C before it was done, as shells count
    // it: 128 and the signal's number.
    public const int Interrupted = 130;
}
