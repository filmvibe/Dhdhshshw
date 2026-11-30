using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace GAT
{
	public class BufferRelayoutUtil : MonoBehaviour
	{
		[SerializeField]
		private ComputeShader relayoutComputeShader;

		private int _kernel4 = -1;

		private int _kernel8 = -1;

		private int _kernel12 = -1;

		private int _kernel64 = -1;

		private int _kernel72 = -1;

		private int _remapKernel = -1;

		private int _remapLookInfoKernel = -1;

		private bool _kernelsInitialized;

		private readonly List<(GraphicsFence fence, Action action)> _pendingGpuActions = new List<(GraphicsFence, Action)>();

		public event Action<GAT.StructuralDelta> onRelayout;

		private void Awake()
		{
			InitializeKernels();
		}

		private void InitializeKernels()
		{
			if (!_kernelsInitialized)
			{
				if (relayoutComputeShader == null)
				{
					Debug.LogError("[BufferRelayoutUtil] relayoutComputeShader is not assigned; buffer relayout will lose per-instance data. Assign GAT_RelayoutBuffers.compute in the inspector.", this);
					return;
				}
				_kernel4 = relayoutComputeShader.FindKernel("RelayoutStride4");
				_kernel8 = relayoutComputeShader.FindKernel("RelayoutStride8");
				_kernel12 = relayoutComputeShader.FindKernel("RelayoutStride12");
				_kernel64 = relayoutComputeShader.FindKernel("RelayoutStride64");
				_kernel72 = relayoutComputeShader.FindKernel("RelayoutStride72");
				_remapKernel = relayoutComputeShader.FindKernel("RemapLODIndices");
				_remapLookInfoKernel = relayoutComputeShader.FindKernel("RemapLookInfoPhysical");
				_kernelsInitialized = true;
			}
		}

		public void RaiseRelayout(GAT.StructuralDelta delta)
		{
			if (delta != null)
			{
				onRelayout?.Invoke(delta);
			}
		}

		public void RelayoutStructuredBuffer(ComputeBuffer src, ComputeBuffer dst, ComputeBuffer indexOffsets, int oldCount, int strideBytes)
		{
			if (!_kernelsInitialized)
			{
				InitializeKernels();
			}
			if (!(relayoutComputeShader == null) && src != null && dst != null && indexOffsets != null && oldCount > 0)
			{
				int num;
				int nameID;
				int nameID2;
				switch (strideBytes)
				{
				case 4:
					num = _kernel4;
					nameID = Constants.relayoutSrc4ID;
					nameID2 = Constants.relayoutDst4ID;
					break;
				case 8:
					num = _kernel8;
					nameID = Constants.relayoutSrc8ID;
					nameID2 = Constants.relayoutDst8ID;
					break;
				case 12:
					num = _kernel12;
					nameID = Constants.relayoutSrc12ID;
					nameID2 = Constants.relayoutDst12ID;
					break;
				case 64:
					num = _kernel64;
					nameID = Constants.relayoutSrc64ID;
					nameID2 = Constants.relayoutDst64ID;
					break;
				case 72:
					num = _kernel72;
					nameID = Constants.relayoutSrc72ID;
					nameID2 = Constants.relayoutDst72ID;
					break;
				default:
					Debug.LogError($"[BufferRelayoutUtil] RelayoutStructuredBuffer: unsupported stride {strideBytes}.");
					return;
				}
				if (num >= 0)
				{
					relayoutComputeShader.SetBuffer(num, Constants.relayoutIndexOffsetsID, indexOffsets);
					relayoutComputeShader.SetInt(Constants.relayoutOldCountID, oldCount);
					relayoutComputeShader.SetBuffer(num, nameID, src);
					relayoutComputeShader.SetBuffer(num, nameID2, dst);
					relayoutComputeShader.Dispatch(num, (oldCount + 63) / 64, 1, 1);
				}
			}
		}

		public void RemapPhysicalIndices(ComputeBuffer buffer, int count, int oldCount, ComputeBuffer indexOffsets, uint sentinel = uint.MaxValue)
		{
			if (!_kernelsInitialized)
			{
				InitializeKernels();
			}
			if (!(relayoutComputeShader == null) && _remapKernel >= 0 && buffer != null && indexOffsets != null && count > 0)
			{
				relayoutComputeShader.SetBuffer(_remapKernel, Constants.relayoutIndexOffsetsID, indexOffsets);
				relayoutComputeShader.SetInt(Constants.remapOldCountID, oldCount);
				relayoutComputeShader.SetInt(Constants.remapCountID, count);
				relayoutComputeShader.SetInt(Constants.remapSentinelID, (int)sentinel);
				relayoutComputeShader.SetBuffer(_remapKernel, Constants.remapIndicesID, buffer);
				relayoutComputeShader.Dispatch(_remapKernel, (count + 63) / 64, 1, 1);
			}
		}

		public void RemapLookInfoPhysical(ComputeBuffer subAnimationInfos, int count, int oldCount, ComputeBuffer indexOffsets)
		{
			if (!_kernelsInitialized)
			{
				InitializeKernels();
			}
			if (!(relayoutComputeShader == null) && _remapLookInfoKernel >= 0 && subAnimationInfos != null && indexOffsets != null && count > 0)
			{
				relayoutComputeShader.SetBuffer(_remapLookInfoKernel, Constants.relayoutIndexOffsetsID, indexOffsets);
				relayoutComputeShader.SetInt(Constants.remapOldCountID, oldCount);
				relayoutComputeShader.SetInt(Constants.remapCountID, count);
				relayoutComputeShader.SetBuffer(_remapLookInfoKernel, Constants.remapLookInfoBufferID, subAnimationInfos);
				relayoutComputeShader.Dispatch(_remapLookInfoKernel, (count + 63) / 64, 1, 1);
			}
		}

		public void ScheduleBufferRelease(ComputeBuffer buffer)
		{
			if (buffer != null)
			{
				ScheduleAfterGpu(buffer.Release);
			}
		}

		public void ScheduleAfterGpu(Action action)
		{
			if (action != null)
			{
				GraphicsFence item = Graphics.CreateGraphicsFence(GraphicsFenceType.CPUSynchronisation, SynchronisationStageFlags.ComputeProcessing);
				_pendingGpuActions.Add((item, action));
			}
		}

		private void Update()
		{
			for (int num = _pendingGpuActions.Count - 1; num >= 0; num--)
			{
				(GraphicsFence, Action) tuple = _pendingGpuActions[num];
				if (tuple.Item1.passed)
				{
					_pendingGpuActions.RemoveAt(num);
					tuple.Item2();
				}
			}
		}

		private void OnDestroy()
		{
			for (int i = 0; i < _pendingGpuActions.Count; i++)
			{
				_pendingGpuActions[i].action?.Invoke();
			}
			_pendingGpuActions.Clear();
		}
	}
}
