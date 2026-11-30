using System.Collections.Concurrent;
using System.Collections.Generic;
using Unity.Collections;

namespace GAT
{
	public class NativeArrayPool<T> where T : struct
	{
		private readonly ConcurrentDictionary<int, ConcurrentStack<NativeArray<T>>> _buckets = new ConcurrentDictionary<int, ConcurrentStack<NativeArray<T>>>();

		public NativeArray<T> Rent(int minCapacity)
		{
			int num = NextPowerOfTwo(minCapacity);
			if (_buckets.TryGetValue(num, out var value) && value.TryPop(out var result))
			{
				return result;
			}
			return new NativeArray<T>(num, Allocator.Persistent);
		}

		public void Return(NativeArray<T> array)
		{
			if (array.IsCreated)
			{
				_buckets.GetOrAdd(array.Length, (int _) => new ConcurrentStack<NativeArray<T>>()).Push(array);
			}
		}

		public void DisposeAll()
		{
			foreach (KeyValuePair<int, ConcurrentStack<NativeArray<T>>> bucket in _buckets)
			{
				NativeArray<T> result;
				while (bucket.Value.TryPop(out result))
				{
					if (result.IsCreated)
					{
						result.Dispose();
					}
				}
			}
			_buckets.Clear();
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
