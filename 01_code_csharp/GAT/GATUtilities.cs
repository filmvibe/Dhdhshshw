using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace GAT
{
	public class GATUtilities : MonoBehaviour
	{
		private enum RequestType : byte
		{
			FlowField = 0,
			Faction = 1
		}

		private struct PendingFlowFieldWrite
		{
			public Handle[] handles;

			public byte flowFieldIndex;

			public int expectedFlowFieldIndex;

			public Action onComplete;
		}

		private struct PendingRequest
		{
			public RequestType type;

			public byte flowFieldIndex;

			public Faction faction;

			public Action<IReadOnlyList<InstanceDataExtraction>> onComplete;
		}

		[Serializable]
		public readonly struct InfoDeltaResult
		{
			public readonly Handle targetHandle;

			public readonly bool requestSucceeded;

			public readonly short effectiveDelta;

			public readonly ushort currentValue;

			public readonly Vector3 headPos;

			public readonly uint info;

			public Faction faction => (Faction)((info >> 16) & 7);

			public bool changed => effectiveDelta != 0;

			public InfoDeltaResult(Handle targetHandle, bool requestSucceeded, short effectiveDelta, ushort currentValue, Vector3 headPos, uint info = 0u)
			{
				this.targetHandle = targetHandle;
				this.requestSucceeded = requestSucceeded;
				this.effectiveDelta = effectiveDelta;
				this.currentValue = currentValue;
				this.headPos = headPos;
				this.info = info;
			}
		}

		private struct InfoDeltaGpuResult
		{
			public Vector3 headPos;

			public uint packedResult;

			public uint info;
		}

		private const int InstanceDataExtractionStride = 8;

		private readonly Dictionary<Handle, ScreenIcon> _screenIconsByHandle = new Dictionary<Handle, ScreenIcon>();

		[Header("References")]
		[SerializeField]
		private ComputeShader utilitiesShader;

		[SerializeField]
		private AudioGroup smallDamageAudioGroup;

		[SerializeField]
		private ComputeShader extractCellsPackedShader;

		[SerializeField]
		private ComputeShader setGroupIndicesComputeShader;

		private int _applyHealthDeltaKernel = -1;

		private int _applyHungerDeltaKernel = -1;

		private int _setInstancesSpriteIconIndexKernel = -1;

		private int _extractKernel = -1;

		private int _setSingleGroupIndicesKernel = -1;

		private int _setGroupIndicesKernel = -1;

		private int _setContinueFollowKernel = -1;

		private int _setInstancesSlowKernel = -1;

		private int _setInstancesMoveAwayFromPointKernel = -1;

		private int _applyJumpKernel = -1;

		private ComputeBuffer _extractedCellsPackedBuffer;

		private ComputeBuffer _jumpResultBuffer;

		private ComputeBuffer _instanceInfoBuffer;

		private bool _readInProgress;

		private bool _jumpReadbackPending;

		private bool _processingPendingWork;

		private readonly Queue<PendingFlowFieldWrite> _pendingFlowFieldWrites = new Queue<PendingFlowFieldWrite>();

		private readonly List<PendingRequest> _pendingRequests = new List<PendingRequest>();

		private static readonly IReadOnlyList<InstanceDataExtraction> _emptyExtractions = Array.Empty<InstanceDataExtraction>();

		private readonly ComputeBufferPool _healthDeltaResultPool = ComputeBufferPool.GetShared(20, ComputeBufferType.Default);

		private readonly ComputeBufferPool _hungerDeltaResultPool = ComputeBufferPool.GetShared(20, ComputeBufferType.Default);

		private readonly ComputeBufferPool _spriteIconTargetPhysicalsPool = ComputeBufferPool.GetShared(4, ComputeBufferType.Default);

		private readonly ComputeBufferPool _defaultUIntBufferPool = ComputeBufferPool.GetShared(4, ComputeBufferType.Default);

		private bool _isDestroying;

		public event Action<InfoDeltaResult> onHungerChanged;

		private void Awake()
		{
			if (utilitiesShader != null)
			{
				_applyHealthDeltaKernel = utilitiesShader.FindKernel("ApplyHealthDelta");
				_applyHungerDeltaKernel = utilitiesShader.FindKernel("ApplyHungerDelta");
				_setInstancesSpriteIconIndexKernel = utilitiesShader.FindKernel("SetInstancesSpriteIconIndex");
				_applyJumpKernel = utilitiesShader.FindKernel("ApplyJump");
			}
			if (extractCellsPackedShader != null)
			{
				_extractKernel = extractCellsPackedShader.FindKernel("ExtractInstances");
			}
			if (setGroupIndicesComputeShader != null)
			{
				_setSingleGroupIndicesKernel = setGroupIndicesComputeShader.FindKernel("SetSingleFlowFieldIndices");
				_setGroupIndicesKernel = setGroupIndicesComputeShader.FindKernel("SetFlowFieldIndices");
				_setContinueFollowKernel = setGroupIndicesComputeShader.FindKernel("SetContinueFollowFlags");
				_setInstancesSlowKernel = setGroupIndicesComputeShader.FindKernel("SetInstancesSlow");
				_setInstancesMoveAwayFromPointKernel = setGroupIndicesComputeShader.FindKernel("SetInstancesMoveAwayFromPoint");
			}
		}

		private void OnDestroy()
		{
			_isDestroying = true;
			_extractedCellsPackedBuffer?.Release();
			_extractedCellsPackedBuffer = null;
			if (!_jumpReadbackPending)
			{
				ReleaseJumpBuffer();
			}
			_pendingFlowFieldWrites.Clear();
			_pendingRequests.Clear();
			_readInProgress = false;
		}

		private void OnDisable()
		{
			if (!_jumpReadbackPending)
			{
				ReleaseJumpBuffer();
			}
		}

		private void ReleaseJumpBuffer()
		{
			_jumpResultBuffer?.Release();
			_jumpResultBuffer = null;
		}

		public void BindShaderData(ComputeBuffer newInstanceInfoBuffer)
		{
			_instanceInfoBuffer = newInstanceInfoBuffer;
			if (!(setGroupIndicesComputeShader == null) && _instanceInfoBuffer != null)
			{
				setGroupIndicesComputeShader.SetBuffer(_setSingleGroupIndicesKernel, Constants.gatInstanceInfoID, _instanceInfoBuffer);
				setGroupIndicesComputeShader.SetBuffer(_setGroupIndicesKernel, Constants.gatInstanceInfoID, _instanceInfoBuffer);
				setGroupIndicesComputeShader.SetBuffer(_setContinueFollowKernel, Constants.gatInstanceInfoID, _instanceInfoBuffer);
				setGroupIndicesComputeShader.SetBuffer(_setInstancesSlowKernel, Constants.gatInstanceInfoID, _instanceInfoBuffer);
				setGroupIndicesComputeShader.SetBuffer(_setInstancesMoveAwayFromPointKernel, Constants.gatInstanceInfoID, _instanceInfoBuffer);
			}
		}

		public bool TryDispatchPlayerJump(Handle handle, float jumpVelocity, Action onJumped)
		{
			GAT gat = World.gat;
			if (!base.isActiveAndEnabled || gat == null || utilitiesShader == null || _applyJumpKernel < 0 || _jumpReadbackPending)
			{
				return false;
			}
			ushort num = gat.ResolveHandle(handle);
			if (num == ushort.MaxValue || num >= gat.instanceCount)
			{
				return false;
			}
			if (_jumpResultBuffer == null)
			{
				_jumpResultBuffer = new ComputeBuffer(1, 4);
			}
			utilitiesShader.SetInt(Constants.instanceCountID, gat.instanceCount);
			utilitiesShader.SetFloat(Constants.currentTimeID, Time.time);
			utilitiesShader.SetFloat(Constants.maxAirNavTimeID, GAT.maxAirNavTime);
			utilitiesShader.SetInt(Constants.jumpPhysicalIndexID, num);
			utilitiesShader.SetFloat(Constants.jumpVelocityID, jumpVelocity);
			utilitiesShader.SetBuffer(_applyJumpKernel, Constants.gatInstanceVelocitiesID, gat.GetInstanceVelocityBuffer());
			utilitiesShader.SetBuffer(_applyJumpKernel, Constants.gatLastTimeOnGroundID, gat.GetLastTimeOnGroundBuffer());
			utilitiesShader.SetBuffer(_applyJumpKernel, Constants.jumpResultID, _jumpResultBuffer);
			utilitiesShader.Dispatch(_applyJumpKernel, 1, 1, 1);
			_jumpReadbackPending = true;
			AsyncGPUReadback.Request(_jumpResultBuffer, (AsyncGPUReadbackRequest request) =>
			{
				try
				{
					if (!request.hasError && request.GetData<uint>()[0] == 1 && !_isDestroying && base.isActiveAndEnabled)
					{
						onJumped?.Invoke();
					}
				}
				finally
				{
					_jumpReadbackPending = false;
					ReleaseJumpBuffer();
				}
			});
			return true;
		}

		public void GetInstancesByFlowFieldIndex(int flowFieldIndex, Action<IReadOnlyList<InstanceDataExtraction>> onResult)
		{
			if (onResult == null)
			{
				throw new ArgumentNullException("onResult", "[GAT] Callback cannot be null");
			}
			if (flowFieldIndex < 0 || flowFieldIndex > 255)
			{
				onResult(_emptyExtractions);
				return;
			}
			_pendingRequests.Add(new PendingRequest
			{
				type = RequestType.FlowField,
				flowFieldIndex = (byte)flowFieldIndex,
				faction = Faction.UNUSED_1,
				onComplete = onResult
			});
			TryProcessPendingWork();
		}

		public void SetInstancesFlowFieldIndex(Handle[] handles, byte flowFieldIndex, Action onComplete)
		{
			if (handles == null || handles.Length == 0)
			{
				onComplete?.Invoke();
				return;
			}
			Handle[] array = new Handle[handles.Length];
			Array.Copy(handles, array, handles.Length);
			_pendingFlowFieldWrites.Enqueue(new PendingFlowFieldWrite
			{
				handles = array,
				flowFieldIndex = flowFieldIndex,
				expectedFlowFieldIndex = -1,
				onComplete = onComplete
			});
			TryProcessPendingWork();
		}

		public void SetInstancesFlowFieldIndexIfMatches(Handle[] handles, byte expectedFlowFieldIndex, byte flowFieldIndex, Action onComplete)
		{
			if (handles == null || handles.Length == 0)
			{
				onComplete?.Invoke();
				return;
			}
			Handle[] array = new Handle[handles.Length];
			Array.Copy(handles, array, handles.Length);
			_pendingFlowFieldWrites.Enqueue(new PendingFlowFieldWrite
			{
				handles = array,
				flowFieldIndex = flowFieldIndex,
				expectedFlowFieldIndex = expectedFlowFieldIndex,
				onComplete = onComplete
			});
			TryProcessPendingWork();
		}

		public void SetInstancesContinueFollow(Handle[] handles, bool enabled)
		{
			if (handles == null || handles.Length == 0 || World.isShuttingDown || World.gat == null || setGroupIndicesComputeShader == null || _instanceInfoBuffer == null || _setContinueFollowKernel < 0)
			{
				return;
			}
			ushort[] array = World.gat.ResolveHandles(handles);
			uint[] array2 = new uint[array.Length];
			int num = 0;
			for (int i = 0; i < array.Length; i++)
			{
				if (array[i] != ushort.MaxValue)
				{
					array2[num++] = array[i];
				}
			}
			if (num != 0)
			{
				ComputeBuffer computeBuffer = _defaultUIntBufferPool.Rent(num);
				computeBuffer.SetData(array2, 0, 0, num);
				setGroupIndicesComputeShader.SetBuffer(_setContinueFollowKernel, Constants.ratIndicesID, computeBuffer);
				setGroupIndicesComputeShader.SetInt(Constants.continueFollowID, enabled ? 1 : 0);
				setGroupIndicesComputeShader.SetInt(Constants.setCountID, num);
				setGroupIndicesComputeShader.SetInt(Constants.instanceCountID, World.gat.instanceCount);
				setGroupIndicesComputeShader.Dispatch(_setContinueFollowKernel, (num + 63) / 64, 1, 1);
				RetireDispatchBuffer(computeBuffer, _defaultUIntBufferPool);
			}
		}

		public void SetInstancesSlow(Handle[] handles, bool enabled)
		{
			if (handles == null || handles.Length == 0 || World.isShuttingDown || World.gat == null || setGroupIndicesComputeShader == null || _instanceInfoBuffer == null || _setInstancesSlowKernel < 0)
			{
				return;
			}
			ushort[] array = World.gat.ResolveHandles(handles);
			uint[] array2 = new uint[array.Length];
			int num = 0;
			for (int i = 0; i < array.Length; i++)
			{
				if (array[i] != ushort.MaxValue)
				{
					array2[num++] = array[i];
				}
			}
			if (num != 0)
			{
				ComputeBuffer computeBuffer = _defaultUIntBufferPool.Rent(num);
				computeBuffer.SetData(array2, 0, 0, num);
				setGroupIndicesComputeShader.SetBuffer(_setInstancesSlowKernel, Constants.ratIndicesID, computeBuffer);
				setGroupIndicesComputeShader.SetInt(Constants.slowMovementID, enabled ? 1 : 0);
				setGroupIndicesComputeShader.SetInt(Constants.setCountID, num);
				setGroupIndicesComputeShader.SetInt(Constants.instanceCountID, World.gat.instanceCount);
				setGroupIndicesComputeShader.Dispatch(_setInstancesSlowKernel, (num + 63) / 64, 1, 1);
				RetireDispatchBuffer(computeBuffer, _defaultUIntBufferPool);
			}
		}

		public void SetInstancesMoveAwayFromPointImmediate(Handle[] handles, Vector3 point)
		{
			if (handles == null || handles.Length == 0 || World.isShuttingDown || World.gat == null || setGroupIndicesComputeShader == null || _instanceInfoBuffer == null || _setInstancesMoveAwayFromPointKernel < 0 || World.gat.GetInstanceMatricesBuffer() == null)
			{
				return;
			}
			ushort[] array = World.gat.ResolveHandles(handles);
			uint[] array2 = new uint[array.Length];
			int num = 0;
			for (int i = 0; i < array.Length; i++)
			{
				if (array[i] != ushort.MaxValue)
				{
					array2[num++] = array[i];
				}
			}
			if (num != 0)
			{
				ComputeBuffer computeBuffer = _defaultUIntBufferPool.Rent(num);
				computeBuffer.SetData(array2, 0, 0, num);
				setGroupIndicesComputeShader.SetBuffer(_setInstancesMoveAwayFromPointKernel, Constants.gatInstanceInfoID, _instanceInfoBuffer);
				setGroupIndicesComputeShader.SetBuffer(_setInstancesMoveAwayFromPointKernel, Constants.ratIndicesID, computeBuffer);
				setGroupIndicesComputeShader.SetBuffer(_setInstancesMoveAwayFromPointKernel, Constants.gatInstanceMatricesID, World.gat.GetInstanceMatricesBuffer());
				setGroupIndicesComputeShader.SetVector(Constants.moveAwayFromPointID, new Vector4(point.x, point.y, point.z, 0f));
				setGroupIndicesComputeShader.SetInt(Constants.setCountID, num);
				setGroupIndicesComputeShader.SetInt(Constants.instanceCountID, World.gat.instanceCount);
				setGroupIndicesComputeShader.Dispatch(_setInstancesMoveAwayFromPointKernel, (num + 63) / 64, 1, 1);
				RetireDispatchBuffer(computeBuffer, _defaultUIntBufferPool);
			}
		}

		public void SetInstancesFlowFieldIndex(List<Handle> handles, byte flowFieldIndex, Action onComplete)
		{
			if (handles == null || handles.Count == 0)
			{
				onComplete?.Invoke();
				return;
			}
			_pendingFlowFieldWrites.Enqueue(new PendingFlowFieldWrite
			{
				handles = handles.ToArray(),
				flowFieldIndex = flowFieldIndex,
				expectedFlowFieldIndex = -1,
				onComplete = onComplete
			});
			TryProcessPendingWork();
		}

		public void SetAllFlowFieldIndices(int[] flowFieldIndices)
		{
			if (flowFieldIndices != null && flowFieldIndices.Length != 0 && !(World.gat == null) && !(setGroupIndicesComputeShader == null) && _instanceInfoBuffer != null && _setGroupIndicesKernel >= 0)
			{
				int num = flowFieldIndices.Length;
				ComputeBuffer computeBuffer = _defaultUIntBufferPool.Rent(num);
				computeBuffer.SetData(flowFieldIndices);
				setGroupIndicesComputeShader.SetBuffer(_setGroupIndicesKernel, Constants.ratIndicesID, computeBuffer);
				setGroupIndicesComputeShader.SetInt(Constants.setCountID, num);
				setGroupIndicesComputeShader.SetInt(Constants.instanceCountID, World.gat.instanceCount);
				int threadGroupsX = (num + 63) / 64;
				setGroupIndicesComputeShader.Dispatch(_setGroupIndicesKernel, threadGroupsX, 1, 1);
				RetireDispatchBuffer(computeBuffer, _defaultUIntBufferPool);
			}
		}

		public void ClearAllFlowFieldIndices()
		{
			if (!(World.gat == null) && World.gat.instanceCount > 0)
			{
				int[] array = new int[World.gat.instanceCount];
				for (int i = 0; i < array.Length; i++)
				{
					array[i] = 255;
				}
				SetAllFlowFieldIndices(array);
			}
		}

		public void GetInstancesByFaction(Faction faction, Action<IReadOnlyList<InstanceDataExtraction>> onResult)
		{
			if (onResult == null)
			{
				throw new ArgumentNullException("onResult", "[GAT] Callback cannot be null");
			}
			_pendingRequests.Add(new PendingRequest
			{
				type = RequestType.Faction,
				flowFieldIndex = 0,
				faction = faction,
				onComplete = onResult
			});
			TryProcessPendingWork();
		}

		public void ClearPendingRequests()
		{
			_pendingFlowFieldWrites.Clear();
			_pendingRequests.Clear();
			_readInProgress = false;
		}

		private void TryProcessPendingWork()
		{
			if (_processingPendingWork)
			{
				return;
			}
			_processingPendingWork = true;
			try
			{
				while (!_readInProgress && _pendingFlowFieldWrites.Count > 0)
				{
					PendingFlowFieldWrite write = _pendingFlowFieldWrites.Dequeue();
					ApplyPendingFlowFieldWrite(write);
				}
				if (!_readInProgress && _pendingRequests.Count > 0)
				{
					StartReadback();
				}
			}
			finally
			{
				_processingPendingWork = false;
			}
		}

		private void ApplyPendingFlowFieldWrite(PendingFlowFieldWrite write)
		{
			if (World.isShuttingDown || World.gat == null || setGroupIndicesComputeShader == null || _instanceInfoBuffer == null || _setSingleGroupIndicesKernel < 0)
			{
				try
				{
					write.onComplete?.Invoke();
					return;
				}
				catch (Exception exception)
				{
					Debug.LogException(exception, this);
					return;
				}
			}
			ushort[] array = World.gat.ResolveHandles(write.handles);
			uint[] array2 = new uint[array.Length];
			int num = 0;
			for (int i = 0; i < array.Length; i++)
			{
				if (array[i] != ushort.MaxValue)
				{
					array2[num++] = array[i];
				}
			}
			if (num > 0)
			{
				ComputeBuffer computeBuffer = _defaultUIntBufferPool.Rent(num);
				computeBuffer.SetData(array2, 0, 0, num);
				setGroupIndicesComputeShader.SetBuffer(_setSingleGroupIndicesKernel, Constants.ratIndicesID, computeBuffer);
				setGroupIndicesComputeShader.SetInt(Constants.setCountID, num);
				setGroupIndicesComputeShader.SetInt(Constants.flowFieldIndexID, write.flowFieldIndex);
				setGroupIndicesComputeShader.SetInt(Constants.expectedFlowFieldIndexID, write.expectedFlowFieldIndex);
				setGroupIndicesComputeShader.SetInt(Constants.instanceCountID, World.gat.instanceCount);
				setGroupIndicesComputeShader.Dispatch(_setSingleGroupIndicesKernel, (num + 63) / 64, 1, 1);
				RetireDispatchBuffer(computeBuffer, _defaultUIntBufferPool);
			}
			try
			{
				write.onComplete?.Invoke();
			}
			catch (Exception exception2)
			{
				Debug.LogException(exception2, this);
			}
		}

		private static void RetireDispatchBuffer(ComputeBuffer buffer, ComputeBufferPool pool)
		{
			if (buffer == null)
			{
				return;
			}
			Action retire = () =>
			{
				pool.Return(buffer);
			};
			if (World.bufferRelayoutUtil != null)
			{
				World.bufferRelayoutUtil.ScheduleAfterGpu(retire);
				return;
			}
			AsyncGPUReadback.Request(buffer, (AsyncGPUReadbackRequest _) =>
			{
				retire();
			});
		}

		private void StartReadback()
		{
			if (_readInProgress || _pendingRequests.Count == 0)
			{
				return;
			}
			if (World.isShuttingDown || World.gat == null || extractCellsPackedShader == null || _extractKernel < 0)
			{
				FlushAllPendingWithNull();
				return;
			}
			int count = World.gat.instanceCount;
			if (count <= 0)
			{
				FlushAllPendingWithEmpty();
				return;
			}
			ComputeBuffer instanceMatricesBuffer = World.gat.GetInstanceMatricesBuffer();
			ComputeBuffer instanceInfoBuffer = World.gat.GetInstanceInfoBuffer();
			if (instanceMatricesBuffer == null || instanceInfoBuffer == null)
			{
				FlushAllPendingWithNull();
				return;
			}
			EnsureExtractBuffer(count);
			_readInProgress = true;
			extractCellsPackedShader.SetBuffer(_extractKernel, Constants.gatInstanceMatricesID, instanceMatricesBuffer);
			extractCellsPackedShader.SetBuffer(_extractKernel, Constants.gatInstanceInfoID, instanceInfoBuffer);
			extractCellsPackedShader.SetBuffer(_extractKernel, Constants.gatInstanceCellsPackedID, _extractedCellsPackedBuffer);
			extractCellsPackedShader.SetInt(Constants.instanceCountID, count);
			extractCellsPackedShader.SetVector(Constants.sampleJitterID, World.gat.sampleJitter);
			extractCellsPackedShader.Dispatch(_extractKernel, (count + 255) / 256, 1, 1);
			AsyncGPUReadback.Request(_extractedCellsPackedBuffer, (AsyncGPUReadbackRequest request) =>
			{
				if (request.hasError || World.isShuttingDown)
				{
					_readInProgress = false;
					FlushAllPendingWithNull();
				}
				else
				{
					NativeArray<InstanceDataExtraction> data = request.GetData<InstanceDataExtraction>();
					int count2 = Mathf.Min(count, data.Length);
					bool includeFactionGroups = HasPendingFactionRequests();
					Dictionary<int, List<InstanceDataExtraction>> groupedByFlowField = BuildGroupedExtractions(data, count2, includeFactionGroups, out var groupedFactionLists);
					_readInProgress = false;
					FlushAllPendingWithGrouped(groupedByFlowField, groupedFactionLists);
					TryProcessPendingWork();
				}
			});
		}

		private bool HasPendingFactionRequests()
		{
			for (int i = 0; i < _pendingRequests.Count; i++)
			{
				if (_pendingRequests[i].type == RequestType.Faction)
				{
					return true;
				}
			}
			return false;
		}

		private void EnsureExtractBuffer(int count)
		{
			if (count > 0 && (_extractedCellsPackedBuffer == null || _extractedCellsPackedBuffer.count != count))
			{
				_extractedCellsPackedBuffer?.Release();
				_extractedCellsPackedBuffer = new ComputeBuffer(count, 8);
			}
		}

		private static Dictionary<int, List<InstanceDataExtraction>> BuildGroupedExtractions(NativeArray<InstanceDataExtraction> raw, int count, bool includeFactionGroups, out Dictionary<Faction, List<InstanceDataExtraction>> groupedFactionLists)
		{
			Dictionary<int, List<InstanceDataExtraction>> dictionary = new Dictionary<int, List<InstanceDataExtraction>>();
			groupedFactionLists = (includeFactionGroups ? new Dictionary<Faction, List<InstanceDataExtraction>>() : null);
			for (int i = 0; i < count; i++)
			{
				InstanceDataExtraction item = raw[i];
				int flowFieldIndex = item.flowFieldIndex;
				if (!dictionary.TryGetValue(flowFieldIndex, out var value))
				{
					value = new List<InstanceDataExtraction>();
					dictionary.Add(flowFieldIndex, value);
				}
				value.Add(item);
				if (includeFactionGroups)
				{
					Faction faction = item.faction;
					if (!groupedFactionLists.TryGetValue(faction, out var value2))
					{
						value2 = new List<InstanceDataExtraction>();
						groupedFactionLists.Add(faction, value2);
					}
					value2.Add(item);
				}
			}
			return dictionary;
		}

		private void FlushAllPendingWithGrouped(Dictionary<int, List<InstanceDataExtraction>> groupedByFlowField, Dictionary<Faction, List<InstanceDataExtraction>> groupedByFaction)
		{
			PendingRequest[] array = _pendingRequests.ToArray();
			_pendingRequests.Clear();
			for (int i = 0; i < array.Length; i++)
			{
				PendingRequest pendingRequest = array[i];
				IReadOnlyList<InstanceDataExtraction> obj = _emptyExtractions;
				List<InstanceDataExtraction> value2;
				if (pendingRequest.type == RequestType.FlowField)
				{
					if (groupedByFlowField.TryGetValue(pendingRequest.flowFieldIndex, out var value))
					{
						obj = value;
					}
				}
				else if (groupedByFaction != null && groupedByFaction.TryGetValue(pendingRequest.faction, out value2))
				{
					obj = value2;
				}
				try
				{
					pendingRequest.onComplete?.Invoke(obj);
				}
				catch (Exception exception)
				{
					Debug.LogException(exception, this);
				}
			}
		}

		private void FlushAllPendingWithNull()
		{
			PendingRequest[] array = _pendingRequests.ToArray();
			_pendingRequests.Clear();
			for (int i = 0; i < array.Length; i++)
			{
				try
				{
					array[i].onComplete?.Invoke(null);
				}
				catch (Exception exception)
				{
					Debug.LogException(exception, this);
				}
			}
		}

		private void FlushAllPendingWithEmpty()
		{
			PendingRequest[] array = _pendingRequests.ToArray();
			_pendingRequests.Clear();
			for (int i = 0; i < array.Length; i++)
			{
				try
				{
					array[i].onComplete?.Invoke(_emptyExtractions);
				}
				catch (Exception exception)
				{
					Debug.LogException(exception, this);
				}
			}
		}

		public void SetInstancesScreenIconIndex(Handle[] handles, ScreenIcon icon)
		{
			if (World.isShuttingDown || World.gat == null || utilitiesShader == null || _setInstancesSpriteIconIndexKernel < 0 || handles == null || handles.Length == 0)
			{
				return;
			}
			uint[] array = new uint[handles.Length];
			int validCount = 0;
			int num = 0;
			foreach (Handle handle in handles)
			{
				ushort num2 = World.gat.ResolveHandle(handle);
				if (num2 == ushort.MaxValue)
				{
					continue;
				}
				CommandOwnershipService commandOwnershipService = World.commandOwnershipService;
				if ((object)commandOwnershipService != null && commandOwnershipService.IsCommandLocked(handle))
				{
					array[^(++num)] = num2;
					_screenIconsByHandle[handle] = ScreenIcon.LOCKED;
					continue;
				}
				array[validCount++] = num2;
				if (icon == ScreenIcon.NONE)
				{
					_screenIconsByHandle.Remove(handle);
				}
				else
				{
					_screenIconsByHandle[handle] = icon;
				}
			}
			SetInstancesScreenIconIndex(array, 0, validCount, (int)icon);
			SetInstancesScreenIconIndex(array, array.Length - num, num, 7);
		}

		internal void SetInstancesScreenIconIndex(CommandOwnershipToken owner, ScreenIcon icon)
		{
			if (World.isShuttingDown || World.gat == null || utilitiesShader == null || _setInstancesSpriteIconIndexKernel < 0 || owner == null || owner.AgentCount == 0)
			{
				return;
			}
			IReadOnlyList<ushort> stableIndices = owner.StableIndices;
			uint[] array = new uint[stableIndices.Count];
			int validCount = 0;
			int num = 0;
			for (int i = 0; i < stableIndices.Count; i++)
			{
				Handle handle = new Handle
				{
					stableIndex = stableIndices[i]
				};
				ushort num2 = World.gat.ResolveHandle(handle);
				if (num2 == ushort.MaxValue)
				{
					continue;
				}
				CommandOwnershipService commandOwnershipService = World.commandOwnershipService;
				if ((object)commandOwnershipService != null && commandOwnershipService.IsCommandLocked(handle))
				{
					array[^(++num)] = num2;
					_screenIconsByHandle[handle] = ScreenIcon.LOCKED;
					continue;
				}
				array[validCount++] = num2;
				if (icon == ScreenIcon.NONE)
				{
					_screenIconsByHandle.Remove(handle);
				}
				else
				{
					_screenIconsByHandle[handle] = icon;
				}
			}
			SetInstancesScreenIconIndex(array, 0, validCount, (int)icon);
			SetInstancesScreenIconIndex(array, array.Length - num, num, 7);
		}

		private void SetInstancesScreenIconIndex(uint[] physicals, int validCount, int iconIndex)
		{
			SetInstancesScreenIconIndex(physicals, 0, validCount, iconIndex);
		}

		private void SetInstancesScreenIconIndex(uint[] physicals, int sourceIndex, int validCount, int iconIndex)
		{
			if (validCount == 0)
			{
				return;
			}
			iconIndex = Mathf.Clamp(iconIndex, 0, 15);
			ComputeBuffer instanceInfoBuffer = World.gat.GetInstanceInfoBuffer();
			if (instanceInfoBuffer == null)
			{
				return;
			}
			ComputeBuffer computeBuffer = _spriteIconTargetPhysicalsPool.Rent(validCount);
			computeBuffer.SetData(physicals, sourceIndex, 0, validCount);
			try
			{
				utilitiesShader.SetBuffer(_setInstancesSpriteIconIndexKernel, Constants.gatInstanceInfoID, instanceInfoBuffer);
				utilitiesShader.SetBuffer(_setInstancesSpriteIconIndexKernel, Constants.targetPhysicalIndicesID, computeBuffer);
				utilitiesShader.SetInt(Constants.iconIndexID, iconIndex);
				utilitiesShader.SetInt(Constants.setCountID, validCount);
				utilitiesShader.SetInt(Constants.instanceCountID, World.gat.instanceCount);
				utilitiesShader.Dispatch(_setInstancesSpriteIconIndexKernel, (validCount + 63) / 64, 1, 1);
			}
			finally
			{
				if (_isDestroying)
				{
					_spriteIconTargetPhysicalsPool.Release(computeBuffer);
				}
				else
				{
					RetireDispatchBuffer(computeBuffer, _spriteIconTargetPhysicalsPool);
				}
			}
		}

		public ScreenIcon GetInstancesScreenIconIndex(Handle handle)
		{
			if (World.gat == null || !World.gat.IsHandleValid(handle))
			{
				return ScreenIcon.NONE;
			}
			if (!_screenIconsByHandle.TryGetValue(handle, out var value))
			{
				return ScreenIcon.NONE;
			}
			return value;
		}

		public void CreateTemplateSpawnGroups(SpawnGroup[] spawnGroups, Vector3 position)
		{
			if (spawnGroups == null || spawnGroups.Length == 0)
			{
				return;
			}
			foreach (SpawnGroup spawnGroup in spawnGroups)
			{
				int num = Mathf.Max(spawnGroup.minSpawnCount, UnityEngine.Random.Range(0, spawnGroup.randomExtraSpawnCount));
				if (spawnGroup.spawnTemplate != null && num > 0)
				{
					Matrix4x4[] array = new Matrix4x4[num];
					for (int j = 0; j < num; j++)
					{
						float y = UnityEngine.Random.Range(0f, 360f);
						Vector3 pos = position;
						Vector2 vector = UnityEngine.Random.insideUnitCircle * 0.25f;
						pos.x += vector.x;
						pos.z += vector.y;
						array[j] = Matrix4x4.TRS(pos, Quaternion.Euler(0f, y, 0f), Vector3.one);
					}
					World.gat?.CreateInstances(array, World.gat.GetTemplateIndex(spawnGroup.spawnTemplate));
				}
			}
		}

		public void ApplyHealthDelta(Vector3 position, Handle sourceHandle, Handle targetHandle, short delta, float maxDistanceToSource, Action<InfoDeltaResult> onResult)
		{
			if (World.isShuttingDown || World.gat == null || utilitiesShader == null || _applyHealthDeltaKernel < 0)
			{
				onResult?.Invoke(new InfoDeltaResult(targetHandle, requestSucceeded: false, 0, 0, Vector3.zero));
				return;
			}
			ushort num = World.gat.ResolveHandle(sourceHandle);
			ushort physicalIndex = World.gat.ResolveHandle(targetHandle);
			ComputeBuffer instanceInfoBuffer = World.gat.GetInstanceInfoBuffer();
			ComputeBuffer instanceMatricesBuffer = World.gat.GetInstanceMatricesBuffer();
			if (num == ushort.MaxValue || physicalIndex == ushort.MaxValue || instanceInfoBuffer == null || instanceMatricesBuffer == null)
			{
				onResult?.Invoke(new InfoDeltaResult(targetHandle, requestSucceeded: false, 0, 0, Vector3.zero));
				return;
			}
			World.soundManager.PlayAudioGroup(position, smallDamageAudioGroup);
			ComputeBuffer resultBuffer = _healthDeltaResultPool.Rent(1);
			utilitiesShader.SetBuffer(_applyHealthDeltaKernel, Constants.gatInstanceInfoID, instanceInfoBuffer);
			utilitiesShader.SetBuffer(_applyHealthDeltaKernel, Constants.gatInstanceMatricesID, instanceMatricesBuffer);
			utilitiesShader.SetBuffer(_applyHealthDeltaKernel, Constants.resultID, resultBuffer);
			utilitiesShader.SetInt(Constants.sourcePhysicalIndexID, num);
			utilitiesShader.SetInt(Constants.targetPhysicalIndexID, physicalIndex);
			utilitiesShader.SetFloat(Constants.maxDistanceToSourceID, maxDistanceToSource);
			utilitiesShader.SetInt(Constants.largeObjectPhysIndexID, World.gat.largeObjectPhysIndex);
			utilitiesShader.SetInt(Constants.healthDeltaID, delta);
			utilitiesShader.SetInt(Constants.instanceCountID, World.gat.instanceCount);
			utilitiesShader.Dispatch(_applyHealthDeltaKernel, 1, 1, 1);
			AsyncGPUReadback.Request(resultBuffer, (AsyncGPUReadbackRequest req) =>
			{
				try
				{
					if (req.hasError || World.isShuttingDown)
					{
						onResult?.Invoke(new InfoDeltaResult(targetHandle, requestSucceeded: false, 0, 0, Vector3.zero));
					}
					else
					{
						InfoDeltaGpuResult infoDeltaGpuResult = req.GetData<InfoDeltaGpuResult>()[0];
						uint packedResult = infoDeltaGpuResult.packedResult;
						ushort currentValue = (ushort)(packedResult & 0xFFFF);
						short num2 = (short)((packedResult >> 16) & 0xFFFF);
						if (num2 < 0)
						{
							World.speechManager.PlaySpeech(position, AudioGroupEnum.PAIN_SMALL, physicalIndex);
						}
						onResult?.Invoke(new InfoDeltaResult(targetHandle, requestSucceeded: true, num2, currentValue, infoDeltaGpuResult.headPos, infoDeltaGpuResult.info));
					}
				}
				finally
				{
					if (_isDestroying)
					{
						_healthDeltaResultPool.Release(resultBuffer);
					}
					else
					{
						_healthDeltaResultPool.Return(resultBuffer);
					}
				}
			});
		}

		public void ApplyHungerDelta(Handle targetHandle, short delta, Action<InfoDeltaResult> onResult)
		{
			if (World.isShuttingDown || World.gat == null || utilitiesShader == null || _applyHungerDeltaKernel < 0)
			{
				onResult?.Invoke(new InfoDeltaResult(targetHandle, requestSucceeded: false, 0, 0, Vector3.zero));
				return;
			}
			ushort num = World.gat.ResolveHandle(targetHandle);
			ComputeBuffer instanceInfoBuffer = World.gat.GetInstanceInfoBuffer();
			ComputeBuffer instanceMatricesBuffer = World.gat.GetInstanceMatricesBuffer();
			if (num == ushort.MaxValue || instanceInfoBuffer == null || instanceMatricesBuffer == null)
			{
				onResult?.Invoke(new InfoDeltaResult(targetHandle, requestSucceeded: false, 0, 0, Vector3.zero));
				return;
			}
			ComputeBuffer resultBuffer = _hungerDeltaResultPool.Rent(1);
			utilitiesShader.SetBuffer(_applyHungerDeltaKernel, Constants.gatInstanceInfoID, instanceInfoBuffer);
			utilitiesShader.SetBuffer(_applyHungerDeltaKernel, Constants.gatInstanceMatricesID, instanceMatricesBuffer);
			utilitiesShader.SetBuffer(_applyHungerDeltaKernel, Constants.resultID, resultBuffer);
			utilitiesShader.SetInt(Constants.targetPhysicalIndexID, num);
			utilitiesShader.SetInt(Constants.largeObjectPhysIndexID, World.gat.largeObjectPhysIndex);
			utilitiesShader.SetInt(Constants.hungerDeltaID, delta);
			utilitiesShader.SetInt(Constants.instanceCountID, World.gat.instanceCount);
			utilitiesShader.Dispatch(_applyHungerDeltaKernel, 1, 1, 1);
			AsyncGPUReadback.Request(resultBuffer, (AsyncGPUReadbackRequest req) =>
			{
				try
				{
					if (req.hasError || World.isShuttingDown)
					{
						onResult?.Invoke(new InfoDeltaResult(targetHandle, requestSucceeded: false, 0, 0, Vector3.zero));
					}
					else
					{
						InfoDeltaGpuResult infoDeltaGpuResult = req.GetData<InfoDeltaGpuResult>()[0];
						uint packedResult = infoDeltaGpuResult.packedResult;
						ushort currentValue = (ushort)(packedResult & 0xFFFF);
						short num2 = (short)((packedResult >> 16) & 0xFFFF);
						InfoDeltaResult obj = new InfoDeltaResult(targetHandle, requestSucceeded: true, num2, currentValue, infoDeltaGpuResult.headPos, infoDeltaGpuResult.info);
						if (num2 != 0)
						{
							onHungerChanged?.Invoke(obj);
						}
						onResult?.Invoke(obj);
					}
				}
				finally
				{
					if (_isDestroying)
					{
						_hungerDeltaResultPool.Release(resultBuffer);
					}
					else
					{
						_hungerDeltaResultPool.Return(resultBuffer);
					}
				}
			});
		}
	}
}
