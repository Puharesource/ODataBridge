using System.Text.RegularExpressions;
using ODataBridge.Cli;

namespace ODataBridge.Tests;

public sealed class GenerateServiceTests
{
    [Fact]
    public async Task GenerateAsync_creates_expected_v3_reference_file()
    {
        var workspaceRoot = FindWorkspaceRoot();
        var metadataPath = Path.Combine(
            workspaceRoot,
            "ODataConnectedService",
            "test",
            "ODataConnectedService.Tests",
            "CodeGeneration",
            "SampleServiceV3.xml");
        var expectedPath = Path.Combine(
            workspaceRoot,
            "ODataConnectedService",
            "test",
            "ODataConnectedService.Tests",
            "CodeGenReferences",
            "SampleServiceV3.cs");

        var tempDirectory = Directory.CreateTempSubdirectory(nameof(GenerateAsync_creates_expected_v3_reference_file));

        try
        {
            var configPath = Path.Combine(tempDirectory.FullName, "ConnectedService.json");
            await File.WriteAllTextAsync(configPath, CreateConfigJson(metadataPath, useDataServiceCollection: false));

            var service = new GenerateService();
            var result = await service.GenerateAsync(
                new GenerateRequest(
                    new FileInfo(configPath),
                    new DirectoryInfo(tempDirectory.FullName)));

            Assert.Equal(ODataConstants.EdmxVersion1, result.EdmxVersion);
            Assert.Equal(Path.Combine(tempDirectory.FullName, "Reference.cs"), result.GeneratedFilePath);
            Assert.Equal(ODataConstants.V3NuGetPackages, result.RequiredPackages);

            var generatedCode = await File.ReadAllTextAsync(result.GeneratedFilePath);
            var expectedCode = await File.ReadAllTextAsync(expectedPath);

            Assert.Equal(NormalizeGeneratedCode(expectedCode), NormalizeGeneratedCode(generatedCode));
        }
        finally
        {
            tempDirectory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task GenerateAsync_throws_for_v4_metadata()
    {
        var workspaceRoot = FindWorkspaceRoot();
        var metadataPath = Path.Combine(
            workspaceRoot,
            "ODataConnectedService",
            "test",
            "Microsoft.OData.Cli.Tests",
            "CodeGeneration",
            "Artifacts",
            "SampleServiceV4.xml");

        var tempDirectory = Directory.CreateTempSubdirectory(nameof(GenerateAsync_throws_for_v4_metadata));

        try
        {
            var configPath = Path.Combine(tempDirectory.FullName, "ConnectedService.json");
            await File.WriteAllTextAsync(configPath, CreateConfigJson(metadataPath, useDataServiceCollection: false));

            var service = new GenerateService();
            var exception = await Assert.ThrowsAsync<NotSupportedException>(
                () => service.GenerateAsync(
                    new GenerateRequest(
                        new FileInfo(configPath),
                        new DirectoryInfo(tempDirectory.FullName))));

            Assert.Contains("only supports V1-V3 metadata", exception.Message, StringComparison.Ordinal);
        }
        finally
        {
            tempDirectory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task GenerateAsync_accepts_visual_studio_version_shape_and_relative_endpoint()
    {
        var workspaceRoot = FindWorkspaceRoot();
        var sourceDirectory = Path.Combine(workspaceRoot, "TestConnectedService");
        var tempDirectory = Directory.CreateTempSubdirectory(nameof(GenerateAsync_accepts_visual_studio_version_shape_and_relative_endpoint));

        try
        {
            var configPath = Path.Combine(tempDirectory.FullName, "ConnectedService.json");
            var metadataPath = Path.Combine(tempDirectory.FullName, "metadata.xml");

            File.Copy(Path.Combine(sourceDirectory, "ConnectedService.json"), configPath, overwrite: true);
            File.Copy(Path.Combine(sourceDirectory, "metadata.xml"), metadataPath, overwrite: true);

            var service = new GenerateService();
            var result = await service.GenerateAsync(
                new GenerateRequest(
                    new FileInfo(configPath),
                    new DirectoryInfo(Path.Combine(tempDirectory.FullName, "out"))));

            Assert.Equal(ODataConstants.EdmxVersion1, result.EdmxVersion);
            Assert.True(File.Exists(result.GeneratedFilePath));
        }
        finally
        {
            tempDirectory.Delete(recursive: true);
        }
    }

    private static string CreateConfigJson(string metadataPath, bool useDataServiceCollection)
    {
        return $$"""
        {
          "ProviderId": "Microsoft.OData.ConnectedService",
          "ExtendedData": {
            "ServiceName": "OData Service",
            "Endpoint": "{{metadataPath}}",
            "GeneratedFileNamePrefix": "Reference",
            "UseDataServiceCollection": {{useDataServiceCollection.ToString().ToLowerInvariant()}},
            "UseNamespacePrefix": false,
            "GenerateMultipleFiles": false,
            "MakeTypesInternal": false
          }
        }
        """;
    }

    private static string FindWorkspaceRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);

        while (current is not null)
        {
            var hasBridge = Directory.Exists(Path.Combine(current.FullName, "ODataBridge"));
            var hasConnectedService = Directory.Exists(Path.Combine(current.FullName, "ODataConnectedService"));

            if (hasBridge && hasConnectedService)
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate the workspace root.");
    }

    private static string NormalizeGeneratedCode(string code)
    {
        var normalized = Regex.Replace(code, "// Generation date:.*", "// Generation date:", RegexOptions.Multiline);
        normalized = Regex.Replace(normalized, "//     Runtime Version:.*", "//     Runtime Version:", RegexOptions.Multiline);
        normalized = Regex.Replace(
            normalized,
            "global::System.CodeDom.Compiler.GeneratedCodeAttribute\\(.*\\)",
            "global::System.CodeDom.Compiler.GeneratedCodeAttribute(\"System.Data.Services.Design\", \"#Version#\")",
            RegexOptions.Multiline);
        normalized = Regex.Replace(normalized, @"\s+", string.Empty);

        return normalized;
    }
}
