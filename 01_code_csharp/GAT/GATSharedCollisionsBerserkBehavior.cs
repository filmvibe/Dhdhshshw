using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace GAT
{
	public sealed class GATSharedCollisionsBerserkBehavior : MonoBehaviour
	{
		private struct BerserkerHitResultGPU
		{
			public uint packedIndices;

			public Vector3 position;

			public uint eventType;
		}

		private const int ResultBufferCount = 3;

		private const int MaxBerserkEvents = 16;

		private const int RecentEventBucketCount = 5;

		private const uint BerserkWallHitEventType = 1u;

		[SerializeField]
		private ComputeShader berserkShader;

		[SerializeField]
		private float minHitVelocity = 0.5f;

		[SerializeField]
		private float berserkPushUpForce = 5f;

		[SerializeField]
		private float berserkHorizPushForce = 5f;

		[SerializeField]
		private float wallHitKnockoutDuration = 5f;

		[SerializeField]
		[Min(0f)]
		private float collisionInflateRadius = 0.05f;

		[SerializeField]
		[Range(0f, 1f)]
		private float collisionAlignDotMin = 0.5f;

		[SerializeField]
		private AudioGroup berserkHitAudioGroup;

		[SerializeField]
		[Range(1f, 90f)]
		private float berserkHitDegreeRange = 45f;

		[SerializeField]
		private AudioGroup pigWallHitAudioGroup;

		private readonly ComputeBuffer[] _resultBuffers = new ComputeBuffer[3];

		private readonly ComputeBuffer[] _resultCountBuffers = new ComputeBuffer[3];

		private readonly bool[] _readbackPending = new bool[3];

		private readonly HashSet<ulong>[] _recentEventBuckets = new HashSet<ulong>[5]
		{
			new HashSet<ulong>(),
			new HashSet<ulong>(),
			new HashSet<ulong>(),
			new HashSet<ulong>(),
			new HashSet<ulong>()
		};

		private readonly ComputeBufferPool _resultCountPool = ComputeBufferPool.GetShared(4, ComputeBufferType.Raw);

		private int _writeBufferIndex;

		private int _activeBufferIndex = -1;

		private int _recentEventRotationFrame = -1;

		private int _berserkKernel = -1;

		private bool _destroying;

		private readonly List<Handle> _berserkHitHandles = new List<Handle>();

		private readonly HashSet<Handle> _berserkHitHandleSet = new HashSet<Handle>();

		private readonly List<Handle> _berserkWallHitHandles = new List<Handle>();

		private readonly HashSet<Handle> _berserkWallHitHandleSet = new HashSet<Handle>();

		private readonly HashSet<Handle> _knockedOutHandles = new HashSet<Handle>();

		private readonly Dictionary<Handle, Coroutine> _knockoutCoroutines = new Dictionary<Handle, Coroutine>();

		public bool HasActiveCollisionPass => _activeBufferIndex >= 0;

		public ComputeBuffer ActiveResultBuffer
		{
			get
			{
				if (_activeBufferIndex < 0)
				{
					return null;
				}
				return _resultBuffers[_activeBufferIndex];
			}
		}

		public float MinHitVelocity => minHitVelocity;

		public float CollisionInflateRadius => collisionInflateRadius;

		public float CollisionAlignDotMin => collisionAlignDotMin;

		public event Action<Handle> onHandleKnockedOut;

		private void Awake()
		{
			if (berserkShader == null)
			{
				return;
			}
			try
			{
				_berserkKernel = berserkShader.FindKernel("BerserkCheck");
			}
			catch (Exception)
			{
				_berserkKernel = -1;
			}
		}

		private void OnEnable()
		{
			if (World.gat != null)
			{
				World.gat.onHandleDeleted += OnHandleDeleted;
			}
		}

		private void OnDisable()
		{
			foreach (Coroutine value in _knockoutCoroutines.Values)
			{
				if (value != null)
				{
					StopCoroutine(value);
				}
			}
			_knockoutCoroutines.Clear();
			_knockedOutHandles.Clear();
			ClearRecentEventBuckets();
			if (World.gat != null)
			{
				World.gat.onHandleDeleted -= OnHandleDeleted;
			}
		}

		private void OnDestroy()
		{
			_destroying = true;
			for (int i = 0; i < 3; i++)
			{
				if (!_readbackPending[i])
				{
					RetireBufferAfterGpu(_resultBuffers[i]);
					_resultBuffers[i] = null;
					_resultCountPool.Release(_resultCountBuffers[i]);
					_resultCountBuffers[i] = null;
				}
			}
		}

		public bool BeginCollisionPass(GAT gat)
		{
			_activeBufferIndex = -1;
			if (!base.isActiveAndEnabled || _destroying || gat == null || gat.instanceCount <= 0 || berserkShader == null || _berserkKernel < 0)
			{
				return false;
			}
			RotateRecentEventBucketsIfNeeded();
			EnsureBuffers();
			int num = FindWritableBuffer();
			if (num < 0 || _resultBuffers[num] == null || _resultCountBuffers[num] == null)
			{
				return false;
			}
			_resultBuffers[num].SetCounterValue(0u);
			_activeBufferIndex = num;
			return true;
		}

		public void DispatchAgentHits(GAT gat)
		{
			if (!HasActiveCollisionPass || gat == null || gat.instanceCount <= 0)
			{
				return;
			}
			int num = Mathf.Clamp(gat.largeObjectPhysIndex, 0, gat.instanceCount);
			int num2 = gat.instanceCount - num;
			if (num2 > 0)
			{
				ComputeBuffer instanceMatricesBuffer = gat.GetInstanceMatricesBuffer();
				ComputeBuffer instanceVelocityBuffer = gat.GetInstanceVelocityBuffer();
				ComputeBuffer lastTimeOnGroundBuffer = gat.GetLastTimeOnGroundBuffer();
				ComputeBuffer gridCellCountsBuffer = gat.GetGridCellCountsBuffer();
				ComputeBuffer gridParticleIndicesBuffer = gat.GetGridParticleIndicesBuffer();
				if (instanceMatricesBuffer != null && instanceVelocityBuffer != null && lastTimeOnGroundBuffer != null && gridCellCountsBuffer != null && gridParticleIndicesBuffer != null)
				{
					int berserkKernel = _berserkKernel;
					berserkShader.SetBuffer(berserkKernel, Constants.gatInstanceMatricesID, instanceMatricesBuffer);
					berserkShader.SetBuffer(berserkKernel, Constants.gatInstanceVelocitiesID, instanceVelocityBuffer);
					berserkShader.SetBuffer(berserkKernel, Constants.gatLastTimeOnGroundID, lastTimeOnGroundBuffer);
					berserkShader.SetBuffer(berserkKernel, Constants.gridCellCountsID, gridCellCountsBuffer);
					berserkShader.SetBuffer(berserkKernel, Constants.gridParticleIndicesID, gridParticleIndicesBuffer);
					berserkShader.SetBuffer(berserkKernel, Constants.berserkerHitResultsAppendID, ActiveResultBuffer);
					berserkShader.SetInt(Constants.instanceCountID, gat.instanceCount);
					berserkShader.SetInt(Constants.collisionStartIndexID, num);
					berserkShader.SetInt(Constants.collisionInstanceCountID, num2);
					berserkShader.SetInt(Constants.largeObjectPhysIndexID, gat.largeObjectPhysIndex);
					berserkShader.SetFloat(Constants.smallRepulsionRangeID, gat.SmallRepulsionRange);
					berserkShader.SetFloat(Constants.bigRepulsionRangeID, gat.BigRepulsionRange);
					berserkShader.SetFloat(Constants.currentTimeID, Time.time);
					berserkShader.SetFloat(Constants.maxAirNavTimeID, GAT.maxAirNavTime);
					berserkShader.SetFloat(Constants.minHitVelocityID, minHitVelocity);
					berserkShader.SetFloat(Constants.berserkDotID, Mathf.Cos(berserkHitDegreeRange * (MathF.PI / 180f)));
					berserkShader.SetVector(Constants.berserkHitForceID, new Vector4(berserkHorizPushForce, berserkPushUpForce, 0f, 0f));
					berserkShader.Dispatch(berserkKernel, (num2 + 63) / 64, 1, 1);
				}
			}
		}

		public void EndCollisionPass()
		{
			if (HasActiveCollisionPass)
			{
				int slot = _activeBufferIndex;
				_activeBufferIndex = -1;
				_readbackPending[slot] = true;
				_writeBufferIndex = (slot + 1) % 3;
				ComputeBuffer src = _resultBuffers[slot];
				ComputeBuffer computeBuffer = _resultCountBuffers[slot];
				ComputeBuffer.CopyCount(src, computeBuffer, 0);
				AsyncGPUReadback.Request(computeBuffer, (AsyncGPUReadbackRequest request) =>
				{
					OnResultCountReadback(slot, request);
				});
			}
		}

		public bool IsKnockedOut(Handle handle)
		{
			if (_knockedOutHandles.Contains(handle) && World.gat != null)
			{
				return World.gat.IsHandleValid(handle);
			}
			return false;
		}

		public void ClearKnockedOut(Handle handle)
		{
			_knockedOutHandles.Remove(handle);
			if (_knockoutCoroutines.TryGetValue(handle, out var value) && value != null)
			{
				StopCoroutine(value);
			}
			_knockoutCoroutines.Remove(handle);
		}

		private void EnsureBuffers()
		{
			for (int i = 0; i < 3; i++)
			{
				if (_resultBuffers[i] == null)
				{
					_resultBuffers[i] = new ComputeBuffer(16, Marshal.SizeOf<BerserkerHitResultGPU>(), ComputeBufferType.Append);
					_resultBuffers[i].SetCounterValue(0u);
				}
				if (_resultCountBuffers[i] == null)
				{
					_resultCountBuffers[i] = _resultCountPool.Rent(1);
				}
			}
		}

		private void RotateRecentEventBucketsIfNeeded()
		{
			if (_recentEventRotationFrame != Time.frameCount)
			{
				_recentEventRotationFrame = Time.frameCount;
				HashSet<ulong> hashSet = _recentEventBuckets[4];
				for (int num = 4; num > 0; num--)
				{
					_recentEventBuckets[num] = _recentEventBuckets[num - 1];
				}
				_recentEventBuckets[0] = hashSet;
				hashSet.Clear();
			}
		}

		private void ClearRecentEventBuckets()
		{
			for (int i = 0; i < 5; i++)
			{
				_recentEventBuckets[i].Clear();
			}
			_recentEventRotationFrame = -1;
		}

		private int FindWritableBuffer()
		{
			for (int i = 0; i < 3; i++)
			{
				int num = (_writeBufferIndex + i) % 3;
				if (!_readbackPending[num])
				{
					return num;
				}
			}
			return -1;
		}

		private void OnResultCountReadback(int slot, AsyncGPUReadbackRequest request)
		{
			if (!_readbackPending[slot])
			{
				return;
			}
			if (request.hasError || World.isShuttingDown || _destroying)
			{
				CompleteReadback(slot);
				return;
			}
			NativeArray<uint> data = request.GetData<uint>();
			int count = ((data.Length > 0) ? Mathf.Min((int)data[0], 16) : 0);
			if (count <= 0)
			{
				CompleteReadback(slot);
				return;
			}
			AsyncGPUReadback.Request(_resultBuffers[slot], count * Marshal.SizeOf<BerserkerHitResultGPU>(), 0, (AsyncGPUReadbackRequest dataRequest) =>
			{
				OnResultDataReadback(slot, count, dataRequest);
			});
		}

		private void OnResultDataReadback(int slot, int count, AsyncGPUReadbackRequest request)
		{
			if (_readbackPending[slot])
			{
				if (!request.hasError && !World.isShuttingDown && !_destroying && World.gat != null)
				{
					ProcessResults(request.GetData<BerserkerHitResultGPU>(), count);
				}
				CompleteReadback(slot);
			}
		}

		private void ProcessResults(NativeArray<BerserkerHitResultGPU> data, int count)
		{
			_berserkHitHandles.Clear();
			_berserkHitHandleSet.Clear();
			_berserkWallHitHandles.Clear();
			_berserkWallHitHandleSet.Clear();
			for (int i = 0; i < count && i < data.Length; i++)
			{
				BerserkerHitResultGPU berserkerHitResultGPU = data[i];
				ushort stableIndex = (ushort)(berserkerHitResultGPU.packedIndices >> 16);
				Handle handle = new Handle
				{
					stableIndex = stableIndex
				};
				if (!World.gat.IsHandleValid(handle))
				{
					continue;
				}
				ulong eventKey = ((ulong)berserkerHitResultGPU.packedIndices << 32) | berserkerHitResultGPU.eventType;
				if (IsRecentEvent(eventKey))
				{
					continue;
				}
				if (berserkerHitResultGPU.eventType == 1)
				{
					if (_berserkWallHitHandleSet.Add(handle))
					{
						_berserkWallHitHandles.Add(handle);
						World.vfxBurstSpawner?.SpawnAtPos(berserkerHitResultGPU.position);
						World.soundManager?.PlayAudioGroup(berserkerHitResultGPU.position, pigWallHitAudioGroup);
					}
				}
				else if (_berserkHitHandleSet.Add(handle))
				{
					_berserkHitHandles.Add(handle);
					World.vfxBurstSpawner?.SpawnAtPos(berserkerHitResultGPU.position);
					World.soundManager?.PlayAudioGroup(berserkerHitResultGPU.position, berserkHitAudioGroup);
					if (World.playerController != null && handle.Equals(World.playerController.PossessedHandle))
					{
						World.playerController.OnDamage(1);
					}
				}
			}
			if (_berserkHitHandles.Count > 0 && World.gatAnimationManager != null)
			{
				World.gatAnimationManager.PlayAnimations(_berserkHitHandles.ToArray(), AnimationEnum.IN_AIR_FALL);
			}
			if (_berserkWallHitHandles.Count > 0 && World.gatAnimationManager != null)
			{
				World.gatAnimationManager.PlayAnimations(_berserkWallHitHandles.ToArray(), AnimationEnum.WALL_HIT, 0, filterOnlyWhenIdling: true);
				for (int j = 0; j < _berserkWallHitHandles.Count; j++)
				{
					StartKnockout(_berserkWallHitHandles[j]);
				}
			}
		}

		private bool IsRecentEvent(ulong eventKey)
		{
			for (int i = 0; i < 5; i++)
			{
				if (_recentEventBuckets[i].Contains(eventKey))
				{
					return true;
				}
			}
			_recentEventBuckets[0].Add(eventKey);
			return false;
		}

		private void CompleteReadback(int slot)
		{
			_readbackPending[slot] = false;
			if (_destroying)
			{
				_resultBuffers[slot]?.Release();
				_resultBuffers[slot] = null;
				_resultCountPool.Release(_resultCountBuffers[slot]);
				_resultCountBuffers[slot] = null;
			}
		}

		private void OnHandleDeleted(Handle handle, DeletionReason reason)
		{
			ClearKnockedOut(handle);
		}

		private void StartKnockout(Handle handle)
		{
			if (!handle.isNull && !(World.gat == null) && World.gat.IsHandleValid(handle) && _knockedOutHandles.Add(handle))
			{
				onHandleKnockedOut?.Invoke(handle);
				_knockoutCoroutines[handle] = StartCoroutine(KnockoutRoutine(handle));
			}
		}

		private IEnumerator KnockoutRoutine(Handle handle)
		{
			yield return new WaitForSeconds(Mathf.Max(0f, wallHitKnockoutDuration));
			_knockoutCoroutines.Remove(handle);
			if (_knockedOutHandles.Remove(handle) && !(World.gat == null) && World.gat.IsHandleValid(handle) && !(World.gatAnimationManager == null))
			{
				GATAnimationManager gatAnimationManager = World.gatAnimationManager;
				Handle[] handles = new Handle[1] { handle };
				Template templateFromHandle = World.gat.GetTemplateFromHandle(handle);
				gatAnimationManager.PlayAnimations(handles, AnimationEnum.KNOCKED_OUT_GET_UP, null, filterOnlyWhenIdling: false, null, templateFromHandle);
			}
		}

		private void RetireBufferAfterGpu(ComputeBuffer buffer)
		{
			if (buffer == null)
			{
				return;
			}
			if (World.bufferRelayoutUtil != null)
			{
				World.bufferRelayoutUtil.ScheduleBufferRelease(buffer);
				return;
			}
			AsyncGPUReadback.Request(buffer, (AsyncGPUReadbackRequest _) =>
			{
				buffer.Release();
			});
		}
	}
}
