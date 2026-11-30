using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace GAT
{
	public class GATHungerBehavior : MonoBehaviour
	{
		public struct HungryInstanceResult
		{
			public Vector3 headPos;

			public uint stableIndex;
		}

		private struct DrinkRequestGpu
		{
			public uint physicalIndex;

			public uint waterCell;
		}

		private struct HungryCountRequest
		{
			public Faction faction;

			public Action<uint> onResult;
		}

		[SerializeField]
		private ushort minDrinkWater = 100;

		[SerializeField]
		private ushort effectiveDrinkWater = 250;

		[SerializeField]
		private ComputeShader hungerShader;

		[SerializeField]
		private List<Template> hungerTemplates = new List<Template>();

		[SerializeField]
		private float checkHungerFrequency = 10f;

		[SerializeField]
		private int checkHungerPieces = 15;

		[SerializeField]
		private HungerType hungerType;

		[SerializeField]
		private HungerTypeInfo[] hungerTypeInfos = new HungerTypeInfo[2]
		{
			new HungerTypeInfo
			{
				screenIconIndex = 0u,
				name = "Food"
			},
			new HungerTypeInfo
			{
				screenIconIndex = 0u,
				name = "Thirst"
			}
		};

		[SerializeField]
		private AudioGroup hungerStartAudioGroup;

		private ComputeBuffer _hungryAppendBuffer;

		private ComputeBuffer _hungryAppendCountBuffer;

		private ComputeBuffer _hungryFactionCountBuffer;

		private readonly ComputeBufferPool _drinkRequestPool = ComputeBufferPool.GetShared(8, ComputeBufferType.Default);

		private readonly ComputeBufferPool _drinkResultPool = ComputeBufferPool.GetShared(4, ComputeBufferType.Default);

		private readonly ComputeBufferPool _hungryAppendCountPool = ComputeBufferPool.GetShared(4, ComputeBufferType.Raw);

		private readonly ComputeBufferPool _hungryFactionCountPool = ComputeBufferPool.GetShared(4, ComputeBufferType.Default);

		private readonly uint[] _zeroCount = new uint[1];

		private readonly List<GATTemplateEntry> _templateEntriesScratch = new List<GATTemplateEntry>();

		private readonly Dictionary<uint, Handle> _drinkHandlesByCell = new Dictionary<uint, Handle>();

		private readonly Queue<HungryCountRequest> _hungryCountRequests = new Queue<HungryCountRequest>();

		private float _checkAccum;

		private bool _checkReadbackPending;

		private bool _hungryCountReadbackPending;

		private bool _drinkReadbackPending;

		private bool _isDestroying;

		private int _nextCheckPiece;

		private int _incrementKernel = -1;

		private int _checkKernel = -1;

		private int _countKernel = -1;

		private int _drinkKernel = -1;

		private HungryCountRequest _activeHungryCountRequest;

		public float MinDrinkWaterNormalized => (float)(int)minDrinkWater / 65535f;

		public float EffectiveDrinkWaterNormalized => (float)(int)effectiveDrinkWater / 65535f;

		public HungerType HungerType => hungerType;

		public HungerTypeInfo CurrentHungerTypeInfo
		{
			get
			{
				int num = (int)hungerType;
				if (hungerTypeInfos == null || num < 0 || num >= hungerTypeInfos.Length)
				{
					return null;
				}
				return hungerTypeInfos[num];
			}
		}

		public event Action onHungerIncreased;

		public event Action onDrinkSucceeded;

		public event Action onHungerTypeChanged;

		private void Awake()
		{
			if (hungerShader != null)
			{
				_incrementKernel = hungerShader.FindKernel("IncrementHunger");
				_checkKernel = hungerShader.FindKernel("CheckHunger");
				_countKernel = hungerShader.FindKernel("CountHungry");
				_drinkKernel = hungerShader.FindKernel("DrinkWater");
			}
			SetHungerType(hungerType);
		}

		private void OnValidate()
		{
			SetHungerType(hungerType);
		}

		private void OnDestroy()
		{
			_isDestroying = true;
			_hungryAppendBuffer?.Release();
			_hungryAppendCountPool.Release(_hungryAppendCountBuffer);
			_hungryFactionCountPool.Release(_hungryFactionCountBuffer);
			_hungryCountRequests.Clear();
			_drinkHandlesByCell.Clear();
		}

		private void Update()
		{
			if (hungerShader == null || World.gat == null)
			{
				return;
			}
			DispatchNextDrinkBatch();
			if (_checkKernel >= 0)
			{
				_checkAccum += Time.deltaTime;
				float num = ((checkHungerFrequency > 0f) ? (1f / checkHungerFrequency) : 0f);
				if (num > 0f && _checkAccum >= num && !_checkReadbackPending)
				{
					_checkAccum -= num;
					DispatchCheckHungerPiece();
				}
			}
		}

		public void SetHungerType(HungerType type)
		{
			if (hungerTypeInfos == null || type < HungerType.FOOD || (int)type >= hungerTypeInfos.Length || hungerTypeInfos[(int)type] == null)
			{
				Debug.LogError($"[GATHungerBehavior] No hunger type info configured for {type}.");
				return;
			}
			bool num = hungerType != type;
			hungerType = type;
			Shader.SetGlobalInt(Constants.hungerIconIndexID, (int)hungerTypeInfos[(int)type].screenIconIndex);
			if (num)
			{
				onHungerTypeChanged?.Invoke();
			}
		}

		public void IncreaseHunger()
		{
			if (!(hungerShader == null) && !(World.gat == null) && _incrementKernel >= 0)
			{
				DispatchIncrementHunger();
				onHungerIncreased?.Invoke();
			}
		}

		public void PerformDrink(Handle handle, Vector2Int waterCell)
		{
			if (!(hungerShader == null) && _drinkKernel >= 0 && !handle.isNull)
			{
				QueueDrink(handle, PackWaterCell(waterCell));
			}
		}

		public void GetHungryInstanceCount(Faction faction, Action<uint> onResult)
		{
			if (onResult != null)
			{
				_hungryCountRequests.Enqueue(new HungryCountRequest
				{
					faction = faction,
					onResult = onResult
				});
				DispatchNextHungryInstanceCount();
			}
		}

		private IReadOnlyList<GATTemplateEntry> GetConfiguredTemplateEntries()
		{
			_templateEntriesScratch.Clear();
			if (World.gat == null || hungerTemplates == null || hungerTemplates.Count == 0)
			{
				return _templateEntriesScratch;
			}
			IReadOnlyList<GATTemplateEntry> templateEntries = World.gat.GetTemplateEntries();
			for (int i = 0; i < hungerTemplates.Count; i++)
			{
				Template template = hungerTemplates[i];
				if (template == null)
				{
					continue;
				}
				for (int j = 0; j < templateEntries.Count; j++)
				{
					GATTemplateEntry gATTemplateEntry = templateEntries[j];
					if (gATTemplateEntry != null && !(gATTemplateEntry.template != template) && !_templateEntriesScratch.Contains(gATTemplateEntry))
					{
						_templateEntriesScratch.Add(gATTemplateEntry);
						break;
					}
				}
			}
			return _templateEntriesScratch;
		}

		private void DispatchIncrementHunger()
		{
			if (_incrementKernel < 0)
			{
				return;
			}
			ComputeBuffer instanceInfoBuffer = World.gat.GetInstanceInfoBuffer();
			IReadOnlyList<GATTemplateEntry> configuredTemplateEntries = GetConfiguredTemplateEntries();
			if (instanceInfoBuffer == null || configuredTemplateEntries.Count == 0)
			{
				return;
			}
			hungerShader.SetBuffer(_incrementKernel, Constants.gatInstanceInfoID, instanceInfoBuffer);
			for (int i = 0; i < configuredTemplateEntries.Count; i++)
			{
				GATTemplateEntry gATTemplateEntry = configuredTemplateEntries[i];
				if (gATTemplateEntry.count > 0)
				{
					hungerShader.SetInt(Constants.templateStartID, gATTemplateEntry.startIndex);
					hungerShader.SetInt(Constants.templateCountID, gATTemplateEntry.count);
					hungerShader.Dispatch(_incrementKernel, (gATTemplateEntry.count + 63) / 64, 1, 1);
				}
			}
		}

		private static uint PackWaterCell(Vector2Int waterCell)
		{
			return (uint)((ushort)waterCell.x | ((ushort)waterCell.y << 16));
		}

		private void QueueDrink(Handle handle, uint waterCell)
		{
			_drinkHandlesByCell.TryAdd(waterCell, handle);
		}

		private void DispatchNextDrinkBatch()
		{
			WaterManager waterManager = World.waterManager;
			if (_drinkReadbackPending || _drinkHandlesByCell.Count == 0 || _isDestroying || World.isShuttingDown || _drinkKernel < 0 || waterManager == null || !waterManager.IsWaterWindowInitialized)
			{
				return;
			}
			RenderTexture waterWindow = waterManager.WaterWindow;
			int waterWindowOriginX = waterManager.WaterWindowOriginX;
			int waterWindowOriginZ = waterManager.WaterWindowOriginZ;
			int waterWindowResolution = waterManager.WaterWindowResolution;
			GAT gat = World.gat;
			if (gat == null || gat.instanceCount <= 0)
			{
				return;
			}
			ComputeBuffer instanceInfoBuffer = gat.GetInstanceInfoBuffer();
			if (instanceInfoBuffer == null)
			{
				return;
			}
			int count = _drinkHandlesByCell.Count;
			DrinkRequestGpu[] array = new DrinkRequestGpu[count];
			List<Handle> list = new List<Handle>(count);
			int num = 0;
			foreach (KeyValuePair<uint, Handle> item in _drinkHandlesByCell)
			{
				Handle value = item.Value;
				ushort num2 = gat.ResolveHandle(value);
				if (num2 != ushort.MaxValue && num2 < gat.instanceCount)
				{
					array[num] = new DrinkRequestGpu
					{
						physicalIndex = num2,
						waterCell = item.Key
					};
					list.Add(value);
					num++;
				}
			}
			_drinkHandlesByCell.Clear();
			if (num != 0)
			{
				ComputeBuffer requestBuffer = _drinkRequestPool.Rent(num);
				ComputeBuffer resultBuffer = _drinkResultPool.Rent(num);
				requestBuffer.SetData(array, 0, 0, num);
				hungerShader.SetBuffer(_drinkKernel, Constants.gatInstanceInfoID, instanceInfoBuffer);
				hungerShader.SetBuffer(_drinkKernel, Constants.drinkRequestsID, requestBuffer);
				hungerShader.SetBuffer(_drinkKernel, Constants.drinkResultsID, resultBuffer);
				hungerShader.SetTexture(_drinkKernel, Constants.waterWindowWriteID, waterWindow);
				hungerShader.SetInt(Constants.drinkCellCountID, num);
				hungerShader.SetInt(Constants.instanceCountID, gat.instanceCount);
				hungerShader.SetInt(Constants.waterWindowOriginXID, waterWindowOriginX);
				hungerShader.SetInt(Constants.waterWindowOriginZID, waterWindowOriginZ);
				hungerShader.SetInt(Constants.waterWindowResolutionID, waterWindowResolution);
				hungerShader.SetFloat(Constants.minDrinkWaterID, MinDrinkWaterNormalized);
				hungerShader.SetFloat(Constants.effectiveDrinkWaterID, EffectiveDrinkWaterNormalized);
				hungerShader.Dispatch(_drinkKernel, (num + 63) / 64, 1, 1);
				Handle[] batchHandleArray = list.ToArray();
				_drinkReadbackPending = true;
				AsyncGPUReadback.Request(resultBuffer, num * 4, 0, (AsyncGPUReadbackRequest request) =>
				{
					CompleteDrinkBatch(request, requestBuffer, resultBuffer, batchHandleArray);
				});
			}
		}

		private void CompleteDrinkBatch(AsyncGPUReadbackRequest request, ComputeBuffer requestBuffer, ComputeBuffer resultBuffer, Handle[] batchHandles)
		{
			try
			{
				if (request.hasError || _isDestroying || World.isShuttingDown)
				{
					return;
				}
				NativeArray<uint> data = request.GetData<uint>();
				int num = Mathf.Min(batchHandles.Length, data.Length);
				List<Handle> list = new List<Handle>(num);
				for (int i = 0; i < num; i++)
				{
					if (data[i] == 1)
					{
						list.Add(batchHandles[i]);
					}
				}
				if (list.Count > 0)
				{
					onDrinkSucceeded?.Invoke();
					World.gatAnimationManager?.PlayAnimations(list.ToArray(), AnimationEnum.DRINKING, 0, filterOnlyWhenIdling: true);
				}
			}
			finally
			{
				_drinkRequestPool.Return(requestBuffer);
				_drinkResultPool.Return(resultBuffer);
				_drinkReadbackPending = false;
				if (!_isDestroying && !World.isShuttingDown)
				{
					DispatchNextDrinkBatch();
				}
			}
		}

		private void DispatchNextHungryInstanceCount()
		{
			if (_hungryCountReadbackPending || _hungryCountRequests.Count == 0)
			{
				return;
			}
			_activeHungryCountRequest = _hungryCountRequests.Dequeue();
			if (World.isShuttingDown || hungerShader == null || World.gat == null || _countKernel < 0 || World.gat.instanceCount == 0)
			{
				CompleteHungryInstanceCount(0u);
				return;
			}
			ComputeBuffer instanceInfoBuffer = World.gat.GetInstanceInfoBuffer();
			if (instanceInfoBuffer == null)
			{
				CompleteHungryInstanceCount(0u);
				return;
			}
			if (_hungryFactionCountBuffer == null)
			{
				_hungryFactionCountBuffer = _hungryFactionCountPool.Rent(1);
			}
			_zeroCount[0] = 0u;
			_hungryFactionCountBuffer.SetData(_zeroCount);
			hungerShader.SetBuffer(_countKernel, Constants.gatInstanceInfoID, instanceInfoBuffer);
			hungerShader.SetBuffer(_countKernel, Constants.hungryCountID, _hungryFactionCountBuffer);
			hungerShader.SetInt(Constants.factionFilterID, (int)_activeHungryCountRequest.faction);
			hungerShader.SetInt(Constants.instanceCountID, World.gat.instanceCount);
			hungerShader.Dispatch(_countKernel, (World.gat.instanceCount + 63) / 64, 1, 1);
			_hungryCountReadbackPending = true;
			AsyncGPUReadback.Request(_hungryFactionCountBuffer, (AsyncGPUReadbackRequest request) =>
			{
				uint count = 0u;
				if (!request.hasError && !World.isShuttingDown)
				{
					count = request.GetData<uint>()[0];
				}
				_hungryCountReadbackPending = false;
				CompleteHungryInstanceCount(count);
			});
		}

		private void CompleteHungryInstanceCount(uint count)
		{
			Action<uint> onResult = _activeHungryCountRequest.onResult;
			_activeHungryCountRequest = default;
			try
			{
				onResult?.Invoke(count);
			}
			finally
			{
				DispatchNextHungryInstanceCount();
			}
		}

		private void DispatchCheckHungerPiece()
		{
			IReadOnlyList<GATTemplateEntry> configuredTemplateEntries = GetConfiguredTemplateEntries();
			int num = Mathf.Max(1, checkHungerPieces);
			int num2 = 0;
			for (int i = 0; i < configuredTemplateEntries.Count; i++)
			{
				int count = configuredTemplateEntries[i].count;
				if (count > 0)
				{
					int num3 = Mathf.Clamp(checkHungerPieces, 1, count);
					int num4 = _nextCheckPiece % num3;
					int num5 = count / num3;
					int num6 = count % num3;
					num2 += num5 + ((num4 < num6) ? 1 : 0);
				}
			}
			if (num2 == 0)
			{
				return;
			}
			ComputeBuffer instanceInfoBuffer = World.gat.GetInstanceInfoBuffer();
			ComputeBuffer instanceMatricesBuffer = World.gat.GetInstanceMatricesBuffer();
			if (instanceInfoBuffer == null || instanceMatricesBuffer == null)
			{
				return;
			}
			int count2 = Mathf.NextPowerOfTwo(Mathf.Max(1, num2));
			if (_hungryAppendBuffer == null || _hungryAppendBuffer.count < num2)
			{
				_hungryAppendBuffer?.Release();
				_hungryAppendBuffer = new ComputeBuffer(count2, Marshal.SizeOf<HungryInstanceResult>(), ComputeBufferType.Append);
			}
			if (_hungryAppendCountBuffer == null)
			{
				_hungryAppendCountBuffer = _hungryAppendCountPool.Rent(1);
			}
			_hungryAppendBuffer.SetCounterValue(0u);
			hungerShader.SetBuffer(_checkKernel, Constants.gatInstanceInfoID, instanceInfoBuffer);
			hungerShader.SetBuffer(_checkKernel, Constants.gatInstanceMatricesID, instanceMatricesBuffer);
			hungerShader.SetBuffer(_checkKernel, Constants.appendHungryInstancesID, _hungryAppendBuffer);
			hungerShader.SetInt(Constants.largeObjectPhysIndexID, World.gat.largeObjectPhysIndex);
			hungerShader.SetFloat(Constants.currentTimeID, Time.time);
			hungerShader.SetFloat(Constants.maxAirNavTimeID, GAT.maxAirNavTime);
			for (int j = 0; j < configuredTemplateEntries.Count; j++)
			{
				GATTemplateEntry gATTemplateEntry = configuredTemplateEntries[j];
				int count3 = gATTemplateEntry.count;
				if (count3 > 0)
				{
					int num7 = Mathf.Clamp(checkHungerPieces, 1, count3);
					int num8 = _nextCheckPiece % num7;
					int num9 = count3 / num7;
					int num10 = count3 % num7;
					int num11 = num8 * num9 + Mathf.Min(num8, num10);
					int num12 = num9 + ((num8 < num10) ? 1 : 0);
					hungerShader.SetInt(Constants.templateStartID, gATTemplateEntry.startIndex + num11);
					hungerShader.SetInt(Constants.templateCountID, num12);
					hungerShader.Dispatch(_checkKernel, (num12 + 63) / 64, 1, 1);
				}
			}
			_nextCheckPiece = (_nextCheckPiece + 1) % num;
			ComputeBuffer.CopyCount(_hungryAppendBuffer, _hungryAppendCountBuffer, 0);
			_checkReadbackPending = true;
			AsyncGPUReadback.Request(_hungryAppendCountBuffer, (AsyncGPUReadbackRequest countReq) =>
			{
				if (countReq.hasError || World.isShuttingDown)
				{
					_checkReadbackPending = false;
				}
				else
				{
					int hungryCount = (int)countReq.GetData<uint>()[0];
					if (hungryCount <= 0)
					{
						_checkReadbackPending = false;
					}
					else
					{
						AsyncGPUReadback.Request(_hungryAppendBuffer, hungryCount * Marshal.SizeOf<HungryInstanceResult>(), 0, (AsyncGPUReadbackRequest dataReq) =>
						{
							_checkReadbackPending = false;
							if (!dataReq.hasError && !World.isShuttingDown)
							{
								ProcessHungryInstances(dataReq.GetData<HungryInstanceResult>(), hungryCount);
							}
						});
					}
				}
			});
		}

		private void ProcessHungryInstances(NativeArray<HungryInstanceResult> raw, int count)
		{
			Handle[] array = new Handle[count];
			for (int i = 0; i < count; i++)
			{
				array[i] = new Handle
				{
					stableIndex = (ushort)raw[i].stableIndex
				};
				World.soundManager?.PlayAudioGroup(raw[i].headPos, hungerStartAudioGroup);
			}
			if (World.gat != null && World.gatAnimationManager != null)
			{
				World.gatAnimationManager.PlayAnimations(array, AnimationEnum.HUNGER, 0, filterOnlyWhenIdling: true);
			}
		}
	}
}
