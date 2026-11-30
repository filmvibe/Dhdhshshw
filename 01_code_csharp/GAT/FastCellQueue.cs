using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace GAT
{
	public class FastCellQueue
	{
		private readonly RingBuffer<uint2> _deque = new RingBuffer<uint2>(4096);

		private readonly HashSet<uint> _inQueue = new HashSet<uint>(4096);

		public int Count => _deque.Count;

		public void Clear()
		{
			_deque.Clear();
			_inQueue.Clear();
		}

		public void AddToFront(uint2 item)
		{
			if (_inQueue.Add(item.x))
			{
				_deque.AddToFront(item);
			}
		}

		public void AddToBack(uint2 item)
		{
			if (_inQueue.Add(item.x))
			{
				_deque.AddToBack(item);
			}
		}

		public uint2 RemoveFromFront()
		{
			if (_deque.Count == 0)
			{
				throw new InvalidOperationException("FastCellQueue is empty");
			}
			uint2 result = _deque.RemoveFromFront();
			_inQueue.Remove(result.x);
			return result;
		}

		public bool Contains(uint cellPacked)
		{
			return _inQueue.Contains(cellPacked);
		}
	}
}
