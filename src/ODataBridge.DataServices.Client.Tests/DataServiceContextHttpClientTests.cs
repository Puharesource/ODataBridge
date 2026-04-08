using System.Collections.Generic;
using System.Data.Services.Client;
using System.Net;
using System.Net.Http;

namespace ODataBridge.DataServices.Client.Tests;

public class DataServiceContextHttpClientTests
{
    [Fact]
    public void UseHttpClientTransportReturnsSameContext()
    {
        using var httpClient = new HttpClient(new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));
        var context = new DataServiceContext(new Uri("https://example.test/"));

        DataServiceContext configuredContext = context.UseHttpClientTransport(httpClient);

        Assert.Same(context, configuredContext);
    }

    [Fact]
    public void UseHttpClientTransportConfiguresOnMessageCreating()
    {
        using var httpClient = new HttpClient(new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));
        var context = new DataServiceContext(new Uri("https://example.test/")).UseHttpClientTransport(httpClient);
        Func<DataServiceClientRequestMessageArgs, DataServiceClientRequestMessage> onMessageCreating = context.Configurations.RequestPipeline.OnMessageCreating;

        var requestMessage = onMessageCreating(
            new DataServiceClientRequestMessageArgs(
                "GET",
                new Uri("https://example.test/Customers"),
                useDefaultCredentials: false,
                usePostTunneling: false,
                headers: new Dictionary<string, string>()));

        Assert.IsType<HttpClientRequestMessage>(requestMessage);
    }

    [Fact]
    public void ExternalHttpClientIsUsedForRequestExecution()
    {
        HttpRequestMessage? capturedRequest = null;
        using var httpClient = new HttpClient(new StubHttpMessageHandler(
            request =>
            {
                capturedRequest = request;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"d\":[]}")
                };
            }));

        var context = new DataServiceContext(new Uri("https://example.test/")).UseHttpClientTransport(httpClient);
        Func<DataServiceClientRequestMessageArgs, DataServiceClientRequestMessage> onMessageCreating = context.Configurations.RequestPipeline.OnMessageCreating;
        var requestMessage = (HttpClientRequestMessage)onMessageCreating(
            new DataServiceClientRequestMessageArgs(
                "GET",
                new Uri("https://example.test/Customers"),
                useDefaultCredentials: false,
                usePostTunneling: false,
                headers: new Dictionary<string, string>()));

        var response = requestMessage.GetResponse();

        Assert.NotNull(capturedRequest);
        Assert.Equal(HttpMethod.Get, capturedRequest.Method);
        Assert.Equal("https://example.test/Customers", capturedRequest.RequestUri!.ToString());
        Assert.Equal((int)HttpStatusCode.OK, response.StatusCode);
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responseFactory) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(responseFactory(request));
        }
    }
}
