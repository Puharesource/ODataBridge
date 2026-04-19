namespace ODataBridge.DataServices.Client.HttpClient;

using System;
using System.Collections.Generic;
using System.Data.Services.Client;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

public static class DataServiceContextAsyncExtensions
{
    public static Task<QueryOperationResponse<TElement>> ExecuteAsync<TElement>(
        this DataServiceQuery<TElement> query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        return DataServiceAsyncTaskAdapter.FromAsync(
            begin: query.BeginExecute,
            end: asyncResult => EnsureQueryResponse(query.EndExecute(asyncResult)),
            cancel: asyncResult => GetContext(query).CancelRequest(asyncResult),
            cancellationToken: cancellationToken);
    }

    public static async Task<List<TElement>> ToListAsync<TElement>(
        this DataServiceQuery<TElement> query,
        CancellationToken cancellationToken = default)
    {
        var response = await query.ExecuteAsync(cancellationToken).ConfigureAwait(false);

        return [.. response];
    }

    public static Task<QueryOperationResponse<TElement>> ExecuteAsync<TElement>(
        this DataServiceContext context,
        Uri requestUri,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(requestUri);

        return DataServiceAsyncTaskAdapter.FromAsync(
            begin: (callback, state) => context.BeginExecute<TElement>(requestUri, callback, state),
            end: asyncResult => EnsureQueryResponse(context.EndExecute<TElement>(asyncResult)),
            cancel: context.CancelRequest,
            cancellationToken: cancellationToken);
    }

    public static Task<QueryOperationResponse<TElement>> ExecuteAsync<TElement>(
        this DataServiceContext context,
        DataServiceQueryContinuation<TElement> continuation,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(continuation);

        return DataServiceAsyncTaskAdapter.FromAsync(
            begin: (callback, state) => context.BeginExecute(continuation, callback, state),
            end: asyncResult => EnsureQueryResponse(context.EndExecute<TElement>(asyncResult)),
            cancel: context.CancelRequest,
            cancellationToken: cancellationToken);
    }

    public static Task ExecuteAsync(
        this DataServiceContext context,
        Uri requestUri,
        string httpMethod,
        params OperationParameter[] operationParameters)
    {
        return context.ExecuteAsync(requestUri, httpMethod, CancellationToken.None, operationParameters);
    }

    public static async Task ExecuteAsync(
        this DataServiceContext context,
        Uri requestUri,
        string httpMethod,
        CancellationToken cancellationToken,
        params OperationParameter[] operationParameters)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(requestUri);
        ArgumentException.ThrowIfNullOrEmpty(httpMethod);
        ArgumentNullException.ThrowIfNull(operationParameters);

        await DataServiceAsyncTaskAdapter.FromAsync(
            begin: (callback, state) => context.BeginExecute(requestUri, callback, state, httpMethod, operationParameters),
            end: asyncResult =>
            {
                context.EndExecute(asyncResult);
                return true;
            },
            cancel: context.CancelRequest,
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    public static Task<DataServiceResponse> SaveChangesAsync(
        this DataServiceContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        return DataServiceAsyncTaskAdapter.FromAsync(
            begin: context.BeginSaveChanges,
            end: context.EndSaveChanges,
            cancel: context.CancelRequest,
            cancellationToken: cancellationToken);
    }

    public static Task<DataServiceResponse> SaveChangesAsync(
        this DataServiceContext context,
        SaveChangesOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        return DataServiceAsyncTaskAdapter.FromAsync(
            begin: (callback, state) => context.BeginSaveChanges(options, callback, state),
            end: context.EndSaveChanges,
            cancel: context.CancelRequest,
            cancellationToken: cancellationToken);
    }

    public static Task<QueryOperationResponse> LoadPropertyAsync(
        this DataServiceContext context,
        object entity,
        string propertyName,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentException.ThrowIfNullOrEmpty(propertyName);

        return DataServiceAsyncTaskAdapter.FromAsync(
            begin: (callback, state) => context.BeginLoadProperty(entity, propertyName, callback, state),
            end: context.EndLoadProperty,
            cancel: context.CancelRequest,
            cancellationToken: cancellationToken);
    }

    public static Task<QueryOperationResponse> LoadPropertyAsync(
        this DataServiceContext context,
        object entity,
        string propertyName,
        Uri nextLinkUri,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentException.ThrowIfNullOrEmpty(propertyName);
        ArgumentNullException.ThrowIfNull(nextLinkUri);

        return DataServiceAsyncTaskAdapter.FromAsync(
            begin: (callback, state) => context.BeginLoadProperty(entity, propertyName, nextLinkUri, callback, state),
            end: context.EndLoadProperty,
            cancel: context.CancelRequest,
            cancellationToken: cancellationToken);
    }

    public static Task<QueryOperationResponse> LoadPropertyAsync(
        this DataServiceContext context,
        object entity,
        string propertyName,
        DataServiceQueryContinuation continuation,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentException.ThrowIfNullOrEmpty(propertyName);
        ArgumentNullException.ThrowIfNull(continuation);

        return DataServiceAsyncTaskAdapter.FromAsync(
            begin: (callback, state) => context.BeginLoadProperty(entity, propertyName, continuation, callback, state),
            end: context.EndLoadProperty,
            cancel: context.CancelRequest,
            cancellationToken: cancellationToken);
    }

    public static Task<DataServiceStreamResponse> GetReadStreamAsync(
        this DataServiceContext context,
        object entity,
        DataServiceRequestArgs args,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentNullException.ThrowIfNull(args);

        return DataServiceAsyncTaskAdapter.FromAsync(
            begin: (callback, state) => context.BeginGetReadStream(entity, args, callback, state),
            end: context.EndGetReadStream,
            cancel: context.CancelRequest,
            cancellationToken: cancellationToken);
    }

    public static Task<DataServiceStreamResponse> GetReadStreamAsync(
        this DataServiceContext context,
        object entity,
        string name,
        DataServiceRequestArgs args,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(args);

        return DataServiceAsyncTaskAdapter.FromAsync(
            begin: (callback, state) => context.BeginGetReadStream(entity, name, args, callback, state),
            end: context.EndGetReadStream,
            cancel: context.CancelRequest,
            cancellationToken: cancellationToken);
    }

    public static Task<DataServiceResponse> ExecuteBatchAsync(
        this DataServiceContext context,
        params DataServiceRequest[] queries)
    {
        return context.ExecuteBatchAsync(CancellationToken.None, queries);
    }

    public static Task<DataServiceResponse> ExecuteBatchAsync(
        this DataServiceContext context,
        CancellationToken cancellationToken,
        params DataServiceRequest[] queries)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(queries);

        return DataServiceAsyncTaskAdapter.FromAsync(
            begin: (callback, state) => context.BeginExecuteBatch(callback, state, queries),
            end: context.EndExecuteBatch,
            cancel: context.CancelRequest,
            cancellationToken: cancellationToken);
    }

    private static QueryOperationResponse<TElement> EnsureQueryResponse<TElement>(IEnumerable<TElement> response)
    {
        if (response is not QueryOperationResponse<TElement> queryOperationResponse)
        {
            throw new InvalidOperationException("Expected a QueryOperationResponse from the data service query.");
        }

        return queryOperationResponse;
    }

    private static DataServiceContext GetContext<TElement>(DataServiceQuery<TElement> query)
    {
        object? provider = query.Provider;
        var contextProperty = provider?.GetType().GetProperty("Context", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (contextProperty?.GetValue(provider) is not DataServiceContext context)
        {
            throw new InvalidOperationException("The query provider is not associated with a DataServiceContext.");
        }

        return context;
    }
}
