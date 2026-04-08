namespace ODataBridge.Cli;

public sealed class ServiceConfiguration
{
    public string? ServiceName { get; set; }

    public string? Endpoint { get; set; }

    public Version? EdmxVersion { get; set; }

    public string? GeneratedFileNamePrefix { get; set; }

    public bool UseNamespacePrefix { get; set; }

    public string? NamespacePrefix { get; set; }

    public bool UseDataServiceCollection { get; set; }

    public bool MakeTypesInternal { get; set; }

    public bool OpenGeneratedFilesInIDE { get; set; }

    public bool GenerateMultipleFiles { get; set; }

    public string? CustomHttpHeaders { get; set; }

    public bool IncludeWebProxy { get; set; }

    public string? WebProxyHost { get; set; }

    public bool IncludeWebProxyNetworkCredentials { get; set; }

    public bool StoreWebProxyNetworkCredentials { get; set; }

    public string? WebProxyNetworkCredentialsUsername { get; set; }

    public string? WebProxyNetworkCredentialsPassword { get; set; }

    public string? WebProxyNetworkCredentialsDomain { get; set; }

    public bool IncludeCustomHeaders { get; set; }

    public bool StoreCustomHttpHeaders { get; set; }

    public List<string> ExcludedSchemaTypes { get; set; } = [];
}
