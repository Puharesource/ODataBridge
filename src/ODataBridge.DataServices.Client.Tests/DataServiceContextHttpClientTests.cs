using System.Collections.Generic;
using System.Data.Services.Client;
using System.IO;
using System.Net;
using System.Net.Http;

namespace ODataBridge.DataServices.Client.Tests;

using BridgeExtensions = ODataBridge.DataServices.Client.HttpClient.DataServiceContextHttpClientExtensions;
using BridgeSerialization = ODataBridge.DataServices.Client.HttpClient.Serialization;

public class DataServiceContextHttpClientTests
{
    [Fact]
    public void UseHttpClientTransportReturnsSameContext()
    {
        using var httpClient = new global::System.Net.Http.HttpClient(new StubHttpMessageHandler(_ => new(HttpStatusCode.OK)));
        var context = new DataServiceContext(new("https://example.test/"));

        var configuredContext = BridgeExtensions.UseHttpClientTransport(context, httpClient);

        Assert.Same(context, configuredContext);
    }

    [Fact]
    public void UseHttpClientTransportConfiguresOnMessageCreating()
    {
        using var httpClient = new global::System.Net.Http.HttpClient(new StubHttpMessageHandler(_ => new(HttpStatusCode.OK)));
        var context = BridgeExtensions.UseHttpClientTransport(new DataServiceContext(new("https://example.test/")), httpClient);
        Func<DataServiceClientRequestMessageArgs, DataServiceClientRequestMessage> onMessageCreating = context.Configurations.RequestPipeline.OnMessageCreating;

        var requestMessage = onMessageCreating(
            new(
                "GET",
                new("https://example.test/Customers"),
                useDefaultCredentials: false,
                usePostTunneling: false,
                headers: new Dictionary<string, string>()));

        Assert.IsType<BridgeSerialization.HttpClientRequestMessage>(requestMessage);
    }

    [Fact]
    public void ExternalHttpClientIsUsedForRequestExecution()
    {
        HttpRequestMessage? capturedRequest = null;
        using var httpClient = new global::System.Net.Http.HttpClient(new StubHttpMessageHandler(
            request =>
            {
                capturedRequest = request;
                return new(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"d\":[]}")
                };
            }));

        var context = BridgeExtensions.UseHttpClientTransport(new DataServiceContext(new("https://example.test/")), httpClient);
        Func<DataServiceClientRequestMessageArgs, DataServiceClientRequestMessage> onMessageCreating = context.Configurations.RequestPipeline.OnMessageCreating;
        var requestMessage = (BridgeSerialization.HttpClientRequestMessage)onMessageCreating(
            new(
                "GET",
                new("https://example.test/Customers"),
                useDefaultCredentials: false,
                usePostTunneling: false,
                headers: new Dictionary<string, string>()));

        var response = requestMessage.GetResponse();

        Assert.NotNull(capturedRequest);
        Assert.Equal(HttpMethod.Get, capturedRequest.Method);
        Assert.Equal("https://example.test/Customers", capturedRequest.RequestUri!.ToString());
        Assert.Equal((int)HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task DisposedRequestStreamStillSendsBufferedContent()
    {
        HttpRequestMessage? capturedRequest = null;
        using var httpClient = new global::System.Net.Http.HttpClient(new StubHttpMessageHandler(
            request =>
            {
                capturedRequest = request;
                return new(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"d\":[]}")
                };
            }));

        var context = BridgeExtensions.UseHttpClientTransport(new DataServiceContext(new("https://example.test/")), httpClient);
        Func<DataServiceClientRequestMessageArgs, DataServiceClientRequestMessage> onMessageCreating = context.Configurations.RequestPipeline.OnMessageCreating;
        var requestMessage = (BridgeSerialization.HttpClientRequestMessage)onMessageCreating(
            new(
                "POST",
                new("https://example.test/Customers"),
                useDefaultCredentials: false,
                usePostTunneling: false,
                headers: new Dictionary<string, string>
                {
                    ["Content-Type"] = "application/json"
                }));

        using (var stream = requestMessage.GetStream())
        using (var writer = new StreamWriter(stream))
        {
            writer.Write("{\"Name\":\"Alice\"}");
        }

        requestMessage.GetResponse();

        Assert.NotNull(capturedRequest);
        Assert.NotNull(capturedRequest.Content);
        Assert.Equal("{\"Name\":\"Alice\"}", await capturedRequest.Content.ReadAsStringAsync());
    }

    [Fact]
    public void CreateNtlmCredentialUsesExplicitDomain()
    {
        var credential = BridgeExtensions.CreateNtlmCredential("user", "password", "DOMAIN");

        Assert.Equal("user", credential.UserName);
        Assert.Equal("password", credential.Password);
        Assert.Equal("DOMAIN", credential.Domain);
    }

    [Fact]
    public void CreateNtlmCredentialParsesDomainQualifiedUserName()
    {
        var credential = BridgeExtensions.CreateNtlmCredential(@"DOMAIN\user", "password");

        Assert.Equal("user", credential.UserName);
        Assert.Equal("password", credential.Password);
        Assert.Equal("DOMAIN", credential.Domain);
    }

    [Fact]
    public void CreateNtlmHttpClientHandlerAssignsCredentials()
    {
        var handler = BridgeExtensions.CreateNtlmHttpClientHandler("user", "password", "DOMAIN");

        var credential = Assert.IsType<NetworkCredential>(handler.Credentials);
        Assert.Equal("user", credential.UserName);
        Assert.Equal("password", credential.Password);
        Assert.Equal("DOMAIN", credential.Domain);
        Assert.False(handler.UseDefaultCredentials);
    }

    [Fact]
    public void ResponseStatusCodeRemainsAvailableAfterDispose()
    {
        using var requestMessage = new HttpRequestMessage(HttpMethod.Get, "https://example.test/Customers");
        using var responseMessage = new HttpResponseMessage(HttpStatusCode.Accepted)
        {
            Content = new StringContent("{\"d\":[]}")
        };

        var wrapper = new ODataBridge.DataServices.Client.HttpClient.HttpClientResponseMessage(responseMessage, requestMessage, ownedHttpClient: null);
        wrapper.Dispose();

        Assert.Equal((int)HttpStatusCode.Accepted, wrapper.StatusCode);
    }

    [Fact]
    public void ResponseStreamRemainsReadableAfterWrapperDispose()
    {
        using var requestMessage = new HttpRequestMessage(HttpMethod.Get, "https://example.test/Customers");
        using var responseMessage = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent([1, 2, 3, 4])
        };

        var wrapper = new ODataBridge.DataServices.Client.HttpClient.HttpClientResponseMessage(responseMessage, requestMessage, ownedHttpClient: null);
        using var stream = wrapper.GetStream();

        wrapper.Dispose();

        using var memoryStream = new MemoryStream();
        stream.CopyTo(memoryStream);

        Assert.Equal(new byte[] { 1, 2, 3, 4 }, memoryStream.ToArray());
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responseFactory) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(responseFactory(request));
        }
    }
}
