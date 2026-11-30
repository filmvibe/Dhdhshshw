using System;

namespace GAT
{
	public class FlowField : IDisposable
	{
		public const int FLOW_BUCKET_COUNT = 8192;

		public const int FLOW_BUCKET_MAX = 4;

		public const int FLOW_COUNTS_PER_UINT = 8;

		public readonly byte id;

		public readonly int cells;

		private bool disposed;

		public event Action<FlowField> OnDisposed;

		public FlowField(byte _id, int _cells)
		{
			id = _id;
			cells = _cells;
		}

		public void Dispose()
		{
			if (!disposed)
			{
				disposed = true;
				OnDisposed?.Invoke(this);
				OnDisposed = null;
			}
		}
	}
}
