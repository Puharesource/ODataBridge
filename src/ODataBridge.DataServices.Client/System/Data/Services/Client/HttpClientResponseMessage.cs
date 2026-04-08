namespace System.Data.Services.Client;

using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using Microsoft.Data.OData;

internal sealed class HttpClientResponseMessage : IODataResponseMessage, IDisposable
{
    private readonly Dictionary<string, string> _headers;
    private readonly HttpRequestMessage _requestMessage;
    private readonly HttpClient _ownedHttpClient;
    private HttpResponseMessage _responseMessage;

    internal HttpClientResponseMessage(HttpResponseMessage responseMessage, HttpRequestMessage requestMessage, HttpClient ownedHttpClient)
    {
        ArgumentNullException.ThrowIfNull(responseMessage);

        this._responseMessage = responseMessage;
        this._requestMessage = requestMessage;
        this._ownedHttpClient = ownedHttpClient;
        this._headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        this.SetHeaders(responseMessage.Headers);
        if (responseMessage.Content != null)
        {
            this.SetHeaders(responseMessage.Content.Headers);
        }
    }

    public IEnumerable<KeyValuePair<string, string>> Headers => this._headers;

    public int StatusCode
    {
        get { return (int)this._responseMessage.StatusCode; }
        set { throw new NotSupportedException(); }
    }

    public string GetHeader(string headerName)
    {
        ArgumentException.ThrowIfNullOrEmpty(headerName);
        if (this._headers.TryGetValue(headerName, out string result))
        {
            return result;
        }

        if (string.Equals(headerName, "Content-Length", StringComparison.Ordinal))
        {
            return "-1";
        }

        return null;
    }

    public void SetHeader(string headerName, string headerValue)
    {
        throw new NotSupportedException();
    }

    public Stream GetStream()
    {
        return this._responseMessage.Content == null
            ? Stream.Null
            : this._responseMessage.Content.ReadAsStreamAsync().GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        this._responseMessage?.Dispose();
        this._responseMessage = null;
        this._requestMessage?.Dispose();
        this._ownedHttpClient?.Dispose();
    }

    private void SetHeaders(IEnumerable<KeyValuePair<string, IEnumerable<string>>> headers)
    {
        foreach (KeyValuePair<string, IEnumerable<string>> header in headers)
        {
            this._headers[header.Key] = string.Join(", ", header.Value);
        }
    }
}
