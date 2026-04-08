namespace System.Data.Services.Client;

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.OData;

/// <summary>
/// <see cref="DataServiceClientRequestMessage"/> implementation backed by <see cref="HttpClient"/>.
/// </summary>
public class HttpClientRequestMessage : DataServiceClientRequestMessage
{
    private readonly Dictionary<string, string> _headers;
    private readonly HttpClient _externalHttpClient;
    private readonly bool _useDefaultCredentials;
    private Uri _requestUrl;
    private string _effectiveHttpMethod;
    private ICredentials _credentials;
    private MemoryStream _requestStream;
    private CancellationTokenSource _activeRequestCancellationSource;
    private bool _requestSent;

    public HttpClientRequestMessage(DataServiceClientRequestMessageArgs args)
        : this(args, null)
    {
    }

    public HttpClientRequestMessage(DataServiceClientRequestMessageArgs args, HttpClient httpClient)
        : base(args?.ActualMethod ?? throw new ArgumentNullException(nameof(args)))
    {
        this._headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        this._effectiveHttpMethod = args.Method;
        this._requestUrl = args.RequestUri;
        this._useDefaultCredentials = args.UseDefaultCredentials;
        this._externalHttpClient = httpClient;

        foreach (KeyValuePair<string, string> header in args.Headers)
        {
            this.SetHeader(header.Key, header.Value);
        }
    }

    public override Uri Url
    {
        get { return this._requestUrl; }
        set { throw new NotSupportedException(); }
    }

    public override string Method
    {
        get { return this._effectiveHttpMethod; }
        set { throw new NotSupportedException(); }
    }

    public override IEnumerable<KeyValuePair<string, string>> Headers
    {
        get { return this._headers; }
    }

    public override ICredentials Credentials
    {
        get { return this._credentials; }
        set { this._credentials = value; }
    }

    public override int Timeout { get; set; }

    public override bool SendChunked { get; set; }

    public override string GetHeader(string headerName)
    {
        ArgumentException.ThrowIfNullOrEmpty(headerName);
        return this._headers.TryGetValue(headerName, out string value)
            ? value
            : null;
    }

    public override void SetHeader(string headerName, string headerValue)
    {
        ArgumentException.ThrowIfNullOrEmpty(headerName);
        this._headers[headerName] = headerValue;
    }

    public override Stream GetStream()
    {
        this.EnsureRequestNotSent();
        return this.GetOrCreateRequestStream();
    }

    public override void Abort()
    {
        this._activeRequestCancellationSource?.Cancel();
    }

    public override IAsyncResult BeginGetRequestStream(AsyncCallback callback, object state)
    {
        Task<Stream> task = CreateCompletedTask(this.GetStream(), state);
        RegisterCallback(task, callback);
        return task;
    }

    public override Stream EndGetRequestStream(IAsyncResult asyncResult)
    {
        return EndTask<Stream>(asyncResult);
    }

    public override IAsyncResult BeginGetResponse(AsyncCallback callback, object state)
    {
        Task<IODataResponseMessage> task = BeginTask(this.SendAsync, state);
        RegisterCallback(task, callback);
        return task;
    }

    public override IODataResponseMessage EndGetResponse(IAsyncResult asyncResult)
    {
        return EndTask<IODataResponseMessage>(asyncResult);
    }

    public override IODataResponseMessage GetResponse()
    {
        return this.SendAsync().GetAwaiter().GetResult();
    }

    private async Task<IODataResponseMessage> SendAsync()
    {
        this.EnsureRequestNotSent();
        this._requestSent = true;

        HttpRequestMessage requestMessage = this.CreateRequestMessage();
        HttpClient httpClient = this._externalHttpClient;
        bool ownsHttpClient = false;

        if (httpClient == null)
        {
            httpClient = this.CreateOwnedHttpClient();
            ownsHttpClient = true;
        }

        CancellationToken cancellationToken = CancellationToken.None;
        if (this._externalHttpClient != null && this.Timeout > 0)
        {
            this._activeRequestCancellationSource = new CancellationTokenSource(TimeSpan.FromSeconds(this.Timeout));
            cancellationToken = this._activeRequestCancellationSource.Token;
        }

        try
        {
            HttpResponseMessage responseMessage = await httpClient
                .SendAsync(requestMessage, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            return new HttpClientResponseMessage(responseMessage, requestMessage, ownsHttpClient ? httpClient : null);
        }
        catch (Exception exception) when (exception is HttpRequestException || exception is TaskCanceledException || exception is OperationCanceledException)
        {
            requestMessage.Dispose();
            if (ownsHttpClient)
            {
                httpClient.Dispose();
            }

            throw new DataServiceTransportException(null, exception);
        }
        finally
        {
            this._activeRequestCancellationSource?.Dispose();
            this._activeRequestCancellationSource = null;
        }
    }

    private HttpRequestMessage CreateRequestMessage()
    {
        var requestMessage = new HttpRequestMessage(new HttpMethod(this.ActualMethod), this._requestUrl);
        HttpContent content = this.CreateRequestContent();

        foreach (KeyValuePair<string, string> header in this._headers)
        {
            if (IsContentHeader(header.Key))
            {
                if (string.Equals(header.Key, "Content-Length", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (content == null)
                {
                    content = new ByteArrayContent(Array.Empty<byte>());
                }

                content.Headers.TryAddWithoutValidation(header.Key, header.Value);
                continue;
            }

            if (!requestMessage.Headers.TryAddWithoutValidation(header.Key, header.Value))
            {
                if (content == null)
                {
                    content = new ByteArrayContent(Array.Empty<byte>());
                }

                content.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }
        }

        if (this.SendChunked)
        {
            requestMessage.Headers.TransferEncodingChunked = true;
            if (content != null)
            {
                content.Headers.ContentLength = null;
            }
        }

        requestMessage.Content = content;
        return requestMessage;
    }

    private HttpContent CreateRequestContent()
    {
        if (this._requestStream != null && this._requestStream.Length > 0)
        {
            return new ByteArrayContent(this._requestStream.ToArray());
        }

        if (this._headers.ContainsKey("Content-Length") || this._headers.ContainsKey("Content-Type"))
        {
            return new ByteArrayContent(Array.Empty<byte>());
        }

        return null;
    }

    private HttpClient CreateOwnedHttpClient()
    {
        var handler = new HttpClientHandler();
        if (this._credentials != null)
        {
            handler.Credentials = this._credentials;
        }
        else if (this._useDefaultCredentials)
        {
            handler.UseDefaultCredentials = true;
        }

        var client = new HttpClient(handler, disposeHandler: true);
        if (this.Timeout > 0)
        {
            client.Timeout = TimeSpan.FromSeconds(this.Timeout);
        }

        return client;
    }

    private MemoryStream GetOrCreateRequestStream()
    {
        return this._requestStream ??= new MemoryStream();
    }

    private void EnsureRequestNotSent()
    {
        if (this._requestSent)
        {
            throw new InvalidOperationException("The request has already been sent.");
        }
    }

    private static bool IsContentHeader(string headerName)
    {
        return headerName.StartsWith("Content-", StringComparison.OrdinalIgnoreCase);
    }

    private static Task<T> CreateCompletedTask<T>(T result, object state)
    {
        var taskCompletionSource = new TaskCompletionSource<T>(state, TaskCreationOptions.RunContinuationsAsynchronously);
        taskCompletionSource.SetResult(result);
        return taskCompletionSource.Task;
    }

    private static Task<T> BeginTask<T>(Func<Task<T>> operation, object state)
    {
        var taskCompletionSource = new TaskCompletionSource<T>(state, TaskCreationOptions.RunContinuationsAsynchronously);
        _ = operation().ContinueWith(
            task =>
            {
                if (task.IsCanceled)
                {
                    taskCompletionSource.TrySetCanceled();
                }
                else if (task.IsFaulted)
                {
                    taskCompletionSource.TrySetException(task.Exception.InnerExceptions);
                }
                else
                {
                    taskCompletionSource.TrySetResult(task.Result);
                }
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

        return taskCompletionSource.Task;
    }

    private static T EndTask<T>(IAsyncResult asyncResult)
    {
        return ((Task<T>)asyncResult).GetAwaiter().GetResult();
    }

    private static void RegisterCallback(Task task, AsyncCallback callback)
    {
        if (callback == null)
        {
            return;
        }

        _ = task.ContinueWith(
            completedTask => callback(completedTask),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }
}
