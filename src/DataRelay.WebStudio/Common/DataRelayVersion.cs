using System.Reflection;

namespace DataRelay.WebStudio.Common;

// Which DataRelay this is, the same text wherever it is told: the number
// written once in Directory.Build.props and, when it was built inside the
// repository, the commit after a plus. DataRelay --version prints it too,
// read by the command line from the same place.
public static class DataRelayVersion
{
    public static string Text { get; } = typeof(DataRelayVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
}
