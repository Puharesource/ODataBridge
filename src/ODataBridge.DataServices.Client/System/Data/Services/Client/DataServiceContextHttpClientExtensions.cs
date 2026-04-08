namespace System.Data.Services.Client;

using System;
using System.Net.Http;

public static class DataServiceContextHttpClientExtensions
{
    public static DataServiceContext UseHttpClientTransport(this DataServiceContext context, HttpClient httpClient)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(httpClient);

        context.Configurations.RequestPipeline.OnMessageCreating = args => new HttpClientRequestMessage(args, httpClient);
        return context;
    }
}
