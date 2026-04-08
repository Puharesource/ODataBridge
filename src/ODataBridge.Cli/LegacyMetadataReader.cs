using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Xml;

namespace ODataBridge.Cli;

internal sealed class LegacyMetadataReader
{
    private readonly Func<ServiceConfiguration, HttpMessageHandler>? _httpMessageHandlerFactory;

    public LegacyMetadataReader()
        : this(null)
    {
    }

    internal LegacyMetadataReader(Func<ServiceConfiguration, HttpMessageHandler>? httpMessageHandlerFactory)
    {
        _httpMessageHandlerFactory = httpMessageHandlerFactory;
    }

    public async Task<MetadataDocumentResult> ProcessServiceMetadataAsync(
        ServiceConfiguration serviceConfiguration,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(serviceConfiguration.Endpoint))
        {
            throw new ArgumentNullException(
                nameof(serviceConfiguration.Endpoint),
                ODataConstants.InputServiceEndpointMessage);
        }

        if (serviceConfiguration.Endpoint.StartsWith("https:", StringComparison.Ordinal)
            || serviceConfiguration.Endpoint.StartsWith("http", StringComparison.Ordinal))
        {
            if (!Uri.TryCreate(serviceConfiguration.Endpoint, UriKind.Absolute, out var metadataUri))
            {
                throw new ArgumentException(
                    $"The value '{serviceConfiguration.Endpoint}' is not a valid absolute metadata URI.");
            }

            metadataUri = CleanMetadataUri(metadataUri);
            serviceConfiguration.Endpoint = metadataUri.AbsoluteUri;
        }

        var endpointUri = new Uri(serviceConfiguration.Endpoint);
        Stream metadataStream;
        HttpResponseMessage? response = null;

        try
        {
            if (!endpointUri.IsFile)
            {
                using var httpClient = CreateHttpClient(serviceConfiguration);
                using var request = new HttpRequestMessage(HttpMethod.Get, endpointUri);

                ApplyCustomHeaders(request, serviceConfiguration.CustomHttpHeaders);

                response = await httpClient.SendAsync(
                        request,
                        HttpCompletionOption.ResponseHeadersRead,
                        cancellationToken)
                    .ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                metadataStream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            }
            else
            {
                metadataStream = File.OpenRead(endpointUri.LocalPath);
            }
        }
        catch (HttpRequestException exception)
        {
            throw new InvalidOperationException($"Cannot access {serviceConfiguration.Endpoint}", exception);
        }

        var workFile = Path.GetTempFileName();

        try
        {
            using var reader = XmlReader.Create(metadataStream);
            using var writer = XmlWriter.Create(workFile);

            while (reader.NodeType != XmlNodeType.Element)
            {
                reader.Read();
            }

            if (reader.EOF)
            {
                throw new InvalidOperationException("The metadata document is empty.");
            }

            if (!ODataConstants.SupportedEdmxNamespaces.TryGetValue(reader.NamespaceURI, out var detectedVersion))
            {
                throw new NotSupportedException(
                    $"The metadata namespace '{reader.NamespaceURI}' is not supported by this baseline.");
            }

            writer.WriteNode(reader, false);

            return new MetadataDocumentResult(workFile, detectedVersion);
        }
        finally
        {
            metadataStream.Dispose();
            response?.Dispose();
        }
    }

    private HttpClient CreateHttpClient(ServiceConfiguration serviceConfiguration)
    {
        var handler = _httpMessageHandlerFactory?.Invoke(serviceConfiguration) ?? CreateDefaultHandler(serviceConfiguration);
        return new HttpClient(handler, disposeHandler: true);
    }

    private static HttpMessageHandler CreateDefaultHandler(ServiceConfiguration serviceConfiguration)
    {
        var handler = new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
        };

        if (!serviceConfiguration.IncludeWebProxy)
        {
            return handler;
        }

        var proxy = new WebProxy(serviceConfiguration.WebProxyHost);
        if (serviceConfiguration.IncludeWebProxyNetworkCredentials)
        {
            proxy.Credentials = new NetworkCredential(
                serviceConfiguration.WebProxyNetworkCredentialsUsername,
                serviceConfiguration.WebProxyNetworkCredentialsPassword,
                serviceConfiguration.WebProxyNetworkCredentialsDomain);
        }

        handler.UseProxy = true;
        handler.Proxy = proxy;

        return handler;
    }

    private static void ApplyCustomHeaders(HttpRequestMessage request, string? customHttpHeaders)
    {
        if (string.IsNullOrWhiteSpace(customHttpHeaders))
        {
            return;
        }

        var headerElements = customHttpHeaders.Split(
            [Environment.NewLine],
            StringSplitOptions.RemoveEmptyEntries);

        foreach (var headerElement in headerElements)
        {
            var header = headerElement.Trim();
            var separatorIndex = header.IndexOf(':');
            if (separatorIndex <= 0 || separatorIndex == header.Length - 1)
            {
                throw new InvalidOperationException($"The custom HTTP header '{header}' is not in the expected 'Name: Value' format.");
            }

            var headerName = header[..separatorIndex].Trim();
            var headerValue = header[(separatorIndex + 1)..].Trim();

            if (!request.Headers.TryAddWithoutValidation(headerName, headerValue)
                && request.Content?.Headers.TryAddWithoutValidation(headerName, headerValue) != true)
            {
                throw new InvalidOperationException($"The custom HTTP header '{header}' could not be applied to the metadata request.");
            }
        }
    }

    private static Uri CleanMetadataUri(Uri uri)
    {
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
        {
            return uri;
        }

        UriBuilder uriBuilder;
        var preserveQueryAndFragment = true;

        if (uri.Segments.Last().Equals("$metadata", StringComparison.InvariantCultureIgnoreCase)
            || uri.Segments.Last().Equals("$metadata/", StringComparison.InvariantCultureIgnoreCase))
        {
            preserveQueryAndFragment = !uri.AbsolutePath.EndsWith("/", StringComparison.Ordinal);
            uriBuilder = new UriBuilder(uri.Scheme, uri.Host, uri.Port, uri.AbsolutePath.TrimEnd('/'));
        }
        else if (!uri.AbsolutePath.EndsWith("/", StringComparison.Ordinal))
        {
            var absolutePathUri = new UriBuilder(uri.Scheme, uri.Host, uri.Port, $"{uri.AbsolutePath.TrimEnd('/')}/").Uri;
            uriBuilder = new UriBuilder(new Uri(absolutePathUri, "$metadata"));
        }
        else
        {
            uriBuilder = new UriBuilder(uri.Scheme, uri.Host, uri.Port, $"{uri.AbsolutePath}$metadata");
        }

        if (preserveQueryAndFragment)
        {
            uriBuilder.Query = uri.Query.TrimStart('?');
            uriBuilder.Fragment = uri.Fragment.TrimStart('#');
        }

        uriBuilder.UserName = uri.UserInfo;

        return uriBuilder.Uri;
    }
}

internal sealed record MetadataDocumentResult(string FilePath, Version EdmxVersion);
