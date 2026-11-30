using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace GAT
{
	public class GATSightBehavior : MonoBehaviour
	{
		private struct DebugSightCellData
		{
			public int startCellX;

			public int startCellY;

			public int startCellZ;

			public int testCell1X;

			public int testCell1Y;

			public int testCell1Z;

			public int testCell2X;

			public int testCell2Y;

			public int testCell2Z;

			public int testCell3X;

			public int testCell3Y;

			public int testCell3Z;

			public uint currentLookTargetPackedCell;
		}

		public struct SightChange
		{
			public uint handlesPacked;

			public uint sourceInfo;

			public uint epoch;

			public Vector3 sourcePosition;

			public Vector3 targetPosition;

			public Handle sourceHandle => new Handle
			{
				stableIndex = (ushort)(handlesPacked & 0xFFFF)
			};

			public Handle targetHandle
			{
				get
				{
					ushort num = (ushort)((handlesPacked >> 16) & 0xFFFF);
					if (num != ushort.MaxValue)
					{
						return new Handle
						{
							stableIndex = num
						};
					}
					return Handle.Null;
				}
			}

			public byte sourceFlowFieldIndex => (byte)(sourceInfo & 0xFF);

			public Faction sourceFaction => (Faction)((sourceInfo >> 16) & 7);

			public byte sourceFactionRaw => (byte)((sourceInfo >> 16) & 7);

			public byte sourceHunger => (byte)((sourceInfo >> 19) & 1);

			public byte sourceHealth => (byte)((sourceInfo >> 20) & 0xF);

			public byte sourceIconIndex => (byte)((sourceInfo >> 24) & 0xF);
		}

		public sealed class SightChangeBatch
		{
			public readonly uint epoch;

			public readonly SightChange[] changes;

			public SightChangeBatch(uint epoch, SightChange[] changes)
			{
				this.epoch = epoch;
				this.changes = changes ?? Array.Empty<SightChange>();
			}
		}

		private struct SightSampleState
		{
			public int nearSampleIndex;

			public int farSampleIndex;

			public int nearIterationsSinceFarSight;
		}

		[SerializeField]
		private ComputeShader behaviorShader;

		[SerializeField]
		private ComputeShader debugSightShader;

		[SerializeField]
		private SightCone smallSightCone;

		[SerializeField]
		private SightCone bigSightCone;

		[SerializeField]
		private float smallObjUpdateFrequency = 40f;

		[SerializeField]
		private float largeObjUpdateFrequency = 20f;

		[SerializeField]
		private float sharedFactionDeltaStrideLength = 10f;

		[SerializeField]
		private int maxExtraLookEvents = 64;

		[SerializeField]
		[Min(1f)]
		private int nearPerFarIterations = 3;

		[SerializeField]
		[Min(0f)]
		private float failLookFlushInterval = 0.5f;

		[SerializeField]
		private bool debugSight;

		[SerializeField]
		private bool debugToggleCurrentTargets;

		private readonly SortedDictionary<uint, SightChangeBatch> _pendingSightBatches = new SortedDictionary<uint, SightChangeBatch>();

		private readonly Dictionary<Handle, int> _sightBatchSourceIndices = new Dictionary<Handle, int>();

		private readonly List<SightChange> _sightBatchChangesScratch = new List<SightChange>();

		private readonly HashSet<uint> _failedLookFlushList = new HashSet<uint>();

		private uint[] _failedLookFlushSourceScratch = Array.Empty<uint>();

		private readonly ComputeBuffer[] _newOtherSeenAppendBuffers = new ComputeBuffer[2];

		private readonly ComputeBuffer[] _newOtherSeenCountBuffers = new ComputeBuffer[2];

		private readonly ComputeBufferPool _newOtherSeenCountPool = ComputeBufferPool.GetShared(4, ComputeBufferType.Raw);

		private int _newOtherSeenWriteBufferIndex;

		private bool _newOtherReadbackPending;

		private int _newOtherReadbackBufferIndex = -1;

		private int _updateKernel = -1;

		private int _setLookTargetKernel = -1;

		private int _alertInstancesKernel = -1;

		private float _smallObjTimer;

		private float _largeObjTimer;

		private float _failLookFlushTimer;

		private SightSampleState _smallSampleState;

		private SightSampleState _bigSampleState;

		private Vector3 _smallSamplePoint;

		private Vector3 _bigSamplePoint;

		private bool _hasSmallSamplePoint;

		private bool _hasBigSamplePoint;

		private uint _nextSightEventEpoch = 1u;

		private uint _nextSightBatchEpoch = 1u;

		private uint _nextSightBatchDispatchEpoch = 1u;

		private ComputeBufferPool _sourcePhysicalIndicesPool;

		private ComputeBuffer _debugBuffer;

		private DebugSightCellData[] _cachedDebugCells;

		private bool _debugReadbackPending;

		private int _debugKernel = -1;

		private int _lastDebugAgentCount;

		public event Action<SightChangeBatch> onSightChange;

		public void AlertInstancesToTarget(float alertRadius, GATTemplateEntry templateEntry, int onlyIfMotionSetIndex, Handle targetHandle)
		{
			if (templateEntry == null || templateEntry.template == null || templateEntry.count <= 0 || World.gat == null || World.gatAnimationManager == null || behaviorShader == null || _alertInstancesKernel < 0 || !World.gat.IsHandleValid(targetHandle))
			{
				return;
			}
			ushort num = World.gat.ResolveHandle(targetHandle);
			if (num == ushort.MaxValue || num >= World.gat.instanceCount)
			{
				return;
			}
			ComputeBuffer instanceMatricesBuffer = World.gat.GetInstanceMatricesBuffer();
			ComputeBuffer instanceInfoBuffer = World.gat.GetInstanceInfoBuffer();
			ComputeBuffer animationInfosBuffer = World.gatAnimationManager.GetAnimationInfosBuffer();
			ComputeBuffer subAnimationInfosBuffer = World.gatAnimationManager.GetSubAnimationInfosBuffer();
			if (instanceMatricesBuffer == null || instanceInfoBuffer == null || animationInfosBuffer == null || subAnimationInfosBuffer == null)
			{
				return;
			}
			int templateIndex = World.gat.GetTemplateIndex(templateEntry.template);
			if (templateIndex >= 0)
			{
				int val = World.gatAnimationManager.BuildMotionSetFilter(templateIndex, onlyIfMotionSetIndex);
				EnsureNewOtherSeenBuffers(Mathf.Max(World.gat.instanceCount, templateEntry.count) + Mathf.Max(0, maxExtraLookEvents));
				ComputeBuffer currentWriteNewOtherSeenAppendBuffer = GetCurrentWriteNewOtherSeenAppendBuffer();
				if (currentWriteNewOtherSeenAppendBuffer != null)
				{
					uint val2 = NextSightEventEpoch();
					behaviorShader.SetBuffer(_alertInstancesKernel, Constants.gatInstanceMatricesID, instanceMatricesBuffer);
					behaviorShader.SetBuffer(_alertInstancesKernel, Constants.gatInstanceInfoID, instanceInfoBuffer);
					behaviorShader.SetBuffer(_alertInstancesKernel, Constants.gatAnimationInfosID, animationInfosBuffer);
					behaviorShader.SetBuffer(_alertInstancesKernel, Constants.gatSubAnimationInfosID, subAnimationInfosBuffer);
					behaviorShader.SetBuffer(_alertInstancesKernel, Constants.newOtherSeenAppendID, currentWriteNewOtherSeenAppendBuffer);
					behaviorShader.SetInt(Constants.totalInstanceCountID, World.gat.instanceCount);
					behaviorShader.SetInt(Constants.alertStartIndexID, templateEntry.startIndex);
					behaviorShader.SetInt(Constants.alertInstanceCountID, templateEntry.count);
					behaviorShader.SetFloat(Constants.alertRadiusSqID, Mathf.Max(0f, alertRadius) * Mathf.Max(0f, alertRadius));
					behaviorShader.SetInt(Constants.alertTargetPhysicalIndexID, num);
					behaviorShader.SetInt(Constants.alertTargetStableIndexID, targetHandle.stableIndex);
					behaviorShader.SetInt(Constants.getMotionSetFilterID, val);
					behaviorShader.SetInt(Constants.alertTemplateFactionID, (int)templateEntry.template.faction);
					behaviorShader.SetInt(Constants.alertIdleAnimationCountID, templateEntry.template.idleAnimationCount);
					behaviorShader.SetInt(Constants.sightEventEpochID, (int)val2);
					behaviorShader.Dispatch(_alertInstancesKernel, (templateEntry.count + 63) / 64, 1, 1);
				}
			}
		}

		public bool SetLookTarget(Handle[] handles, Handle? newTargetHandle, bool? lockTarget)
		{
			if (handles == null || handles.Length == 0)
			{
				return false;
			}
			return DispatchSetLookTarget(handles, newTargetHandle, lockTarget);
		}

		internal bool SetLookTarget(CommandOwnershipToken owner, Handle? newTargetHandle, bool? lockTarget)
		{
			if (owner == null || owner.AgentCount == 0)
			{
				return false;
			}
			return DispatchSetLookTarget(owner.StableIndices, newTargetHandle, lockTarget);
		}

		private uint NextSightEventEpoch()
		{
			uint result = _nextSightEventEpoch++;
			if (_nextSightEventEpoch == 0)
			{
				_nextSightEventEpoch = 1u;
			}
			return result;
		}

		private uint NextSightBatchEpoch()
		{
			uint result = _nextSightBatchEpoch++;
			if (_nextSightBatchEpoch == 0)
			{
				_nextSightBatchEpoch = 1u;
			}
			return result;
		}

		private bool DispatchSetLookTarget(Handle[] handles, Handle? newTargetHandle, bool? lockTarget)
		{
			if (handles == null || handles.Length == 0)
			{
				return false;
			}
			if (World.gat == null || World.gatAnimationManager == null)
			{
				return false;
			}
			if (behaviorShader == null || _setLookTargetKernel < 0)
			{
				return false;
			}
			ComputeBuffer subAnimationInfosBuffer = World.gatAnimationManager.GetSubAnimationInfosBuffer();
			if (subAnimationInfosBuffer == null)
			{
				return false;
			}
			uint[] array = new uint[handles.Length];
			for (int i = 0; i < handles.Length; i++)
			{
				ushort num = World.gat.ResolveHandle(handles[i]);
				uint num2 = (uint)(handles[i].stableIndex & 0xFFFF);
				array[i] = (num2 << 16) | num;
			}
			return DispatchSetLookTarget(array, handles.Length, newTargetHandle, lockTarget, subAnimationInfosBuffer);
		}

		private bool DispatchSetLookTarget(IReadOnlyList<ushort> stableIndices, Handle? newTargetHandle, bool? lockTarget)
		{
			if (stableIndices == null || stableIndices.Count == 0)
			{
				return false;
			}
			if (World.gat == null || World.gatAnimationManager == null)
			{
				return false;
			}
			if (behaviorShader == null || _setLookTargetKernel < 0)
			{
				return false;
			}
			ComputeBuffer subAnimationInfosBuffer = World.gatAnimationManager.GetSubAnimationInfosBuffer();
			if (subAnimationInfosBuffer == null)
			{
				return false;
			}
			uint[] array = new uint[stableIndices.Count];
			for (int i = 0; i < stableIndices.Count; i++)
			{
				ushort num = stableIndices[i];
				ushort num2 = World.gat.ResolveHandle(new Handle
				{
					stableIndex = num
				});
				array[i] = (uint)((num << 16) | num2);
			}
			return DispatchSetLookTarget(array, stableIndices.Count, newTargetHandle, lockTarget, subAnimationInfosBuffer);
		}

		private bool DispatchSetLookTarget(uint[] sourcePhysicals, int count, Handle? newTargetHandle, bool? lockTarget, ComputeBuffer subAnimationInfos)
		{
			bool hasValue = newTargetHandle.HasValue;
			Handle handle = (hasValue ? newTargetHandle.Value : default(Handle));
			int val = (hasValue ? World.gat.ResolveHandle(handle) : (-1));
			ComputeBuffer computeBuffer = null;
			try
			{
				computeBuffer = (_sourcePhysicalIndicesPool ?? (_sourcePhysicalIndicesPool = ComputeBufferPool.GetShared(4, ComputeBufferType.Default))).Rent(count);
				computeBuffer.SetData(sourcePhysicals, 0, 0, count);
				behaviorShader.SetBuffer(_setLookTargetKernel, Constants.sourcePhysicalIndicesID, computeBuffer);
				behaviorShader.SetBuffer(_setLookTargetKernel, Constants.gatSubAnimationInfosID, subAnimationInfos);
				behaviorShader.SetInt(Constants.setCountID, count);
				behaviorShader.SetInt(Constants.totalInstanceCountID, World.gat.instanceCount);
				behaviorShader.SetInt(Constants.setLookTargetPhysicalIndexID, val);
				behaviorShader.SetInt(Constants.setLookTargetStableIndexID, hasValue ? handle.stableIndex : 0);
				behaviorShader.SetInt(Constants.setLookTargetLockedID, (!lockTarget.HasValue) ? (-1) : (lockTarget.Value ? 1 : 0));
				behaviorShader.SetInt(Constants.setLookTargetConditionalClearID, 0);
				behaviorShader.Dispatch(_setLookTargetKernel, (count + 63) / 64, 1, 1);
			}
			finally
			{
				RetireSourcePhysicalIndicesBuffer(computeBuffer);
			}
			return true;
		}

		private void TryDispatchFailedLookFlush()
		{
			if (_failedLookFlushList.Count == 0)
			{
				_failLookFlushTimer = 0f;
			}
			else if (IsSightUpdateDue(_failLookFlushTimer, failLookFlushInterval) && DispatchFailedLookFlush())
			{
				ConsumeSightUpdateTimer(ref _failLookFlushTimer, failLookFlushInterval);
			}
		}

		private bool DispatchFailedLookFlush()
		{
			if (World.gat == null || World.gatAnimationManager == null)
			{
				return false;
			}
			if (behaviorShader == null || _setLookTargetKernel < 0)
			{
				return false;
			}
			ComputeBuffer subAnimationInfosBuffer = World.gatAnimationManager.GetSubAnimationInfosBuffer();
			if (subAnimationInfosBuffer == null)
			{
				return false;
			}
			int count = _failedLookFlushList.Count;
			if (_failedLookFlushSourceScratch.Length < count)
			{
				int num = Mathf.NextPowerOfTwo(count);
				_failedLookFlushSourceScratch = new uint[num];
			}
			int num2 = 0;
			foreach (uint failedLookFlush in _failedLookFlushList)
			{
				ushort stableIndex = (ushort)(failedLookFlush & 0xFFFF);
				ushort num3 = World.gat.ResolveHandle(new Handle
				{
					stableIndex = stableIndex
				});
				if (num3 != ushort.MaxValue && num3 < World.gat.instanceCount)
				{
					_failedLookFlushSourceScratch[num2] = (((failedLookFlush >> 16) & 0xFFFF) << 16) | num3;
					num2++;
				}
			}
			if (num2 == 0)
			{
				_failedLookFlushList.Clear();
				return true;
			}
			ComputeBuffer computeBuffer = null;
			try
			{
				computeBuffer = (_sourcePhysicalIndicesPool ?? (_sourcePhysicalIndicesPool = ComputeBufferPool.GetShared(4, ComputeBufferType.Default))).Rent(num2);
				computeBuffer.SetData(_failedLookFlushSourceScratch, 0, 0, num2);
				behaviorShader.SetBuffer(_setLookTargetKernel, Constants.sourcePhysicalIndicesID, computeBuffer);
				behaviorShader.SetBuffer(_setLookTargetKernel, Constants.gatSubAnimationInfosID, subAnimationInfosBuffer);
				behaviorShader.SetInt(Constants.setCountID, num2);
				behaviorShader.SetInt(Constants.totalInstanceCountID, World.gat.instanceCount);
				behaviorShader.SetInt(Constants.setLookTargetPhysicalIndexID, -1);
				behaviorShader.SetInt(Constants.setLookTargetStableIndexID, 0);
				behaviorShader.SetInt(Constants.setLookTargetLockedID, -1);
				behaviorShader.SetInt(Constants.setLookTargetConditionalClearID, 1);
				behaviorShader.Dispatch(_setLookTargetKernel, (num2 + 63) / 64, 1, 1);
			}
			finally
			{
				RetireSourcePhysicalIndicesBuffer(computeBuffer);
			}
			_failedLookFlushList.Clear();
			return true;
		}

		private void RetireSourcePhysicalIndicesBuffer(ComputeBuffer buffer)
		{
			if (buffer == null)
			{
				return;
			}
			Action retire = () =>
			{
				(_sourcePhysicalIndicesPool ?? (_sourcePhysicalIndicesPool = ComputeBufferPool.GetShared(4, ComputeBufferType.Default))).Return(buffer);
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

		private void Awake()
		{
			if (behaviorShader != null)
			{
				_updateKernel = behaviorShader.FindKernel("AutonomousSightCheck");
				_setLookTargetKernel = behaviorShader.FindKernel("SetLookTarget");
				_alertInstancesKernel = behaviorShader.FindKernel("AlertInstancesToTarget");
			}
			if (debugSightShader != null)
			{
				_debugKernel = debugSightShader.FindKernel("AutonomousSightCheckDebugSight");
			}
			if (_sourcePhysicalIndicesPool == null)
			{
				_sourcePhysicalIndicesPool = ComputeBufferPool.GetShared(4, ComputeBufferType.Default);
			}
		}

		private void OnDestroy()
		{
			for (int i = 0; i < _newOtherSeenAppendBuffers.Length; i++)
			{
				_newOtherSeenAppendBuffers[i]?.Release();
				_newOtherSeenCountPool.Release(_newOtherSeenCountBuffers[i]);
			}
			_debugBuffer?.Release();
			_pendingSightBatches.Clear();
		}

		private void LateUpdate()
		{
			_failLookFlushTimer += Time.deltaTime;
			TryDispatchFailedLookFlush();
			if (!(World.gat == null) && !(World.gatAnimationManager == null) && World.gat.instanceCount != 0 && !(behaviorShader == null) && _updateKernel >= 0)
			{
				_smallObjTimer += Time.deltaTime;
				_largeObjTimer += Time.deltaTime;
				bool flag = IsSightUpdateDue(_smallObjTimer, smallObjUpdateFrequency);
				bool flag2 = IsSightUpdateDue(_largeObjTimer, largeObjUpdateFrequency);
				if ((flag || flag2) && !_newOtherReadbackPending && DispatchAutonomousSight(flag, flag2) && debugSight && !_debugReadbackPending)
				{
					DispatchDebugSight();
				}
			}
		}

		private void OnDrawGizmos()
		{
			if (!debugSight)
			{
				return;
			}
			smallSightCone?.DrawGizmos(base.transform.position + Vector3.up * 10f);
			bigSightCone?.DrawGizmos(base.transform.position);
			if (_cachedDebugCells == null || World.gat == null || World.isShuttingDown)
			{
				return;
			}
			Vector3 one = Vector3.one;
			for (int i = 0; i < _cachedDebugCells.Length; i++)
			{
				DebugSightCellData debugSightCellData = _cachedDebugCells[i];
				SightCone sightConeForPhysicalIndex = GetSightConeForPhysicalIndex(i);
				Vector3 vector = new Vector3((float)debugSightCellData.startCellX + 0.5f, (float)debugSightCellData.startCellY + 0.5f, (float)debugSightCellData.startCellZ + 0.5f);
				if (debugToggleCurrentTargets)
				{
					if (debugSightCellData.currentLookTargetPackedCell != uint.MaxValue)
					{
						Vector3Int vector3Int = Cell.Unpack(debugSightCellData.currentLookTargetPackedCell);
						Gizmos.color = ((sightConeForPhysicalIndex == null || Vector3.Distance(vector, vector3Int) > sightConeForPhysicalIndex.Radius) ? Color.red : Color.blue);
						Gizmos.DrawWireCube(vector, one);
						Vector3 to = new Vector3((float)vector3Int.x + 0.5f, (float)vector3Int.y + 0.5f, (float)vector3Int.z + 0.5f);
						Gizmos.DrawLine(vector, to);
					}
				}
				else
				{
					Vector3 vector2 = new Vector3((float)debugSightCellData.testCell1X + 0.5f, (float)debugSightCellData.testCell1Y + 0.5f, (float)debugSightCellData.testCell1Z + 0.5f);
					Vector3 vector3 = new Vector3((float)debugSightCellData.testCell2X + 0.5f, (float)debugSightCellData.testCell2Y + 0.5f, (float)debugSightCellData.testCell2Z + 0.5f);
					Vector3 vector4 = new Vector3((float)debugSightCellData.testCell3X + 0.5f, (float)debugSightCellData.testCell3Y + 0.5f, (float)debugSightCellData.testCell3Z + 0.5f);
					Gizmos.color = Color.grey;
					Gizmos.DrawWireCube(vector2, one);
					Gizmos.DrawWireCube(vector3, one);
					Gizmos.DrawWireCube(vector4, one);
					Gizmos.DrawLine(vector, vector2);
					Gizmos.DrawLine(vector, vector3);
					Gizmos.DrawLine(vector, vector4);
				}
			}
		}

		private void EnsureNewOtherSeenBuffers(int newCount)
		{
			for (int i = 0; i < _newOtherSeenAppendBuffers.Length; i++)
			{
				if (_newOtherSeenAppendBuffers[i] == null || _newOtherSeenAppendBuffers[i].count < newCount)
				{
					if (_newOtherReadbackPending && _newOtherReadbackBufferIndex == i)
					{
						continue;
					}
					_newOtherSeenAppendBuffers[i]?.Release();
					_newOtherSeenAppendBuffers[i] = new ComputeBuffer(newCount, 36, ComputeBufferType.Append);
					_newOtherSeenAppendBuffers[i].SetCounterValue(0u);
				}
				if (_newOtherSeenCountBuffers[i] == null)
				{
					_newOtherSeenCountBuffers[i] = _newOtherSeenCountPool.Rent(1);
				}
			}
			if (_newOtherSeenAppendBuffers[_newOtherSeenWriteBufferIndex] == null)
			{
				_newOtherSeenWriteBufferIndex = 1 - _newOtherSeenWriteBufferIndex;
			}
		}

		private ComputeBuffer GetCurrentWriteNewOtherSeenAppendBuffer()
		{
			return _newOtherSeenAppendBuffers[_newOtherSeenWriteBufferIndex];
		}

		private ComputeBuffer GetCurrentWriteNewOtherSeenCountBuffer()
		{
			return _newOtherSeenCountBuffers[_newOtherSeenWriteBufferIndex];
		}

		private static bool IsSightUpdateDue(float timer, float frequency)
		{
			if (!(frequency <= 0f))
			{
				return timer >= 1f / frequency;
			}
			return true;
		}

		private static void ConsumeSightUpdateTimer(ref float timer, float frequency)
		{
			if (frequency <= 0f)
			{
				timer = 0f;
				return;
			}
			timer -= 1f / frequency;
			if (timer < 0f)
			{
				timer = 0f;
			}
		}

		private Vector3 GetNextSamplePoint(SightCone sightCone, ref SightSampleState sampleState)
		{
			if (sightCone == null)
			{
				return Vector3.zero;
			}
			Vector3[] nearSamplePoints = sightCone.nearSamplePoints;
			Vector3[] farSamplePoints = sightCone.farSamplePoints;
			bool num = nearSamplePoints != null && nearSamplePoints.Length != 0;
			bool flag = farSamplePoints != null && farSamplePoints.Length != 0;
			if (!num)
			{
				if (!flag)
				{
					return Vector3.zero;
				}
				return farSamplePoints[sampleState.farSampleIndex % farSamplePoints.Length];
			}
			if (!flag)
			{
				return nearSamplePoints[sampleState.nearSampleIndex % nearSamplePoints.Length];
			}
			int num2 = Mathf.Max(1, nearPerFarIterations);
			if (sampleState.nearIterationsSinceFarSight >= num2)
			{
				return farSamplePoints[sampleState.farSampleIndex % farSamplePoints.Length];
			}
			return nearSamplePoints[sampleState.nearSampleIndex % nearSamplePoints.Length];
		}

		private void AdvanceSamplePoint(SightCone sightCone, ref SightSampleState sampleState)
		{
			if (sightCone == null)
			{
				return;
			}
			Vector3[] nearSamplePoints = sightCone.nearSamplePoints;
			Vector3[] farSamplePoints = sightCone.farSamplePoints;
			bool num = nearSamplePoints != null && nearSamplePoints.Length != 0;
			bool flag = farSamplePoints != null && farSamplePoints.Length != 0;
			if (!num)
			{
				if (flag)
				{
					sampleState.farSampleIndex = (sampleState.farSampleIndex + 1) % farSamplePoints.Length;
				}
				return;
			}
			if (!flag)
			{
				sampleState.nearSampleIndex = (sampleState.nearSampleIndex + 1) % nearSamplePoints.Length;
				return;
			}
			int num2 = Mathf.Max(1, nearPerFarIterations);
			if (sampleState.nearIterationsSinceFarSight >= num2)
			{
				sampleState.farSampleIndex = (sampleState.farSampleIndex + 1) % farSamplePoints.Length;
				sampleState.nearIterationsSinceFarSight = 0;
			}
			else
			{
				sampleState.nearSampleIndex = (sampleState.nearSampleIndex + 1) % nearSamplePoints.Length;
				sampleState.nearIterationsSinceFarSight++;
			}
		}

		private bool BindSharedParams(ComputeShader cs, int kernel, int startIndex, int agentCount, SightCone sightCone, Vector3 samplePoint)
		{
			ComputeBuffer instanceMatricesBuffer = World.gat.GetInstanceMatricesBuffer();
			ComputeBuffer instanceInfoBuffer = World.gat.GetInstanceInfoBuffer();
			ComputeBuffer gridCellCountsBuffer = World.gat.GetGridCellCountsBuffer();
			ComputeBuffer gridParticleIndicesBuffer = World.gat.GetGridParticleIndicesBuffer();
			ComputeBuffer computeBuffer = World.gatAnimationManager?.GetSubAnimationInfosBuffer();
			if (instanceMatricesBuffer == null || instanceInfoBuffer == null || gridCellCountsBuffer == null || gridParticleIndicesBuffer == null || computeBuffer == null)
			{
				return false;
			}
			cs.SetBuffer(kernel, Constants.gatInstanceMatricesID, instanceMatricesBuffer);
			cs.SetBuffer(kernel, Constants.gatInstanceInfoID, instanceInfoBuffer);
			cs.SetBuffer(kernel, Constants.gridCellCountsID, gridCellCountsBuffer);
			cs.SetBuffer(kernel, Constants.gridParticleIndicesID, gridParticleIndicesBuffer);
			cs.SetBuffer(kernel, Constants.gatSubAnimationInfosID, computeBuffer);
			cs.SetInt(Constants.agentCountID, agentCount);
			cs.SetInt(Constants.totalInstanceCountID, World.gat.instanceCount);
			cs.SetInt(Constants.sightStartIndexID, startIndex);
			cs.SetInt(Constants.sharedFactionSwitchStrideFrameID, (int)(Time.time / (sharedFactionDeltaStrideLength + 0.01f)));
			cs.SetInt(Constants.cellMinYID, 0);
			cs.SetInt(Constants.cellMaxYID, 255);
			cs.SetFloat(Constants.sightConeSqRadiusID, (sightCone != null) ? (sightCone.Radius * sightCone.Radius) : 0f);
			cs.SetFloat(Constants.sightConeSourceRadiusSqID, (sightCone != null) ? (sightCone.SourceRadius * sightCone.SourceRadius) : 0f);
			cs.SetFloat(Constants.sightConeCosHalfFovID, (sightCone != null) ? sightCone.CosHalfFov : (-1f));
			cs.SetVector(Constants.precomputedSamplePointID, new Vector4(samplePoint.x, samplePoint.y, samplePoint.z, 0f));
			World.heightfield?.BindToComputeShader(cs, kernel);
			return true;
		}

		private bool DispatchAutonomousSight(bool smallDue, bool largeDue)
		{
			ComputeBuffer instanceMatricesBuffer = World.gat.GetInstanceMatricesBuffer();
			ComputeBuffer gridCellCountsBuffer = World.gat.GetGridCellCountsBuffer();
			if (instanceMatricesBuffer == null || gridCellCountsBuffer == null)
			{
				return false;
			}
			int instanceCount = World.gat.instanceCount;
			int num = Mathf.Clamp(World.gat.largeObjectPhysIndex, 0, instanceCount);
			int agentCount = num;
			int agentCount2 = instanceCount - num;
			EnsureNewOtherSeenBuffers(instanceCount + Mathf.Max(0, maxExtraLookEvents));
			ComputeBuffer currentWriteNewOtherSeenAppendBuffer = GetCurrentWriteNewOtherSeenAppendBuffer();
			ComputeBuffer currentWriteNewOtherSeenCountBuffer = GetCurrentWriteNewOtherSeenCountBuffer();
			if (currentWriteNewOtherSeenAppendBuffer == null || currentWriteNewOtherSeenCountBuffer == null)
			{
				return false;
			}
			uint eventEpoch = NextSightEventEpoch();
			bool flag = false;
			bool flag2 = false;
			if (smallDue)
			{
				flag = DispatchSightRange(0, agentCount, smallSightCone, ref _smallSampleState, currentWriteNewOtherSeenAppendBuffer, eventEpoch, out _smallSamplePoint);
				if (flag)
				{
					_hasSmallSamplePoint = true;
				}
			}
			if (largeDue)
			{
				flag2 = DispatchSightRange(num, agentCount2, bigSightCone, ref _bigSampleState, currentWriteNewOtherSeenAppendBuffer, eventEpoch, out _bigSamplePoint);
				if (flag2)
				{
					_hasBigSamplePoint = true;
				}
			}
			if (!flag && !flag2)
			{
				return false;
			}
			if (flag)
			{
				ConsumeSightUpdateTimer(ref _smallObjTimer, smallObjUpdateFrequency);
			}
			if (flag2)
			{
				ConsumeSightUpdateTimer(ref _largeObjTimer, largeObjUpdateFrequency);
			}
			int readBufferIndex = _newOtherSeenWriteBufferIndex;
			ComputeBuffer readAppendBuffer = currentWriteNewOtherSeenAppendBuffer;
			ComputeBuffer computeBuffer = currentWriteNewOtherSeenCountBuffer;
			uint batchEpoch = NextSightBatchEpoch();
			ComputeBuffer.CopyCount(readAppendBuffer, computeBuffer, 0);
			_newOtherReadbackPending = true;
			_newOtherReadbackBufferIndex = readBufferIndex;
			_newOtherSeenWriteBufferIndex = 1 - _newOtherSeenWriteBufferIndex;
			GetCurrentWriteNewOtherSeenAppendBuffer()?.SetCounterValue(0u);
			AsyncGPUReadback.Request(computeBuffer, (AsyncGPUReadbackRequest countReq) =>
			{
				if (countReq.hasError || World.isShuttingDown)
				{
					QueueSightBatch(batchEpoch, Array.Empty<SightChange>());
					EndNewOtherSeenReadback(readBufferIndex);
				}
				else
				{
					int seenCount = (int)countReq.GetData<uint>()[0];
					if (seenCount <= 0)
					{
						QueueSightBatch(batchEpoch, Array.Empty<SightChange>());
						EndNewOtherSeenReadback(readBufferIndex);
					}
					else
					{
						AsyncGPUReadback.Request(readAppendBuffer, (AsyncGPUReadbackRequest dataReq) =>
						{
							if (dataReq.hasError || World.isShuttingDown || World.gat == null)
							{
								QueueSightBatch(batchEpoch, Array.Empty<SightChange>());
							}
							else
							{
								NativeArray<SightChange> data = dataReq.GetData<SightChange>();
								QueueSightBatch(batchEpoch, data, Mathf.Min(seenCount, data.Length));
							}
							EndNewOtherSeenReadback(readBufferIndex);
						});
					}
				}
			});
			return true;
		}

		private bool DispatchSightRange(int startIndex, int agentCount, SightCone sightCone, ref SightSampleState sampleState, ComputeBuffer appendBuffer, uint eventEpoch, out Vector3 samplePoint)
		{
			samplePoint = GetNextSamplePoint(sightCone, ref sampleState);
			if (agentCount <= 0 || sightCone == null || appendBuffer == null)
			{
				return false;
			}
			if (!BindSharedParams(behaviorShader, _updateKernel, startIndex, agentCount, sightCone, samplePoint))
			{
				return false;
			}
			behaviorShader.SetInt(Constants.sightEventEpochID, (int)eventEpoch);
			behaviorShader.SetBuffer(_updateKernel, Constants.newOtherSeenAppendID, appendBuffer);
			behaviorShader.Dispatch(_updateKernel, (agentCount + 63) / 64, 1, 1);
			AdvanceSamplePoint(sightCone, ref sampleState);
			return true;
		}

		private void QueueSightBatch(uint batchEpoch, NativeArray<SightChange> raw, int count)
		{
			_sightBatchSourceIndices.Clear();
			_sightBatchChangesScratch.Clear();
			if (World.gat == null)
			{
				QueueSightBatch(batchEpoch, Array.Empty<SightChange>());
				return;
			}
			for (int i = 0; i < count; i++)
			{
				SightChange sightChange = raw[i];
				Handle sourceHandle = sightChange.sourceHandle;
				Handle targetHandle = sightChange.targetHandle;
				if (!World.gat.IsHandleValid(sourceHandle) || (!targetHandle.isNull && !World.gat.IsHandleValid(targetHandle)))
				{
					continue;
				}
				if (_sightBatchSourceIndices.TryGetValue(sourceHandle, out var value))
				{
					if (IsSightEpochBefore(_sightBatchChangesScratch[value].epoch, sightChange.epoch))
					{
						_sightBatchChangesScratch[value] = sightChange;
					}
				}
				else
				{
					_sightBatchSourceIndices.Add(sourceHandle, _sightBatchChangesScratch.Count);
					_sightBatchChangesScratch.Add(sightChange);
				}
			}
			int num = 0;
			for (int j = 0; j < _sightBatchChangesScratch.Count; j++)
			{
				SightChange value2 = _sightBatchChangesScratch[j];
				Handle targetHandle2 = value2.targetHandle;
				Vector3 direction = value2.targetPosition - value2.sourcePosition;
				Vector3 vector = new Vector3(0f, 0.5f, 0f);
				float magnitude = direction.magnitude;
				if (!targetHandle2.isNull && magnitude > 1E-06f && World.Raycast(value2.sourcePosition + vector, direction, magnitude, out var _, CPUCollisionMask.NONE))
				{
					_failedLookFlushList.Add(value2.handlesPacked);
					continue;
				}
				if (!targetHandle2.isNull)
				{
					_failedLookFlushList.Remove(value2.handlesPacked);
				}
				_sightBatchChangesScratch[num++] = value2;
			}
			if (num < _sightBatchChangesScratch.Count)
			{
				_sightBatchChangesScratch.RemoveRange(num, _sightBatchChangesScratch.Count - num);
			}
			if (_sightBatchChangesScratch.Count > 1)
			{
				_sightBatchChangesScratch.Sort(CompareSightChangesChronologically);
			}
			SightChange[] changes = ((_sightBatchChangesScratch.Count == 0) ? Array.Empty<SightChange>() : _sightBatchChangesScratch.ToArray());
			QueueSightBatch(batchEpoch, changes);
		}

		private void QueueSightBatch(uint batchEpoch, SightChange[] changes)
		{
			_pendingSightBatches[batchEpoch] = new SightChangeBatch(batchEpoch, changes);
			DrainSightEventQueue();
		}

		private void DrainSightEventQueue()
		{
			SightChangeBatch value;
			while (_pendingSightBatches.TryGetValue(_nextSightBatchDispatchEpoch, out value))
			{
				_pendingSightBatches.Remove(_nextSightBatchDispatchEpoch);
				_nextSightBatchDispatchEpoch++;
				if (_nextSightBatchDispatchEpoch == 0)
				{
					_nextSightBatchDispatchEpoch = 1u;
				}
				if (value.changes.Length != 0)
				{
					try
					{
						onSightChange?.Invoke(value);
					}
					catch (Exception exception)
					{
						Debug.LogException(exception);
					}
				}
			}
		}

		private static bool IsSightEpochBefore(uint epoch, uint referenceEpoch)
		{
			if (epoch != referenceEpoch)
			{
				return (int)(epoch - referenceEpoch) < 0;
			}
			return false;
		}

		private static int CompareSightChangesChronologically(SightChange left, SightChange right)
		{
			if (left.epoch == right.epoch)
			{
				return 0;
			}
			return (int)(left.epoch - right.epoch);
		}

		private void EndNewOtherSeenReadback(int readBufferIndex)
		{
			if (!World.isShuttingDown && _newOtherSeenAppendBuffers != null && readBufferIndex >= 0 && readBufferIndex < _newOtherSeenAppendBuffers.Length)
			{
				ComputeBuffer computeBuffer = _newOtherSeenAppendBuffers[readBufferIndex];
				if (computeBuffer != null && computeBuffer.IsValid())
				{
					computeBuffer.SetCounterValue(0u);
				}
			}
			_newOtherReadbackPending = false;
			_newOtherReadbackBufferIndex = -1;
		}

		private void DispatchDebugSight()
		{
			if (debugSightShader == null || _debugKernel < 0)
			{
				return;
			}
			int count = World.gat.instanceCount;
			if (_debugBuffer == null || _lastDebugAgentCount != count)
			{
				_debugBuffer?.Release();
				_debugBuffer = new ComputeBuffer(count, 52);
				_lastDebugAgentCount = count;
			}
			int num = Mathf.Clamp(World.gat.largeObjectPhysIndex, 0, count);
			int agentCount = num;
			int agentCount2 = count - num;
			if (!_hasSmallSamplePoint)
			{
				_smallSamplePoint = GetNextSamplePoint(smallSightCone, ref _smallSampleState);
				_hasSmallSamplePoint = true;
			}
			if (!_hasBigSamplePoint)
			{
				_bigSamplePoint = GetNextSamplePoint(bigSightCone, ref _bigSampleState);
				_hasBigSamplePoint = true;
			}
			DispatchDebugSightRange(0, agentCount, smallSightCone, _smallSamplePoint);
			DispatchDebugSightRange(num, agentCount2, bigSightCone, _bigSamplePoint);
			_debugReadbackPending = true;
			AsyncGPUReadback.Request(_debugBuffer, (AsyncGPUReadbackRequest dataReq) =>
			{
				if (dataReq.hasError || World.isShuttingDown)
				{
					_debugReadbackPending = false;
				}
				else
				{
					NativeArray<DebugSightCellData> data = dataReq.GetData<DebugSightCellData>();
					_cachedDebugCells = new DebugSightCellData[count];
					data.Slice(0, count).CopyTo(_cachedDebugCells);
					_debugReadbackPending = false;
				}
			});
		}

		private void DispatchDebugSightRange(int startIndex, int agentCount, SightCone sightCone, Vector3 samplePoint)
		{
			if (agentCount > 0 && BindSharedParams(debugSightShader, _debugKernel, startIndex, agentCount, sightCone, samplePoint))
			{
				debugSightShader.SetBuffer(_debugKernel, Constants.debugCellsID, _debugBuffer);
				debugSightShader.Dispatch(_debugKernel, (agentCount + 63) / 64, 1, 1);
			}
		}

		private SightCone GetSightConeForPhysicalIndex(int physicalIndex)
		{
			int num = ((World.gat != null) ? Mathf.Clamp(World.gat.largeObjectPhysIndex, 0, World.gat.instanceCount) : int.MaxValue);
			if (physicalIndex < num)
			{
				return smallSightCone;
			}
			return bigSightCone;
		}
	}
}
