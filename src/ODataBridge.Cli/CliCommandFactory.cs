using System.CommandLine;

namespace ODataBridge.Cli;

internal static class CliCommandFactory
{
    public static RootCommand CreateRootCommand()
    {
        var rootCommand = new RootCommand(ToolInfo.Description)
        {
        };
        rootCommand.Subcommands.Add(CreateGenerateCommand());

        return rootCommand;
    }

    private static Command CreateGenerateCommand()
    {
        var configFileOption = new Option<FileInfo>("--config-file", "-c")
        {
            Description = "Path to a legacy OData Connected Service JSON file.",
        };

        var metadataOption = new Option<string>("--metadata", "-m")
        {
            Description = "Path or URL to an OData metadata document. Overrides the endpoint from --config-file.",
        };

        var outputDirectoryOption = new Option<DirectoryInfo>("--output-dir", "-o")
        {
            Description = "Directory where generated files should be written.",
            Required = true,
        };

        var namespaceOption = new Option<string>("--namespace", "-n")
        {
            Description = "Override the generated client namespace. When omitted, the metadata namespace is used.",
        };

        var fileNamePrefixOption = new Option<string>("--file-name-prefix", "-f")
        {
            Description = "Override the generated output file name prefix. Defaults to Reference.",
        };

        var useDataServiceCollectionOption = new Option<bool?>("--use-data-service-collection")
        {
            Description = "Override whether generated types use DataServiceCollection support. Accepts true or false.",
        };

        var splitFilesOption = new Option<bool?>("--split-files")
        {
            Description = "Write one generated C# file per top-level type. Accepts true or false.",
        };

        var fileScopedNamespacesOption = new Option<bool?>("--file-scoped-namespaces")
        {
            Description = "Rewrite generated namespaces to file-scoped form. Defaults to true when files are split.",
        };

        var command = new Command("generate", "Generate a V3 client from metadata or a legacy connected service configuration.");
        command.Options.Add(configFileOption);
        command.Options.Add(metadataOption);
        command.Options.Add(outputDirectoryOption);
        command.Options.Add(namespaceOption);
        command.Options.Add(fileNamePrefixOption);
        command.Options.Add(useDataServiceCollectionOption);
        command.Options.Add(splitFilesOption);
        command.Options.Add(fileScopedNamespacesOption);

        command.SetAction(async parseResult =>
        {
            var configFile = parseResult.GetValue(configFileOption);
            var metadataSource = parseResult.GetValue(metadataOption);
            var outputDirectory = parseResult.GetValue(outputDirectoryOption)
                ?? throw new InvalidOperationException("The output directory option is required.");
            var namespaceOverride = parseResult.GetValue(namespaceOption);
            var fileNamePrefixOverride = parseResult.GetValue(fileNamePrefixOption);
            var useDataServiceCollectionOverride = parseResult.GetValue(useDataServiceCollectionOption);
            var splitFilesOverride = parseResult.GetValue(splitFilesOption);
            var fileScopedNamespacesOverride = parseResult.GetValue(fileScopedNamespacesOption);

            var handler = new GenerateCommandHandler(new GenerateService());
            await handler.HandleAsync(
                new GenerateRequest(
                    outputDirectory,
                    configFile,
                    metadataSource,
                    namespaceOverride,
                    fileNamePrefixOverride,
                    useDataServiceCollectionOverride,
                    splitFilesOverride,
                    fileScopedNamespacesOverride));

            return 0;
        });

        return command;
    }
}
