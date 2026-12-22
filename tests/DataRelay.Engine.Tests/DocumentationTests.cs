using System.Diagnostics;
using System.Text.RegularExpressions;
using Xunit;

namespace DataRelay.Engine.Tests;

// The documents are read by whoever arrives at the repository, and a link
// that leads nowhere tells them the rest may be out of date too. Checked by
// a machine because a link goes stale silently when a document is renamed or
// removed.
public sealed partial class DocumentationTests
{
    // Only the documents git tracks are read: notes kept beside a working copy
    // are nobody else's to follow, and must not decide whether a clean clone
    // passes.
    [Fact]
    public void EveryLinkBetweenDocuments_PointsToAFileThatExists()
    {
        string root = Repository.Root();
        IEnumerable<string> documents = TrackedDocuments(root);

        List<string> broken = [];
        foreach (string document in documents)
        {
            foreach (Match link in RelativeLink().Matches(File.ReadAllText(document)))
            {
                string target = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(document)!, link.Groups[1].Value));
                if (!File.Exists(target) && !Directory.Exists(target))
                {
                    broken.Add($"{Path.GetRelativePath(root, document)} -> {link.Groups[1].Value}");
                }
            }
        }

        Assert.True(broken.Count == 0, "Links to nothing: " + string.Join(", ", broken));
    }

    private static IEnumerable<string> TrackedDocuments(string root)
    {
        using Process git = Process.Start(new ProcessStartInfo("git", ["ls-files", "-z", "--", "*.md"])
        {
            WorkingDirectory = root,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        })!;
        string listed = git.StandardOutput.ReadToEnd();
        git.WaitForExit();
        Assert.True(git.ExitCode == 0, "git ls-files failed, so no document could be read");
        return listed.Split('\0', StringSplitOptions.RemoveEmptyEntries).Select(path => Path.Combine(root, path));
    }

    // A Markdown link whose target is a path in the repository, not a web
    // address or an anchor on the same page.
    [GeneratedRegex(@"\]\((?!https?:|mailto:|#)([^)#\s]+)(?:#[^)]*)?\)")]
    private static partial Regex RelativeLink();
}
