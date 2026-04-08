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
        var settings = _configLoader.Load(request.ConfigFile);
        var serviceConfiguration = CreateServiceConfiguration(settings);
        var metadataPath = string.Empty;

        try
        {
            metadataPath = _metadataReader.ProcessServiceMetadata(serviceConfiguration, out var edmxVersion);

            if (!ODataConstants.IsV3Compatible(edmxVersion))
            {
                throw new NotSupportedException(
                    $"The configuration resolved to EDMX version '{edmxVersion}', but this baseline only supports V1-V3 metadata.");
            }

            Directory.CreateDirectory(request.OutputDirectory.FullName);

            var generatedFilePath = await _v3ClientGenerator.GenerateAsync(
                metadataPath,
                request.OutputDirectory.FullName,
                serviceConfiguration);

            return new GenerateResult(
                edmxVersion,
                serviceConfiguration.Endpoint ?? string.Empty,
                generatedFilePath,
                ODataConstants.V3NuGetPackages);
        }
        finally
        {
            if (!string.IsNullOrWhiteSpace(metadataPath) && File.Exists(metadataPath))
            {
                File.Delete(metadataPath);
            }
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
}
