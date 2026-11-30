using System.Collections.Generic;
using System.Runtime.InteropServices;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace GAT
{
	public class GATCharacterProximityBehavior : MonoBehaviour
	{
		private struct ValidTarget
		{
			public Vector3 headPos;

			public uint stableIndex;
		}

		[SerializeField]
		private ComputeShader proximityShader;

		[Header("Sampling")]
		[SerializeField]
		private float updateFrequency = 30f;

		[SerializeField]
		private float characterSampleRadius = 3f;

		[Header("Debug")]
		[SerializeField]
		private bool debugSamples;

		private const int MaxValidTargets = 16;

		private int _kernel = -1;

		private ComputeBuffer _validTargetsBuffer;

		private ComputeBuffer _validTargetsCountBuffer;

		private readonly ComputeBufferPool _validTargetsCountPool = ComputeBufferPool.GetShared(4, ComputeBufferType.Raw);

		private bool _readbackInFlight;

		private bool _sampleWolfMamaNext;

		private bool _readbackIsWolfMama;

		private float _timer;

		private Vector3Int _lastSampledCell;

		private void Awake()
		{
			if (proximityShader != null)
			{
				_kernel = proximityShader.FindKernel("PlayerProximityLookAndSpeak");
			}
			_validTargetsBuffer = new ComputeBuffer(16, Marshal.SizeOf<ValidTarget>(), ComputeBufferType.Append);
			_validTargetsCountBuffer = _validTargetsCountPool.Rent(1);
		}

		private void OnDestroy()
		{
			_validTargetsBuffer?.Release();
			_validTargetsCountPool.Release(_validTargetsCountBuffer);
		}

		private void Update()
		{
			if (!_readbackInFlight)
			{
				_timer += Time.deltaTime;
				float num = ((updateFrequency > 0f) ? (1f / updateFrequency) : 0f);
				if (!(_timer < num))
				{
					_timer -= num;
					DispatchProximityShader();
				}
			}
		}

		private void DispatchProximityShader()
		{
			if (World.gat == null || proximityShader == null || _kernel < 0)
			{
				return;
			}
			ComputeBuffer instanceMatricesBuffer = World.gat.GetInstanceMatricesBuffer();
			ComputeBuffer computeBuffer = World.gatAnimationManager?.GetAnimationInfosBuffer();
			ComputeBuffer computeBuffer2 = World.gatAnimationManager?.GetSubAnimationInfosBuffer();
			ComputeBuffer instanceInfoBuffer = World.gat.GetInstanceInfoBuffer();
			ComputeBuffer lastTimeOnGroundBuffer = World.gat.GetLastTimeOnGroundBuffer();
			ComputeBuffer gridCellCountsBuffer = World.gat.GetGridCellCountsBuffer();
			ComputeBuffer gridParticleIndicesBuffer = World.gat.GetGridParticleIndicesBuffer();
			if (instanceMatricesBuffer == null || computeBuffer == null || computeBuffer2 == null || instanceInfoBuffer == null || lastTimeOnGroundBuffer == null || gridCellCountsBuffer == null || gridParticleIndicesBuffer == null)
			{
				return;
			}
			IReadOnlyList<GATTemplateEntry> templateEntries = World.gat.GetTemplateEntries();
			if (templateEntries == null || templateEntries.Count == 0 || !TryGetProximitySource(out var sourcePosition, out var sourcePhysicalIndex, out var isWolfMama))
			{
				return;
			}
			Vector3 vector = sourcePosition + Random.insideUnitSphere * characterSampleRadius;
			if ((bool)World.heightfield)
			{
				vector.y = Mathf.Max(vector.y, World.heightfield.GetWorldHeight(vector.x, vector.z));
			}
			Vector3Int vector3Int = (_lastSampledCell = new Vector3Int(Mathf.FloorToInt(vector.x), Mathf.FloorToInt(vector.y), Mathf.FloorToInt(vector.z)));
			_validTargetsBuffer.SetCounterValue(0u);
			proximityShader.SetBuffer(_kernel, Constants.gatInstanceMatricesID, instanceMatricesBuffer);
			proximityShader.SetBuffer(_kernel, Constants.gatAnimationInfosID, computeBuffer);
			proximityShader.SetBuffer(_kernel, Constants.gatInstanceInfoID, instanceInfoBuffer);
			proximityShader.SetBuffer(_kernel, Constants.gatSubAnimationInfosID, computeBuffer2);
			proximityShader.SetBuffer(_kernel, Constants.gatLastTimeOnGroundID, lastTimeOnGroundBuffer);
			proximityShader.SetBuffer(_kernel, Constants.validPlayerLookTargetsID, _validTargetsBuffer);
			proximityShader.SetBuffer(_kernel, Constants.gridCellCountsID, gridCellCountsBuffer);
			proximityShader.SetBuffer(_kernel, Constants.gridParticleIndicesID, gridParticleIndicesBuffer);
			proximityShader.SetInt(Constants.playerSampleCellXID, vector3Int.x);
			proximityShader.SetInt(Constants.playerSampleCellYID, vector3Int.y);
			proximityShader.SetInt(Constants.playerSampleCellZID, vector3Int.z);
			proximityShader.SetInt(Constants.characterIndexID, sourcePhysicalIndex);
			proximityShader.SetInt(Constants.totalInstanceCountID, World.gat.instanceCount);
			proximityShader.SetVector(Constants.cameraPosID, sourcePosition);
			proximityShader.SetFloat(Constants.playerSampleRadiusSqID, characterSampleRadius * characterSampleRadius);
			proximityShader.SetFloat(Constants.currentTimeID, Time.time);
			proximityShader.SetFloat(Constants.maxAirNavTimeID, GAT.maxAirNavTime);
			bool flag = false;
			for (int i = 0; i < templateEntries.Count; i++)
			{
				GATTemplateEntry gATTemplateEntry = templateEntries[i];
				Template template = gATTemplateEntry.template;
				if (!(template == null) && gATTemplateEntry.count > 0 && !template.disableAnimations)
				{
					proximityShader.SetInt(Constants.idleAnimationCountID, template.idleAnimationCount);
					proximityShader.SetInt(Constants.motionSetZeroPackedIndicesID, (int)World.gatAnimationManager.GetTemplatePackedMotionSetIndices(i, 0));
					proximityShader.SetVector(Constants.lookAtBoneBindPosID, template.lookAtBoneBindPos);
					proximityShader.SetInt(Constants.templateStartIndexID, gATTemplateEntry.startIndex);
					proximityShader.SetInt(Constants.templateEndIndexID, gATTemplateEntry.startIndex + gATTemplateEntry.count);
					proximityShader.Dispatch(_kernel, 1, 1, 1);
					flag = true;
				}
			}
			if (flag)
			{
				ComputeBuffer.CopyCount(_validTargetsBuffer, _validTargetsCountBuffer, 0);
				_readbackIsWolfMama = isWolfMama;
				_readbackInFlight = true;
				AsyncGPUReadback.Request(_validTargetsCountBuffer, OnCountReadback);
			}
		}

		private bool TryGetProximitySource(out Vector3 sourcePosition, out int sourcePhysicalIndex, out bool isWolfMama)
		{
			isWolfMama = _sampleWolfMamaNext;
			_sampleWolfMamaNext = !_sampleWolfMamaNext;
			if (isWolfMama && TryGetWolfMamaSource(out sourcePosition, out sourcePhysicalIndex))
			{
				return true;
			}
			isWolfMama = false;
			Camera main = Camera.main;
			sourcePosition = ((main != null) ? main.transform.position : Vector3.zero);
			sourcePhysicalIndex = Shader.GetGlobalInt(Constants.possessedIndexID);
			if (sourcePhysicalIndex >= 0)
			{
				return sourcePhysicalIndex < World.gat.instanceCount;
			}
			return false;
		}

		private static bool TryGetWolfMamaSource(out Vector3 sourcePosition, out int sourcePhysicalIndex)
		{
			sourcePosition = Vector3.zero;
			sourcePhysicalIndex = -1;
			WolfMama activeInstance = WolfMama.ActiveInstance;
			if (activeInstance == null || !activeInstance.TryGetHandle(out var handle))
			{
				return false;
			}
			ushort num = World.gat.ResolveHandle(handle);
			if (num == ushort.MaxValue)
			{
				return false;
			}
			sourcePosition = activeInstance.transform.position;
			sourcePhysicalIndex = num;
			return true;
		}

		private void OnCountReadback(AsyncGPUReadbackRequest req)
		{
			if (req.hasError || World.isShuttingDown)
			{
				_readbackInFlight = false;
				return;
			}
			int num = (int)req.GetData<uint>()[0];
			if (num <= 0)
			{
				_readbackInFlight = false;
				return;
			}
			int readCount = Mathf.Min(num, 16);
			AsyncGPUReadback.Request(_validTargetsBuffer, readCount * Marshal.SizeOf<ValidTarget>(), 0, (AsyncGPUReadbackRequest req2) =>
			{
				OnDataReadback(req2, readCount);
			});
		}

		private void OnDataReadback(AsyncGPUReadbackRequest req, int count)
		{
			_readbackInFlight = false;
			if (req.hasError || World.isShuttingDown || World.speechManager == null || World.gat == null)
			{
				return;
			}
			NativeArray<ValidTarget> data = req.GetData<ValidTarget>();
			for (int i = 0; i < count && i < data.Length; i++)
			{
				Vector3 headPos = data[i].headPos;
				Handle handle = new Handle
				{
					stableIndex = (ushort)data[i].stableIndex
				};
				ushort num = World.gat.ResolveHandle(handle);
				if (num == ushort.MaxValue)
				{
					continue;
				}
				Template templateFromHandle = World.gat.GetTemplateFromHandle(handle);
				if (!(templateFromHandle == null))
				{
					if (!_readbackIsWolfMama && Camera.main != null && Camera.main.transform.forward.y < -0.5f)
					{
						World.speechManager.PlaySpeech(headPos, AudioGroupEnum.UPPIES, num);
						GATAnimationManager gatAnimationManager = World.gatAnimationManager;
						Handle[] handles = new Handle[1] { handle };
						int? motionSetFilterMatch = 0;
						Template templateHint = templateFromHandle;
						gatAnimationManager.PlayAnimations(handles, AnimationEnum.WANT, motionSetFilterMatch, filterOnlyWhenIdling: true, null, templateHint);
					}
					else if (_readbackIsWolfMama)
					{
						WolfMama.ActiveInstance?.LookAtTemporary(handle);
						World.speechManager.PlaySpeech(headPos, AudioGroupEnum.WOLF_MAMA_PROXIMITY, num);
					}
					else
					{
						World.speechManager.PlaySpeech(headPos, AudioGroupEnum.PLAYER_PROXIMITY, num);
					}
				}
			}
		}

		private void OnDrawGizmosSelected()
		{
			if (debugSamples && !World.isShuttingDown)
			{
				Gizmos.color = Color.cyan;
				Gizmos.DrawWireCube(new Vector3((float)_lastSampledCell.x + 0.5f, (float)_lastSampledCell.y + 0.5f, (float)_lastSampledCell.z + 0.5f), Vector3.one);
			}
		}
	}
}
