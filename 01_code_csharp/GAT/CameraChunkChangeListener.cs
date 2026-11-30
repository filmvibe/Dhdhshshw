using System;
using System.Collections.Generic;
using UnityEngine;

namespace GAT
{
	public class CameraChunkChangeListener : MonoBehaviour
	{
		[Tooltip("Radius (in chunks, fractional allowed) around the camera that should be visible.")]
		public float chunkRadius = 2.5f;

		[Tooltip("World-space size of one chunk on the XZ plane.")]
		public int chunkSize = 16;

		[Range(1f, 16f)]
		[Tooltip("Divides the XY thread-group dispatch when generating instances that use this listener. A value > 1 strides cell indices so only 1-in-N cells are processed, reducing GPU cost for large sparse distant-chunk meshes at the cost of visible gaps between instances.")]
		public int threadPerformanceDivisor = 1;

		private HashSet<Vector2Int> currentVisible = new HashSet<Vector2Int>();

		private HashSet<Vector2Int> nextVisible = new HashSet<Vector2Int>();

		private Vector2Int lastCameraChunk = new Vector2Int(int.MinValue, int.MinValue);

		public IReadOnlyCollection<Vector2Int> CurrentlyVisible => currentVisible;

		public Vector2Int CurrentCameraChunk => lastCameraChunk;

		public bool HasCurrentCameraChunk
		{
			get
			{
				if (lastCameraChunk.x != int.MinValue)
				{
					return lastCameraChunk.y != int.MinValue;
				}
				return false;
			}
		}

		public int MaxChunkCount
		{
			get
			{
				int num = Mathf.CeilToInt(chunkRadius);
				int num2 = 2 * num + 1;
				return num2 * num2;
			}
		}

		public event Action<Vector2Int> onChunkBecameVisible;

		public event Action<Vector2Int> onChunkBecameInvisible;

		public void OnDrawGizmosSelected()
		{
			Camera main = Camera.main;
			if (!(main == null))
			{
				Gizmos.color = Color.cyan;
				float radius = (float)chunkSize * chunkRadius;
				Gizmos.DrawWireSphere(main.transform.position, radius);
			}
		}

		public void Subscribe(Action<Vector2Int> onAdd, Action<Vector2Int> onRemove)
		{
			if (onAdd != null)
			{
				onChunkBecameVisible += onAdd;
				foreach (Vector2Int item in currentVisible)
				{
					onAdd(item);
				}
			}
			if (onRemove != null)
			{
				onChunkBecameInvisible += onRemove;
			}
		}

		public void Unsubscribe(Action<Vector2Int> onAdd, Action<Vector2Int> onRemove)
		{
			if (onAdd != null)
			{
				onChunkBecameVisible -= onAdd;
			}
			if (onRemove != null)
			{
				onChunkBecameInvisible -= onRemove;
			}
		}

		private void Update()
		{
			Camera main = Camera.main;
			if (main == null)
			{
				return;
			}
			Vector3 position = main.transform.position;
			float num = 1f / (float)Mathf.Max(1, chunkSize);
			int num2 = Mathf.FloorToInt(position.x * num);
			int num3 = Mathf.FloorToInt(position.z * num);
			Vector2Int vector2Int = new Vector2Int(num2, num3);
			if (vector2Int == lastCameraChunk)
			{
				return;
			}
			lastCameraChunk = vector2Int;
			int num4 = Mathf.CeilToInt(chunkRadius);
			float num5 = chunkRadius * chunkRadius;
			nextVisible.Clear();
			for (int i = -num4; i <= num4; i++)
			{
				for (int j = -num4; j <= num4; j++)
				{
					if (!((float)(j * j + i * i) > num5))
					{
						nextVisible.Add(new Vector2Int(num2 + j, num3 + i));
					}
				}
			}
			foreach (Vector2Int item in nextVisible)
			{
				if (!currentVisible.Contains(item))
				{
					onChunkBecameVisible?.Invoke(item);
				}
			}
			foreach (Vector2Int item2 in currentVisible)
			{
				if (!nextVisible.Contains(item2))
				{
					onChunkBecameInvisible?.Invoke(item2);
				}
			}
			HashSet<Vector2Int> hashSet = nextVisible;
			HashSet<Vector2Int> hashSet2 = currentVisible;
			currentVisible = hashSet;
			nextVisible = hashSet2;
		}
	}
}
