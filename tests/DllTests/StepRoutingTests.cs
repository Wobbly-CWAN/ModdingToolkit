using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

/// <summary>
/// TwoPcTest's steps, read from its source: every name the host sends as a literal reaches a case on the guest. Names built
/// at run time aren't seen.
/// </summary>
public class StepRoutingTests
{
    private static string Here([CallerFilePath] string path = null) => path;

    [Fact]
    public void EveryStepTheHostSendsIsRoutedOnTheGuest()
    {
        var folder = Path.Combine(Path.GetDirectoryName(Here()), "../TwoPcTest");
        var all = string.Join("\n", Directory.GetFiles(folder, "*.cs").Select(File.ReadAllText));
        var cases = File.ReadAllText(Path.Combine(folder, "TwoPcCases.cs"));
        int from = cases.IndexOf("IEnumerator ClientCase("), to = cases.IndexOf("client: knows the case", from);
        Assert.True(from >= 0 && to > from, "ClientCase not found");
        var router = cases.Substring(from, to - from);

        string[] Found(string text, string pattern) => Regex.Matches(text, pattern).Cast<Match>().Select(m => m.Groups[1].Value).Distinct().ToArray();
        var sent = Found(all, "\\bStep\\(\"([^\"]+)\"\\s*[,)]");
        var routed = Found(router, "case \"([^\"]+)\"");
        var prefixes = Found(router, "StartsWith\\(\"([^\"]+)\"");
        var handled = Found(all, "case \"([^\"]+)\"");
        Assert.Contains("sq-list", sent);

        // "leave" and the like are cases of the router itself; a prefixed name also needs its case in the handler behind it.
        var lost = sent.Where(n => !routed.Contains(n) && !(prefixes.Any(n.StartsWith) && handled.Contains(n))).ToArray();
        Assert.True(lost.Length == 0, "not routed on the guest: " + string.Join(", ", lost));
    }
}
