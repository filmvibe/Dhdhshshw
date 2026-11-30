using System;
using System.Collections.Generic;

namespace GAT
{
	public class FastChunkQueue
	{
		private readonly List<ChunkSearch> _deque = new List<ChunkSearch>(4096);

		private readonly HashSet<uint> _inQueue = new HashSet<uint>(4096);

		public int Count => _deque.Count;

		public void Clear()
		{
			_deque.Clear();
			_inQueue.Clear();
		}

		public void Insert(ChunkSearch item, int heuristic)
		{
			int binaryInsertionIndex = ISortComparison.GetBinaryInsertionIndex(_deque, heuristic);
			_deque.Insert(binaryInsertionIndex, item);
			_inQueue.Add(item.chunkCoordPacked);
		}

		public ChunkSearch RemoveFromFront()
		{
			if (_deque.Count == 0)
			{
				throw new InvalidOperationException("FastCellQueue is empty");
			}
			ChunkSearch chunkSearch = _deque[0];
			_deque.RemoveAt(0);
			_inQueue.Remove(chunkSearch.chunkCoordPacked);
			return chunkSearch;
		}

		public bool Contains(uint cellPacked)
		{
			return _inQueue.Contains(cellPacked);
		}
	}
}
