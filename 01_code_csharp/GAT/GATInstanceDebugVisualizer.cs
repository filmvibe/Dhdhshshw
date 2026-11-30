using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace GAT
{
	public class GATInstanceDebugVisualizer : MonoBehaviour
	{
		private struct InstanceDebugData
		{
			public Matrix4x4 matrix;

			public Vector3 velocity;

			public Vector2 lastTimeOnGround;

			public uint lookInfo;

			public uint stateFlags;

			public uint sourceIndices;

			public uint info;
		}

		private const int kStride = 100;

		[SerializeField]
		private ComputeShader debugReadbackShader;

		[SerializeField]
		private bool debugVelocity;

		[SerializeField]
		private bool debugGroundTimes;

		[SerializeField]
		private bool debugMatrices;

		private int _kernel = -1;

		private ComputeBuffer _outputBuffer;

		private int _outputCapacity;

		private InstanceDebugData[] _cachedData;

		private int _cachedCount;

		private bool _readbackPending;

		private void Awake()
		{
			if (debugReadbackShader != null)
			{
				_kernel = debugReadbackShader.FindKernel("ReadbackInstanceData");
			}
		}

		private void Update()
		{
			if (_kernel < 0 || World.gat == null || World.gatAnimationManager == null)
			{
				return;
			}
			int instanceCount = World.gat.instanceCount;
			if (instanceCount <= 0)
			{
				return;
			}
			ComputeBuffer instanceMatricesBuffer = World.gat.GetInstanceMatricesBuffer();
			ComputeBuffer instanceVelocityBuffer = World.gat.GetInstanceVelocityBuffer();
			ComputeBuffer lastTimeOnGroundBuffer = World.gat.GetLastTimeOnGroundBuffer();
			ComputeBuffer instanceInfoBuffer = World.gat.GetInstanceInfoBuffer();
			ComputeBuffer subAnimationInfosBuffer = World.gatAnimationManager.GetSubAnimationInfosBuffer();
			if (instanceMatricesBuffer == null || instanceVelocityBuffer == null || lastTimeOnGroundBuffer == null || instanceInfoBuffer == null || subAnimationInfosBuffer == null)
			{
				return;
			}
			EnsureBuffer(instanceCount);
			debugReadbackShader.SetBuffer(_kernel, Constants.gatInstanceMatricesID, instanceMatricesBuffer);
			debugReadbackShader.SetBuffer(_kernel, Constants.gatInstanceVelocitiesID, instanceVelocityBuffer);
			debugReadbackShader.SetBuffer(_kernel, Constants.gatLastTimeOnGroundID, lastTimeOnGroundBuffer);
			debugReadbackShader.SetBuffer(_kernel, Constants.gatInstanceInfoID, instanceInfoBuffer);
			debugReadbackShader.SetBuffer(_kernel, Constants.gatSubAnimationInfosID, subAnimationInfosBuffer);
			debugReadbackShader.SetBuffer(_kernel, Constants.debugOutputID, _outputBuffer);
			debugReadbackShader.SetInt(Constants.instanceCountID, instanceCount);
			debugReadbackShader.Dispatch(_kernel, Mathf.CeilToInt((float)instanceCount / 256f), 1, 1);
			if (_readbackPending)
			{
				return;
			}
			int capturedCount = instanceCount;
			_readbackPending = true;
			AsyncGPUReadback.Request(_outputBuffer, (AsyncGPUReadbackRequest req) =>
			{
				_readbackPending = false;
				if (!req.hasError)
				{
					NativeArray<InstanceDebugData> data = req.GetData<InstanceDebugData>();
					if (_cachedData == null || _cachedData.Length < capturedCount)
					{
						_cachedData = new InstanceDebugData[capturedCount];
					}
					for (int i = 0; i < capturedCount; i++)
					{
						_cachedData[i] = data[i];
					}
					_cachedCount = capturedCount;
				}
			});
		}

		private void EnsureBuffer(int count)
		{
			if (_outputBuffer == null || _outputCapacity < count)
			{
				_outputBuffer?.Release();
				_outputCapacity = Mathf.Max(count, 64);
				_outputBuffer = new ComputeBuffer(_outputCapacity, 100);
			}
		}

		private void OnDestroy()
		{
			_outputBuffer?.Release();
			_outputBuffer = null;
		}
	}
}
