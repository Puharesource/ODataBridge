using Newtonsoft.Json;

namespace ODataBridge.Cli;

internal sealed class ConnectedServiceConfigLoader
{
    public ConnectedServiceSettings Load(FileInfo configFile)
    {
        if (!configFile.Exists)
        {
            throw new FileNotFoundException("The connected service configuration file could not be found.", configFile.FullName);
        }

        var json = File.ReadAllText(configFile.FullName);
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new InvalidOperationException($"The connected service configuration '{configFile.FullName}' is empty.");
        }

        var fileData = JsonConvert.DeserializeObject<ConnectedServiceFileData>(json)
            ?? throw new InvalidOperationException(
                $"The connected service configuration '{configFile.FullName}' could not be deserialized.");

        if (!string.IsNullOrWhiteSpace(fileData.ProviderId)
            && !string.Equals(fileData.ProviderId, ODataConstants.ProviderId, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"The connected service configuration provider '{fileData.ProviderId}' is not supported.");
        }

        var settings = ConnectedServiceDefaults.Create();
        settings.CopyPropertiesFrom(fileData.ExtendedData);
        settings.ExcludedBoundOperations ??= [];
        settings.ExcludedOperationImports ??= [];
        settings.ExcludedSchemaTypes ??= [];
        settings.Endpoint = NormalizeEndpoint(settings.Endpoint, configFile.DirectoryName);

        return settings;
    }

    private static string? NormalizeEndpoint(string? endpoint, string? configDirectory)
    {
        if (string.IsNullOrWhiteSpace(endpoint))
        {
            return endpoint;
        }

        if (Uri.TryCreate(endpoint, UriKind.Absolute, out var endpointUri))
        {
            return endpointUri.IsFile ? endpointUri.LocalPath : endpoint;
        }

        if (Path.IsPathRooted(endpoint) || string.IsNullOrWhiteSpace(configDirectory))
        {
            return endpoint;
        }

        return Path.GetFullPath(Path.Combine(configDirectory, endpoint));
    }
}
