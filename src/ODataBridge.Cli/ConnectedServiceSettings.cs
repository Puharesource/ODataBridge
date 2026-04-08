namespace ODataBridge.Cli;

public sealed class ConnectedServiceSettings
{
    public bool EnableNamingAlias { get; set; }

    public bool IgnoreUnexpectedElementsAndAttributes { get; set; }

    public bool IncludeT4File { get; set; }

    public List<string> ExcludedOperationImports { get; set; } = [];

    public List<string> ExcludedBoundOperations { get; set; } = [];

    public List<string> ExcludedSchemaTypes { get; set; } = [];

    public bool OmitVersioningInfo { get; set; }

    public string? ServiceName { get; set; }

    public string? Endpoint { get; set; }

    [Newtonsoft.Json.JsonConverter(typeof(ConnectedServiceVersionJsonConverter))]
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
}
