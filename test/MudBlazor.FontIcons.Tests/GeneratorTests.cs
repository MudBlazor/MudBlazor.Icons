using System.Globalization;
using GoogleMaterialDesignIconsGenerator.Generator;
using GoogleMaterialDesignIconsGenerator.Model.Google;
using GoogleMaterialDesignIconsGenerator.Service;
using GoogleMaterialDesignIconsGenerator.Utility;
using Microsoft.CodeAnalysis;

namespace MudBlazor.FontIcons.Tests;

/// <summary>
/// Guards the Material Symbols generator against malformed upstream responses,
/// non-deterministic output, and C# identifier collisions before anything ships.
/// </summary>
public class GeneratorTests
{
    private const string SampleCommitSha = "10ecc14790612ca8fd164e3f4ffe9c16fc50d5b7";

    [Test]
    public async Task CodepointsParserSortsAndDeduplicatesValidEntries()
    {
        const string content = """

            rocket_launch eb9b
            10k e951
            rocket_launch eb9b
            add_circle   e990

            """;

        var icons = CodepointsParser.Parse(content);

        await Assert.That(icons.Select(i => (i.Name, i.Codepoint)).ToArray()).IsEquivalentTo(
        [
            ("10k", 0xe951),
            ("add_circle", 0xe990),
            ("rocket_launch", 0xeb9b)
        ]);
    }

    [Test]
    [Arguments("")]
    [Arguments("   \n\t\n")]
    [Arguments("<html><body>502 Bad Gateway</body></html>")]
    [Arguments("RocketLaunch eb9b")]
    [Arguments("rocket-launch eb9b")]
    [Arguments("rocket_launch nothex")]
    [Arguments("rocket_launch")]
    public async Task CodepointsParserRejectsMalformedContent(string content)
    {
        await Assert.That(() => CodepointsParser.Parse(content)).Throws<FormatException>();
    }

    [Test]
    public async Task CodepointsParserRejectsConflictingCodepointsForSameName()
    {
        const string content = """
            rocket_launch eb9b
            rocket_launch eb9c
            """;

        await Assert.That(() => CodepointsParser.Parse(content)).Throws<FormatException>();
    }

    [Test]
    public async Task ParseGitRefCommitShaExtractsMasterRefFromSmartHttpPayload()
    {
        var payload = string.Concat(
            PktLine("# service=git-upload-pack\n"),
            "0000",
            PktLine($"{SampleCommitSha} HEAD\0multi_ack symref=HEAD:refs/heads/master\n"),
            PktLine($"{SampleCommitSha} refs/heads/master\n"),
            PktLine("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa refs/tags/v1.0.0\n"),
            "0000");

        var sha = IconHttpClientService.ParseGitRefCommitSha(payload);

        await Assert.That(sha).IsEqualTo(SampleCommitSha);
    }

    [Test]
    public async Task ParseGitRefCommitShaHandlesMasterAsFirstAdvertisedRef()
    {
        var payload = string.Concat(
            PktLine("# service=git-upload-pack\n"),
            "0000",
            PktLine($"{SampleCommitSha} refs/heads/master\0multi_ack thin-pack\n"),
            "0000");

        var sha = IconHttpClientService.ParseGitRefCommitSha(payload);

        await Assert.That(sha).IsEqualTo(SampleCommitSha);
    }

    [Test]
    public async Task ParseGitRefCommitShaThrowsWhenRefIsMissing()
    {
        var payload = string.Concat(
            PktLine("# service=git-upload-pack\n"),
            "0000",
            PktLine($"{SampleCommitSha} refs/heads/main\n"),
            "0000");

        await Assert.That(() => IconHttpClientService.ParseGitRefCommitSha(payload)).Throws<InvalidOperationException>();
    }

    [Test]
    [Arguments("zzzzinvalid")]
    [Arguments("00fftruncated")]
    public async Task ParseGitRefCommitShaRejectsInvalidPktLineFraming(string payload)
    {
        await Assert.That(() => IconHttpClientService.ParseGitRefCommitSha(payload)).Throws<FormatException>();
    }

    [Test]
    public async Task MaterialSymbolsGeneratorOutputIsDeterministicAndEscapesDigits()
    {
        var generator = new MaterialSymbolsGenerator();
        var group = new KeyValuePair<string, IReadOnlyCollection<Icon>>(
            FamilyMap.MaterialSymbolsOutlined,
            [
                new Icon { Name = "10k", Codepoint = 0xe951 },
                new Icon { Name = "rocket_launch", Codepoint = 0xeb9b }
            ]);

        var first = generator.GetCompilationUnitSyntax(group, "Outlined", "material-symbols-outlined").NormalizeWhitespace().ToFullString();
        var second = generator.GetCompilationUnitSyntax(group, "Outlined", "material-symbols-outlined").NormalizeWhitespace().ToFullString();

        await Assert.That(first).IsEqualTo(second);
        await Assert.That(first).Contains("public const string _10K = \"material-symbols-outlined/10k\";");
        await Assert.That(first).Contains("public const string RocketLaunch = \"material-symbols-outlined/rocket_launch\";");
    }

    [Test]
    public async Task MaterialSymbolsGeneratorRejectsDuplicateCSharpIdentifiers()
    {
        var generator = new MaterialSymbolsGenerator();
        var group = new KeyValuePair<string, IReadOnlyCollection<Icon>>(
            FamilyMap.MaterialSymbolsOutlined,
            [
                new Icon { Name = "2d_2", Codepoint = 0xe001 },
                new Icon { Name = "2d2", Codepoint = 0xe002 }
            ]);

        await Assert.That(() => generator.GetCompilationUnitSyntax(group, "Outlined", "material-symbols-outlined"))
            .Throws<InvalidOperationException>();
    }

    private static string PktLine(string payload) =>
        string.Create(CultureInfo.InvariantCulture, $"{payload.Length + 4:x4}{payload}");
}
