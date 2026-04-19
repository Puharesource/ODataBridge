namespace ODataBridge.DataServices.Client.HttpClient;

using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.OData;

internal sealed class HttpClientResponseMessage : IODataResponseMessage, IDisposable
{
    private readonly Dictionary<string, string> _headers;
    private readonly HttpRequestMessage _requestMessage;
    private readonly HttpClient? _ownedHttpClient;
    private readonly int _statusCode;
    private HttpResponseMessage? _responseMessage;
    private Stream? _responseStream;
    private bool _resourcesOwnedByResponseStream;

    internal HttpClientResponseMessage(HttpResponseMessage responseMessage, HttpRequestMessage requestMessage, HttpClient? ownedHttpClient)
    {
        ArgumentNullException.ThrowIfNull(responseMessage);

        _responseMessage = responseMessage;
        _requestMessage = requestMessage;
        _ownedHttpClient = ownedHttpClient;
        _statusCode = (int)responseMessage.StatusCode;
        _headers = new(StringComparer.OrdinalIgnoreCase);
        SetHeaders(responseMessage.Headers);
        if (responseMessage.Content != null)
        {
            SetHeaders(responseMessage.Content.Headers);
        }
    }

    public IEnumerable<KeyValuePair<string, string>> Headers => _headers;

    public int StatusCode
    {
        get => _statusCode;
        set => throw new NotSupportedException();
    }

    public string? GetHeader(string headerName)
    {
        ArgumentException.ThrowIfNullOrEmpty(headerName);
        if (_headers.TryGetValue(headerName, out var result))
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
        if (_responseStream is not null)
        {
            return _responseStream;
        }

        var responseMessage = _responseMessage ?? throw new ObjectDisposedException(nameof(HttpClientResponseMessage));

        if (responseMessage.Content == null)
        {
            _responseStream = Stream.Null;
            return _responseStream;
        }

        var responseStream = responseMessage.Content.ReadAsStreamAsync().GetAwaiter().GetResult();
        _resourcesOwnedByResponseStream = true;
        _responseStream = new ResponseStream(responseStream, DisposeOwnedResources);

        return _responseStream;
    }

    public void Dispose()
    {
        if (_resourcesOwnedByResponseStream)
        {
            return;
        }

        DisposeOwnedResources();
    }

    private void SetHeaders(IEnumerable<KeyValuePair<string, IEnumerable<string>>> headers)
    {
        foreach (var header in headers)
        {
            _headers[header.Key] = string.Join(", ", header.Value);
        }
    }

    private void DisposeOwnedResources()
    {
        _responseMessage?.Dispose();
        _responseMessage = null;
        _requestMessage.Dispose();
        _ownedHttpClient?.Dispose();
    }

    private sealed class ResponseStream(Stream innerStream, Action disposeAction) : Stream
    {
        private readonly Stream _innerStream = innerStream;
        private readonly Action _disposeAction = disposeAction;
        private bool _disposed;

        public override bool CanRead => _innerStream.CanRead;

        public override bool CanSeek => _innerStream.CanSeek;

        public override bool CanWrite => _innerStream.CanWrite;

        public override long Length => _innerStream.Length;

        public override long Position
        {
            get => _innerStream.Position;
            set => _innerStream.Position = value;
        }

        public override void Flush() => _innerStream.Flush();

        public override int Read(byte[] buffer, int offset, int count) => _innerStream.Read(buffer, offset, count);

        public override long Seek(long offset, SeekOrigin origin) => _innerStream.Seek(offset, origin);

        public override void SetLength(long value) => _innerStream.SetLength(value);

        public override void Write(byte[] buffer, int offset, int count) => _innerStream.Write(buffer, offset, count);

        public override int Read(Span<byte> buffer) => _innerStream.Read(buffer);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            _innerStream.ReadAsync(buffer, cancellationToken);

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            _innerStream.ReadAsync(buffer, offset, count, cancellationToken);

        public override void Write(ReadOnlySpan<byte> buffer) => _innerStream.Write(buffer);

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            _innerStream.WriteAsync(buffer, cancellationToken);

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            _innerStream.WriteAsync(buffer, offset, count, cancellationToken);

        protected override void Dispose(bool disposing)
        {
            if (!disposing || _disposed)
            {
                base.Dispose(disposing);
                return;
            }

            _disposed = true;

            try
            {
                _innerStream.Dispose();
            }
            finally
            {
                _disposeAction();
            }

            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            if (_disposed)
            {
                await base.DisposeAsync().ConfigureAwait(false);
                return;
            }

            _disposed = true;

            try
            {
                await _innerStream.DisposeAsync().ConfigureAwait(false);
            }
            finally
            {
                _disposeAction();
            }

            await base.DisposeAsync().ConfigureAwait(false);
        }
    }
}
