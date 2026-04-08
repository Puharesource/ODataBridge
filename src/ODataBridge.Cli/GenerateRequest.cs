namespace ODataBridge.Cli;

public sealed record GenerateRequest(
    DirectoryInfo OutputDirectory,
    FileInfo? ConfigFile = null,
    string? MetadataSource = null,
    string? NamespaceOverride = null,
    string? FileNamePrefixOverride = null,
    bool? UseDataServiceCollectionOverride = null,
    bool? SplitFilesOverride = null,
    bool? FileScopedNamespacesOverride = null);
