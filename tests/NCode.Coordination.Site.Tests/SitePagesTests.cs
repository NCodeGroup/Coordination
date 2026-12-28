// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.RegularExpressions;

namespace NCode.Coordination.Site.Tests;

// Checks the site's pages against the primitives and the samples, so it mirrors no single type.
public sealed partial class SitePagesTests
{
    private static readonly string[] SkippedFolders = ["bin", "obj", "TestResults"];

    #region Guides Tests

    [Fact]
    public void Guides_WhenListed_HaveOnePagePerPrimitive()
    {
        var expected = GetPrimitiveNames();

        var actual = GetPageNames("guides");

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Guides_WhenTheLandingPageIsRead_AreEachLinkedFromItsSituations()
    {
        var expected = GetPrimitiveNames();
        var siteFolder = GetSiteFolder();
        var landingPath = Path.Combine(siteFolder, "index.mdx");
        var landing = File.ReadAllText(landingPath);
        var start = landing.IndexOf("<Situations>", StringComparison.Ordinal);
        var end = landing.IndexOf("</Situations>", StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start, "The landing page has no <Situations> block.");
        var situations = landing[start..end];
        var guideLinks = GuideLinkRegex();

        var actual = GetLinkedNames(situations, guideLinks);

        Assert.Equal(expected, actual);
    }

    #endregion

    #region Examples Tests

    [Fact]
    public void Examples_WhenListed_HaveOnePagePerPrimitive()
    {
        var expected = GetPrimitiveNames();

        var actual = GetPageNames("examples");

        Assert.Equal(expected, actual);
    }

    #endregion

    #region Primitives Page Tests

    [Fact]
    public void PrimitivesPage_WhenRead_LinksEachGuideAndExample()
    {
        var expected = GetPrimitiveNames();
        var siteFolder = GetSiteFolder();
        var pagePath = Path.Combine(siteFolder, "start", "primitives.mdx");
        var page = File.ReadAllText(pagePath);

        var guideLinks = GuideLinkRegex();
        var exampleLinks = ExampleLinkRegex();

        var guides = GetLinkedNames(page, guideLinks);
        var examples = GetLinkedNames(page, exampleLinks);

        Assert.Equal(expected, guides);
        Assert.Equal(expected, examples);
    }

    #endregion

    #region Samples Tests

    [Fact]
    public void Samples_WhenDefined_AreEachShownOnAPage()
    {
        var expected = GetDefinedSnippetKeys();
        Assert.NotEmpty(expected);

        var actual = GetShownSnippetKeys();

        Assert.Equal(expected, actual);
    }

    #endregion

    #region Helpers

    [GeneratedRegex(@"\]\(/guides/([a-z-]+)/\)")]
    private static partial Regex GuideLinkRegex();

    [GeneratedRegex(@"\]\(/examples/([a-z-]+)/\)")]
    private static partial Regex ExampleLinkRegex();

    [GeneratedRegex(@"^[ \t]*// begin-snippet: (\S+)[ \t\r]*$", RegexOptions.Multiline)]
    private static partial Regex SnippetDefinitionRegex();

    [GeneratedRegex(@"^```cs snippet=(\S+)[ \t\r]*$", RegexOptions.Multiline)]
    private static partial Regex SnippetUseRegex();

    private static List<string> GetPrimitiveNames()
    {
        var names = Primitives.All.Select(primitive => primitive.Name);
        var sorted = names.Order(StringComparer.Ordinal);
        return sorted.ToList();
    }

    private static List<string> GetPageNames(string folder)
    {
        var siteFolder = GetSiteFolder();
        var path = Path.Combine(siteFolder, folder);
        var files = Directory.GetFiles(path, "*.mdx");
        var names = files.Select(Path.GetFileNameWithoutExtension).OfType<string>();
        var sorted = names.Order(StringComparer.Ordinal);
        return sorted.ToList();
    }

    private static List<string> GetLinkedNames(string text, Regex regex)
    {
        var matches = regex.Matches(text);
        var names = matches.Select(match => match.Groups[1].Value);
        var distinct = names.Distinct(StringComparer.Ordinal);
        var sorted = distinct.Order(StringComparer.Ordinal);
        return sorted.ToList();
    }

    private static List<string> GetDefinedSnippetKeys()
    {
        var root = GetRepositoryRoot();
        var testsFolder = Path.Combine(root, "tests");
        var allFiles = Directory.GetFiles(testsFolder, "*.cs", SearchOption.AllDirectories);
        var files = allFiles.Where(file => !IsInSkippedFolder(testsFolder, file));
        var regex = SnippetDefinitionRegex();
        return CollectSnippetKeys(files, regex);
    }

    private static List<string> GetShownSnippetKeys()
    {
        var siteFolder = GetSiteFolder();
        var files = Directory.GetFiles(siteFolder, "*.mdx", SearchOption.AllDirectories);
        var regex = SnippetUseRegex();
        return CollectSnippetKeys(files, regex);
    }

    private static bool IsInSkippedFolder(string root, string file)
    {
        var relative = Path.GetRelativePath(root, file);
        var parts = relative.Split(Path.DirectorySeparatorChar);
        return parts.Any(part => SkippedFolders.Contains(part, StringComparer.Ordinal));
    }

    private static List<string> CollectSnippetKeys(IEnumerable<string> files, Regex regex)
    {
        var keys = new List<string>();
        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            var matches = regex.Matches(text);
            var fileKeys = matches.Select(match => match.Groups[1].Value);
            keys.AddRange(fileKeys);
        }

        var sorted = keys.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
        return sorted.ToList();
    }

    private static string GetSiteFolder()
    {
        var root = GetRepositoryRoot();
        return Path.Combine(root, "docs", "site");
    }

    private static string GetRepositoryRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null)
        {
            var marker = Path.Combine(folder.FullName, "NCode.Coordination.slnx");
            if (File.Exists(marker))
                return folder.FullName;

            folder = folder.Parent;
        }

        throw new InvalidOperationException(
            "The repository root, which holds NCode.Coordination.slnx, was not found."
        );
    }

    #endregion
}
