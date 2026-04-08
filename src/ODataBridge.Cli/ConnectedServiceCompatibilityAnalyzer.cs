namespace ODataBridge.Cli;

internal static class ConnectedServiceCompatibilityAnalyzer
{
    public static IReadOnlyList<string> GetWarnings(ConnectedServiceSettings settings)
    {
        var warnings = new List<string>();

        if (settings.MakeTypesInternal)
        {
            warnings.Add("`MakeTypesInternal` is ignored for the V3 baseline; generated types remain public.");
        }

        if (settings.ExcludedSchemaTypes.Count > 0)
        {
            warnings.Add("`ExcludedSchemaTypes` is not applied by the legacy V3 generator baseline.");
        }

        if (settings.ExcludedOperationImports.Count > 0)
        {
            warnings.Add("`ExcludedOperationImports` is not applied by the legacy V3 generator baseline.");
        }

        if (settings.ExcludedBoundOperations.Count > 0)
        {
            warnings.Add("`ExcludedBoundOperations` is not applied by the legacy V3 generator baseline.");
        }

        if (settings.OpenGeneratedFilesInIDE)
        {
            warnings.Add("`OpenGeneratedFilesInIDE` is a Visual Studio behavior and is ignored by the CLI.");
        }

        if (settings.IncludeT4File)
        {
            warnings.Add("`IncludeT4File` is not supported by the current V3 baseline.");
        }

        if (settings.OmitVersioningInfo)
        {
            warnings.Add("`OmitVersioningInfo` is not supported by the current V3 baseline.");
        }

        return warnings;
    }
}
