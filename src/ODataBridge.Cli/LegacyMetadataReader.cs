using System.Net;
using System.Xml;

namespace ODataBridge.Cli;

internal sealed class LegacyMetadataReader
{
    public string ProcessServiceMetadata(ServiceConfiguration serviceConfiguration, out Version edmxVersion)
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

        if (!endpointUri.IsFile)
        {
#pragma warning disable SYSLIB0014
            var webRequest = (HttpWebRequest)WebRequest.Create(endpointUri);
#pragma warning restore SYSLIB0014

            if (!string.IsNullOrWhiteSpace(serviceConfiguration.CustomHttpHeaders))
            {
                var headerElements = serviceConfiguration.CustomHttpHeaders.Split(
                    [Environment.NewLine],
                    StringSplitOptions.RemoveEmptyEntries);

                foreach (var headerElement in headerElements)
                {
                    webRequest.Headers.Add(headerElement.Trim());
                }
            }

            if (serviceConfiguration.IncludeWebProxy)
            {
                var proxy = new WebProxy(serviceConfiguration.WebProxyHost);
                if (serviceConfiguration.IncludeWebProxyNetworkCredentials)
                {
                    proxy.Credentials = new NetworkCredential(
                        serviceConfiguration.WebProxyNetworkCredentialsUsername,
                        serviceConfiguration.WebProxyNetworkCredentialsPassword,
                        serviceConfiguration.WebProxyNetworkCredentialsDomain);
                }

                webRequest.Proxy = proxy;
            }

            metadataStream = webRequest.GetResponse().GetResponseStream()
                ?? throw new InvalidOperationException("The service metadata response did not include a body.");
        }
        else
        {
            metadataStream = File.OpenRead(endpointUri.LocalPath);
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

            edmxVersion = detectedVersion;
            writer.WriteNode(reader, false);

            return workFile;
        }
        catch (WebException exception)
        {
            throw new InvalidOperationException($"Cannot access {serviceConfiguration.Endpoint}", exception);
        }
        finally
        {
            metadataStream.Dispose();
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
