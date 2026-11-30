using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace GAT
{
	[DisallowMultipleComponent]
	public sealed class MapManager : MonoBehaviour
	{
		private const int StableHandleCapacity = 65536;

		private const int PositionStrideBytes = 4;

		[SerializeField]
		private ComputeShader instancePositionsComputeShader;

		[SerializeField]
		private float refreshInterval = 5f;

		private readonly uint[] _cachedPackedCells = new uint[65536];

		private ComputeBuffer _instancePositionsBuffer;

		private int _extractInstancePositionsKernel = -1;

		private float _nextRefreshTime;

		private int _layoutVersion;

		private bool _refreshRequested = true;

		private bool _readbackPending;

		private bool _subscribedToGAT;

		private bool _destroying;

		private bool _releasePositionBufferWhenSafe;

		private void Awake()
		{
			if (instancePositionsComputeShader != null)
			{
				_extractInstancePositionsKernel = instancePositionsComputeShader.FindKernel("ExtractInstancePositions");
			}
			EnsurePositionBuffer();
		}

		private void OnEnable()
		{
			_releasePositionBufferWhenSafe = false;
			TrySubscribeToGAT();
			_refreshRequested = true;
		}

		private void OnDisable()
		{
			UnsubscribeFromGAT();
			_layoutVersion++;
			Array.Clear(_cachedPackedCells, 0, _cachedPackedCells.Length);
			_releasePositionBufferWhenSafe = true;
			if (!_readbackPending)
			{
				ReleasePositionBuffer();
			}
		}

		private void OnDestroy()
		{
			_destroying = true;
			UnsubscribeFromGAT();
			_releasePositionBufferWhenSafe = true;
			if (!_readbackPending)
			{
				ReleasePositionBuffer();
			}
		}

		private void LateUpdate()
		{
			TrySubscribeToGAT();
			if (!World.isShuttingDown && !(World.gat == null) && !(instancePositionsComputeShader == null) && _extractInstancePositionsKernel >= 0 && !_readbackPending && (_refreshRequested || !(Time.unscaledTime < _nextRefreshTime)))
			{
				DispatchPositionRefresh();
			}
		}

		public bool TryGetCachedPackedCell(ushort stableIndex, out uint packedCell)
		{
			packedCell = _cachedPackedCells[stableIndex];
			if (packedCell != 0)
			{
				return true;
			}
			return false;
		}

		public bool TryGetCachedPosition(Handle handle, out Vector3 position)
		{
			if (handle.isNull || !TryGetCachedPackedCell(handle.stableIndex, out var packedCell))
			{
				position = Vector3.zero;
				return false;
			}
			position = Cell.Unpack(packedCell) + Vector3.one * 0.5f;
			return true;
		}

		public void ResetForWorldLoad()
		{
			_layoutVersion++;
			_refreshRequested = true;
			_nextRefreshTime = 0f;
			Array.Clear(_cachedPackedCells, 0, _cachedPackedCells.Length);
		}

		private void TrySubscribeToGAT()
		{
			if (!_subscribedToGAT && !(World.gat == null))
			{
				World.gat.onGATInstanceLayoutChanged += OnGATLayoutChanged;
				World.gat.onGATInstanceCountChanged += OnGATCountChanged;
				World.gat.onHandleDeleted += OnHandleDeleted;
				_subscribedToGAT = true;
			}
		}

		private void UnsubscribeFromGAT()
		{
			if (_subscribedToGAT && !(World.gat == null))
			{
				World.gat.onGATInstanceLayoutChanged -= OnGATLayoutChanged;
				World.gat.onGATInstanceCountChanged -= OnGATCountChanged;
				World.gat.onHandleDeleted -= OnHandleDeleted;
				_subscribedToGAT = false;
			}
		}

		private void OnGATLayoutChanged()
		{
			_layoutVersion++;
			_refreshRequested = true;
			_nextRefreshTime = 0f;
		}

		private void OnGATCountChanged()
		{
			_layoutVersion++;
			_refreshRequested = true;
			_nextRefreshTime = 0f;
		}

		private void OnHandleDeleted(Handle handle, DeletionReason reason)
		{
			if (!handle.isNull)
			{
				_layoutVersion++;
				_refreshRequested = true;
				_cachedPackedCells[handle.stableIndex] = 0u;
			}
		}

		private void DispatchPositionRefresh()
		{
			if (!EnsurePositionBuffer())
			{
				return;
			}
			int instanceCount = World.gat.instanceCount;
			ComputeBuffer instanceMatricesBuffer = World.gat.GetInstanceMatricesBuffer();
			if (instanceCount <= 0 || instanceMatricesBuffer == null)
			{
				_refreshRequested = false;
				_nextRefreshTime = Time.unscaledTime + Mathf.Max(0.01f, refreshInterval);
				return;
			}
			int layoutVersion = _layoutVersion;
			instancePositionsComputeShader.SetBuffer(_extractInstancePositionsKernel, Constants.gatInstanceMatricesID, instanceMatricesBuffer);
			instancePositionsComputeShader.SetBuffer(_extractInstancePositionsKernel, Constants.instancePositionsBufferID, _instancePositionsBuffer);
			instancePositionsComputeShader.SetInt(Constants.instanceCountID, instanceCount);
			instancePositionsComputeShader.Dispatch(_extractInstancePositionsKernel, (instanceCount + 255) / 256, 1, 1);
			_readbackPending = true;
			_refreshRequested = false;
			_nextRefreshTime = Time.unscaledTime + Mathf.Max(0.01f, refreshInterval);
			AsyncGPUReadback.Request(_instancePositionsBuffer, (AsyncGPUReadbackRequest request) =>
			{
				_readbackPending = false;
				try
				{
					if (!_destroying && !World.isShuttingDown && !request.hasError && layoutVersion == _layoutVersion)
					{
						request.GetData<uint>().CopyTo(_cachedPackedCells);
					}
				}
				finally
				{
					if (_releasePositionBufferWhenSafe)
					{
						ReleasePositionBuffer();
					}
				}
			});
		}

		private bool EnsurePositionBuffer()
		{
			if (_instancePositionsBuffer != null)
			{
				return true;
			}
			_instancePositionsBuffer = new ComputeBuffer(65536, 4);
			_instancePositionsBuffer.SetData(_cachedPackedCells);
			return true;
		}

		private void ReleasePositionBuffer()
		{
			_instancePositionsBuffer?.Release();
			_instancePositionsBuffer = null;
		}
	}
}
