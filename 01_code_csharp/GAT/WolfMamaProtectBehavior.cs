using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace GAT
{
	[DisallowMultipleComponent]
	[RequireComponent(typeof(WolfMama))]
	[RequireComponent(typeof(Animator))]
	[RequireComponent(typeof(WolfMamaIdleBehaviors))]
	public sealed class WolfMamaProtectBehavior : MonoBehaviour
	{
		private struct ProtectResult
		{
			public uint sourceStableIndex;

			public uint targetStableIndex;

			public float distanceSq;

			public Vector3 sourcePosition;
		}

		private enum ScanMode
		{
			Closest = 0,
			Scare = 1
		}

		private const ushort InvalidStableIndex = ushort.MaxValue;

		private const string StandingRoarAnimation = "standing_scare";

		private static readonly int GatInstanceMatricesID = Shader.PropertyToID("_GATInstanceMatrices");

		private static readonly int GatInstanceInfoID = Shader.PropertyToID("_GATInstanceInfo");

		private static readonly int GatSubAnimationInfosID = Shader.PropertyToID("_GATSubAnimationInfos");

		private static readonly int SourcePhysicalIndicesID = Shader.PropertyToID("_SourcePhysicalIndices");

		private static readonly int ClosestResultsID = Shader.PropertyToID("_ClosestResults");

		private static readonly int ScareResultsID = Shader.PropertyToID("_ScareResults");

		private static readonly int SourceCountID = Shader.PropertyToID("_SourceCount");

		private static readonly int SourceOutputOffsetID = Shader.PropertyToID("_SourceOutputOffset");

		private static readonly int ScanModeID = Shader.PropertyToID("_ScanMode");

		private static readonly int TotalInstanceCountID = Shader.PropertyToID("_TotalInstanceCount");

		private static readonly int WolfMamaOriginID = Shader.PropertyToID("_WolfMamaOrigin");

		private static readonly int WolfMamaRadiusSqID = Shader.PropertyToID("_WolfMamaRadiusSq");

		[Header("Detection")]
		[SerializeField]
		[Min(0.05f)]
		private float scanFrequency = 2f;

		[SerializeField]
		[Min(0f)]
		private float defendRadius = 7f;

		[SerializeField]
		[Min(0f)]
		private float defendScareAwayRadius = 5f;

		[SerializeField]
		private ComputeShader protectionShader;

		[Header("Facing")]
		[SerializeField]
		[Min(0f)]
		private float rotationSpeed = 8f;

		[SerializeField]
		[Min(0f)]
		private float rootRotationSpeedMultiplier = 1f;

		[Header("Roar")]
		[SerializeField]
		[Min(0f)]
		private float scareRunAwayDuration = 5f;

		[SerializeField]
		[Min(2.5f)]
		private float roarCooldown = 3f;

		[SerializeField]
		private AudioGroup roarAudioGroup;

		private WolfMama _wolfMama;

		private WolfMamaIdleBehaviors _idleBehaviors;

		private Animator _animator;

		private Handle _fakeGATHandle = Handle.Null;

		private Handle _trackedAttacker = Handle.Null;

		private Vector3 _trackedAttackerPosition;

		private bool _hasTrackedAttackerPosition;

		private bool _lookTargetLocked;

		private bool _wasInScareRange;

		private bool _roarInProgress;

		private float _lastRoarTime = float.NegativeInfinity;

		private float _scanTimer;

		private int _scanKernel = -1;

		private bool _movementFlagInitialized;

		private bool _movementDisabled;

		private bool _scanPending;

		private bool _scareScanRequested;

		private bool _releaseBuffersAfterReadback;

		private int _requestSerial;

		private int _pendingRequestSerial;

		private ScanMode _pendingScanMode;

		private int _pendingClosestResultCount;

		private Coroutine _fleeCoroutine;

		private Coroutine _roarRotationCoroutine;

		private ComputeBuffer _closestResults;

		private ComputeBuffer _scareResults;

		private ComputeBuffer _scareCountBuffer;

		private static int ResultStride => Marshal.SizeOf<ProtectResult>();

		private void Awake()
		{
			_wolfMama = GetComponent<WolfMama>();
			_idleBehaviors = GetComponent<WolfMamaIdleBehaviors>();
			_animator = GetComponent<Animator>();
			if (protectionShader != null)
			{
				_scanKernel = protectionShader.FindKernel("ScanCombat");
			}
		}

		private void OnDrawGizmos()
		{
			Color color = Gizmos.color;
			Vector3 position = base.transform.position;
			Gizmos.color = Color.yellow;
			Gizmos.DrawWireSphere(position, Mathf.Max(0f, defendRadius));
			Gizmos.color = Color.red;
			Gizmos.DrawWireSphere(position, Mathf.Max(0f, defendScareAwayRadius));
			Gizmos.color = color;
		}

		private void OnEnable()
		{
			_scanTimer = 0f;
			_scareScanRequested = false;
			if (World.gat != null)
			{
				World.gat.onHandleDeleted += OnHandleDeleted;
			}
		}

		private void Update()
		{
			TrySyncFakeGATHandle();
			UpdateMovementFlag();
			UpdateRoarState();
			UpdateTrackedAttacker();
			if (_scareScanRequested)
			{
				if (!_scanPending && DispatchScan(ScanMode.Scare, defendScareAwayRadius))
				{
					_scareScanRequested = false;
				}
			}
			else if (!_scanPending && !((_scanTimer -= Time.deltaTime) > 0f))
			{
				_scanTimer = Mathf.Max(0.05f, 1f / Mathf.Max(0.05f, scanFrequency));
				DispatchScan(ScanMode.Closest, defendRadius);
			}
		}

		private void LateUpdate()
		{
			if (_hasTrackedAttackerPosition && !_trackedAttacker.isNull && !(_wolfMama == null))
			{
				Vector3 wolfMamaPosition = GetWolfMamaPosition();
				Vector3 targetForward = _trackedAttackerPosition - wolfMamaPosition;
				targetForward.y = 0f;
				_wolfMama.LerpTransformForward(targetForward, Mathf.Max(0f, rotationSpeed) * Mathf.Max(0f, rootRotationSpeedMultiplier));
			}
		}

		public void TriggerScareAttackers()
		{
			if (base.isActiveAndEnabled && TrySyncFakeGATHandle())
			{
				_idleBehaviors?.CancelIdleAnimation();
				_scareScanRequested = true;
				_roarInProgress = false;
				World.soundManager.PlayAudioGroup(GetWolfMamaPosition(), roarAudioGroup);
			}
		}

		private void UpdateTrackedAttacker()
		{
			if (_trackedAttacker.isNull)
			{
				return;
			}
			GATSmartCombatBehavior gatSmartCombatBehavior = World.gatSmartCombatBehavior;
			if (World.gat == null || gatSmartCombatBehavior == null || !gatSmartCombatBehavior.IsAssigned(_trackedAttacker) || !World.gat.IsHandleValid(_trackedAttacker) || World.fakeGATManager == null)
			{
				ClearTrackedAttacker();
			}
			else
			{
				if (!World.fakeGATManager.TryGetPosition(_trackedAttacker.stableIndex, out var position))
				{
					return;
				}
				Vector3 wolfMamaPosition = GetWolfMamaPosition();
				float sqrMagnitude = (position - wolfMamaPosition).sqrMagnitude;
				if (sqrMagnitude > GetRadiusSq(defendRadius))
				{
					ClearTrackedAttacker();
					return;
				}
				_trackedAttackerPosition = position;
				_hasTrackedAttackerPosition = true;
				bool flag = sqrMagnitude <= GetRadiusSq(defendScareAwayRadius);
				if (flag && !_wasInScareRange)
				{
					TryStartRoar();
				}
				_wasInScareRange = flag;
			}
		}

		private void TryStartRoar()
		{
			if (!_roarInProgress && !(Time.time < _lastRoarTime + Mathf.Max(3f, roarCooldown)))
			{
				_roarInProgress = true;
				_lastRoarTime = Time.time;
				_idleBehaviors?.CancelIdleAnimation();
				_wolfMama.PlayAnimation("standing_scare", BodyState.STANDING);
				_roarRotationCoroutine = StartCoroutine(RotateTowardsTrackedAttackerDuringRoar());
				World.commandService?.MoveUnassignedAgentsTo(_fakeGATHandle, GetWolfMamaPosition(), defendRadius);
			}
		}

		private void UpdateRoarState()
		{
			if (_roarInProgress && !(_animator == null) && !_animator.IsInTransition(0))
			{
				_roarInProgress = _animator.GetCurrentAnimatorStateInfo(0).IsName("standing_scare");
			}
		}

		private IEnumerator RotateTowardsTrackedAttackerDuringRoar()
		{
			while (base.isActiveAndEnabled && _animator != null && (_animator.IsInTransition(0) || _animator.GetCurrentAnimatorStateInfo(0).IsName("standing_scare")))
			{
				if (_hasTrackedAttackerPosition)
				{
					Vector3 targetForward = _trackedAttackerPosition - GetWolfMamaPosition();
					targetForward.y = 0f;
					_wolfMama.LerpTransformForward(targetForward, rotationSpeed);
				}
				yield return null;
			}
			_roarRotationCoroutine = null;
		}

		private void UpdateMovementFlag()
		{
			if (!_fakeGATHandle.isNull && !(World.gat == null))
			{
				bool flag = _wolfMama.MovementAlpha <= 0.5f;
				if (!_movementFlagInitialized || flag != _movementDisabled)
				{
					_movementFlagInitialized = true;
					_movementDisabled = flag;
					World.gat.SetInstanceFlag(_fakeGATHandle, GAT.InstanceFlags.Movement, !flag);
				}
			}
		}

		private bool DispatchScan(ScanMode mode, float radius)
		{
			if (_scanPending)
			{
				return false;
			}
			if (protectionShader == null || _scanKernel < 0 || World.gat == null || World.gatAnimationManager == null || !TrySyncFakeGATHandle())
			{
				return FailScan(mode);
			}
			GATSmartCombatBehavior gatSmartCombatBehavior = World.gatSmartCombatBehavior;
			if (gatSmartCombatBehavior == null)
			{
				return FailScan(mode);
			}
			ComputeBuffer instanceMatricesBuffer = World.gat.GetInstanceMatricesBuffer();
			ComputeBuffer instanceInfoBuffer = World.gat.GetInstanceInfoBuffer();
			ComputeBuffer subAnimationInfosBuffer = World.gatAnimationManager.GetSubAnimationInfosBuffer();
			if (instanceMatricesBuffer == null || instanceInfoBuffer == null || subAnimationInfosBuffer == null)
			{
				return FailScan(mode);
			}
			int requiredCount = Mathf.Max(1, gatSmartCombatBehavior.ActiveSourceCount);
			EnsureClosestResults(requiredCount);
			EnsureScareResults(requiredCount);
			Vector3 wolfMamaPosition = GetWolfMamaPosition();
			protectionShader.SetBuffer(_scanKernel, GatInstanceMatricesID, instanceMatricesBuffer);
			protectionShader.SetBuffer(_scanKernel, GatInstanceInfoID, instanceInfoBuffer);
			protectionShader.SetBuffer(_scanKernel, GatSubAnimationInfosID, subAnimationInfosBuffer);
			protectionShader.SetBuffer(_scanKernel, ClosestResultsID, _closestResults);
			protectionShader.SetBuffer(_scanKernel, ScareResultsID, _scareResults);
			protectionShader.SetInt(TotalInstanceCountID, World.gat.instanceCount);
			protectionShader.SetVector(WolfMamaOriginID, new Vector4(wolfMamaPosition.x, wolfMamaPosition.y, wolfMamaPosition.z, 0f));
			protectionShader.SetFloat(WolfMamaRadiusSqID, GetRadiusSq(radius));
			protectionShader.SetInt(ScanModeID, (int)mode);
			if (mode == ScanMode.Scare)
			{
				_scareResults.SetCounterValue(0u);
			}
			int outputOffset = 0;
			bool dispatched = false;
			if (!gatSmartCombatBehavior.VisitActiveCombatGroups((ComputeBuffer sourcePhysicalIndices, int count, Faction sourceFaction) =>
			{
				if (sourceFaction != Faction.PLAYER)
				{
					protectionShader.SetBuffer(_scanKernel, SourcePhysicalIndicesID, sourcePhysicalIndices);
					protectionShader.SetInt(SourceCountID, count);
					protectionShader.SetInt(SourceOutputOffsetID, outputOffset);
					protectionShader.Dispatch(_scanKernel, (count + 63) / 64, 1, 1);
					outputOffset += count;
					dispatched = true;
				}
			}) || !dispatched)
			{
				return FailScan(mode);
			}
			int requestSerial = ++_requestSerial;
			_scanPending = true;
			_pendingRequestSerial = requestSerial;
			_pendingScanMode = mode;
			_pendingClosestResultCount = outputOffset;
			if (mode == ScanMode.Closest)
			{
				ComputeBuffer resultBuffer = _closestResults;
				AsyncGPUReadback.Request(resultBuffer, (AsyncGPUReadbackRequest request) =>
				{
					if (IsCurrentReadback(requestSerial, resultBuffer) && !request.hasError && !World.isShuttingDown)
					{
						ProcessClosestResults(request, _pendingClosestResultCount);
					}
					FinishReadback(requestSerial);
				});
			}
			else
			{
				ComputeBuffer resultBuffer2 = _scareResults;
				ComputeBuffer scareCountBuffer = _scareCountBuffer;
				ComputeBuffer.CopyCount(resultBuffer2, scareCountBuffer, 0);
				AsyncGPUReadback.Request(scareCountBuffer, (AsyncGPUReadbackRequest countRequest) =>
				{
					if (!IsCurrentReadback(requestSerial, resultBuffer2) || countRequest.hasError || World.isShuttingDown)
					{
						FinishReadback(requestSerial);
					}
					else
					{
						int resultCount = (int)countRequest.GetData<uint>()[0];
						if (resultCount <= 0)
						{
							FinishReadback(requestSerial);
						}
						else
						{
							AsyncGPUReadback.Request(resultBuffer2, (AsyncGPUReadbackRequest dataRequest) =>
							{
								if (IsCurrentReadback(requestSerial, resultBuffer2) && !dataRequest.hasError && !World.isShuttingDown)
								{
									ProcessScareResults(dataRequest, resultCount);
								}
								FinishReadback(requestSerial);
							});
						}
					}
				});
			}
			return true;
		}

		private bool FailScan(ScanMode mode)
		{
			if (mode == ScanMode.Closest)
			{
				ClearTrackedAttacker();
			}
			return false;
		}

		private void ProcessClosestResults(AsyncGPUReadbackRequest request, int resultCount)
		{
			NativeArray<ProtectResult> data = request.GetData<ProtectResult>();
			int num = Mathf.Min(resultCount, data.Length);
			ProtectResult protectResult = default;
			float num2 = float.PositiveInfinity;
			bool flag = false;
			for (int i = 0; i < num; i++)
			{
				ProtectResult protectResult2 = data[i];
				if (IsValidResult(protectResult2) && !float.IsNaN(protectResult2.distanceSq) && !(protectResult2.distanceSq >= num2))
				{
					protectResult = protectResult2;
					num2 = protectResult2.distanceSq;
					flag = true;
				}
			}
			if (!flag)
			{
				ClearTrackedAttacker();
				return;
			}
			SetTrackedAttacker(new Handle
			{
				stableIndex = (ushort)protectResult.sourceStableIndex
			}, protectResult.sourcePosition);
		}

		private void ProcessScareResults(AsyncGPUReadbackRequest request, int resultCount)
		{
			NativeArray<ProtectResult> data = request.GetData<ProtectResult>();
			int num = Mathf.Min(resultCount, data.Length);
			List<Handle> list = new List<Handle>(num);
			for (int i = 0; i < num; i++)
			{
				ProtectResult result = data[i];
				if (IsValidResult(result))
				{
					list.Add(new Handle
					{
						stableIndex = (ushort)result.sourceStableIndex
					});
				}
			}
			GATSmartCombatBehavior gatSmartCombatBehavior = World.gatSmartCombatBehavior;
			if (list.Count != 0 && !(gatSmartCombatBehavior == null))
			{
				Handle[] array = list.ToArray();
				World.gatAnimationManager?.PlayAnimations(array, AnimationEnum.ALERT, 0, filterOnlyWhenIdling: true);
				for (int j = 0; j < array.Length; j++)
				{
					gatSmartCombatBehavior.PreventAttacker(array[j], scareRunAwayDuration);
				}
				gatSmartCombatBehavior.StopAttacking(array);
				if (Array.IndexOf(array, _trackedAttacker) >= 0)
				{
					ClearTrackedAttacker();
				}
				StartFlee(array);
			}
		}

		private static bool IsValidResult(ProtectResult result)
		{
			if (result.sourceStableIndex == 65535 || result.targetStableIndex == 65535 || World.gat == null)
			{
				return false;
			}
			if (World.gat.IsHandleValid(new Handle
			{
				stableIndex = (ushort)result.sourceStableIndex
			}))
			{
				return World.gat.IsHandleValid(new Handle
				{
					stableIndex = (ushort)result.targetStableIndex
				});
			}
			return false;
		}

		private void StartFlee(Handle[] sources)
		{
			if (_fleeCoroutine != null)
			{
				StopCoroutine(_fleeCoroutine);
			}
			_fleeCoroutine = StartCoroutine(Flee(sources));
		}

		private IEnumerator Flee(Handle[] sources)
		{
			float endTime = Time.time + Mathf.Max(0f, scareRunAwayDuration);
			while (base.isActiveAndEnabled && Time.time < endTime)
			{
				if (World.gat != null && World.gatUtilities != null)
				{
					List<Handle> list = new List<Handle>(sources.Length);
					for (int i = 0; i < sources.Length; i++)
					{
						if (World.gat.IsHandleValid(sources[i]))
						{
							list.Add(sources[i]);
						}
					}
					if (list.Count > 0)
					{
						World.gatUtilities.SetInstancesMoveAwayFromPointImmediate(list.ToArray(), GetWolfMamaPosition());
					}
				}
				yield return null;
			}
			_fleeCoroutine = null;
		}

		private void SetTrackedAttacker(Handle attacker, Vector3 position)
		{
			if (_trackedAttacker != attacker)
			{
				ClearTrackedAttacker();
				if (World.fakeGATManager == null || !World.fakeGATManager.RegisterHandle(attacker))
				{
					return;
				}
				_trackedAttacker = attacker;
				if (!_fakeGATHandle.isNull && World.gatSightBehavior != null)
				{
					_lookTargetLocked = World.gatSightBehavior.SetLookTarget(new Handle[1] { _fakeGATHandle }, attacker, true);
				}
			}
			_trackedAttackerPosition = position;
			_hasTrackedAttackerPosition = true;
		}

		private void ClearTrackedAttacker()
		{
			if (_lookTargetLocked && !_fakeGATHandle.isNull)
			{
				World.gatSightBehavior?.SetLookTarget(new Handle[1] { _fakeGATHandle }, null, false);
			}
			if (!_trackedAttacker.isNull)
			{
				World.fakeGATManager?.UnregisterHandle(_trackedAttacker);
			}
			_trackedAttacker = Handle.Null;
			_trackedAttackerPosition = Vector3.zero;
			_hasTrackedAttackerPosition = false;
			_lookTargetLocked = false;
			_wasInScareRange = false;
			_roarInProgress = false;
		}

		private bool TrySyncFakeGATHandle()
		{
			if (_wolfMama == null || !_wolfMama.TryGetHandle(out var handle))
			{
				ClearTrackedAttacker();
				_fakeGATHandle = Handle.Null;
				return false;
			}
			if (_fakeGATHandle != handle)
			{
				ClearTrackedAttacker();
				_fakeGATHandle = handle;
				_scanTimer = 0f;
				_movementFlagInitialized = false;
			}
			if (World.fakeGATManager == null)
			{
				ClearTrackedAttacker();
				return false;
			}
			return !_fakeGATHandle.isNull;
		}

		private Vector3 GetWolfMamaPosition()
		{
			if (World.fakeGATManager != null && !_fakeGATHandle.isNull && World.fakeGATManager.TryGetPosition(_fakeGATHandle.stableIndex, out var position))
			{
				return position;
			}
			return base.transform.position;
		}

		private void OnHandleDeleted(Handle handle, DeletionReason reason)
		{
			if (handle == _trackedAttacker || handle == _fakeGATHandle)
			{
				ClearTrackedAttacker();
			}
			_scanTimer = 0f;
		}

		private bool IsCurrentReadback(int requestSerial, ComputeBuffer resultBuffer)
		{
			if (base.isActiveAndEnabled && _scanPending && _pendingRequestSerial == requestSerial && _requestSerial == requestSerial)
			{
				if (_pendingScanMode != ScanMode.Closest || _closestResults != resultBuffer)
				{
					if (_pendingScanMode == ScanMode.Scare)
					{
						return _scareResults == resultBuffer;
					}
					return false;
				}
				return true;
			}
			return false;
		}

		private void FinishReadback(int requestSerial)
		{
			if (_pendingRequestSerial == requestSerial)
			{
				_scanPending = false;
				if (_releaseBuffersAfterReadback)
				{
					_releaseBuffersAfterReadback = false;
					ReleaseBuffers();
				}
			}
		}

		private void EnsureClosestResults(int requiredCount)
		{
			if (_closestResults == null || _closestResults.count < requiredCount)
			{
				int count = Mathf.NextPowerOfTwo(Mathf.Max(16, requiredCount));
				_closestResults?.Release();
				_closestResults = new ComputeBuffer(count, ResultStride, ComputeBufferType.Structured);
			}
		}

		private void EnsureScareResults(int requiredCount)
		{
			if (_scareResults == null || _scareResults.count < requiredCount)
			{
				_scareResults?.Release();
				_scareResults = new ComputeBuffer(requiredCount, ResultStride, ComputeBufferType.Append);
			}
			if (_scareCountBuffer == null)
			{
				_scareCountBuffer = new ComputeBuffer(1, 4, ComputeBufferType.Raw);
			}
		}

		private void ReleaseBuffers()
		{
			if (_scanPending)
			{
				_releaseBuffersAfterReadback = true;
				return;
			}
			_closestResults?.Release();
			_scareResults?.Release();
			_scareCountBuffer?.Release();
			_closestResults = null;
			_scareResults = null;
			_scareCountBuffer = null;
		}

		private static float GetRadiusSq(float radius)
		{
			return Mathf.Max(0f, radius) * Mathf.Max(0f, radius);
		}

		private void OnDisable()
		{
			_requestSerial++;
			_scareScanRequested = false;
			if (_fleeCoroutine != null)
			{
				StopCoroutine(_fleeCoroutine);
				_fleeCoroutine = null;
			}
			if (_roarRotationCoroutine != null)
			{
				StopCoroutine(_roarRotationCoroutine);
				_roarRotationCoroutine = null;
			}
			ClearTrackedAttacker();
			_idleBehaviors?.CancelIdleAnimation();
			RestoreMovement();
			if (World.gat != null)
			{
				World.gat.onHandleDeleted -= OnHandleDeleted;
			}
			ReleaseBuffers();
		}

		private void RestoreMovement()
		{
			if (_movementFlagInitialized && !_fakeGATHandle.isNull && !(World.gat == null))
			{
				World.gat.SetInstanceFlag(_fakeGATHandle, GAT.InstanceFlags.Movement, enable: true);
				_movementFlagInitialized = false;
				_movementDisabled = false;
			}
		}

		private void OnDestroy()
		{
			ReleaseBuffers();
		}
	}
}
