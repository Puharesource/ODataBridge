using Spectre.Console;

namespace ODataBridge.Cli;

internal sealed class GenerateCommandHandler
{
    private readonly GenerateService _generateService;

    public GenerateCommandHandler(GenerateService generateService)
    {
        _generateService = generateService;
    }

    public async Task HandleAsync(GenerateRequest request)
    {
        var result = await _generateService.GenerateAsync(request);

        var summary = new Table().Border(TableBorder.Rounded);
        summary.AddColumn("Property");
        summary.AddColumn("Value");
        summary.AddRow("EDMX version", result.EdmxVersion.ToString());
        summary.AddRow("Endpoint", result.Endpoint);
        summary.AddRow("Generated file", result.GeneratedFilePath);
        summary.AddRow("Generated file count", result.GeneratedFileCount.ToString());
        summary.AddRow("Required packages", string.Join(", ", result.RequiredPackages));

        AnsiConsole.MarkupLine("[green]Generation completed.[/]");
        AnsiConsole.Write(summary);

        foreach (var warning in result.Warnings)
        {
            AnsiConsole.MarkupLineInterpolated($"[yellow]Warning:[/] {warning}");
        }
    }
}
