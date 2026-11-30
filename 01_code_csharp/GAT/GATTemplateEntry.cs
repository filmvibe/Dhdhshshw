using System;
using System.Collections.Generic;
using UnityEngine;

namespace GAT
{
	[Serializable]
	public class GATTemplateEntry
	{
		[SerializeField]
		public Template template;

		[NonSerialized]
		public int startIndex;

		[NonSerialized]
		public int count;

		[NonSerialized]
		public readonly List<ComputeBuffer> lodWriteBuffers = new List<ComputeBuffer>();

		[NonSerialized]
		public readonly List<ComputeBuffer> lodCountBuffers = new List<ComputeBuffer>();

		[NonSerialized]
		public readonly List<ComputeBuffer> lodRenderBuffers = new List<ComputeBuffer>();

		[NonSerialized]
		public readonly List<int> cachedLodCounts = new List<int>();

		[NonSerialized]
		public bool lodPrepassInProgress;

		[NonSerialized]
		public int pendingLodReadbacks;

		[NonSerialized]
		public int lodPrepassEpoch;

		[NonSerialized]
		public readonly List<int> tempLodCounts = new List<int>();

		[NonSerialized]
		public readonly List<Material> runtimeMaterials = new List<Material>();

		private static readonly ComputeBufferPool LodCountPool = ComputeBufferPool.GetShared(4, ComputeBufferType.Raw);

		public void AllocateLODBuffers(int capacity, int lodCount)
		{
			capacity = Mathf.Max(1, capacity);
			lodCount = Mathf.Max(1, lodCount);
			ReleaseLODBuffers();
			for (int i = 0; i < lodCount; i++)
			{
				lodWriteBuffers.Add(App());
				lodRenderBuffers.Add(App());
				lodCountBuffers.Add(Ind());
				cachedLodCounts.Add(0);
				tempLodCounts.Add(0);
			}
			lodPrepassInProgress = false;
			pendingLodReadbacks = 0;
			ComputeBuffer App()
			{
				return new ComputeBuffer(capacity, 4, ComputeBufferType.Append);
			}
			static ComputeBuffer Ind()
			{
				return LodCountPool.Rent(1);
			}
		}

		public void EnsureLODBuffersCapacity(int capacity, int lodCount)
		{
			capacity = Mathf.Max(1, capacity);
			lodCount = Mathf.Max(1, lodCount);
			if (lodWriteBuffers.Count != lodCount || lodWriteBuffers.Count <= 0 || lodWriteBuffers[0] == null || lodWriteBuffers[0].count < capacity)
			{
				AllocateLODBuffers(capacity, lodCount);
			}
		}

		public void ReleaseLODBuffers()
		{
			for (int i = 0; i < lodWriteBuffers.Count; i++)
			{
				lodWriteBuffers[i]?.Release();
			}
			for (int j = 0; j < lodCountBuffers.Count; j++)
			{
				LodCountPool.Release(lodCountBuffers[j]);
			}
			for (int k = 0; k < lodRenderBuffers.Count; k++)
			{
				lodRenderBuffers[k]?.Release();
			}
			lodWriteBuffers.Clear();
			lodCountBuffers.Clear();
			lodRenderBuffers.Clear();
			cachedLodCounts.Clear();
			tempLodCounts.Clear();
			lodPrepassInProgress = false;
			pendingLodReadbacks = 0;
		}

		public void ReleaseRuntimeMaterials()
		{
			for (int i = 0; i < runtimeMaterials.Count; i++)
			{
				if (runtimeMaterials[i] != null)
				{
					UnityEngine.Object.Destroy(runtimeMaterials[i]);
				}
			}
			runtimeMaterials.Clear();
		}

		public bool IsWithinRange(ushort physicalIndex)
		{
			if (physicalIndex >= startIndex)
			{
				return physicalIndex < startIndex + count;
			}
			return false;
		}
	}
}
