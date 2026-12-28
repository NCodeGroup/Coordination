// Copyright © NCode Group
// SPDX-License-Identifier: Apache-2.0

using System.Text.RegularExpressions;
using Xunit.Sdk;

namespace NCode.Coordination.Site.Tests;

// Checks the site's pages against the primitives and the samples, so it mirrors no single type.
public sealed partial class SitePagesTests
{
    private const int MaxSidebarLabelLength = 25;
    private const char LabelCharacter = 'x';
    private const string SampleLabel = "Send the digest once";
    private const string SampleTitle = "Choose a provider";
    private const string SamplePageFile = "docs/site/sample.mdx";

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

    #region Sidebar Labels Tests

    [Fact]
    public void SidebarLabels_WhenSetInTheConfig_AreEachAtMost25Characters()
    {
        var siteFolder = GetSiteFolder();
        var configPath = Path.Combine(siteFolder, "site.config.json");
        var config = File.ReadAllText(configPath);
        var regex = ConfigLabelRegex();
        var matches = regex.Matches(config);
        var labels = matches.Select(match => match.Groups[1].Value).ToList();
        Assert.NotEmpty(labels);

        var tooLong = labels.Where(IsTooLong).ToList();

        Assert.Empty(tooLong);
    }

    [Fact]
    public void SidebarLabels_WhenTakenFromThePages_AreEachAtMost25Characters()
    {
        var siteFolder = GetSiteFolder();
        var files = Directory.GetFiles(siteFolder, "*.mdx", SearchOption.AllDirectories);
        Assert.NotEmpty(files);

        var tooLong = new List<string>();
        foreach (var file in files)
        {
            var page = File.ReadAllText(file);
            var label = GetPageSidebarLabel(file, page);
            if (IsTooLong(label))
                tooLong.Add($"{file}: {label}");
        }

        Assert.Empty(tooLong);
    }

    #endregion

    #region GetPageSidebarLabel Tests

    [Fact]
    public void GetPageSidebarLabel_WhenTheFrontMatterSetsALabel_ReturnsTheLabel()
    {
        const string page =
            $"---\ntitle: Send the daily digest once\nsidebar:\n  label: '{SampleLabel}'\n---\n\nText.\n";

        var label = GetPageSidebarLabel(SamplePageFile, page);

        Assert.Equal(SampleLabel, label);
    }

    [Fact]
    public void GetPageSidebarLabel_WhenTheFrontMatterSetsNoLabel_ReturnsTheTitle()
    {
        const string page = $"---\ntitle: {SampleTitle}\ndescription: Pick one.\n---\n\nText.\n";

        var label = GetPageSidebarLabel(SamplePageFile, page);

        Assert.Equal(SampleTitle, label);
    }

    [Fact]
    public void GetPageSidebarLabel_WhenTheLabelIsDoubleQuoted_ReturnsTheLabel()
    {
        const string page =
            $"---\ntitle: {SampleTitle}\nsidebar:\n  label: \"{SampleLabel}\"\n---\n\nText.\n";

        var label = GetPageSidebarLabel(SamplePageFile, page);

        Assert.Equal(SampleLabel, label);
    }

    [Fact]
    public void GetPageSidebarLabel_WhenAPageWithCrlfLineEndingsSetsALabel_ReturnsTheLabel()
    {
        const string page =
            $"---\r\ntitle: {SampleTitle}\r\nsidebar:\r\n  label: '{SampleLabel}'\r\n---\r\n\r\nText.\r\n";

        var label = GetPageSidebarLabel(SamplePageFile, page);

        Assert.Equal(SampleLabel, label);
    }

    [Fact]
    public void GetPageSidebarLabel_WhenAPageWithCrlfLineEndingsSetsNoLabel_ReturnsTheTitle()
    {
        const string page =
            $"---\r\ntitle: {SampleTitle}\r\ndescription: Pick one.\r\n---\r\n\r\nText.\r\n";

        var label = GetPageSidebarLabel(SamplePageFile, page);

        Assert.Equal(SampleTitle, label);
    }

    [Fact]
    public void GetPageSidebarLabel_WhenSidebarHasAValueOnItsLine_FailsNamingThePage()
    {
        const string page =
            $"---\ntitle: {SampleTitle}\nsidebar: {{ label: '{SampleLabel}' }}\n---\n\nText.\n";

        var exception = Assert.Throws<FalseException>(() =>
            GetPageSidebarLabel(SamplePageFile, page)
        );

        Assert.Contains(SamplePageFile, exception.Message, StringComparison.Ordinal);
    }

    #endregion

    #region IsTooLong Tests

    [Fact]
    public void IsTooLong_WhenTheLabelHasTheMaximumLength_ReturnsFalse()
    {
        var label = new string(LabelCharacter, MaxSidebarLabelLength);

        var isTooLong = IsTooLong(label);

        Assert.False(isTooLong);
    }

    [Fact]
    public void IsTooLong_WhenTheLabelIsOneCharacterLonger_ReturnsTrue()
    {
        var label = new string(LabelCharacter, MaxSidebarLabelLength + 1);

        var isTooLong = IsTooLong(label);

        Assert.True(isTooLong);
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

    [GeneratedRegex(@"""label"":\s*""([^""]*)""")]
    private static partial Regex ConfigLabelRegex();

    [GeneratedRegex(@"\A---\r?\n(.*?)\r?\n---\r?\n", RegexOptions.Singleline)]
    private static partial Regex FrontMatterRegex();

    [GeneratedRegex(@"^title:[ \t]*(.+?)[ \t\r]*$", RegexOptions.Multiline)]
    private static partial Regex TitleRegex();

    [GeneratedRegex(
        @"^sidebar:[ \t\r]*\n(?:[ \t]+.*\n)*?[ \t]+label:[ \t]*(.+?)[ \t\r]*$",
        RegexOptions.Multiline
    )]
    private static partial Regex SidebarLabelRegex();

    [GeneratedRegex(@"^sidebar:[ \t]*[^ \t\r\n#]", RegexOptions.Multiline)]
    private static partial Regex InlineSidebarRegex();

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

    private static string GetPageSidebarLabel(string file, string page)
    {
        var frontMatterRegex = FrontMatterRegex();
        var frontMatterMatch = frontMatterRegex.Match(page);
        Assert.True(frontMatterMatch.Success, $"{file} has no front matter.");
        var frontMatter = frontMatterMatch.Groups[1].Value;

        var inlineRegex = InlineSidebarRegex();
        var inlineMatch = inlineRegex.Match(frontMatter);
        Assert.False(
            inlineMatch.Success,
            $"{file} sets sidebar: on one line, which this test can't read; put label: on a line of its own under it."
        );

        var labelRegex = SidebarLabelRegex();
        var labelMatch = labelRegex.Match(frontMatter);
        if (labelMatch.Success)
            return Unquote(labelMatch.Groups[1].Value);

        var titleRegex = TitleRegex();
        var titleMatch = titleRegex.Match(frontMatter);
        Assert.True(titleMatch.Success, $"{file} has no title.");
        return Unquote(titleMatch.Groups[1].Value);
    }

    private static string Unquote(string value)
    {
        if (value.Length >= 2 && value[0] == '\'' && value[^1] == '\'')
            return value[1..^1].Replace("''", "'", StringComparison.Ordinal);

        if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
            return value[1..^1];

        return value;
    }

    private static bool IsTooLong(string label) => label.Length > MaxSidebarLabelLength;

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
