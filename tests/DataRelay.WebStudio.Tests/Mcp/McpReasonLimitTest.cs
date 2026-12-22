using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Mcp;
using Xunit;

namespace DataRelay.WebStudio.Tests.Mcp;

// A tool's description is a constant, so the length a reason may have is
// written there as a number apart from the service that enforces it.
public sealed class McpReasonLimitTest
{
    // Every reason a tool takes is described with the very limit its service
    // enforces: a limit changed in the service but not in the description
    // would have an AI write reasons that are refused for their length.
    [Theory]
    [InlineData(typeof(LineTools))]
    [InlineData(typeof(AccessTools))]
    public void AReasonsDescription_NamesTheLimitItsServiceEnforces(Type tools)
    {
        string[] descriptions = [.. tools.GetMethods(BindingFlags.Public | BindingFlags.Static)
            .SelectMany(method => method.GetParameters())
            .Where(parameter => parameter.Name == "reason")
            .Select(parameter => parameter.GetCustomAttribute<DescriptionAttribute>()!.Description)];

        Assert.NotEmpty(descriptions);
        Assert.All(descriptions, description => Assert.Contains($"at most {ChangeReason.MaxLength.ToString(CultureInfo.InvariantCulture)} characters", description, StringComparison.Ordinal));
    }
}
