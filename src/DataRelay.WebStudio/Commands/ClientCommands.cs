using System.CommandLine;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Commands;

// Every command of the terminal that does its work through DataRelay's
// routes, over the local channel of the data folder.
public static class ClientCommands
{
    public static IReadOnlyList<RouteCommand> All(ChannelAddress address, Terminal terminal)
    {
        var kit = new CommandKit(address, terminal);
        RouteCommand[] all =
        [
            SetupCommand.Make(kit), UnlockCommand.Make(kit), StateCommand.Make(kit), ConfigurationCommand.Make(kit),
            AccountsCommand.Make(kit), KeysCommand.Make(kit), PasswordCommand.Make(kit), KeyPasswordsCommand.Make(kit),
            StationsCommand.Make(kit), FourEyesCommand.Make(kit), CredentialsCommand.Make(kit), CertificatesCommand.Make(kit), PlcsCommand.Make(kit),
            SnapshotCommand.Make(kit), KeyCopyCommand.Make(kit), StartOverCommand.Make(kit),
            AuditCommand.Make(kit), AuditCopyCommand.Make(kit), AliasesCommand.Make(kit)
        ];
        foreach (RouteCommand command in all)
        {
            RefuseOptionsAsValues(command);
        }

        return all;
    }

    // An argument whose value looks like an option is a mistyped option,
    // never a name or a file: the parser would take an option it does not
    // know for the value, and a command that puts a key back or writes the
    // installation out must not read its file out of what was meant for
    // something else. A file whose name starts with a dash is written
    // ./-name.
    private static void RefuseOptionsAsValues(Command command)
    {
        foreach (Argument argument in command.Arguments)
        {
            argument.Validators.Add(result =>
            {
                foreach (string value in result.Tokens.Select(token => token.Value).Where(value => value.StartsWith('-')))
                {
                    result.AddError($"{value} is not an option of {command.Name}.");
                }
            });
        }

        foreach (Command subcommand in command.Subcommands)
        {
            RefuseOptionsAsValues(subcommand);
        }
    }
}
