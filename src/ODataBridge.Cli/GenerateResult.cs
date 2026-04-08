namespace ODataBridge.Cli;

public sealed record GenerateResult(
    Version EdmxVersion,
    string Endpoint,
    string GeneratedFilePath,
    int GeneratedFileCount,
    IReadOnlyList<string> RequiredPackages,
    IReadOnlyList<string> Warnings);
