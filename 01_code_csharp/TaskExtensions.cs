using System;
using System.Threading;
using System.Threading.Tasks;

public static class TaskExtensions
{
	public static async Task<T> WaitOrCancel<T>(this Task<T> task, CancellationToken token)
	{
		token.ThrowIfCancellationRequested();
		await Task.WhenAny(task, token.WhenCanceled());
		token.ThrowIfCancellationRequested();
		return await task;
	}

	public static async Task WaitOrCancel(this Task task, CancellationToken token)
	{
		token.ThrowIfCancellationRequested();
		await Task.WhenAny(task, token.WhenCanceled());
		token.ThrowIfCancellationRequested();
	}

	public static Task WhenCanceled(this CancellationToken cancellationToken)
	{
		TaskCompletionSource<bool> taskCompletionSource = new TaskCompletionSource<bool>();
		cancellationToken.Register((object s) =>
		{
			((TaskCompletionSource<bool>)s).SetResult(result: true);
		}, taskCompletionSource);
		return taskCompletionSource.Task;
	}

	public static async Task<T> TimeoutAfter<T>(this Task<T> task, TimeSpan timeout, CancellationToken cancellationToken)
	{
		using CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		Task timeoutTask = Task.Delay(timeout, timeoutCts.Token);
		if (await Task.WhenAny(task, timeoutTask) == timeoutTask)
		{
			throw new TimeoutException();
		}
		timeoutCts.Cancel();
		return await task;
	}
}
