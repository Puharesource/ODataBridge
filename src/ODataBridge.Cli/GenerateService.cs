namespace ODataBridge.Cli;

public sealed class GenerateService
{
    private readonly ConnectedServiceConfigLoader _configLoader;
    private readonly LegacyMetadataReader _metadataReader;
    private readonly V3ClientGenerator _v3ClientGenerator;

    public GenerateService()
        : this(
            new ConnectedServiceConfigLoader(),
            new LegacyMetadataReader(),
            new V3ClientGenerator())
    {
    }

    internal GenerateService(
        ConnectedServiceConfigLoader configLoader,
        LegacyMetadataReader metadataReader,
        V3ClientGenerator v3ClientGenerator)
    {
        _configLoader = configLoader;
        _metadataReader = metadataReader;
        _v3ClientGenerator = v3ClientGenerator;
    }

    public async Task<GenerateResult> GenerateAsync(GenerateRequest request)
    {
        ValidateRequest(request);

        var settings = request.ConfigFile is null
            ? ConnectedServiceDefaults.Create()
            : _configLoader.Load(request.ConfigFile);
        var warnings = request.ConfigFile is null
            ? new List<string>()
            : ConnectedServiceCompatibilityAnalyzer.GetWarnings(settings).ToList();

        ApplyOverrides(settings, request);
        var splitFiles = request.SplitFilesOverride ?? settings.GenerateMultipleFiles;
        var fileScopedNamespaces = request.FileScopedNamespacesOverride ?? splitFiles;

        var serviceConfiguration = CreateServiceConfiguration(settings);
        var metadataPath = string.Empty;

        try
        {
            var metadataDocument = await _metadataReader.ProcessServiceMetadataAsync(serviceConfiguration).ConfigureAwait(false);
            metadataPath = metadataDocument.FilePath;
            var edmxVersion = metadataDocument.EdmxVersion;

            if (!ODataConstants.IsV3Compatible(edmxVersion))
            {
                throw new NotSupportedException(
                    $"The configuration resolved to EDMX version '{edmxVersion}', but this baseline only supports V1-V3 metadata.");
            }

            Directory.CreateDirectory(request.OutputDirectory.FullName);

            var generatedFilePath = await _v3ClientGenerator.GenerateAsync(
                metadataPath,
                request.OutputDirectory.FullName,
                serviceConfiguration,
                splitFiles,
                fileScopedNamespaces);
            var generatedFileCount = splitFiles
                ? request.OutputDirectory.GetFiles("*.cs", SearchOption.TopDirectoryOnly).Length
                : 1;

            return new GenerateResult(
                edmxVersion,
                serviceConfiguration.Endpoint ?? string.Empty,
                generatedFilePath,
                generatedFileCount,
                ODataConstants.V3NuGetPackages,
                warnings);
        }
        finally
        {
            if (!string.IsNullOrWhiteSpace(metadataPath) && File.Exists(metadataPath))
            {
                File.Delete(metadataPath);
            }
        }
    }

    private static void ValidateRequest(GenerateRequest request)
    {
        if (request.ConfigFile is null && string.IsNullOrWhiteSpace(request.MetadataSource))
        {
            throw new InvalidOperationException(
                "Specify either --config-file for legacy connected-service compatibility or --metadata for native CLI generation.");
        }
    }

    private static void ApplyOverrides(ConnectedServiceSettings settings, GenerateRequest request)
    {
        if (!string.IsNullOrWhiteSpace(request.MetadataSource))
        {
            settings.Endpoint = NormalizeMetadataSource(request.MetadataSource);
        }

        if (!string.IsNullOrWhiteSpace(request.NamespaceOverride))
        {
            settings.UseNamespacePrefix = true;
            settings.NamespacePrefix = request.NamespaceOverride;
        }

        if (!string.IsNullOrWhiteSpace(request.FileNamePrefixOverride))
        {
            settings.GeneratedFileNamePrefix = request.FileNamePrefixOverride;
        }

        if (request.UseDataServiceCollectionOverride.HasValue)
        {
            settings.UseDataServiceCollection = request.UseDataServiceCollectionOverride.Value;
        }

        if (request.SplitFilesOverride.HasValue)
        {
            settings.GenerateMultipleFiles = request.SplitFilesOverride.Value;
        }
    }

    private static ServiceConfiguration CreateServiceConfiguration(ConnectedServiceSettings settings)
    {
        var serviceConfiguration = new ServiceConfiguration();
        serviceConfiguration.CopyPropertiesFrom(settings);

        if (!serviceConfiguration.UseNamespacePrefix)
        {
            serviceConfiguration.NamespacePrefix = null;
        }

        serviceConfiguration.GeneratedFileNamePrefix = string.IsNullOrWhiteSpace(serviceConfiguration.GeneratedFileNamePrefix)
            ? ODataConstants.DefaultReferenceFileName
            : serviceConfiguration.GeneratedFileNamePrefix;

        serviceConfiguration.ServiceName = string.IsNullOrWhiteSpace(serviceConfiguration.ServiceName)
            ? ODataConstants.DefaultServiceName
            : serviceConfiguration.ServiceName;

        return serviceConfiguration;
    }

    private static string NormalizeMetadataSource(string metadataSource)
    {
        if (Uri.TryCreate(metadataSource, UriKind.Absolute, out var metadataUri))
        {
            return metadataUri.IsFile ? metadataUri.LocalPath : metadataSource;
        }

        return Path.GetFullPath(metadataSource);
    }
}
