using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

namespace GAT
{
	[ExecuteInEditMode]
	public class LightManager : MonoBehaviour
	{
		public struct MapLightData
		{
			public Vector3 position;

			public float radius;

			public Vector4 color;
		}

		public const int maxLightRadius = 7;

		public const int MAX_LIGHTS = 1024;

		private readonly Dictionary<int, MapLightData> m_lights = new Dictionary<int, MapLightData>();

		private int m_nextId;

		private bool m_dirty = true;

		private ComputeBuffer m_lightsBuffer;

		private MapLightData[] m_uploadScratch;

		public static LightManager Instance { get; private set; }

		public BlockManager BlockManager => World.blockManager;

		public Heightfield Heightfield => World.heightfield;

		public ComputeBuffer LightsBuffer => m_lightsBuffer;

		public int LightCount => m_lights.Count;

		private void OnEnable()
		{
			Instance = this;
			m_dirty = true;
		}

		private void OnDisable()
		{
			if (Instance == this)
			{
				Instance = null;
			}
			ReleaseBuffer();
		}

		public int CreateLight(Vector3 pos, Color color)
		{
			if (m_lights.Count >= 1024)
			{
				Debug.LogError($"[LightManager] MAX_LIGHTS ({1024}) reached; ignoring CreateLight.");
				return -1;
			}
			int num = m_nextId++;
			m_lights[num] = new MapLightData
			{
				position = pos,
				radius = 7f,
				color = new Vector4(color.r, color.g, color.b, color.a)
			};
			m_dirty = true;
			return num;
		}

		public void RemoveLight(int id)
		{
			if (m_lights.Remove(id))
			{
				m_dirty = true;
			}
		}

		public bool UpdateLight(int id, Vector3 pos, Color color)
		{
			if (!m_lights.ContainsKey(id))
			{
				return false;
			}
			m_lights[id] = new MapLightData
			{
				position = pos,
				radius = 7f,
				color = new Vector4(color.r, color.g, color.b, color.a)
			};
			m_dirty = true;
			return true;
		}

		public bool TryGetLight(int id, out MapLightData light)
		{
			return m_lights.TryGetValue(id, out light);
		}

		private void LateUpdate()
		{
			if (m_dirty)
			{
				UploadBuffer();
			}
		}

		private void UploadBuffer()
		{
			m_dirty = false;
			int count = m_lights.Count;
			int num = Mathf.Max(16, Mathf.NextPowerOfTwo(Mathf.Max(count, 16)));
			if (m_lightsBuffer == null || m_lightsBuffer.count < num)
			{
				ReleaseBuffer();
				m_lightsBuffer = new ComputeBuffer(num, Marshal.SizeOf<MapLightData>());
				m_uploadScratch = new MapLightData[num];
			}
			int num2 = 0;
			foreach (KeyValuePair<int, MapLightData> light in m_lights)
			{
				m_uploadScratch[num2++] = light.Value;
			}
			if (count > 0)
			{
				m_lightsBuffer.SetData(m_uploadScratch, 0, 0, count);
			}
		}

		public void BindResources(ComputeShader cs, int kernel)
		{
			if (m_lightsBuffer == null)
			{
				UploadBuffer();
			}
			cs.SetBuffer(kernel, Constants._LightsBuffer, m_lightsBuffer);
			cs.SetInt(Constants._LightCount, LightCount);
			cs.SetFloat(Constants._MaxLightRadius, 7f);
			if (World.blockManager != null && World.blockManager.GpuAllBlocksBuffer != null)
			{
				cs.SetBuffer(kernel, Constants._AllBlocks, World.blockManager.GpuAllBlocksBuffer);
				cs.SetBuffer(kernel, Constants._GridCellCounts, World.blockManager.GpuGridCellCounts);
				cs.SetBuffer(kernel, Constants._GridBlockIndices, World.blockManager.GpuGridBlockIndices);
				cs.SetFloat(Constants._CellSize, World.blockManager.GpuCellSize);
				cs.SetInt(Constants._BlockCount, World.blockManager.GpuBlockCount);
			}
			else
			{
				cs.SetInt(Constants._BlockCount, 0);
			}
			if (World.heightfield != null)
			{
				World.heightfield.BindToComputeShader(cs, kernel);
			}
		}

		private void OnDestroy()
		{
			ReleaseBuffer();
		}

		private void ReleaseBuffer()
		{
			m_lightsBuffer?.Release();
			m_lightsBuffer = null;
			m_uploadScratch = null;
		}
	}
}
