namespace ODataBridge.Cli;

public sealed record GenerateResult(
    Version EdmxVersion,
    string Endpoint,
    string GeneratedFilePath,
    IReadOnlyList<string> RequiredPackages);
