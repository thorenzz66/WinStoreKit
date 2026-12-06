using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace WinStoreKit.App;

internal enum StoreSearchSource
{
    Both,
    StoreApi,
    Winget
}

internal sealed record StoreApp(
    string Name,
    string Id,
    string Source,
    string? Description = null,
    Uri? ThumbnailUri = null,
    long? PackageSizeBytes = null,
    string? DetailsWarning = null,
    bool IsFree = false)
{
    public string DescriptionText =>
        string.IsNullOrWhiteSpace(Description) ? "Description unavailable." : Description;

    public string PackageSizeText => PackageSizeBytes is long bytes
        ? $"Package size: {bytes / 1048576d:N1} MB"
        : "Package size unavailable";
}

internal sealed record StorePackageIdentity(string Name, string Publisher, string PackageFamilyName);

internal sealed record StoreProductMetadata(
    StorePackageIdentity PackageIdentity,
    string? ProductTitle,
    string? Description,
    Uri? ThumbnailUri,
    bool IsFree);

internal sealed record PackageManifestIdentity(string Name, string Publisher);

internal sealed record PackageDownload(
    string AppName,
    string AppId,
    string Name,
    Uri Url,
    StorePackageIdentity ExpectedIdentity);

internal sealed record PackageDownloadResult(long BytesRead, bool MatchesStoreIdentity);

internal sealed record PackageProgress(string FileName, long BytesRead, long? TotalBytes);

internal sealed record PackageSetResult(
    string OutputDirectory,
    IReadOnlyList<string> DownloadedFiles,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Warnings,
    long TotalBytes);

internal sealed class DownloadWorkflow
{
    private sealed record OfflineAppMetadata(
        string ProductTitle,
        string ProductId,
        string? Description,
        long PackageSizeBytes,
        string? ThumbnailFile,
        IReadOnlyList<string> Packages);

    private sealed record OfflineCollectionManifest(
        DateTimeOffset CreatedAt,
        long TotalPackageBytes,
        IReadOnlyList<OfflineAppMetadata> Apps);

    private const string StoreHost = "storeedgefd.dsx.mp.microsoft.com";
    private const string StoreCatalogUrl = "https://displaycatalog.mp.microsoft.com/v7.0/products";
    private const string StoreImagesHost = "store-images.s-microsoft.com";
    private const string ResolverUrl = "https://store.rg-adguard.net/api/GetFiles";
    private const long MaximumThumbnailBytes = 10 * 1024 * 1024;
    private static readonly Regex ProductIdPattern = new(@"\b(9[A-Z0-9]{11}|XP[A-Z0-9]{10,12})\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex AnchorPattern = new("<a\\s+href=\"([^\"]+)\"[^>]*>([^<]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex PackagePattern = new(@"\.(appx|msix|appxbundle|msixbundle)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex VersionedNamePattern = new(@"^([^_]+)_(\d+\.\d+\.\d+\.\d+)_", RegexOptions.Compiled);
    private static readonly HttpClient HttpClient = new(new HttpClientHandler { AllowAutoRedirect = true })
    {
        Timeout = TimeSpan.FromMinutes(10)
    };
    private static readonly HttpClient PackageHttpClient = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromMinutes(10)
    };

    public async Task<IReadOnlyList<StoreApp>> SearchAsync(string query, StoreSearchSource source, CancellationToken cancellationToken)
    {
        var productId = ProductIdPattern.Match(query);
        var results = new List<StoreApp>();
        var errors = new List<string>();
        if (productId.Success)
        {
            var id = productId.Groups[1].Value.ToUpperInvariant();
            results.Add(new StoreApp(id, id, "Product ID"));
        }
        else
        {
            if (source is StoreSearchSource.Both or StoreSearchSource.StoreApi)
            {
                try
                {
                    results.AddRange(await SearchStoreApiAsync(query, cancellationToken));
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or JsonException)
                {
                    errors.Add($"Store API: {DescribeException(exception)}");
                }
            }

            if (source is StoreSearchSource.Both or StoreSearchSource.Winget)
            {
                IReadOnlyList<StoreApp> wingetResults = [];
                try
                {
                    wingetResults = await SearchWingetAsync(query, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or TaskCanceledException)
                {
                    errors.Add($"winget: {DescribeException(exception)}");
                }

                if (wingetResults.Count == 0 && results.Count == 0)
                {
                    try
                    {
                        wingetResults = await SearchManifestApiAsync(query, cancellationToken);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or JsonException)
                    {
                        errors.Add($"Store manifest API: {DescribeException(exception)}");
                    }
                }

                results.AddRange(wingetResults);
            }
        }

        var deduplicated = results
            .GroupBy(app => app.Id, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToList();

        if (deduplicated.Count == 0 && errors.Count > 0)
        {
            throw new InvalidOperationException(string.Join(Environment.NewLine, errors));
        }

        using var enrichmentLimit = new SemaphoreSlim(4);
        var enrichedResults = await Task.WhenAll(deduplicated.Select(async app =>
        {
            await enrichmentLimit.WaitAsync(cancellationToken);
            try
            {
                return await EnrichStoreAppAsync(app, cancellationToken);
            }
            finally
            {
                enrichmentLimit.Release();
            }
        }));
        var eligibleResults = enrichedResults.Where(app => app.IsFree).ToArray();
        if (deduplicated.Count > 0 && eligibleResults.Length == 0)
        {
            throw new InvalidOperationException(
                "No eligible results were found. Only free Store apps, including free apps with in-app purchases, can be searched and downloaded; paid apps are excluded.");
        }

        return eligibleResults;
    }

    private static async Task<StoreApp> EnrichStoreAppAsync(StoreApp app, CancellationToken cancellationToken)
    {
        StoreProductMetadata metadata;
        try
        {
            metadata = await GetStoreProductMetadataAsync(app.Id, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (
            exception is HttpRequestException or TaskCanceledException or InvalidOperationException or JsonException)
        {
            return app with { DetailsWarning = $"Store details unavailable: {DescribeException(exception)}" };
        }

        var enrichedApp = app with
        {
            Name = string.IsNullOrWhiteSpace(metadata.ProductTitle) ? app.Name : metadata.ProductTitle,
            Description = metadata.Description,
            ThumbnailUri = metadata.ThumbnailUri,
            IsFree = metadata.IsFree
        };
        if (!metadata.IsFree)
        {
            return enrichedApp;
        }

        var warnings = new List<string>();
        if (string.IsNullOrWhiteSpace(metadata.Description))
        {
            warnings.Add("Description unavailable.");
        }

        if (metadata.ThumbnailUri is null)
        {
            warnings.Add("Thumbnail unavailable.");
        }

        long? packageSizeBytes = null;
        try
        {
            var packages = await ResolvePackagesAsync(app, metadata.PackageIdentity, cancellationToken);
            if (packages.Count == 0)
            {
                warnings.Add("No package links were returned to estimate the size.");
            }
            else
            {
                long totalBytes = 0;
                foreach (var package in packages)
                {
                    using var response = await GetPackageResponseAsync(package.Url, cancellationToken);
                    if (response.Content.Headers.ContentLength is not long packageBytes || packageBytes <= 0)
                    {
                        warnings.Add("Package size is unavailable from the package server.");
                        break;
                    }

                    totalBytes = checked(totalBytes + packageBytes);
                }

                if (warnings.All(warning => !warning.StartsWith("Package size", StringComparison.Ordinal)) &&
                    totalBytes > 0)
                {
                    packageSizeBytes = totalBytes;
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (
            exception is HttpRequestException or TaskCanceledException or InvalidOperationException or InvalidDataException)
        {
            warnings.Add($"Package size unavailable: {DescribeException(exception)}");
        }

        return enrichedApp with
        {
            PackageSizeBytes = packageSizeBytes,
            DetailsWarning = warnings.Count == 0 ? null : string.Join(" ", warnings)
        };
    }

    public async Task<PackageSetResult> CreatePackageSetAsync(
        IReadOnlyCollection<StoreApp> apps,
        string parentDirectory,
        bool includeStoreUpdatePolicy,
        IProgress<PackageProgress> progress,
        CancellationToken cancellationToken)
    {
        var packages = new List<PackageDownload>();
        var errors = new List<string>();
        var verifiedProductIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var appDisplayNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var productMetadataById = new Dictionary<string, StoreProductMetadata>(StringComparer.OrdinalIgnoreCase);
        foreach (var app in apps)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var productMetadata = await GetStoreProductMetadataAsync(app.Id, cancellationToken);
                productMetadataById[app.Id] = productMetadata;
                appDisplayNames[app.Id] = string.IsNullOrWhiteSpace(productMetadata.ProductTitle)
                    ? app.Name
                    : productMetadata.ProductTitle;
                packages.AddRange(await ResolvePackagesAsync(app, productMetadata.PackageIdentity, cancellationToken));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or InvalidOperationException)
            {
                errors.Add($"{app.Name}: {DescribeException(exception)}");
            }
        }

        packages = packages
            .GroupBy(package => $"{package.AppId}|{package.Name}", StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToList();

        if (packages.Count == 0)
        {
            throw new InvalidOperationException(errors.Count == 0
                ? "No usable HTTP .appx/.msix packages were returned for the selected apps."
                : string.Join(Environment.NewLine, errors));
        }

        var outputDirectory = CreateUniqueOutputDirectory(parentDirectory, apps, appDisplayNames);
        Directory.CreateDirectory(outputDirectory);
        var downloadedPackages = new List<PackageDownload>();
        foreach (var package in packages)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var destination = Path.Combine(outputDirectory, package.Name);
                var downloadResult = await DownloadPackageAsync(package, destination, progress, cancellationToken);
                if (downloadResult.MatchesStoreIdentity)
                {
                    verifiedProductIds.Add(package.AppId);
                }

                downloadedPackages.Add(package);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception) when (
                exception is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException or TaskCanceledException)
            {
                errors.Add($"{package.Name}: {DescribeException(exception)}");
            }
        }

        if (downloadedPackages.Count == 0)
        {
            Directory.Delete(outputDirectory);
            throw new InvalidOperationException(string.Join(Environment.NewLine, errors));
        }

        var appsWithoutVerifiedIdentity = apps
            .Where(app => !verifiedProductIds.Contains(app.Id))
            .ToArray();
        if (appsWithoutVerifiedIdentity.Length > 0)
        {
            Directory.Delete(outputDirectory, recursive: true);
            throw new InvalidDataException(
                $"No downloaded package matched the Microsoft Store identity for: {string.Join(", ", appsWithoutVerifiedIdentity.Select(app => app.Name))}.");
        }

        await File.WriteAllLinesAsync(
            Path.Combine(outputDirectory, "packages_included.txt"),
            new[]
            {
                "Generated by WinStoreKit V2",
                $"Created: {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}",
                ""
            }.Concat(downloadedPackages.Select(package =>
                $"[{package.AppName} | {package.AppId}] {package.Name} ({new FileInfo(Path.Combine(outputDirectory, package.Name)).Length / 1048576d:N2} MB)")),
            cancellationToken);

        var packageSetBytes = downloadedPackages
            .Select(package => package.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Sum(name => new FileInfo(Path.Combine(outputDirectory, name)).Length);
        var warnings = new List<string>();
        var appMetadata = await BuildOfflineAppMetadataAsync(
            outputDirectory,
            apps,
            downloadedPackages,
            productMetadataById,
            warnings,
            cancellationToken);
        var installerCreated = errors.Count == 0 && downloadedPackages.Count == packages.Count;
        if (installerCreated)
        {
            await WriteInstallScriptsAsync(
                outputDirectory,
                includeStoreUpdatePolicy,
                cancellationToken);
        }

        await WriteOfflineCollectionFilesAsync(
            outputDirectory,
            appMetadata,
            packageSetBytes,
            installerCreated,
            includeStoreUpdatePolicy,
            cancellationToken);

        return new PackageSetResult(
            outputDirectory,
            downloadedPackages.Select(package => package.Name).ToArray(),
            errors,
            warnings,
            packageSetBytes);
    }

    private static Task<IReadOnlyList<StoreApp>> SearchStoreApiAsync(string query, CancellationToken cancellationToken) =>
        SearchManifestApiAsync(query, cancellationToken);

    private static async Task<IReadOnlyList<StoreApp>> SearchManifestApiAsync(string query, CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Serialize(new
        {
            Query = new { KeyWord = query, MatchType = "Substring" }
        });
        using var request = new HttpRequestMessage(HttpMethod.Post, $"https://{StoreHost}/v9.0/manifestSearch")
        {
            Content = new StringContent(payload, System.Text.Encoding.UTF8, "application/json")
        };
        request.Headers.UserAgent.ParseAdd("winget-cli WindowsPackageManager/1.9.25200");
        request.Headers.TryAddWithoutValidation("Version", "1.0.0");
        using var response = await HttpClient.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        using var document = await JsonDocument.ParseAsync(
            await response.Content.ReadAsStreamAsync(cancellationToken),
            cancellationToken: cancellationToken);
        var results = new List<StoreApp>();
        ReadManifestResults(document.RootElement, results);
        return results;
    }

    private static void ReadManifestResults(JsonElement root, ICollection<StoreApp> results)
    {
        if (!root.TryGetProperty("Data", out var data) || data.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (var item in data.EnumerateArray())
        {
            var id = GetStringProperty(item, "PackageIdentifier");
            var name = GetStringProperty(item, "PackageName");
            if (id is not null && name is not null && ProductIdPattern.IsMatch(id))
            {
                results.Add(new StoreApp(name.Trim(), id.ToUpperInvariant(), "Manifest API"));
            }
        }
    }

    private static string? GetStringProperty(JsonElement element, string propertyName) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(propertyName, out var value) &&
        value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static Uri? CreateStoreImageUri(string? imageUrl)
    {
        if (string.IsNullOrWhiteSpace(imageUrl))
        {
            return null;
        }

        var absoluteUrl = imageUrl.StartsWith("//", StringComparison.Ordinal)
            ? $"https:{imageUrl}"
            : imageUrl;
        return Uri.TryCreate(absoluteUrl, UriKind.Absolute, out var uri) && IsStoreImageUri(uri)
            ? uri
            : null;
    }

    private static bool IsStoreImageUri(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttps &&
        uri.IsDefaultPort &&
        uri.Host.Equals(StoreImagesHost, StringComparison.OrdinalIgnoreCase);

    private static async Task<StoreProductMetadata> GetStoreProductMetadataAsync(
        string productId,
        CancellationToken cancellationToken)
    {
        var url = $"{StoreCatalogUrl}?bigIds={Uri.EscapeDataString(productId)}&market=US&languages=en-us";
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        using var response = await HttpClient.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        using var document = await JsonDocument.ParseAsync(
            await response.Content.ReadAsStreamAsync(cancellationToken),
            cancellationToken: cancellationToken);

        if (document.RootElement.TryGetProperty("Products", out var products) &&
            products.ValueKind == JsonValueKind.Array)
        {
            foreach (var product in products.EnumerateArray())
            {
                if (!string.Equals(GetStringProperty(product, "ProductId"), productId, StringComparison.OrdinalIgnoreCase) ||
                    !product.TryGetProperty("Properties", out var properties))
                {
                    continue;
                }

                var identityName = GetStringProperty(properties, "PackageIdentityName");
                var publisher = GetStringProperty(properties, "PublisherCertificateName");
                var packageFamilyName = GetStringProperty(properties, "PackageFamilyName");
                var isFree = IsFreeStoreProduct(product);
                string? productTitle = null;
                string? productDescription = null;
                string? logoUri = null;
                if (product.TryGetProperty("LocalizedProperties", out var localizedProperties) &&
                    localizedProperties.ValueKind == JsonValueKind.Array)
                {
                    foreach (var localizedProperty in localizedProperties.EnumerateArray())
                    {
                        productTitle ??= GetStringProperty(localizedProperty, "ProductTitle");
                        productDescription ??= GetStringProperty(localizedProperty, "ProductDescription");
                        if (logoUri is null &&
                            localizedProperty.TryGetProperty("Images", out var images) &&
                            images.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var image in images.EnumerateArray())
                            {
                                if (string.Equals(
                                    GetStringProperty(image, "ImagePurpose"),
                                    "Logo",
                                    StringComparison.OrdinalIgnoreCase))
                                {
                                    logoUri = GetStringProperty(image, "Uri");
                                    break;
                                }
                            }
                        }
                    }
                }

                if (!string.IsNullOrWhiteSpace(identityName) &&
                    !string.IsNullOrWhiteSpace(publisher) &&
                    !string.IsNullOrWhiteSpace(packageFamilyName) &&
                    packageFamilyName.StartsWith($"{identityName}_", StringComparison.OrdinalIgnoreCase))
                {
                    return new StoreProductMetadata(
                        new StorePackageIdentity(identityName, publisher, packageFamilyName),
                        string.IsNullOrWhiteSpace(productTitle) ? null : productTitle.Trim(),
                        string.IsNullOrWhiteSpace(productDescription) ? null : productDescription.Trim(),
                        CreateStoreImageUri(logoUri),
                        isFree);
                }
            }
        }

        throw new InvalidOperationException(
            $"Microsoft Store did not provide package identity metadata for product {productId}.");
    }

    private static bool IsFreeStoreProduct(JsonElement product)
    {
        if (!product.TryGetProperty("DisplaySkuAvailabilities", out var skuAvailabilities) ||
            skuAvailabilities.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        foreach (var sku in skuAvailabilities.EnumerateArray())
        {
            if (!sku.TryGetProperty("Availabilities", out var availabilities) ||
                availabilities.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var availability in availabilities.EnumerateArray())
            {
                if (!availability.TryGetProperty("Actions", out var actions) ||
                    actions.ValueKind != JsonValueKind.Array ||
                    !actions.EnumerateArray().Any(action =>
                        action.ValueKind == JsonValueKind.String &&
                        string.Equals(action.GetString(), "Purchase", StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                if (!availability.TryGetProperty("OrderManagementData", out var orderManagement) ||
                    !orderManagement.TryGetProperty("Price", out var price))
                {
                    continue;
                }

                if (price.TryGetProperty("ListPrice", out var listPrice) &&
                    listPrice.ValueKind == JsonValueKind.Number &&
                    listPrice.TryGetDecimal(out var listPriceValue) &&
                    listPriceValue == decimal.Zero)
                {
                    return true;
                }

                if (!price.TryGetProperty("ListPrice", out _) &&
                    price.TryGetProperty("MSRP", out var msrp) &&
                    msrp.ValueKind == JsonValueKind.Number &&
                    msrp.TryGetDecimal(out var msrpValue) &&
                    msrpValue == decimal.Zero)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static async Task<IReadOnlyList<StoreApp>> SearchWingetAsync(string query, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo("winget.exe")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("search");
        startInfo.ArgumentList.Add(query);
        startInfo.ArgumentList.Add("--source");
        startInfo.ArgumentList.Add("msstore");
        startInfo.ArgumentList.Add("--accept-source-agreements");

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException("winget could not be started.");
        }

        var outputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);
        try
        {
            await process.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        var output = await outputTask;
        var error = await errorTask;
        if (process.ExitCode != 0 && string.IsNullOrWhiteSpace(output))
        {
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(error) ? $"winget exited with code {process.ExitCode}." : error.Trim());
        }

        return ProductIdPattern.Matches(output)
            .Select(match =>
            {
                var id = match.Groups[1].Value.ToUpperInvariant();
                var line = output.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None)
                    .FirstOrDefault(candidate => candidate.Contains(id, StringComparison.OrdinalIgnoreCase));
                var name = line?.Split(new[] { id }, StringSplitOptions.None)[0].Trim();
                return string.IsNullOrWhiteSpace(name) ? null : new StoreApp(name, id, "winget");
            })
            .OfType<StoreApp>()
            .ToList();
    }

    private static async Task<IReadOnlyList<PackageDownload>> ResolvePackagesAsync(
        StoreApp app,
        StorePackageIdentity expectedIdentity,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, ResolverUrl)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["type"] = "ProductId",
                ["url"] = app.Id,
                ["ring"] = "Retail",
                ["lang"] = "en-US"
            })
        };
        request.Headers.Referrer = new Uri("https://store.rg-adguard.net/");
        request.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36");
        using var response = await HttpClient.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        var html = await response.Content.ReadAsStringAsync(cancellationToken);
        var candidates = new List<(PackageDownload Package, string BaseName, Version Version)>();
        foreach (Match match in AnchorPattern.Matches(html))
        {
            var link = WebUtility.HtmlDecode(match.Groups[1].Value);
            var name = WebUtility.HtmlDecode(match.Groups[2].Value).Trim();
            if (!PackagePattern.IsMatch(name) ||
                name.Contains("BlockMap", StringComparison.OrdinalIgnoreCase) ||
                Regex.IsMatch(name, @"(arm|x86)", RegexOptions.IgnoreCase))
            {
                continue;
            }

            if (!Uri.TryCreate(link, UriKind.Absolute, out var uri) ||
                uri.Scheme != Uri.UriSchemeHttp ||
                !uri.Host.EndsWith(".mp.microsoft.com", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var versionMatch = VersionedNamePattern.Match(name);
            var packageBase = versionMatch.Success ? versionMatch.Groups[1].Value : name;
            var version = versionMatch.Success && Version.TryParse(versionMatch.Groups[2].Value, out var parsedVersion)
                ? parsedVersion
                : new Version(0, 0, 0, 0);
            candidates.Add((
                new PackageDownload(app.Name, app.Id, Path.GetFileName(name), uri, expectedIdentity),
                packageBase,
                version));
        }

        return candidates
            .GroupBy(item => item.BaseName, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.OrderByDescending(item => item.Version).First().Package)
            .ToList();
    }

    private static async Task<PackageDownloadResult> DownloadPackageAsync(
        PackageDownload package,
        string destination,
        IProgress<PackageProgress> progress,
        CancellationToken cancellationToken)
    {
        var partialPath = destination + ".part";
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            try
            {
                progress.Report(new PackageProgress(package.Name, 0, null));
                using var response = await GetPackageResponseAsync(package.Url, cancellationToken);
                var finalUri = response.RequestMessage?.RequestUri;
                if (finalUri is null || !IsPackageDownloadUri(finalUri))
                {
                    throw new InvalidDataException("The package URL redirected to an untrusted or non-HTTP destination.");
                }

                var totalBytes = response.Content.Headers.ContentLength;
                await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
                long bytesRead = 0;
                await using (var target = new FileStream(partialPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
                {
                    var buffer = new byte[81920];
                    int count;
                    while ((count = await source.ReadAsync(buffer, cancellationToken)) > 0)
                    {
                        await target.WriteAsync(buffer.AsMemory(0, count), cancellationToken);
                        bytesRead += count;
                        progress.Report(new PackageProgress(package.Name, bytesRead, totalBytes));
                    }

                    await target.FlushAsync(cancellationToken);
                }

                var packageIdentity = await Task.Run(
                    () => ValidateAppxPackage(partialPath, cancellationToken),
                    cancellationToken);
                var matchesStoreIdentity = MatchesStorePackageIdentity(packageIdentity, package.ExpectedIdentity);
                File.Move(partialPath, destination, overwrite: true);
                return new PackageDownloadResult(bytesRead, matchesStoreIdentity);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                if (File.Exists(partialPath))
                {
                    File.Delete(partialPath);
                }

                throw;
            }
            catch (HttpRequestException exception) when (
                exception.HttpRequestError == HttpRequestError.SecureConnectionError ||
                exception.GetBaseException() is AuthenticationException)
            {
                if (File.Exists(partialPath))
                {
                    File.Delete(partialPath);
                }

                throw new HttpRequestException(
                    $"TLS connection failed for {package.Url.Host}: {DescribeException(exception)}");
            }
            catch (InvalidDataException)
            {
                if (File.Exists(partialPath))
                {
                    File.Delete(partialPath);
                }

                throw;
            }
            catch (Exception exception) when (
                attempt < 3 &&
                exception is (HttpRequestException or IOException or TaskCanceledException))
            {
                if (File.Exists(partialPath))
                {
                    File.Delete(partialPath);
                }

                await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
            }
            catch
            {
                if (File.Exists(partialPath))
                {
                    File.Delete(partialPath);
                }

                throw;
            }
        }

        throw new InvalidOperationException($"Could not download {package.Name}.");
    }

    private static async Task<HttpResponseMessage> GetPackageResponseAsync(
        Uri packageUri,
        CancellationToken cancellationToken)
    {
        const int maximumRedirects = 5;
        if (!IsPackageDownloadUri(packageUri))
        {
            throw new InvalidDataException("The package URL must use HTTP and a Microsoft CDN host.");
        }

        var currentUri = packageUri;
        for (var redirectCount = 0; redirectCount <= maximumRedirects; redirectCount++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, currentUri);
            var response = await PackageHttpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            var statusCode = (int)response.StatusCode;
            if (statusCode is >= 300 and < 400)
            {
                var location = response.Headers.Location;
                response.Dispose();
                if (redirectCount == maximumRedirects || location is null)
                {
                    throw new InvalidDataException("The package URL returned an invalid or excessive redirect.");
                }

                currentUri = location.IsAbsoluteUri ? location : new Uri(currentUri, location);
                if (!IsPackageDownloadUri(currentUri))
                {
                    throw new InvalidDataException("The package URL redirected to an untrusted or non-HTTP destination.");
                }

                continue;
            }

            if (!response.IsSuccessStatusCode)
            {
                var responseStatus = response.StatusCode;
                response.Dispose();
                throw new HttpRequestException(
                    $"Package download returned HTTP status {(int)responseStatus}.",
                    null,
                    responseStatus);
            }

            return response;
        }

        throw new InvalidOperationException("The package URL redirect limit was exceeded.");
    }

    private static PackageManifestIdentity ValidateAppxPackage(string packagePath, CancellationToken cancellationToken)
    {
        var validationDirectory = Path.Combine(Path.GetTempPath(), $"WinStoreKitSignature_{Guid.NewGuid():N}");
        Directory.CreateDirectory(validationDirectory);
        var blockMapPath = Path.Combine(validationDirectory, "AppxBlockMap.xml");
        var signaturePath = Path.Combine(validationDirectory, "AppxSignature.p7x");

        try
        {
            using var archive = ZipFile.OpenRead(packagePath);
            var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in archive.Entries)
            {
                if (!entry.FullName.EndsWith('/') && !entries.TryAdd(entry.FullName, entry))
                {
                    throw new InvalidDataException($"Package contains a duplicate entry: {entry.FullName}");
                }
            }

            var packageEntries = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in entries.Values)
            {
                var name = NormalizePackageEntryName(entry.FullName);
                if (!packageEntries.TryAdd(name, entry))
                {
                    throw new InvalidDataException($"Package contains an ambiguous escaped entry: {name}");
                }
            }

            if (!entries.TryGetValue("AppxBlockMap.xml", out var blockMapEntry) ||
                !entries.TryGetValue("AppxSignature.p7x", out var signatureEntry))
            {
                throw new InvalidDataException("Package is missing its signed block map or signature.");
            }

            CopySignatureFootprint(blockMapEntry, blockMapPath, cancellationToken);
            CopySignatureFootprint(signatureEntry, signaturePath, cancellationToken);
            ValidateSignedBlockMap(blockMapPath, signaturePath);
            var embeddedPackages = ReadEmbeddedPackages(packageEntries, cancellationToken);
            ValidatePackagePayloads(archive, packageEntries, embeddedPackages.Keys, blockMapPath, cancellationToken);
            var packageIdentity = ReadPackageManifestIdentity(packageEntries, cancellationToken);
            foreach (var (name, entry) in embeddedPackages)
            {
                var nestedPath = Path.Combine(validationDirectory, $"Nested_{Guid.NewGuid():N}{Path.GetExtension(name)}");
                try
                {
                    using (var source = entry.Open())
                    using (var target = new FileStream(nestedPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        source.CopyTo(target);
                    }

                    var nestedIdentity = ValidateAppxPackage(nestedPath, cancellationToken);
                    if (!nestedIdentity.Name.Equals(packageIdentity.Name, StringComparison.OrdinalIgnoreCase) ||
                        !nestedIdentity.Publisher.Equals(packageIdentity.Publisher, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidDataException("A bundle payload has a different package identity from its bundle.");
                    }
                }
                finally
                {
                    if (File.Exists(nestedPath))
                    {
                        File.Delete(nestedPath);
                    }
                }
            }

            return packageIdentity;
        }
        catch (COMException exception)
        {
            throw new InvalidDataException($"Windows rejected the package signature: {exception.Message}", exception);
        }
        catch (XmlException exception)
        {
            throw new InvalidDataException($"Package block map is invalid: {exception.Message}", exception);
        }
        finally
        {
            if (File.Exists(blockMapPath))
            {
                File.Delete(blockMapPath);
            }

            if (File.Exists(signaturePath))
            {
                File.Delete(signaturePath);
            }

            Directory.Delete(validationDirectory);
        }
    }

    private static PackageManifestIdentity ReadPackageManifestIdentity(
        IReadOnlyDictionary<string, ZipArchiveEntry> entries,
        CancellationToken cancellationToken)
    {
        var manifestEntry =
            entries.TryGetValue("AppxMetadata/AppxBundleManifest.xml", out var bundleManifest)
                ? bundleManifest
                : entries.TryGetValue("AppxManifest.xml", out var packageManifest)
                    ? packageManifest
                    : throw new InvalidDataException("Package is missing its identity manifest.");

        cancellationToken.ThrowIfCancellationRequested();
        using var stream = manifestEntry.Open();
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null
        });
        var manifest = XDocument.Load(reader);
        var identity = manifest.Root?.Elements().FirstOrDefault(element => element.Name.LocalName == "Identity");
        var name = identity?.Attribute("Name")?.Value;
        var publisher = identity?.Attribute("Publisher")?.Value;
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(publisher))
        {
            throw new InvalidDataException("Package identity manifest is invalid.");
        }

        return new PackageManifestIdentity(name, publisher);
    }

    private static string NormalizePackageEntryName(string name) =>
        Uri.UnescapeDataString(name.Replace('\\', '/'));

    private static Dictionary<string, ZipArchiveEntry> ReadEmbeddedPackages(
        IReadOnlyDictionary<string, ZipArchiveEntry> entries,
        CancellationToken cancellationToken)
    {
        var embeddedPackages = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        if (!entries.TryGetValue("AppxMetadata/AppxBundleManifest.xml", out var bundleManifest))
        {
            return embeddedPackages;
        }

        cancellationToken.ThrowIfCancellationRequested();
        using var stream = bundleManifest.Open();
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null
        });
        var manifest = XDocument.Load(reader);
        foreach (var package in manifest.Descendants().Where(element => element.Name.LocalName == "Package"))
        {
            var fileName = package.Attribute("FileName")?.Value;
            var name = string.IsNullOrWhiteSpace(fileName) ? null : NormalizePackageEntryName(fileName);
            if (name is null ||
                (!name.EndsWith(".appx", StringComparison.OrdinalIgnoreCase) &&
                 !name.EndsWith(".msix", StringComparison.OrdinalIgnoreCase)) ||
                !entries.TryGetValue(name, out var entry) ||
                !embeddedPackages.TryAdd(name, entry))
            {
                throw new InvalidDataException($"Bundle manifest contains an invalid or duplicate package entry: {fileName}");
            }
        }

        if (embeddedPackages.Count == 0)
        {
            throw new InvalidDataException("Bundle manifest does not reference any package payloads.");
        }

        return embeddedPackages;
    }

    private static bool MatchesStorePackageIdentity(
        PackageManifestIdentity packageIdentity,
        StorePackageIdentity expectedIdentity)
    {
        if (!packageIdentity.Name.Equals(expectedIdentity.Name, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!packageIdentity.Publisher.Equals(expectedIdentity.Publisher, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Package publisher does not match the selected Microsoft Store product.");
        }

        return true;
    }

    private static void CopySignatureFootprint(
        ZipArchiveEntry entry,
        string destination,
        CancellationToken cancellationToken)
    {
        const long maximumFootprintSize = 64 * 1024 * 1024;
        if (entry.Length > maximumFootprintSize)
        {
            throw new InvalidDataException($"Package signature data is unexpectedly large: {entry.FullName}");
        }

        cancellationToken.ThrowIfCancellationRequested();
        using var source = entry.Open();
        using var target = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        source.CopyTo(target);
    }

    private static void ValidateSignedBlockMap(string blockMapPath, string signaturePath)
    {
        var factory = (IAppxFactoryNative)new AppxFactoryNative();
        IStream? blockMapStream = null;
        object? validatedBlockMap = null;
        try
        {
            SHCreateStreamOnFileEx(blockMapPath, 0, 0, false, null, out blockMapStream);
            validatedBlockMap = factory.CreateValidatedBlockMapReader(blockMapStream, signaturePath);
        }
        finally
        {
            if (validatedBlockMap is not null && Marshal.IsComObject(validatedBlockMap))
            {
                Marshal.ReleaseComObject(validatedBlockMap);
            }

            if (blockMapStream is not null && Marshal.IsComObject(blockMapStream))
            {
                Marshal.ReleaseComObject(blockMapStream);
            }

            if (Marshal.IsComObject(factory))
            {
                Marshal.ReleaseComObject(factory);
            }
        }
    }

    private static void ValidatePackagePayloads(
        ZipArchive archive,
        IReadOnlyDictionary<string, ZipArchiveEntry> entries,
        IEnumerable<string> embeddedPackageNames,
        string blockMapPath,
        CancellationToken cancellationToken)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
        using var xmlReader = XmlReader.Create(blockMapPath, settings);
        var blockMap = XDocument.Load(xmlReader);
        XNamespace blockMapNamespace = "http://schemas.microsoft.com/appx/2010/blockmap";
        var root = blockMap.Root;
        if (root?.Name != blockMapNamespace + "BlockMap")
        {
            throw new InvalidDataException("Package block map has an invalid root.");
        }

        const int blockSize = 64 * 1024;
        var hashMethod = root.Attribute("HashMethod")?.Value;
        var hashAlgorithm = hashMethod switch
        {
            "http://www.w3.org/2001/04/xmlenc#sha256" => HashAlgorithmName.SHA256,
            "http://www.w3.org/2001/04/xmldsig-more#sha384" => HashAlgorithmName.SHA384,
            "http://www.w3.org/2001/04/xmlenc#sha512" => HashAlgorithmName.SHA512,
            _ => throw new InvalidDataException($"Unsupported package block-map hash method: {hashMethod}")
        };

        var mappedEntries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var embeddedPackages = embeddedPackageNames
            .Select(NormalizePackageEntryName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        using var hasher = IncrementalHash.CreateHash(hashAlgorithm);
        var buffer = new byte[blockSize];
        foreach (var file in root.Elements(blockMapNamespace + "File"))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var name = file.Attribute("Name")?.Value;
            var entryName = name is null ? null : NormalizePackageEntryName(name);
            if (string.IsNullOrWhiteSpace(name) ||
                !long.TryParse(file.Attribute("Size")?.Value, out var expectedSize) ||
                expectedSize < 0 ||
                entryName is null ||
                !entries.TryGetValue(entryName, out var entry) ||
                !mappedEntries.Add(entryName))
            {
                throw new InvalidDataException($"Package block map contains an invalid or duplicate file entry: {name}");
            }

            if (entry.Length != expectedSize)
            {
                throw new InvalidDataException($"Package file size does not match its signed block map: {name}");
            }

            var blocks = file.Elements(blockMapNamespace + "Block").ToArray();
            using var stream = entry.Open();
            long totalBytesRead = 0;
            foreach (var block in blocks)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var bytesToRead = (int)Math.Min(blockSize, expectedSize - totalBytesRead);
                if (bytesToRead <= 0 ||
                    !TryReadExactly(stream, buffer, bytesToRead))
                {
                    throw new InvalidDataException($"Package file blocks do not match the signed block map: {name}");
                }

                var expectedHashText = block.Attribute("Hash")?.Value;
                if (string.IsNullOrWhiteSpace(expectedHashText))
                {
                    throw new InvalidDataException($"Package block map has a missing hash for: {name}");
                }

                byte[] expectedHash;
                try
                {
                    expectedHash = Convert.FromBase64String(expectedHashText);
                }
                catch (FormatException exception)
                {
                    throw new InvalidDataException($"Package block map has an invalid hash for: {name}", exception);
                }

                hasher.AppendData(buffer, 0, bytesToRead);
                var actualHash = hasher.GetHashAndReset();
                if (!CryptographicOperations.FixedTimeEquals(actualHash, expectedHash))
                {
                    throw new InvalidDataException($"Package file content does not match its signed block map: {name}");
                }

                totalBytesRead += bytesToRead;
            }

            if (totalBytesRead != expectedSize || stream.ReadByte() != -1)
            {
                throw new InvalidDataException($"Package file blocks do not cover the signed file size: {name}");
            }
        }

        foreach (var entry in archive.Entries)
        {
            var entryName = NormalizePackageEntryName(entry.FullName);
            if (entry.FullName.EndsWith('/') ||
                entryName.Equals("[Content_Types].xml", StringComparison.OrdinalIgnoreCase) ||
                entryName.Equals("AppxBlockMap.xml", StringComparison.OrdinalIgnoreCase) ||
                entryName.Equals("AppxSignature.p7x", StringComparison.OrdinalIgnoreCase) ||
                entryName.Equals("AppxMetadata/CodeIntegrity.cat", StringComparison.OrdinalIgnoreCase) ||
                embeddedPackages.Contains(entryName))
            {
                continue;
            }

            if (!mappedEntries.Contains(entryName))
            {
                throw new InvalidDataException($"Package contains a file not covered by its signed block map: {entry.FullName}");
            }
        }
    }

    private static bool TryReadExactly(Stream stream, byte[] buffer, int byteCount)
    {
        var totalBytesRead = 0;
        while (totalBytesRead < byteCount)
        {
            var count = stream.Read(buffer, totalBytesRead, byteCount - totalBytesRead);
            if (count == 0)
            {
                return false;
            }

            totalBytesRead += count;
        }

        return true;
    }

    private static bool IsPackageDownloadUri(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttp &&
        uri.IsDefaultPort &&
        uri.Host.EndsWith(".mp.microsoft.com", StringComparison.OrdinalIgnoreCase);

    private static string DescribeException(Exception exception)
    {
        var rootException = exception.GetBaseException();
        return ReferenceEquals(exception, rootException)
            ? exception.Message
            : $"{exception.Message} ({rootException.Message})";
    }

    private static async Task<IReadOnlyList<OfflineAppMetadata>> BuildOfflineAppMetadataAsync(
        string outputDirectory,
        IReadOnlyCollection<StoreApp> apps,
        IReadOnlyCollection<PackageDownload> downloadedPackages,
        IReadOnlyDictionary<string, StoreProductMetadata> productMetadataById,
        ICollection<string> warnings,
        CancellationToken cancellationToken)
    {
        var appMetadata = new List<OfflineAppMetadata>(apps.Count);
        foreach (var app in apps)
        {
            cancellationToken.ThrowIfCancellationRequested();
            productMetadataById.TryGetValue(app.Id, out var storeMetadata);
            var title = string.IsNullOrWhiteSpace(storeMetadata?.ProductTitle)
                ? app.Name
                : storeMetadata.ProductTitle;
            var appPackages = downloadedPackages
                .Where(package => package.AppId.Equals(app.Id, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            if (appPackages.Length == 0)
            {
                continue;
            }

            var packageNames = appPackages.Select(package => package.Name).ToArray();
            var packageSizeBytes = packageNames.Sum(name =>
                new FileInfo(Path.Combine(outputDirectory, name)).Length);
            string? thumbnailFile = null;
            if (storeMetadata?.ThumbnailUri is null)
            {
                warnings.Add($"{title}: Microsoft Store did not provide a usable logo thumbnail.");
            }
            else
            {
                try
                {
                    thumbnailFile = await DownloadStoreThumbnailAsync(
                        storeMetadata.ThumbnailUri,
                        app.Id,
                        outputDirectory,
                        cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception) when (
                    exception is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException or TaskCanceledException)
                {
                    warnings.Add($"{title}: Could not save the Store logo thumbnail: {DescribeException(exception)}");
                }
            }

            if (string.IsNullOrWhiteSpace(storeMetadata?.Description))
            {
                warnings.Add($"{title}: Microsoft Store did not provide a description.");
            }

            appMetadata.Add(new OfflineAppMetadata(
                title,
                app.Id,
                storeMetadata?.Description,
                packageSizeBytes,
                thumbnailFile,
                packageNames));
        }

        return appMetadata;
    }

    private static async Task<string> DownloadStoreThumbnailAsync(
        Uri thumbnailUri,
        string productId,
        string outputDirectory,
        CancellationToken cancellationToken)
    {
        if (!IsStoreImageUri(thumbnailUri))
        {
            throw new InvalidDataException("The Store logo URL is not on the Microsoft image host.");
        }

        using var response = await HttpClient.GetAsync(
            thumbnailUri,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        response.EnsureSuccessStatusCode();
        if (response.RequestMessage?.RequestUri is not { } finalUri || !IsStoreImageUri(finalUri))
        {
            throw new InvalidDataException("The Store logo redirected outside the Microsoft image host.");
        }

        var mediaType = response.Content.Headers.ContentType?.MediaType?.ToLowerInvariant();
        var extension = mediaType switch
        {
            "image/png" => ".png",
            "image/jpeg" => ".jpg",
            "image/webp" => ".webp",
            "image/gif" => ".gif",
            "image/avif" => ".avif",
            _ => throw new InvalidDataException($"Unsupported Store logo content type: {mediaType ?? "unknown"}.")
        };
        if (response.Content.Headers.ContentLength is > MaximumThumbnailBytes)
        {
            throw new InvalidDataException("The Store logo exceeds the 10 MB limit.");
        }

        var imageBytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        if (imageBytes.Length > MaximumThumbnailBytes)
        {
            throw new InvalidDataException("The Store logo exceeds the 10 MB limit.");
        }

        var fileName = $"thumbnail_{productId}{extension}";
        await File.WriteAllBytesAsync(Path.Combine(outputDirectory, fileName), imageBytes, cancellationToken);
        return fileName;
    }

    private static async Task WriteOfflineCollectionFilesAsync(
        string outputDirectory,
        IReadOnlyList<OfflineAppMetadata> apps,
        long totalPackageBytes,
        bool installerCreated,
        bool includeStoreUpdatePolicy,
        CancellationToken cancellationToken)
    {
        var manifest = new OfflineCollectionManifest(
            DateTimeOffset.Now,
            totalPackageBytes,
            apps);
        var json = JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true });
        await File.WriteAllTextAsync(
            Path.Combine(outputDirectory, "offline_collection.json"),
            json,
            cancellationToken);

        var collectionTitle = string.Join(" + ", apps.Select(app => app.ProductTitle));
        var appCards = string.Join(
            Environment.NewLine,
            apps.Select(app =>
            {
                var imageMarkup = app.ThumbnailFile is null
                    ? string.Empty
                    : $$"""<img class="thumbnail" src="{{WebUtility.HtmlEncode(app.ThumbnailFile)}}" alt="{{WebUtility.HtmlEncode(app.ProductTitle)}} logo">""";
                var description = string.IsNullOrWhiteSpace(app.Description)
                    ? "<p class=\"muted\">No Store description is available.</p>"
                    : $"<p class=\"description\">{WebUtility.HtmlEncode(app.Description)}</p>";
                var packageList = string.Join(
                    string.Empty,
                    app.Packages.Select(package => $"<li>{WebUtility.HtmlEncode(package)}</li>"));
                return $$"""
                    <section class="app">
                      {{imageMarkup}}
                      <div>
                        <h2>{{WebUtility.HtmlEncode(app.ProductTitle)}}</h2>
                        <p class="muted">Store product {{WebUtility.HtmlEncode(app.ProductId)}} · {{FormatPackageSize(app.PackageSizeBytes)}}</p>
                        {{description}}
                        <details>
                          <summary>Included packages</summary>
                          <ul>{{packageList}}</ul>
                        </details>
                      </div>
                    </section>
                    """;
            }));
        const string perUserInstallMessage = "<p>Run install.bat to install for the current Windows user without administrator rights. The Microsoft Store app is not required; Windows AppX deployment support must be available.</p>";
        const string allUsersInstallMessage = "<p>Run install_all_users.bat for administrator-approved provisioning. Windows provisions the package for the approving account and new user profiles; other existing profiles may need the per-user installer. This option requires Windows AppX provisioning support and may be restricted by licensing or device policy.</p>";
        var storeUpdateMessage = installerCreated && includeStoreUpdatePolicy
            ? "<p><strong>Optional Store Update Control:</strong> The installers will ask whether to disable automatic updates for all Microsoft Store apps. This does not affect Windows Update or Windows security updates. The choice is optional and requires administrator approval.</p>"
            : string.Empty;
        var installerMessage = installerCreated
            ? perUserInstallMessage + allUsersInstallMessage
            : "<p>The package set is incomplete, so installer scripts were not generated.</p>";
        var html = $$"""
            <!doctype html>
            <html lang="en">
            <head>
              <meta charset="utf-8">
              <meta name="viewport" content="width=device-width, initial-scale=1">
              <title>{{WebUtility.HtmlEncode(collectionTitle)}} — Offline Collection</title>
              <style>
                body { margin: 0; background: #f3f6fa; color: #20242a; font: 15px "Segoe UI", sans-serif; }
                main { max-width: 860px; margin: 32px auto; padding: 28px; background: #fff; border-radius: 16px; box-shadow: 0 8px 32px #162b4514; }
                header { color: #246ac3; font-weight: 700; }
                h1 { margin: 28px 0 8px; font-size: 28px; }
                h2 { margin: 0 0 6px; font-size: 20px; }
                .summary, .muted { color: #66717f; }
                .summary { margin: 0 0 12px; }
                .app { display: grid; grid-template-columns: 96px 1fr; gap: 20px; padding: 24px 0; border-top: 1px solid #e5e9ef; }
                .thumbnail { width: 88px; height: 88px; object-fit: contain; border-radius: 12px; }
                .description { white-space: pre-wrap; line-height: 1.55; }
                details { margin-top: 12px; color: #46505c; }
                li { margin: 4px 0; overflow-wrap: anywhere; }
                @media (max-width: 600px) { main { margin: 12px; padding: 20px; } .app { grid-template-columns: 64px 1fr; gap: 14px; } .thumbnail { width: 60px; height: 60px; } }
              </style>
            </head>
            <body>
              <main>
                <header>WinStoreKit Offline Collection</header>
                <h1>{{WebUtility.HtmlEncode(collectionTitle)}}</h1>
                <p class="summary">Total package size: <strong>{{FormatPackageSize(totalPackageBytes)}}</strong> · {{apps.Count}} app(s)</p>
                {{installerMessage}}
                {{storeUpdateMessage}}
                {{appCards}}
              </main>
            </body>
            </html>
            """;
        await File.WriteAllTextAsync(
            Path.Combine(outputDirectory, "collection.html"),
            html,
            cancellationToken);
    }

    private static string FormatPackageSize(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB"];
        var size = (double)bytes;
        var unit = 0;
        while (size >= 1024 && unit < units.Length - 1)
        {
            size /= 1024;
            unit++;
        }

        return $"{size:N1} {units[unit]}";
    }

    private static string CreateUniqueOutputDirectory(
        string parentDirectory,
        IReadOnlyCollection<StoreApp> apps,
        IReadOnlyDictionary<string, string> appDisplayNames)
    {
        var safeLabel = string.Join(
            "_",
            apps.Select(app => appDisplayNames.TryGetValue(app.Id, out var displayName) ? displayName : app.Name)
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Select(name => string.Concat(name.Select(character =>
                    Path.GetInvalidFileNameChars().Contains(character) || char.IsControl(character) ? '_' : character))
                    .Trim()
                    .TrimEnd('.'))
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.OrdinalIgnoreCase));
        if (string.IsNullOrWhiteSpace(safeLabel))
        {
            safeLabel = "Apps";
        }

        if (safeLabel.Length > 120)
        {
            safeLabel = safeLabel[..120].TrimEnd(' ', '.', '_');
        }

        if (string.IsNullOrWhiteSpace(safeLabel))
        {
            safeLabel = "Apps";
        }

        var basePath = Path.Combine(parentDirectory, $"Offline_{safeLabel}_{DateTime.Now:yyyyMMdd_HHmmss}");
        var path = basePath;
        var suffix = 1;
        while (Directory.Exists(path) || File.Exists(path))
        {
            path = $"{basePath}_{suffix++}";
        }

        return path;
    }

    private static async Task WriteInstallScriptsAsync(
        string outputDirectory,
        bool includeStoreUpdatePolicy,
        CancellationToken cancellationToken)
    {
        var script = """
            $ErrorActionPreference = 'Stop'
            if (-not (Get-Command Add-AppxPackage -ErrorAction SilentlyContinue)) {
                throw 'This Windows installation does not include AppX deployment support. Microsoft Store is not required, but Windows AppX deployment components must be available.'
            }
            $packages = Get-ChildItem -LiteralPath $PSScriptRoot -Recurse -File |
                Where-Object { $_.Extension -in '.appx', '.msix', '.appxbundle', '.msixbundle' }
            $dependencies = $packages | Where-Object { $_.Name -match '(VCLibs|AppRuntime|UI.Xaml|NET.Native)' }
            $applications = $packages | Where-Object { $_.Name -notmatch '(VCLibs|AppRuntime|UI.Xaml|NET.Native)' }
            if (-not $applications) {
                throw 'No application packages were found in this offline collection.'
            }
            function Test-DependencyAlreadyInstalled {
                param([System.IO.FileInfo]$Package)
                $identity = $Package.BaseName -split '_'
                if ($identity.Count -lt 5 -or $identity[1] -notmatch '^\d+\.\d+\.\d+\.\d+$') {
                    throw "Unable to read package identity from '$($Package.Name)'."
                }
                $requiredVersion = [version]$identity[1]
                $requiredArchitecture = $identity[2]
                $requiredPublisherId = $identity[-1]
                $installedPackages = Get-AppxPackage -Name $identity[0] -ErrorAction SilentlyContinue
                foreach ($installedPackage in $installedPackages) {
                    $installedArchitecture = $installedPackage.Architecture.ToString()
                    $sameArchitecture = $installedArchitecture -ieq $requiredArchitecture -or
                        $installedArchitecture -ieq 'Neutral'
                    if ($installedPackage.PublisherId -eq $requiredPublisherId -and
                        $installedPackage.Version -ge $requiredVersion -and
                        $sameArchitecture) {
                        return $true
                    }
                }
                return $false
            }
            foreach ($dependency in $dependencies) {
                if (Test-DependencyAlreadyInstalled -Package $dependency) {
                    Write-Host "Skipping already-installed dependency $($dependency.Name)."
                    continue
                }
                Add-AppxPackage -Path $dependency.FullName -ErrorAction Stop
            }
            foreach ($application in $applications) {
                Add-AppxPackage -Path $application.FullName -ErrorAction Stop
            }
            Write-Host 'Installation completed for the current Windows user.'
            """;
        const string storeUpdatePolicyScript = """
            param([switch]$ApplyConfirmed)

            function Get-RegistryValueOrNull([string]$Path, [string]$Name) {
                if (-not (Test-Path -LiteralPath $Path)) { return $null }
                $key = Get-Item -LiteralPath $Path
                if ($key.GetValueNames() -contains $Name) { return $key.GetValue($Name) }
                return $null
            }

            $ErrorActionPreference = 'Stop'
            $PolicyPath = 'HKLM:\SOFTWARE\Policies\Microsoft\WindowsStore'
            $BackupPath = 'HKLM:\SOFTWARE\WinStoreKit\StoreUpdateControl'

            if (-not $ApplyConfirmed) {
                Write-Host ''
                Write-Host 'Optional Store Update Control'
                Write-Host 'This affects automatic updates for ALL Microsoft Store apps.'
                Write-Host 'It does not disable Windows Update or Windows security updates.'
                $answer = Read-Host 'Disable automatic Store app updates? (Y/N)'
                if ($answer -notmatch '^(Y|YES)$') {
                    Write-Host 'Store update policy left unchanged.'
                    exit 0
                }
            }

            $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
            $principal = [Security.Principal.WindowsPrincipal]::new($identity)

            if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
                $argumentLine = '-NoProfile -ExecutionPolicy Bypass -File "{0}" -ApplyConfirmed' -f $PSCommandPath
                try {
                    $process = Start-Process -FilePath 'powershell.exe' -Verb RunAs -Wait -PassThru -ArgumentList $argumentLine
                }
                catch {
                    if ($_.Exception.NativeErrorCode -eq 1223) {
                        Write-Warning 'Administrator approval was cancelled. No policy change was made.'
                        exit 0
                    }
                    throw
                }
                if ($process.ExitCode -ne 0) {
                    throw "Elevated policy operation failed with exit code $($process.ExitCode)."
                }
                exit 0
            }

            if (Test-Path $BackupPath) {
                $current = Get-RegistryValueOrNull -Path $PolicyPath -Name AutoDownload
                if ($current -eq 2) {
                    Write-Host 'Automatic Store app updates are already disabled by WinStoreKit.'
                    exit 0
                }
                throw 'A WinStoreKit backup already exists, but the current policy differs. No changes were made.'
            }

            $existing = Get-RegistryValueOrNull -Path $PolicyPath -Name AutoDownload
            if ($null -ne $existing) {
                throw "An existing Store update policy was found (value: $existing). WinStoreKit will not overwrite it."
            }

            $keyExisted = Test-Path $PolicyPath
            New-Item -Path $BackupPath -Force | Out-Null
            try {
                New-ItemProperty -Path $BackupPath -Name BackupVersion -PropertyType DWord -Value 1 -Force | Out-Null
                New-ItemProperty -Path $BackupPath -Name PolicyKeyExisted -PropertyType DWord -Value ([int]$keyExisted) -Force | Out-Null
                New-ItemProperty -Path $BackupPath -Name OriginalValueExisted -PropertyType DWord -Value 0 -Force | Out-Null
                New-ItemProperty -Path $BackupPath -Name AppliedValue -PropertyType DWord -Value 2 -Force | Out-Null
                New-Item -Path $PolicyPath -Force | Out-Null
                New-ItemProperty -Path $PolicyPath -Name AutoDownload -PropertyType DWord -Value 2 -Force | Out-Null
            }
            catch {
                Remove-Item -Path $BackupPath -Recurse -Force -ErrorAction SilentlyContinue
                throw
            }

            Write-Host 'Automatic Store app updates have been disabled. WinStoreKit saved the original registry state.'
            """;

        if (includeStoreUpdatePolicy)
        {
            await File.WriteAllTextAsync(
                Path.Combine(outputDirectory, "store_update_policy.ps1"),
                storeUpdatePolicyScript,
                cancellationToken);
        }
        if (includeStoreUpdatePolicy)
        {
            script += "\r\nif ($env:WINSTOREKIT_SILENT -ne '1') { & \"$PSScriptRoot\\store_update_policy.ps1\" }\r\n";
        }
        await File.WriteAllTextAsync(Path.Combine(outputDirectory, "install.ps1"), script, cancellationToken);
        await File.WriteAllTextAsync(
            Path.Combine(outputDirectory, "install.bat"),
            "@echo off\r\npowershell.exe -NoProfile -ExecutionPolicy Bypass -File \"%~dp0install.ps1\"\r\npause\r\n",
            cancellationToken);
        await File.WriteAllTextAsync(
            Path.Combine(outputDirectory, "install_silent.bat"),
            "@echo off\r\nset WINSTOREKIT_SILENT=1\r\npowershell.exe -NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File \"%~dp0install.ps1\"\r\n",
            cancellationToken);

        var allUsersScript = """
            $ErrorActionPreference = 'Stop'
            if (-not (Get-Command Add-AppxProvisionedPackage -ErrorAction SilentlyContinue)) {
                throw 'This Windows installation does not include AppX provisioning support.'
            }
            $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
            $principal = [Security.Principal.WindowsPrincipal]::new($identity)
            if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
                $scriptArgument = '"' + $PSCommandPath + '"'
                try {
                    $process = Start-Process -FilePath 'powershell.exe' -Verb RunAs -Wait -PassThru -ArgumentList @(
                        '-NoProfile',
                        '-ExecutionPolicy',
                        'Bypass',
                        '-File',
                        $scriptArgument
                    )
                }
                catch [System.ComponentModel.Win32Exception] {
                    if ($_.Exception.NativeErrorCode -eq 1223) {
                        throw 'Administrator approval was cancelled.'
                    }
                    throw
                }
                if ($process.ExitCode -ne 0) {
                    throw "Elevated provisioning failed with exit code $($process.ExitCode)."
                }
                exit 0
            }
            $packages = Get-ChildItem -LiteralPath $PSScriptRoot -Recurse -File |
                Where-Object { $_.Extension -in '.appx', '.msix', '.appxbundle', '.msixbundle' }
            $dependencies = @($packages | Where-Object { $_.Name -match '(VCLibs|AppRuntime|UI.Xaml|NET.Native)' })
            $applications = @($packages | Where-Object { $_.Name -notmatch '(VCLibs|AppRuntime|UI.Xaml|NET.Native)' })
            if ($applications.Count -eq 0) {
                throw 'No application packages were found in this offline collection.'
            }
            foreach ($application in $applications) {
                $provisionArguments = @{
                    Online = $true
                    PackagePath = $application.FullName
                    SkipLicense = $true
                    ErrorAction = 'Stop'
                }
                if ($dependencies.Count -gt 0) {
                    $provisionArguments.DependencyPackagePath = @($dependencies | ForEach-Object FullName)
                }
                Add-AppxProvisionedPackage @provisionArguments | Out-Null
            }
            Write-Host 'Package provisioning completed. Windows applies provisioned packages to the approving account and new user profiles.'
            """;
        if (includeStoreUpdatePolicy)
        {
            allUsersScript += "\r\n& \"$PSScriptRoot\\store_update_policy.ps1\"\r\n";
        }
        await File.WriteAllTextAsync(
            Path.Combine(outputDirectory, "install_all_users.ps1"),
            allUsersScript,
            cancellationToken);
        await File.WriteAllTextAsync(
            Path.Combine(outputDirectory, "install_all_users.bat"),
            "@echo off\r\npowershell.exe -NoProfile -ExecutionPolicy Bypass -File \"%~dp0install_all_users.ps1\"\r\npause\r\n",
            cancellationToken);

    }

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true, PreserveSig = false)]
    private static extern void SHCreateStreamOnFileEx(
        [MarshalAs(UnmanagedType.LPWStr)] string fileName,
        uint mode,
        uint attributes,
        [MarshalAs(UnmanagedType.Bool)] bool create,
        [MarshalAs(UnmanagedType.Interface)] IStream? template,
        [MarshalAs(UnmanagedType.Interface)] out IStream stream);

    [ComImport, Guid("beb94909-e451-438b-b5a7-d79e767b75d8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAppxFactoryNative
    {
        [return: MarshalAs(UnmanagedType.Interface)]
        object CreatePackageWriter([MarshalAs(UnmanagedType.Interface)] IStream outputStream, IntPtr settings);

        [return: MarshalAs(UnmanagedType.Interface)]
        object CreatePackageReader([MarshalAs(UnmanagedType.Interface)] IStream inputStream);

        [return: MarshalAs(UnmanagedType.Interface)]
        object CreateManifestReader([MarshalAs(UnmanagedType.Interface)] IStream inputStream);

        [return: MarshalAs(UnmanagedType.Interface)]
        object CreateBlockMapReader([MarshalAs(UnmanagedType.Interface)] IStream inputStream);

        [return: MarshalAs(UnmanagedType.Interface)]
        object CreateValidatedBlockMapReader(
            [MarshalAs(UnmanagedType.Interface)] IStream blockMapStream,
            [MarshalAs(UnmanagedType.LPWStr)] string signatureFileName);
    }

    [ComImport, Guid("5842a140-ff9f-4166-8f5c-62f5b7b0c781")]
    private class AppxFactoryNative
    {
    }
}
