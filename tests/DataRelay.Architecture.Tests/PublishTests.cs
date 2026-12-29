using System.Xml.Linq;
using Xunit;

namespace DataRelay.Architecture.Tests;

// How the program that ships is published, read from its project and the
// container's build.
public sealed class PublishTests
{
    private static readonly string[] CarriesTheRuntime = ["SelfContained", "PublishSelfContained", "PublishReadyToRunComposite", "PublishSingleFile", "PublishAot"];

    // Rule: DataRelay is published compiled ahead of time (ReadyToRun) and
    // dependent on the .NET installed on the computer, never carrying the
    // runtime itself, by its project or by the container's publish command.
    // Risk: a publish carrying its own runtime, whose security fixes would
    // reach a plant only with a new DataRelay instead of the system's
    // updates; or one that waits on the JIT at every start.
    [Fact]
    public void TheProgram_IsPublishedAheadOfTime_OnTheInstalledRuntime()
    {
        XDocument project = XDocument.Load(Path.Combine(Repository.Root(), "src", "DataRelay.WebStudio", "DataRelay.WebStudio.csproj"));
        IEnumerable<XElement> properties = project.Descendants().Where(element => element.Parent?.Name.LocalName == "PropertyGroup").ToList();
        string dockerfile = File.ReadAllText(Path.Combine(Repository.Root(), "Dockerfile"));

        Assert.Contains(properties, property => property.Name.LocalName == "PublishReadyToRun" && property.Value.Trim() == "true");
        Assert.DoesNotContain(properties, property => CarriesTheRuntime.Contains(property.Name.LocalName) && property.Value.Trim() != "false");
        Assert.DoesNotContain("--self-contained", dockerfile, StringComparison.Ordinal);
        Assert.DoesNotContain(CarriesTheRuntime, name => dockerfile.Contains(name, StringComparison.Ordinal));
    }

    // Rule: the published program leaves out the XML documentation of its own
    // code and of the projects it references, which the build writes only to
    // check the code. Risk: a folder a plant installs that carries files no
    // one there can use, beside the ones that matter.
    [Fact]
    public void TheProgram_IsPublishedWithoutTheCodesDocumentation()
    {
        XDocument project = XDocument.Load(Path.Combine(Repository.Root(), "src", "DataRelay.WebStudio", "DataRelay.WebStudio.csproj"));

        Assert.Equal("false", project.Descendants("PublishDocumentationFiles").Single().Value);
        Assert.Equal("false", project.Descendants("PublishReferencesDocumentationFiles").Single().Value);
    }
}
