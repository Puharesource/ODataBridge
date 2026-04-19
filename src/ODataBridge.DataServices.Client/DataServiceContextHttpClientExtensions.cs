namespace ODataBridge.DataServices.Client.HttpClient;

using System;
using System.Data.Services.Client;
using System.Net;
using System.Net.Http;
using ODataBridge.DataServices.Client.HttpClient.Serialization;

public static class DataServiceContextHttpClientExtensions
{
    public static NetworkCredential CreateNtlmCredential(string userName, string password, string? domain = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(userName);
        ArgumentNullException.ThrowIfNull(password);

        var (normalizedUserName, normalizedDomain) = NormalizeNtlmIdentity(userName, domain);
        return string.IsNullOrEmpty(normalizedDomain)
            ? new NetworkCredential(normalizedUserName, password)
            : new(normalizedUserName, password, normalizedDomain);
    }

    public static HttpClientHandler CreateNtlmHttpClientHandler(
        string userName,
        string password,
        string? domain = null,
        Action<HttpClientHandler>? configureHandler = null)
    {
        var handler = new HttpClientHandler
        {
            Credentials = CreateNtlmCredential(userName, password, domain),
            PreAuthenticate = false,
            UseDefaultCredentials = false,
        };

        configureHandler?.Invoke(handler);
        return handler;
    }

    public static HttpClient CreateNtlmHttpClient(
        string userName,
        string password,
        string? domain = null,
        Action<HttpClientHandler>? configureHandler = null)
    {
        var handler = CreateNtlmHttpClientHandler(userName, password, domain, configureHandler);
        return new(handler, disposeHandler: true);
    }

    public static DataServiceContext UseHttpClientTransport(this DataServiceContext context, HttpClient httpClient)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(httpClient);

        context.Configurations.RequestPipeline.OnMessageCreating = args => new HttpClientRequestMessage(args, httpClient);
        return context;
    }

    private static (string UserName, string? Domain) NormalizeNtlmIdentity(string userName, string? domain)
    {
        if (!string.IsNullOrEmpty(domain))
        {
            return (userName, domain);
        }

        var separatorIndex = userName.IndexOf('\\');
        if (separatorIndex <= 0 || separatorIndex == userName.Length - 1)
        {
            return (userName, null);
        }

        return (userName[(separatorIndex + 1)..], userName[..separatorIndex]);
    }
}
