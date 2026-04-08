using System.Data.Services.Client;

namespace ODataBridge.DataServices.Client.Tests;

public class DataServiceAsyncTaskAdapterTests
{
    [Fact]
    public async Task FromAsyncCompletesWithEndedResult()
    {
        var operation = new ControlledAsyncOperation<int>(() => 42);

        Task<int> task = DataServiceAsyncTaskAdapter.FromAsync(
            operation.Begin,
            operation.End,
            operation.Cancel,
            CancellationToken.None);

        operation.Complete();

        int result = await task;

        Assert.Equal(42, result);
        Assert.False(operation.CancelCalled);
    }

    [Fact]
    public async Task FromAsyncCancelsUnderlyingRequestWhenTokenIsCanceled()
    {
        var cancellationTokenSource = new CancellationTokenSource();
        var operation = new ControlledAsyncOperation<int>(() => throw new OperationCanceledException());

        Task<int> task = DataServiceAsyncTaskAdapter.FromAsync(
            operation.Begin,
            operation.End,
            operation.Cancel,
            cancellationTokenSource.Token);

        cancellationTokenSource.Cancel();
        operation.Complete();

        await Assert.ThrowsAsync<TaskCanceledException>(async () => await task);
        Assert.True(operation.CancelCalled);
    }

    [Fact]
    public void FromAsyncReturnsCanceledTaskWhenTokenIsAlreadyCanceled()
    {
        using var cancellationTokenSource = new CancellationTokenSource();
        cancellationTokenSource.Cancel();
        var operation = new ControlledAsyncOperation<int>(() => 42);

        Task<int> task = DataServiceAsyncTaskAdapter.FromAsync(
            operation.Begin,
            operation.End,
            operation.Cancel,
            cancellationTokenSource.Token);

        Assert.True(task.IsCanceled);
        Assert.False(operation.BeginCalled);
    }

    private sealed class ControlledAsyncOperation<TResult>(Func<TResult> endResultFactory)
    {
        private readonly Func<TResult> _endResultFactory = endResultFactory;
        private AsyncCallback? _callback;

        public bool BeginCalled { get; private set; }

        public bool CancelCalled { get; private set; }

        public IAsyncResult Begin(AsyncCallback callback, object state)
        {
            this.BeginCalled = true;
            this._callback = callback;
            return this._asyncResult;
        }

        public TResult End(IAsyncResult asyncResult)
        {
            Assert.Same(this._asyncResult, asyncResult);
            return this._endResultFactory();
        }

        public void Cancel(IAsyncResult asyncResult)
        {
            Assert.Same(this._asyncResult, asyncResult);
            this.CancelCalled = true;
        }

        public void Complete()
        {
            this._asyncResult.Complete();
            this._callback?.Invoke(this._asyncResult);
        }

        private readonly ControlledAsyncResult _asyncResult = new();
    }

    private sealed class ControlledAsyncResult : IAsyncResult
    {
        private readonly ManualResetEvent _completionEvent = new(initialState: false);

        public object? AsyncState => null;

        public WaitHandle AsyncWaitHandle => this._completionEvent;

        public bool CompletedSynchronously => false;

        public bool IsCompleted { get; private set; }

        public void Complete()
        {
            this.IsCompleted = true;
            this._completionEvent.Set();
        }
    }
}
