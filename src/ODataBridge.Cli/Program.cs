using Spectre.Console;

namespace ODataBridge.Cli;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        try
        {
            return await CliCommandFactory.CreateRootCommand().Parse(args).InvokeAsync();
        }
        catch (Exception exception)
        {
            AnsiConsole.MarkupLineInterpolated($"[red]Error:[/] {exception.Message}");
            return 1;
        }
    }
}
