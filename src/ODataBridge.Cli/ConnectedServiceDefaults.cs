namespace ODataBridge.Cli;

internal static class ConnectedServiceDefaults
{
    public static ConnectedServiceSettings Create()
    {
        return new ConnectedServiceSettings
        {
            GeneratedFileNamePrefix = ODataConstants.DefaultReferenceFileName,
            ServiceName = ODataConstants.DefaultServiceName,
            UseDataServiceCollection = true,
            EnableNamingAlias = true,
            IgnoreUnexpectedElementsAndAttributes = true,
            ExcludedBoundOperations = [],
            ExcludedOperationImports = [],
            ExcludedSchemaTypes = [],
        };
    }
}
