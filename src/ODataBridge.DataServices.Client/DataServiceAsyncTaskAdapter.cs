namespace ODataBridge.DataServices.Client.HttpClient;

using System;
using System.Threading;
using System.Threading.Tasks;

internal static class DataServiceAsyncTaskAdapter
{
    internal static Task<TResult> FromAsync<TResult>(
        Func<AsyncCallback?, object?, IAsyncResult> begin,
        Func<IAsyncResult, TResult> end,
        Action<IAsyncResult> cancel,
        CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<TResult>(cancellationToken);
        }

        var taskCompletionSource = new TaskCompletionSource<TResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationTokenRegistration cancellationRegistration = default;

        try
        {
            var asyncResult = begin(
                result =>
                {
                    try
                    {
                        var response = end(result);
                        taskCompletionSource.TrySetResult(response);
                    }
                    catch (Exception) when (cancellationToken.IsCancellationRequested)
                    {
                        taskCompletionSource.TrySetCanceled(cancellationToken);
                    }
                    catch (Exception exception)
                    {
                        taskCompletionSource.TrySetException(exception);
                    }
                    finally
                    {
                        cancellationRegistration.Dispose();
                    }
                },
                null);

            if (cancellationToken.CanBeCanceled)
            {
                cancellationRegistration = cancellationToken.Register(
                    state =>
                    {
                        if (state is not IAsyncResult asyncResult)
                        {
                            return;
                        }

                        try
                        {
                            cancel(asyncResult);
                        }
                        catch
                        {
                            // Cancellation is best-effort; the callback path completes the task.
                        }
                    },
                    asyncResult,
                    useSynchronizationContext: false);
            }
        }
        catch (Exception exception)
        {
            cancellationRegistration.Dispose();
            taskCompletionSource.TrySetException(exception);
        }

        return taskCompletionSource.Task;
    }
}
