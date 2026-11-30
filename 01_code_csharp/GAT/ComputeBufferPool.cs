using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using UnityEngine;

namespace GAT
{
	public sealed class ComputeBufferPool
	{
		private readonly struct PoolKey : IEquatable<PoolKey>
		{
			private readonly int _stride;

			private readonly ComputeBufferType _bufferType;

			public PoolKey(int stride, ComputeBufferType bufferType)
			{
				_stride = stride;
				_bufferType = bufferType;
			}

			public bool Equals(PoolKey other)
			{
				if (_stride == other._stride)
				{
					return _bufferType == other._bufferType;
				}
				return false;
			}

			public override bool Equals(object obj)
			{
				if (obj is PoolKey other)
				{
					return Equals(other);
				}
				return false;
			}

			public override int GetHashCode()
			{
				return (_stride * 397) ^ (int)_bufferType;
			}
		}

		private static readonly object SharedPoolsLock = new object();

		private static readonly Dictionary<PoolKey, ComputeBufferPool> SharedPools = new Dictionary<PoolKey, ComputeBufferPool>();

		private readonly int _stride;

		private readonly ComputeBufferType _bufferType;

		private readonly ConcurrentDictionary<int, ConcurrentStack<ComputeBuffer>> _buckets = new ConcurrentDictionary<int, ConcurrentStack<ComputeBuffer>>();

		private readonly ConcurrentDictionary<ComputeBuffer, byte> _rentedBuffers = new ConcurrentDictionary<ComputeBuffer, byte>();

		private bool _disposed;

		private ComputeBufferPool(int stride, ComputeBufferType bufferType)
		{
			_stride = stride;
			_bufferType = bufferType;
		}

		public static ComputeBufferPool GetShared(int stride, ComputeBufferType bufferType)
		{
			PoolKey key = new PoolKey(stride, bufferType);
			lock (SharedPoolsLock)
			{
				if (SharedPools.TryGetValue(key, out var value) && !value._disposed)
				{
					return value;
				}
				value?.DisposeAll();
				value = new ComputeBufferPool(stride, bufferType);
				SharedPools[key] = value;
				return value;
			}
		}

		public static void DisposeAllShared()
		{
			List<ComputeBufferPool> list;
			lock (SharedPoolsLock)
			{
				list = new List<ComputeBufferPool>(SharedPools.Values);
				SharedPools.Clear();
			}
			for (int i = 0; i < list.Count; i++)
			{
				list[i].DisposeAll();
			}
		}

		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
		private static void ResetSharedPools()
		{
			DisposeAllShared();
		}

		public ComputeBuffer Rent(int minCapacity)
		{
			int num = NextPowerOfTwo(minCapacity);
			if (_buckets.TryGetValue(num, out var value) && value.TryPop(out var result))
			{
				_rentedBuffers.TryAdd(result, 0);
				return result;
			}
			ComputeBuffer computeBuffer = new ComputeBuffer(num, _stride, _bufferType);
			_rentedBuffers.TryAdd(computeBuffer, 0);
			return computeBuffer;
		}

		public void Return(ComputeBuffer buffer)
		{
			if (buffer == null || !_rentedBuffers.TryRemove(buffer, out var _))
			{
				return;
			}
			if (_disposed)
			{
				buffer.Release();
				return;
			}
			_buckets.GetOrAdd(buffer.count, (int _) => new ConcurrentStack<ComputeBuffer>()).Push(buffer);
		}

		public void Release(ComputeBuffer buffer)
		{
			if (buffer != null && _rentedBuffers.TryRemove(buffer, out var _))
			{
				buffer.Release();
			}
		}

		public void DisposeAll()
		{
			_disposed = true;
			foreach (KeyValuePair<int, ConcurrentStack<ComputeBuffer>> bucket in _buckets)
			{
				ComputeBuffer result;
				while (bucket.Value.TryPop(out result))
				{
					result?.Release();
				}
			}
			_buckets.Clear();
			foreach (ComputeBuffer key in _rentedBuffers.Keys)
			{
				key?.Release();
			}
			_rentedBuffers.Clear();
		}

		private static int NextPowerOfTwo(int n)
		{
			if (n <= 1)
			{
				return 1;
			}
			n--;
			n |= n >> 1;
			n |= n >> 2;
			n |= n >> 4;
			n |= n >> 8;
			n |= n >> 16;
			return n + 1;
		}
	}
}
