namespace ODataBridge.DataServices.Client.HttpClient.Serialization;

using System;
using System.Collections.Generic;
using System.Data.Services.Client;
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
    private readonly HttpClient? _externalHttpClient;
    private readonly bool _useDefaultCredentials;
    private readonly Uri _requestUrl;
    private readonly string _effectiveHttpMethod;
    private ICredentials? _credentials;
    private RequestContentStream? _requestStream;
    private CancellationTokenSource? _activeRequestCancellationSource;
    private bool _requestSent;

    public HttpClientRequestMessage(DataServiceClientRequestMessageArgs args, HttpClient? httpClient = null)
        : base(args?.ActualMethod ?? throw new ArgumentNullException(nameof(args)))
    {
        _headers = new(StringComparer.OrdinalIgnoreCase);
        _effectiveHttpMethod = args.Method;
        _requestUrl = args.RequestUri;
        _useDefaultCredentials = args.UseDefaultCredentials;
        _externalHttpClient = httpClient;

        foreach (var header in args.Headers)
        {
            SetHeader(header.Key, header.Value);
        }
    }

    public override Uri Url
    {
        get => _requestUrl;
        set => throw new NotSupportedException();
    }

    public override string Method
    {
        get => _effectiveHttpMethod;
        set => throw new NotSupportedException();
    }

    public override IEnumerable<KeyValuePair<string, string>> Headers => _headers;

    public override ICredentials Credentials
    {
        get => _credentials!;
        set => _credentials = value;
    }

    public override string? GetHeader(string headerName)
    {
        ArgumentException.ThrowIfNullOrEmpty(headerName);
        return _headers.GetValueOrDefault(headerName);
    }

    public override void SetHeader(string headerName, string headerValue)
    {
        ArgumentException.ThrowIfNullOrEmpty(headerName);
        _headers[headerName] = headerValue;
    }

    public override Stream GetStream()
    {
        EnsureRequestNotSent();
        return GetOrCreateRequestStream();
    }

    public override void Abort()
    {
        _activeRequestCancellationSource?.Cancel();
    }

    public override IAsyncResult BeginGetRequestStream(AsyncCallback? callback, object? state)
    {
        var task = CreateCompletedTask(GetStream(), state);
        RegisterCallback(task, callback);
        return task;
    }

    public override Stream EndGetRequestStream(IAsyncResult asyncResult)
    {
        return EndTask<Stream>(asyncResult);
    }

    public override IAsyncResult BeginGetResponse(AsyncCallback? callback, object? state)
    {
        var task = BeginTask(SendAsync, state);
        RegisterCallback(task, callback);
        return task;
    }

    public override IODataResponseMessage EndGetResponse(IAsyncResult asyncResult)
    {
        return EndTask<IODataResponseMessage>(asyncResult);
    }

    public IODataResponseMessage GetResponse()
    {
        return SendAsync().GetAwaiter().GetResult();
    }

    private async Task<IODataResponseMessage> SendAsync()
    {
        EnsureRequestNotSent();
        _requestSent = true;

        var requestMessage = CreateRequestMessage();
        var httpClient = _externalHttpClient;
        var ownsHttpClient = false;

        if (httpClient == null)
        {
            httpClient = CreateOwnedHttpClient();
            ownsHttpClient = true;
        }

        var cancellationToken = CancellationToken.None;

        try
        {
            var responseMessage = await httpClient
                .SendAsync(requestMessage, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            return new HttpClientResponseMessage(responseMessage, requestMessage, ownsHttpClient ? httpClient : null);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or OperationCanceledException)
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
            _activeRequestCancellationSource?.Dispose();
            _activeRequestCancellationSource = null;
        }
    }

    private HttpRequestMessage CreateRequestMessage()
    {
        var requestMessage = new HttpRequestMessage(new(ActualMethod), _requestUrl);
        var content = CreateRequestContent();

        foreach (var header in _headers)
        {
            if (IsContentHeader(header.Key))
            {
                if (string.Equals(header.Key, "Content-Length", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (content == null)
                {
                    content = new ByteArrayContent([]);
                }

                content.Headers.TryAddWithoutValidation(header.Key, header.Value);
                continue;
            }

            if (!requestMessage.Headers.TryAddWithoutValidation(header.Key, header.Value))
            {
                if (content == null)
                {
                    content = new ByteArrayContent([]);
                }

                content.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }
        }

        requestMessage.Content = content;
        return requestMessage;
    }

    private HttpContent? CreateRequestContent()
    {
        if (_requestStream is { Length: > 0 })
        {
            return new ByteArrayContent(_requestStream.ToArray());
        }

        if (_headers.ContainsKey("Content-Length") || _headers.ContainsKey("Content-Type"))
        {
            return new ByteArrayContent([]);
        }

        return null;
    }

    private HttpClient CreateOwnedHttpClient()
    {
        var handler = new HttpClientHandler();
        if (_credentials != null)
        {
            handler.Credentials = _credentials;
        }
        else if (_useDefaultCredentials)
        {
            handler.UseDefaultCredentials = true;
        }

        var client = new HttpClient(handler, disposeHandler: true);
        return client;
    }

    private RequestContentStream GetOrCreateRequestStream()
    {
        return _requestStream ??= new();
    }

    private void EnsureRequestNotSent()
    {
        if (_requestSent)
        {
            throw new InvalidOperationException("The request has already been sent.");
        }
    }

    private static bool IsContentHeader(string headerName)
    {
        return headerName.StartsWith("Content-", StringComparison.OrdinalIgnoreCase);
    }

    private static Task<T> CreateCompletedTask<T>(T result, object? state)
    {
        var taskCompletionSource = new TaskCompletionSource<T>(state, TaskCreationOptions.RunContinuationsAsynchronously);
        taskCompletionSource.SetResult(result);
        return taskCompletionSource.Task;
    }

    private static Task<T> BeginTask<T>(Func<Task<T>> operation, object? state)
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

    private static void RegisterCallback(Task task, AsyncCallback? callback)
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

    private sealed class RequestContentStream : MemoryStream
    {
        protected override void Dispose(bool disposing)
        {
            // The OData client disposes the request stream before the transport sends it.
            // Keep the buffer readable so CreateRequestContent can still materialize the body.
        }
    }
}
