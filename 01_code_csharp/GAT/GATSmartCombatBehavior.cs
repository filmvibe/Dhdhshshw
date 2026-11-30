using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace GAT
{
	public class GATSmartCombatBehavior : GATCombatBaseBehavior
	{
		private class EnemyTargetInfo : IDisposable
		{
			public FloodPathRequest flowFieldRequest;

			public readonly HashSet<Handle> sources = new HashSet<Handle>();

			public bool hasSuccessfulRefresh;

			public Vector3? lastTargetPos;

			public void Dispose()
			{
				flowFieldRequest?.Dispose();
				flowFieldRequest = null;
			}
		}

		[SerializeField]
		private float targetFlowFieldRefresh = 2f;

		private readonly Dictionary<Handle, EnemyTargetInfo> _enemyTargets = new Dictionary<Handle, EnemyTargetInfo>();

		private int _extractPositionsKernel = -1;

		private ComputeBuffer _targetPhysIndicesBuffer;

		private ComputeBuffer _lastEnemyPositionsBuffer;

		private bool _positionReadbackPending;

		private float _positionExtractTimer;

		protected override string KernelName => "SmartCombat";

		protected override int CombatStatesBufferID => Constants.smartCombatStatesID;

		protected override bool CanAddSource(Handle source)
		{
			GATSharedCollisionsBerserkBehavior gatSharedCollisionsBerserkBehavior = World.gatSharedCollisionsBerserkBehavior;
			if (!(gatSharedCollisionsBerserkBehavior == null))
			{
				return !gatSharedCollisionsBerserkBehavior.IsKnockedOut(source);
			}
			return true;
		}

		protected override void OnEnable()
		{
			base.OnEnable();
			if (World.gatSharedCollisionsBerserkBehavior != null)
			{
				World.gatSharedCollisionsBerserkBehavior.onHandleKnockedOut += OnHandleKnockedOut;
			}
		}

		protected override void OnDisable()
		{
			if (World.gatSharedCollisionsBerserkBehavior != null)
			{
				World.gatSharedCollisionsBerserkBehavior.onHandleKnockedOut -= OnHandleKnockedOut;
			}
			base.OnDisable();
		}

		protected override void BindExtraShaderData()
		{
			if (!(combatShader == null) && !(World.gat == null))
			{
				ComputeBuffer lastTimeOnGroundBuffer = World.gat.GetLastTimeOnGroundBuffer();
				if (lastTimeOnGroundBuffer != null)
				{
					combatShader.SetBuffer(_combatKernel, Constants.gatLastTimeOnGroundID, lastTimeOnGroundBuffer);
					combatShader.SetFloat(Constants.maxAirNavTimeID, GAT.maxAirNavTime);
				}
			}
		}

		protected override void Awake()
		{
			base.Awake();
			if (combatShader != null)
			{
				_extractPositionsKernel = combatShader.FindKernel("ExtractEnemyPositions");
			}
		}

		protected override void OnDestroy()
		{
			base.OnDestroy();
			foreach (EnemyTargetInfo value in _enemyTargets.Values)
			{
				value.Dispose();
			}
			_enemyTargets.Clear();
			_targetPhysIndicesBuffer?.Release();
			_lastEnemyPositionsBuffer?.Release();
			_targetPhysIndicesBuffer = null;
			_lastEnemyPositionsBuffer = null;
		}

		protected override void Update()
		{
			base.Update();
			TickPositionExtraction();
		}

		protected override void OnSourcesAdded(Handle[] sources, Handle target, Vector3? lastKnownTargetPosHint)
		{
			World.gatUtilities?.SetInstancesContinueFollow(sources, enabled: true);
			AddSourcesToTarget(sources, target, lastKnownTargetPosHint);
		}

		private void OnHandleKnockedOut(Handle handle)
		{
			StopAttacking(handle);
		}

		private void AddSourcesToTarget(Handle[] sources, Handle target, Vector3? lastKnownTargetPosHint)
		{
			if (sources == null || sources.Length == 0)
			{
				return;
			}
			if (!_enemyTargets.TryGetValue(target, out var value))
			{
				if (World.navManager == null)
				{
					return;
				}
				value = new EnemyTargetInfo();
				_enemyTargets[target] = value;
				if (lastKnownTargetPosHint.HasValue)
				{
					CreateFlowFieldRequest(value, lastKnownTargetPosHint.Value);
				}
			}
			for (int i = 0; i < sources.Length; i++)
			{
				value.sources.Add(sources[i]);
			}
			value.flowFieldRequest?.AssignAgents(sources);
		}

		private FloodPathRequest CreateFlowFieldRequest(EnemyTargetInfo info, Vector3 targetPosition)
		{
			if (info == null || info.flowFieldRequest != null || World.navManager == null)
			{
				return info?.flowFieldRequest;
			}
			Vector3Int end = Vector3Int.FloorToInt(targetPosition);
			info.flowFieldRequest = World.navManager.CreateFloodPathRequest(end, 1, 2, (FlowField flowField) =>
			{
				if (flowField != null)
				{
					info.hasSuccessfulRefresh = true;
				}
			});
			return info.flowFieldRequest;
		}

		protected override void OnSourcesRemovedFromTarget(Handle[] sources, Handle target)
		{
			if (sources == null || sources.Length == 0)
			{
				return;
			}
			World.gatUtilities?.SetInstancesContinueFollow(sources, enabled: false);
			if (_enemyTargets.TryGetValue(target, out var value))
			{
				for (int i = 0; i < sources.Length; i++)
				{
					value.sources.Remove(sources[i]);
				}
				value.flowFieldRequest?.RemoveFromFlowField(sources);
				if (value.sources.Count == 0)
				{
					value.Dispose();
					_enemyTargets.Remove(target);
				}
			}
		}

		private void TickPositionExtraction()
		{
			if (_enemyTargets.Count != 0 && !_positionReadbackPending && !(combatShader == null) && _extractPositionsKernel >= 0 && !(World.gat == null))
			{
				_positionExtractTimer -= Time.deltaTime;
				if (!(_positionExtractTimer > 0f))
				{
					_positionExtractTimer = targetFlowFieldRefresh;
					DispatchPositionExtraction();
				}
			}
		}

		private void DispatchPositionExtraction()
		{
			ComputeBuffer instanceMatricesBuffer = World.gat.GetInstanceMatricesBuffer();
			if (instanceMatricesBuffer == null)
			{
				return;
			}
			int count = _enemyTargets.Count;
			Handle[] targetHandles = new Handle[count];
			EnemyTargetInfo[] targetInfos = new EnemyTargetInfo[count];
			uint[] physIndices = new uint[count];
			int num = 0;
			foreach (KeyValuePair<Handle, EnemyTargetInfo> enemyTarget in _enemyTargets)
			{
				targetHandles[num] = enemyTarget.Key;
				targetInfos[num] = enemyTarget.Value;
				physIndices[num] = World.gat.ResolveHandle(enemyTarget.Key);
				num++;
			}
			if (_targetPhysIndicesBuffer == null || _targetPhysIndicesBuffer.count != count)
			{
				_targetPhysIndicesBuffer?.Release();
				_targetPhysIndicesBuffer = new ComputeBuffer(count, 4);
			}
			if (_lastEnemyPositionsBuffer == null || _lastEnemyPositionsBuffer.count != count)
			{
				_lastEnemyPositionsBuffer?.Release();
				_lastEnemyPositionsBuffer = new ComputeBuffer(count, 12);
			}
			_targetPhysIndicesBuffer.SetData(physIndices);
			combatShader.SetBuffer(_extractPositionsKernel, Constants.gatInstanceMatricesID, instanceMatricesBuffer);
			combatShader.SetBuffer(_extractPositionsKernel, Constants.targetPhysicalIndicesID, _targetPhysIndicesBuffer);
			combatShader.SetBuffer(_extractPositionsKernel, Constants.lastEnemyPositionsID, _lastEnemyPositionsBuffer);
			combatShader.SetInt(Constants.targetCountID, count);
			int threadGroupsX = (count + 63) / 64;
			combatShader.Dispatch(_extractPositionsKernel, threadGroupsX, 1, 1);
			_positionReadbackPending = true;
			_ = Time.time;
			AsyncGPUReadback.Request(_lastEnemyPositionsBuffer, (AsyncGPUReadbackRequest req) =>
			{
				if (req.hasError || World.isShuttingDown)
				{
					_positionReadbackPending = false;
				}
				else
				{
					NativeArray<Vector3> data = req.GetData<Vector3>();
					for (int i = 0; i < count; i++)
					{
						if (physIndices[i] != 65535 && _enemyTargets.TryGetValue(targetHandles[i], out var value) && value == targetInfos[i])
						{
							Vector3 vector = data[i];
							if (value.flowFieldRequest == null || value.flowFieldRequest.isDisposed)
							{
								FloodPathRequest floodPathRequest = CreateFlowFieldRequest(value, vector);
								if (floodPathRequest != null)
								{
									value.lastTargetPos = vector;
									floodPathRequest.AssignAgents(value.sources.ToArray());
								}
							}
							else
							{
								Vector3? lastTargetPos = value.lastTargetPos;
								value.lastTargetPos = vector;
								bool flag = !value.hasSuccessfulRefresh;
								bool flag2 = lastTargetPos != value.lastTargetPos;
								FloodPathRequest flowFieldRequest = value.flowFieldRequest;
								if ((flag | flag2) && flowFieldRequest != null && !flowFieldRequest.isDisposed)
								{
									Vector3Int end = Vector3Int.FloorToInt(vector);
									flowFieldRequest.SetEnd(end);
									flowFieldRequest.RefreshTargets();
								}
							}
						}
					}
					_positionReadbackPending = false;
				}
			});
		}
	}
}
