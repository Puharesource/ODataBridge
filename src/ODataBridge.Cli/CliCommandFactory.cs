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
            Description = "Path to an OData Connected Service JSON file.",
            Required = true,
        };

        var outputDirectoryOption = new Option<DirectoryInfo>("--output-dir", "-o")
        {
            Description = "Directory where generated files should be written.",
            Required = true,
        };

        var command = new Command("generate", "Generate a V3 client from a connected service configuration.");
        command.Options.Add(configFileOption);
        command.Options.Add(outputDirectoryOption);

        command.SetAction(async parseResult =>
        {
            var configFile = parseResult.GetValue(configFileOption)
                ?? throw new InvalidOperationException("The config file option is required.");
            var outputDirectory = parseResult.GetValue(outputDirectoryOption)
                ?? throw new InvalidOperationException("The output directory option is required.");

            var handler = new GenerateCommandHandler(new GenerateService());
            await handler.HandleAsync(configFile, outputDirectory);

            return 0;
        });

        return command;
    }
}
