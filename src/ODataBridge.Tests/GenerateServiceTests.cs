using System.Net;
using System.Net.Http;
using System.Text;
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
                new(
                    new(tempDirectory.FullName),
                    new(configPath)));

            Assert.Equal(ODataConstants.EdmxVersion1, result.EdmxVersion);
            Assert.Equal(Path.Combine(tempDirectory.FullName, "Reference.cs"), result.GeneratedFilePath);
            Assert.Equal(1, result.GeneratedFileCount);
            Assert.Equal(ODataConstants.V3NuGetPackages, result.RequiredPackages);
            Assert.Empty(result.Warnings);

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
                    new(
                        new(tempDirectory.FullName),
                        new(configPath))));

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
                new(
                    new(Path.Combine(tempDirectory.FullName, "out")),
                    new(configPath)));

            Assert.Equal(ODataConstants.EdmxVersion1, result.EdmxVersion);
            Assert.True(File.Exists(result.GeneratedFilePath));
            Assert.True(result.GeneratedFileCount > 1);
            Assert.Contains("ODataService.cs", result.GeneratedFilePath, StringComparison.Ordinal);

            var contactCode = await File.ReadAllTextAsync(Path.Combine(tempDirectory.FullName, "out", "Contact.cs"));
            Assert.Contains("this.OnPropertyChanged(nameof(AccessCode));", contactCode, StringComparison.Ordinal);
        }
        finally
        {
            tempDirectory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task GenerateAsync_accepts_native_metadata_input_and_overrides()
    {
        var workspaceRoot = FindWorkspaceRoot();
        var metadataPath = Path.Combine(
            workspaceRoot,
            "ODataConnectedService",
            "test",
            "ODataConnectedService.Tests",
            "CodeGeneration",
            "SampleServiceV3.xml");

        var tempDirectory = Directory.CreateTempSubdirectory(nameof(GenerateAsync_accepts_native_metadata_input_and_overrides));

        try
        {
            var service = new GenerateService();
            var result = await service.GenerateAsync(
                new(
                    new(tempDirectory.FullName),
                    MetadataSource: metadataPath,
                    NamespaceOverride: "Bridge.Client",
                    FileNamePrefixOverride: "SampleClient",
                    UseDataServiceCollectionOverride: false));

            Assert.Equal(Path.Combine(tempDirectory.FullName, "SampleClient.cs"), result.GeneratedFilePath);
            Assert.Equal(1, result.GeneratedFileCount);
            Assert.Empty(result.Warnings);

            var generatedCode = await File.ReadAllTextAsync(result.GeneratedFilePath);
            Assert.Contains("namespace Bridge.Client", generatedCode, StringComparison.Ordinal);
        }
        finally
        {
            tempDirectory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task LegacyMetadataReader_fetches_http_metadata_with_http_client_and_headers()
    {
        var workspaceRoot = FindWorkspaceRoot();
        var metadataPath = Path.Combine(
            workspaceRoot,
            "ODataConnectedService",
            "test",
            "ODataConnectedService.Tests",
            "CodeGeneration",
            "SampleServiceV3.xml");
        var metadataContent = await File.ReadAllTextAsync(metadataPath);
        var handler = new RecordingHttpMessageHandler(_ =>
            new(HttpStatusCode.OK)
            {
                Content = new StringContent(metadataContent, Encoding.UTF8, "application/xml"),
            });
        var reader = new LegacyMetadataReader(_ => handler);
        var serviceConfiguration = new ServiceConfiguration
        {
            Endpoint = "https://example.test/odata",
            CustomHttpHeaders = string.Join(
                Environment.NewLine,
                [
                    "Authorization: Bearer bridge-token",
                    "X-ODataBridge-Test: true",
                ]),
        };

        string? tempFilePath = null;

        try
        {
            var result = await reader.ProcessServiceMetadataAsync(serviceConfiguration);
            tempFilePath = result.FilePath;

            Assert.Equal(ODataConstants.EdmxVersion1, result.EdmxVersion);
            Assert.Equal("https://example.test/odata/$metadata", serviceConfiguration.Endpoint);
            Assert.NotNull(handler.LastRequest);
            Assert.Equal(new("https://example.test/odata/$metadata"), handler.LastRequest!.RequestUri);
            Assert.Equal(HttpMethod.Get, handler.LastRequest.Method);
            Assert.True(handler.LastRequest.Headers.TryGetValues("Authorization", out var authorizationValues));
            Assert.Contains("Bearer bridge-token", authorizationValues);
            Assert.True(handler.LastRequest.Headers.TryGetValues("X-ODataBridge-Test", out var customHeaderValues));
            Assert.Contains("true", customHeaderValues);
            Assert.True(File.Exists(tempFilePath));
        }
        finally
        {
            if (tempFilePath is not null && File.Exists(tempFilePath))
            {
                File.Delete(tempFilePath);
            }
        }
    }

    [Fact]
    public async Task GenerateAsync_splits_files_and_uses_file_scoped_namespaces()
    {
        var workspaceRoot = FindWorkspaceRoot();
        var metadataPath = Path.Combine(
            workspaceRoot,
            "ODataConnectedService",
            "test",
            "ODataConnectedService.Tests",
            "CodeGeneration",
            "SampleServiceV3.xml");

        var tempDirectory = Directory.CreateTempSubdirectory(nameof(GenerateAsync_splits_files_and_uses_file_scoped_namespaces));

        try
        {
            var service = new GenerateService();
            var result = await service.GenerateAsync(
                new(
                    new(tempDirectory.FullName),
                    MetadataSource: metadataPath,
                    SplitFilesOverride: true));

            Assert.True(result.GeneratedFileCount > 1);
            Assert.Equal(Path.Combine(tempDirectory.FullName, "DemoService.cs"), result.GeneratedFilePath);
            Assert.False(File.Exists(Path.Combine(tempDirectory.FullName, "Reference.cs")));

            var serviceCode = await File.ReadAllTextAsync(Path.Combine(tempDirectory.FullName, "DemoService.cs"));
            var serviceModelCode = await File.ReadAllTextAsync(Path.Combine(tempDirectory.FullName, "DemoServiceGeneratedEdmModel.cs"));
            var productCode = await File.ReadAllTextAsync(Path.Combine(tempDirectory.FullName, "Product.cs"));
            var categoryCode = await File.ReadAllTextAsync(Path.Combine(tempDirectory.FullName, "Category.cs"));

            Assert.Contains("namespace ODataDemo;", serviceCode, StringComparison.Ordinal);
            Assert.Contains("namespace ODataDemo;", productCode, StringComparison.Ordinal);
            Assert.DoesNotContain("namespace ODataDemo\r\n{", serviceCode, StringComparison.Ordinal);
            Assert.DoesNotContain("namespace ODataDemo\n{", serviceCode, StringComparison.Ordinal);
            Assert.True(
                serviceCode.IndexOf("namespace ODataDemo;", StringComparison.Ordinal) < serviceCode.IndexOf("using System;", StringComparison.Ordinal));
            Assert.Contains("namespace ODataDemo;\n\nusing System;", serviceCode.Replace("\r\n", "\n", StringComparison.Ordinal), StringComparison.Ordinal);
            Assert.Contains("using System;", serviceCode, StringComparison.Ordinal);
            Assert.Contains("using System.Data.Services.Client;", serviceCode, StringComparison.Ordinal);
            Assert.Contains("using System.Data.Services.Common;", productCode, StringComparison.Ordinal);
            Assert.DoesNotContain("global::System", serviceCode, StringComparison.Ordinal);
            Assert.DoesNotContain("global::System", productCode, StringComparison.Ordinal);
            Assert.Contains("this.Format.LoadServiceModel = DemoServiceGeneratedEdmModel.GetInstance;", serviceCode, StringComparison.Ordinal);
            Assert.DoesNotContain("private abstract class GeneratedEdmModel", serviceCode, StringComparison.Ordinal);
            Assert.DoesNotContain("ModelPart0", serviceCode, StringComparison.Ordinal);
            Assert.Contains("internal static class DemoServiceGeneratedEdmModel", serviceModelCode, StringComparison.Ordinal);
            Assert.Contains("System.Xml.XmlReader", serviceModelCode, StringComparison.Ordinal);
            Assert.Contains("System.IO.StringReader", serviceModelCode, StringComparison.Ordinal);
            Assert.DoesNotContain("return Xml.XmlReader.Create(", serviceModelCode, StringComparison.Ordinal);
            Assert.DoesNotContain("new IO.StringReader(", serviceModelCode, StringComparison.Ordinal);
            Assert.DoesNotContain("return Csdl.EdmxReader.Parse(", serviceModelCode, StringComparison.Ordinal);
            Assert.Contains("[EntitySetAttribute(EntitySetName)]", productCode, StringComparison.Ordinal);
            Assert.Contains("public const string EntitySetName = \"Products\";", productCode, StringComparison.Ordinal);
            Assert.Contains("[DataServiceKeyAttribute(nameof(ID))]", productCode, StringComparison.Ordinal);
            Assert.Contains("public int ID", productCode, StringComparison.Ordinal);
            Assert.Contains("public string? Name", productCode, StringComparison.Ordinal);
            Assert.Contains("partial void OnNameChanging(string? value);", productCode, StringComparison.Ordinal);
            Assert.Contains("field = value;", productCode, StringComparison.Ordinal);
            Assert.Contains("nameof(ID)", productCode, StringComparison.Ordinal);
            Assert.DoesNotContain("private int _ID;", productCode, StringComparison.Ordinal);
            Assert.Contains("public System.DateTime? DiscontinuedDate", productCode, StringComparison.Ordinal);
            Assert.Contains("partial void OnDiscontinuedDateChanging(System.DateTime? value);", productCode, StringComparison.Ordinal);
            Assert.DoesNotContain("global::System.Nullable<", productCode, StringComparison.Ordinal);
            Assert.Contains("public Supplier? Supplier", productCode, StringComparison.Ordinal);
            Assert.Contains("public event PropertyChangedEventHandler? PropertyChanged;", productCode, StringComparison.Ordinal);
            Assert.Contains("private DataServiceQuery<Product>? _Products;", serviceCode, StringComparison.Ordinal);
            Assert.Contains("public DataServiceCollection<Product> Products", categoryCode, StringComparison.Ordinal);
            Assert.Contains("get;", categoryCode, StringComparison.Ordinal);
            Assert.Contains("field = value;", categoryCode, StringComparison.Ordinal);
            Assert.Contains("nameof(Products)", categoryCode, StringComparison.Ordinal);
            Assert.Contains("= new DataServiceCollection<Product>(null, TrackingMode.None);", categoryCode, StringComparison.Ordinal);
            Assert.DoesNotContain("System.Data.Services.Client.TrackingMode.None", categoryCode, StringComparison.Ordinal);
            Assert.DoesNotContain("_Products", categoryCode, StringComparison.Ordinal);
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

    private sealed class RecordingHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responseFactory) : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responseFactory = responseFactory;

        public HttpRequestMessage? LastRequest { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            return Task.FromResult(_responseFactory(request));
        }
    }
}
