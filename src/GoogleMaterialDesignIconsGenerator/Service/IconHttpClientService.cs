using System.Globalization;
using System.Text.Json;
using GoogleMaterialDesignIconsGenerator.Model.Google;
using GoogleMaterialDesignIconsGenerator.Utility;

namespace GoogleMaterialDesignIconsGenerator.Service;

public class IconHttpClientService : IDisposable
{
    public const string GoogleFontUrl = "https://fonts.google.com/";
    public const string GoogleMaterialDesignIconsRawUrl = "https://github.com/google/material-design-icons/raw/refs/heads/master/variablefont/";

    private static readonly Uri GoogleMaterialDesignIconsGitRefsUri = new("https://github.com/google/material-design-icons.git/info/refs?service=git-upload-pack");
    private static readonly Uri GoogleMaterialDesignIconsRawBaseUri = new("https://raw.githubusercontent.com/google/material-design-icons/");

    private readonly HttpClient _httpClient;
    private readonly JsonSerializerOptions _jsonSerializerOptions;
    private static readonly (string Family, string CodepointsFileName, string SourceFontFileName, string TargetFontFileName)[] MaterialSymbolsAssets =
    [
        (
            FamilyMap.MaterialSymbolsOutlined,
            "MaterialSymbolsOutlined[FILL,GRAD,opsz,wght].codepoints",
            "MaterialSymbolsOutlined[FILL,GRAD,opsz,wght].woff2",
            "MaterialSymbolsOutlined.woff2"
        ),
        (
            FamilyMap.MaterialSymbolsRounded,
            "MaterialSymbolsRounded[FILL,GRAD,opsz,wght].codepoints",
            "MaterialSymbolsRounded[FILL,GRAD,opsz,wght].woff2",
            "MaterialSymbolsRounded.woff2"
        ),
        (
            FamilyMap.MaterialSymbolsSharp,
            "MaterialSymbolsSharp[FILL,GRAD,opsz,wght].codepoints",
            "MaterialSymbolsSharp[FILL,GRAD,opsz,wght].woff2",
            "MaterialSymbolsSharp.woff2"
        )
    ];

    public IconHttpClientService()
    {
        _httpClient = new HttpClient
        {
            BaseAddress = new Uri(GoogleFontUrl)
        };
        _jsonSerializerOptions = new JsonSerializerOptions
        {
            TypeInfoResolver = IconMetadataJsonSerializerContext.Default
        };
    }

    public async Task<IconsMetadata> ParseIconsAsync()
    {
        var json = await _httpClient.GetStringAsync(new Uri("metadata/icons?incomplete=1&key=material_symbols", UriKind.Relative)).ConfigureAwait(false);
        using var reader = new StringReader(json);
        // Skip the first line as it's illegal
        await reader.ReadLineAsync().ConfigureAwait(false);
        var validJson = await reader.ReadToEndAsync().ConfigureAwait(false);

        var metadata = JsonSerializer.Deserialize<IconsMetadata>(validJson, _jsonSerializerOptions);
        if (metadata is null)
        {
            throw new InvalidOperationException("Response is null");
        }

        return metadata;
    }

    public async Task<string> ResolveMaterialSymbolsCommitAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var payload = await _httpClient.GetStringAsync(GoogleMaterialDesignIconsGitRefsUri, cancellationToken).ConfigureAwait(false);
            return ParseGitRefCommitSha(payload);
        }
        catch (Exception ex) when (ex is HttpRequestException or FormatException)
        {
            throw new InvalidOperationException($"Failed to resolve Material Symbols commit SHA from '{GoogleMaterialDesignIconsGitRefsUri}'.", ex);
        }
    }

    public static string ParseGitRefCommitSha(string refsPayload, string refName = "refs/heads/master")
    {
        ArgumentNullException.ThrowIfNull(refsPayload);
        ArgumentException.ThrowIfNullOrWhiteSpace(refName);

        var span = refsPayload.AsSpan();
        var offset = 0;

        while (offset + 4 <= span.Length)
        {
            var lengthHex = span.Slice(offset, 4);
            if (!int.TryParse(lengthHex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var packetLength))
            {
                throw new FormatException($"Invalid Git pkt-line length header '{lengthHex.ToString()}'.");
            }

            if (packetLength == 0)
            {
                offset += 4;
                continue;
            }

            if (packetLength < 4 || offset + packetLength > span.Length)
            {
                throw new FormatException("Truncated or malformed Git pkt-line payload.");
            }

            var payload = span.Slice(offset + 4, packetLength - 4);
            offset += packetLength;

            var nullIndex = payload.IndexOf('\0');
            if (nullIndex >= 0)
            {
                payload = payload[..nullIndex];
            }

            payload = payload.TrimEnd("\r\n");
            if (payload.StartsWith("#"))
            {
                continue;
            }

            var spaceIndex = payload.IndexOf(' ');
            if (spaceIndex != 40)
            {
                continue;
            }

            var shaSpan = payload[..40];
            var currentRef = payload[(spaceIndex + 1)..];
            if (currentRef.SequenceEqual(refName.AsSpan()) && IsLowerHexSha(shaSpan))
            {
                return shaSpan.ToString();
            }
        }

        throw new InvalidOperationException($"Could not resolve Git ref '{refName}' from upstream repository.");
    }

    public async Task<Dictionary<string, IReadOnlyCollection<Icon>>> FetchMaterialSymbolsIconsAsync(string commitSha, CancellationToken cancellationToken = default)
    {
        ValidateCommitSha(commitSha);

        var groupedIcons = new Dictionary<string, IReadOnlyCollection<Icon>>(MaterialSymbolsAssets.Length, StringComparer.Ordinal);
        foreach (var (family, codepointsFileName, _, _) in MaterialSymbolsAssets)
        {
            var fileUrl = BuildVariableFontUri(commitSha, codepointsFileName);
            try
            {
                var content = await _httpClient.GetStringAsync(fileUrl, cancellationToken).ConfigureAwait(false);
                groupedIcons[family] = CodepointsParser.Parse(content);
            }
            catch (Exception ex) when (ex is HttpRequestException or FormatException)
            {
                throw new InvalidOperationException($"Failed to fetch and parse Material Symbols codepoints '{codepointsFileName}' from '{fileUrl}'.", ex);
            }
        }

        return groupedIcons;
    }

    public async Task DownloadMaterialSymbolsFontsAsync(string destinationFolderPath, CancellationToken cancellationToken = default)
    {
        var commitSha = await ResolveMaterialSymbolsCommitAsync(cancellationToken).ConfigureAwait(false);
        await DownloadMaterialSymbolsFontsAsync(destinationFolderPath, commitSha, cancellationToken).ConfigureAwait(false);
    }

    public async Task DownloadMaterialSymbolsFontsAsync(string destinationFolderPath, string commitSha, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationFolderPath);
        ValidateCommitSha(commitSha);

        try
        {
            Directory.CreateDirectory(destinationFolderPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException($"Failed to prepare destination folder '{destinationFolderPath}' for Material Symbols fonts.", ex);
        }

        foreach (var (_, _, sourceFileName, targetFileName) in MaterialSymbolsAssets)
        {
            var fileUrl = BuildVariableFontUri(commitSha, sourceFileName);
            try
            {
                var fileContent = await _httpClient.GetByteArrayAsync(fileUrl, cancellationToken).ConfigureAwait(false);
                var destinationPath = Path.Combine(destinationFolderPath, targetFileName);
                await File.WriteAllBytesAsync(destinationPath, fileContent, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException)
            {
                throw new InvalidOperationException($"Failed to download and save Material Symbols font '{sourceFileName}' from '{fileUrl}'.", ex);
            }
        }
    }

    private static Uri BuildVariableFontUri(string commitSha, string fileName)
    {
        return new Uri(GoogleMaterialDesignIconsRawBaseUri, $"{commitSha}/variablefont/{Uri.EscapeDataString(fileName)}");
    }

    private static void ValidateCommitSha(string commitSha)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commitSha);

        if (!IsLowerHexSha(commitSha.AsSpan()))
        {
            throw new ArgumentException($"Commit SHA '{commitSha}' must be a 40-character lowercase hexadecimal string.", nameof(commitSha));
        }
    }

    private static bool IsLowerHexSha(ReadOnlySpan<char> value)
    {
        if (value.Length != 40)
        {
            return false;
        }

        foreach (var c in value)
        {
            if (c is not ((>= '0' and <= '9') or (>= 'a' and <= 'f')))
            {
                return false;
            }
        }

        return true;
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
        {
            _httpClient.Dispose();
        }
    }
}
