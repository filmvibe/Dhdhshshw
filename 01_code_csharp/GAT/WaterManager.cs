using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace GAT
{
	public class WaterManager : MonoBehaviour, IWorldSerializationParticipant
	{
		[Serializable]
		private sealed class SplashSettings
		{
			public Mesh mesh;

			public Material material;

			[Min(0.001f)]
			public float animationScrollLength = 1f;

			[Min(0f)]
			public float boundsRadius = 1f;

			public AudioGroup sound;
		}

		private sealed class WaterWorldSnapshot
		{
			public byte[] ledger;
		}

		private const int LedgerSidePixels = 4096;

		private const int SimulationWindowResolution = 256;

		private const int ChunkSize = 32;

		private const int WaterNavChunkResolution = 32;

		private const int WaterNavChunkCount = 1024;

		private const int WaterNavChunkStride = 16;

		private const int WaterQueryKernelSize = 7;

		private const int WaterQueryResultCount = 49;

		private const int WaterQueryResultStride = 16;

		private static readonly Vector2Int[] WaterQueryNeighborOffsets = new Vector2Int[12]
		{
			new Vector2Int(1, 0),
			new Vector2Int(-1, 0),
			new Vector2Int(2, 0),
			new Vector2Int(-2, 0),
			new Vector2Int(0, 1),
			new Vector2Int(0, -1),
			new Vector2Int(0, 2),
			new Vector2Int(0, -2),
			new Vector2Int(2, 2),
			new Vector2Int(2, -2),
			new Vector2Int(-2, 2),
			new Vector2Int(-2, -2)
		};

		private const int SimulationWindowSideCells = 256;

		private const int ThreadsPerGroup = 8;

		private const float DefaultWaterMaxDepth = 127.5f;

		private const int CarvedCellCapacity = 65536;

		private const int CarvedCellStride = 8;

		private const int SplashTypeCount = 3;

		private const int WaterShakeSplashType = 3;

		private const int DrinkCheckEventType = 4;

		private const float DefaultDrinkCheckInterval = 1f;

		private const uint SplashEventTypeMask = 65535u;

		private const int SplashCapacity = 64;

		private const int SplashEventStride = 16;

		private const int SplashInstanceStride = 16;

		private const string SplashInstancedKeyword = "WATER_SPLASH_INSTANCED";

		private const string WaterShakeAnimationEventName = "water_shake";

		[SerializeField]
		private ComputeShader waterComputeShader;

		[SerializeField]
		private Mesh centerMeshLowQuality;

		[SerializeField]
		private Mesh lodMesh;

		[Range(0f, 4f)]
		[SerializeField]
		private int lodCount = 4;

		[SerializeField]
		private Material material;

		[Min(0.001f)]
		[SerializeField]
		private float simulationStep = 0.1f;

		[Range(0f, 1f)]
		[SerializeField]
		private float flowRate = 0.75f;

		[Range(0f, 1f)]
		[SerializeField]
		private float flowDirectionResponse = 0.2f;

		[SerializeField]
		private bool interpolateFlowFields = true;

		[Min(0f)]
		[SerializeField]
		private float flowMinimumDrop = 0.01f;

		[Min(0.001f)]
		[SerializeField]
		private float flowFullDrop = 0.1f;

		[Header("GAT Interaction")]
		[Range(0f, 1f)]
		[SerializeField]
		private float submersionSwimStateThreshold = 0.4f;

		[Min(0f)]
		[SerializeField]
		private float minWaterSpeedForForce;

		[Min(0f)]
		[SerializeField]
		private float maxWaterForce = 1f;

		[Min(0f)]
		[SerializeField]
		private float instanceBuoyancy = 1f;

		[Range(0f, 1f)]
		[SerializeField]
		private float waterVerticalDampening = 0.98f;

		[Range(0f, 1f)]
		[SerializeField]
		private float waterHorizDampening = 0.98f;

		[SerializeField]
		private AudioGroup waterShakeSound;

		[Min(0.001f)]
		[SerializeField]
		private float clearWaterShakeAnimationBufferInterval = 1f;

		[Range(0f, 1f)]
		[SerializeField]
		private float waterShakeAnimationProbability = 0.2f;

		[Range(0f, 1f)]
		[SerializeField]
		private float spawnWaterLevel = 1f;

		[Min(0.001f)]
		[SerializeField]
		private float terrainCarveInterval = 10f;

		[Range(0f, 1f)]
		[SerializeField]
		private float minCarveWaterAmount;

		[Header("Splash Effects")]
		[Min(0.001f)]
		[SerializeField]
		private float swimmingStateCheckFrequency = 10f;

		[Min(0f)]
		[SerializeField]
		private float minSplashDistance = 30f;

		[Min(0f)]
		[SerializeField]
		private float splashSmallVelSq = 1f;

		[Min(0f)]
		[SerializeField]
		private float splashMedVelSq = 25f;

		[Min(0f)]
		[SerializeField]
		private float splashBigVelSq = 100f;

		[SerializeField]
		private SplashSettings smallSplash = new SplashSettings();

		[SerializeField]
		private SplashSettings mediumSplash = new SplashSettings();

		[SerializeField]
		private SplashSettings bigSplash = new SplashSettings();

		[Header("Navigation")]
		[Min(0.1f)]
		[SerializeField]
		private float waterNavUpdateInterval = 2f;

		[SerializeField]
		private float waterNavYOffset;

		[Range(0f, 4f)]
		[SerializeField]
		private int waterNavFloodGroupVerticalTolerance = 1;

		private RenderTexture waterLedger;

		private readonly RenderTexture[] waterWindow = new RenderTexture[2];

		private readonly RenderTexture[] flowWindow = new RenderTexture[2];

		private GraphicsFormat flowGraphicsFormat;

		private int activeWindowIndex;

		private int windowOriginX;

		private int windowOriginZ;

		private Vector2Int committedCameraChunk;

		private bool windowReady;

		private bool ledgerReady;

		private float simulationAccumulator;

		private int waterFlowPhase;

		private float waterInterpolation;

		private bool interpolationReady;

		private bool loggedMissingResources;

		private float terrainCarveAccumulator;

		private bool carveReadbackPending;

		private int clearWaterKernel = -1;

		private int clearFlowKernel = -1;

		private int simulateWaterKernel = -1;

		private int spawnWaterKernel = -1;

		private int carveTerrainKernel = -1;

		private int applyGATWaterKernel = -1;

		private int updateSwimmingStatesKernel = -1;

		private int reduceWaterNavigationKernel = -1;

		private int queryWaterSurfaceKernel = -1;

		private ComputeBuffer carvedCellsBuffer;

		private ComputeBuffer carvedCellCountBuffer;

		private ComputeBuffer waterNavChunksBuffer;

		private bool waterNavReadbackPending;

		private float nextWaterNavUpdateTime;

		private int waterNavReadbackVersion;

		private ComputeBuffer waterQueryResultsBuffer;

		private bool waterQueryReadbackPending;

		private int waterQueryReadbackVersion;

		private bool hasWaterQueryResult;

		private Vector3 waterQueryIntersection;

		private float waterQueryAmount;

		private Vector2Int waterQueryCell;

		private Vector2Int waterQueryCenterCell;

		private readonly float[] waterQueryCellAmounts = new float[49];

		private ComputeBuffer splashEventsBuffer;

		private ComputeBuffer splashEventCountBuffer;

		private bool splashEventReadbackPending;

		private int splashEventReadbackVersion;

		private float nextSwimmingStateCheckTime;

		private float nextDefaultDrinkCheckTime;

		private float waterShakeAnimationBufferAccumulator;

		private readonly HashSet<ushort> waitingToShakeOffWater = new HashSet<ushort>();

		private readonly List<WaterSplashInstanceData>[] activeSplashLists = new List<WaterSplashInstanceData>[3]
		{
			new List<WaterSplashInstanceData>(64),
			new List<WaterSplashInstanceData>(64),
			new List<WaterSplashInstanceData>(64)
		};

		private readonly ComputeBuffer[] splashInstanceBuffers = new ComputeBuffer[3];

		private readonly bool[] splashInstanceBuffersDirty = new bool[3];

		private int activeSplashCount;

		private float WaterMaxDepth
		{
			get
			{
				if (!(World.heightfield != null))
				{
					return 127.5f;
				}
				return World.heightfield.HeightfieldMaxY;
			}
		}

		private RenderTexture ActiveWindow => waterWindow[activeWindowIndex];

		private RenderTexture InactiveWindow => waterWindow[1 - activeWindowIndex];

		private RenderTexture ActiveFlowWindow => flowWindow[activeWindowIndex];

		private RenderTexture InactiveFlowWindow => flowWindow[1 - activeWindowIndex];

		public RenderTexture WaterLedgerTexture => waterLedger;

		public bool IsWaterWindowInitialized => windowReady;

		public RenderTexture WaterWindow => ActiveWindow;

		public int WaterWindowOriginX => windowOriginX;

		public int WaterWindowOriginZ => windowOriginZ;

		public int WaterWindowResolution => 256;

		public event Action<int, int, int, WaterNavChunkData[]> onWaterNavigationUpdated;

		private void Awake()
		{
			clearWaterKernel = FindKernel("ClearWater");
			clearFlowKernel = FindKernel("ClearFlow");
			simulateWaterKernel = FindKernel("SimulateWater");
			spawnWaterKernel = FindKernel("SpawnWater");
			carveTerrainKernel = FindKernel("CarveTerrain");
			applyGATWaterKernel = FindKernel("WaterForces");
			updateSwimmingStatesKernel = FindKernel("UpdateSwimmingStates");
			reduceWaterNavigationKernel = FindKernel("ReduceWaterNavigation");
			queryWaterSurfaceKernel = FindKernel("QueryWaterSurface");
			if (carveTerrainKernel >= 0)
			{
				carvedCellsBuffer = new ComputeBuffer(65536, 8, ComputeBufferType.Append);
				carvedCellCountBuffer = new ComputeBuffer(1, 4, ComputeBufferType.Raw);
			}
			waterNavChunksBuffer = new ComputeBuffer(1024, 16);
			if (queryWaterSurfaceKernel >= 0)
			{
				waterQueryResultsBuffer = new ComputeBuffer(49, 16);
			}
			splashEventsBuffer = new ComputeBuffer(64, 16, ComputeBufferType.Append);
			splashEventCountBuffer = new ComputeBuffer(1, 4, ComputeBufferType.Raw);
			waterLedger = CreateWaterTexture(4096, "WaterLedger");
			waterWindow[0] = CreateWaterTexture(256, "WaterWindowA");
			waterWindow[1] = CreateWaterTexture(256, "WaterWindowB");
			flowGraphicsFormat = FindFlowGraphicsFormat();
			flowWindow[0] = CreateFlowTexture(256, "FlowWindowA");
			flowWindow[1] = CreateFlowTexture(256, "FlowWindowB");
			UpdateFlowFieldKeyword();
			Bounds bounds = new Bounds(Vector3.zero, new Vector3(2047f, 256f, 2047f));
			if (centerMeshLowQuality != null)
			{
				centerMeshLowQuality.bounds = bounds;
			}
			if (lodMesh != null)
			{
				lodMesh.bounds = bounds;
			}
			SetGlobalWaterUniforms();
		}

		private void OnValidate()
		{
			UpdateFlowFieldKeyword();
		}

		private void UpdateFlowFieldKeyword()
		{
			if (!(material == null))
			{
				if (interpolateFlowFields)
				{
					material.EnableKeyword("INTERPOLATE_FLOW_FIELDS");
				}
				else
				{
					material.DisableKeyword("INTERPOLATE_FLOW_FIELDS");
				}
			}
		}

		private void Start()
		{
			World.gatAnimationManager?.AddEventListener("water_shake", OnWaterShakeAnimationEvent);
			TryInitializeWindow();
		}

		private void OnDestroy()
		{
			World.gatAnimationManager?.RemoveEventListener("water_shake", OnWaterShakeAnimationEvent);
			waterNavReadbackVersion++;
			splashEventReadbackVersion++;
			waterQueryReadbackVersion++;
			waitingToShakeOffWater.Clear();
			for (int i = 0; i < splashInstanceBuffers.Length; i++)
			{
				splashInstanceBuffers[i]?.Release();
				splashInstanceBuffers[i] = null;
			}
			splashEventsBuffer?.Release();
			splashEventsBuffer = null;
			splashEventCountBuffer?.Release();
			splashEventCountBuffer = null;
			waterNavChunksBuffer?.Release();
			waterNavChunksBuffer = null;
			waterQueryResultsBuffer?.Release();
			waterQueryResultsBuffer = null;
			carvedCellsBuffer?.Release();
			carvedCellsBuffer = null;
			carvedCellCountBuffer?.Release();
			carvedCellCountBuffer = null;
			if (waterLedger != null)
			{
				waterLedger.Release();
				UnityEngine.Object.Destroy(waterLedger);
			}
			for (int j = 0; j < waterWindow.Length; j++)
			{
				if (!(waterWindow[j] == null))
				{
					waterWindow[j].Release();
					UnityEngine.Object.Destroy(waterWindow[j]);
				}
			}
			for (int k = 0; k < flowWindow.Length; k++)
			{
				if (!(flowWindow[k] == null))
				{
					flowWindow[k].Release();
					UnityEngine.Object.Destroy(flowWindow[k]);
				}
			}
		}

		private int FindKernel(string kernelName)
		{
			return FindKernel(waterComputeShader, kernelName);
		}

		private static int FindKernel(ComputeShader shader, string kernelName)
		{
			if (shader == null)
			{
				return -1;
			}
			try
			{
				return shader.FindKernel(kernelName);
			}
			catch (Exception)
			{
				return -1;
			}
		}

		private GraphicsFormat FindFlowGraphicsFormat()
		{
			GraphicsFormatUsage usage = GraphicsFormatUsage.Sample | GraphicsFormatUsage.LoadStore;
			return TextureFormatSupport.SelectFormat("WaterManager", "flow textures", GraphicsFormat.R8G8_SNorm, GraphicsFormat.R16G16_SFloat, usage, this);
		}

		private RenderTexture CreateWaterTexture(int side, string textureName)
		{
			GraphicsFormatUsage usage = GraphicsFormatUsage.Sample | GraphicsFormatUsage.LoadStore;
			GraphicsFormat graphicsFormat = TextureFormatSupport.SelectFormat("WaterManager", textureName, GraphicsFormat.R16_UNorm, GraphicsFormat.R8_UNorm, usage, this);
			return CreateTexture(side, textureName, graphicsFormat);
		}

		private RenderTexture CreateFlowTexture(int side, string textureName)
		{
			return CreateTexture(side, textureName, flowGraphicsFormat);
		}

		private RenderTexture CreateTexture(int side, string textureName, GraphicsFormat graphicsFormat)
		{
			if (graphicsFormat == GraphicsFormat.None)
			{
				return null;
			}
			RenderTextureDescriptor renderTextureDescriptor = new RenderTextureDescriptor(side, side, graphicsFormat, 0);
			renderTextureDescriptor.enableRandomWrite = true;
			renderTextureDescriptor.msaaSamples = 1;
			renderTextureDescriptor.useMipMap = false;
			renderTextureDescriptor.autoGenerateMips = false;
			renderTextureDescriptor.sRGB = false;
			RenderTextureDescriptor desc = renderTextureDescriptor;
			try
			{
				RenderTexture renderTexture = new RenderTexture(desc)
				{
					name = textureName,
					filterMode = FilterMode.Point,
					wrapMode = TextureWrapMode.Clamp,
					anisoLevel = 0
				};
				renderTexture.Create();
				if (renderTexture.IsCreated())
				{
					return renderTexture;
				}
				UnityEngine.Object.Destroy(renderTexture);
			}
			catch (Exception ex)
			{
				Debug.LogError("[WaterManager] Could not create " + textureName + ": " + ex.Message, this);
			}
			return null;
		}

		private bool HasSimulationResources()
		{
			int num;
			if (waterComputeShader != null && waterLedger != null && waterWindow[0] != null && waterWindow[1] != null && flowWindow[0] != null && flowWindow[1] != null && carvedCellsBuffer != null && carvedCellCountBuffer != null && clearWaterKernel >= 0 && clearFlowKernel >= 0 && simulateWaterKernel >= 0 && spawnWaterKernel >= 0)
			{
				num = ((carveTerrainKernel >= 0) ? 1 : 0);
				if (num != 0)
				{
					goto IL_00c2;
				}
			}
			else
			{
				num = 0;
			}
			if (!loggedMissingResources)
			{
				loggedMissingResources = true;
				Debug.LogError("[WaterManager] Water compute resources are missing or invalid.", this);
			}
			goto IL_00c2;
			IL_00c2:
			return (byte)num != 0;
		}

		private bool TryGetCameraChunk(out Vector2Int cameraChunk)
		{
			Camera main = Camera.main;
			if (main == null)
			{
				cameraChunk = default;
				return false;
			}
			cameraChunk = new Vector2Int(Mathf.FloorToInt(main.transform.position.x / 32f), Mathf.FloorToInt(main.transform.position.z / 32f));
			return true;
		}

		private static int GetWindowOrigin(int cameraChunkCoordinate)
		{
			int num = 4;
			return (cameraChunkCoordinate - num) * 32;
		}

		private bool TryInitializeWindow()
		{
			if (!HasSimulationResources() || !TryGetCameraChunk(out var cameraChunk))
			{
				return false;
			}
			int windowOrigin = GetWindowOrigin(cameraChunk.x);
			int windowOrigin2 = GetWindowOrigin(cameraChunk.y);
			if (windowReady)
			{
				return true;
			}
			if (!ledgerReady)
			{
				ClearWaterTexture(waterLedger);
				ledgerReady = true;
			}
			ClearWaterTexture(waterWindow[0]);
			ClearWaterTexture(waterWindow[1]);
			ClearFlowTexture(flowWindow[0]);
			ClearFlowTexture(flowWindow[1]);
			activeWindowIndex = 0;
			windowOriginX = windowOrigin;
			windowOriginZ = windowOrigin2;
			committedCameraChunk = cameraChunk;
			waterInterpolation = 0f;
			interpolationReady = false;
			CopyWorldRectToWindow(ActiveWindow, windowOriginX, windowOriginZ, windowOriginX, windowOriginZ, windowOriginX + 256, windowOriginZ + 256);
			windowReady = true;
			SetGlobalWaterUniforms();
			return true;
		}

		private void Update()
		{
			UpdateActiveSplashLists();
			ProcessWaterShakeAnimations();
			if (!World.isShuttingDown && TryInitializeWindow())
			{
				if (TryGetCameraChunk(out var cameraChunk) && cameraChunk != committedCameraChunk)
				{
					ShiftWindow(cameraChunk);
				}
				terrainCarveAccumulator += Time.deltaTime;
				float num = Mathf.Max(0.001f, terrainCarveInterval);
				if (terrainCarveAccumulator >= num)
				{
					terrainCarveAccumulator %= num;
					DispatchTerrainCarve();
				}
				float num2 = Mathf.Max(0.001f, simulationStep);
				simulationAccumulator += Time.deltaTime;
				if (interpolationReady)
				{
					waterInterpolation = Mathf.Clamp01(simulationAccumulator / num2);
					Shader.SetGlobalFloat(Constants.waterWindowInterpolationID, waterInterpolation);
				}
				if (!(simulationAccumulator < num2))
				{
					simulationAccumulator %= num2;
					DispatchSimulation();
				}
			}
		}

		private void DispatchSimulation()
		{
			Heightfield heightfield = World.heightfield;
			if (!(heightfield == null) && simulateWaterKernel >= 0)
			{
				RenderTexture activeWindow = ActiveWindow;
				RenderTexture inactiveWindow = InactiveWindow;
				heightfield.BindToComputeShader(waterComputeShader, simulateWaterKernel);
				waterComputeShader.SetTexture(simulateWaterKernel, Constants.waterWindowReadID, activeWindow);
				waterComputeShader.SetTexture(simulateWaterKernel, Constants.waterWindowWriteID, inactiveWindow);
				waterComputeShader.SetTexture(simulateWaterKernel, Constants.waterFlowWindowReadID, ActiveFlowWindow);
				waterComputeShader.SetTexture(simulateWaterKernel, Constants.waterFlowWindowWriteID, InactiveFlowWindow);
				waterComputeShader.SetInt(Constants.waterWindowOriginXID, windowOriginX);
				waterComputeShader.SetInt(Constants.waterWindowOriginZID, windowOriginZ);
				waterComputeShader.SetInt(Constants.waterWindowResolutionID, 256);
				waterComputeShader.SetFloat(Constants.waterFlowRateID, flowRate);
				waterComputeShader.SetInt(Constants.waterFlowPhaseID, waterFlowPhase);
				waterComputeShader.SetFloat(Constants.waterFlowDirectionResponseID, flowDirectionResponse);
				waterComputeShader.SetFloat(Constants.waterFlowMinimumDropID, Mathf.Max(0f, flowMinimumDrop));
				waterComputeShader.SetFloat(Constants.waterFlowFullDropID, Mathf.Max(flowMinimumDrop + 0.0001f, flowFullDrop));
				waterComputeShader.SetFloat(Constants.waterMaxDepthID, WaterMaxDepth);
				waterComputeShader.Dispatch(simulateWaterKernel, 32, 32, 1);
				activeWindowIndex = 1 - activeWindowIndex;
				waterFlowPhase = (waterFlowPhase + 1) & 3;
				interpolationReady = true;
				waterInterpolation = 0f;
				SetGlobalWaterUniforms();
			}
		}

		private void DispatchTerrainCarve()
		{
			Heightfield heightfield = World.heightfield;
			RenderTexture renderTexture = heightfield?.EffectsTexture;
			if (heightfield == null || renderTexture == null || !renderTexture.IsCreated() || carveTerrainKernel < 0 || carveReadbackPending || carvedCellsBuffer == null || carvedCellCountBuffer == null)
			{
				return;
			}
			carvedCellsBuffer.SetCounterValue(0u);
			heightfield.BindToComputeShader(waterComputeShader, carveTerrainKernel);
			waterComputeShader.SetTexture(carveTerrainKernel, Constants.waterWindowReadID, ActiveWindow);
			waterComputeShader.SetTexture(carveTerrainKernel, Constants.effectsModifyTexID, renderTexture);
			waterComputeShader.SetInt(Constants.waterWindowOriginXID, windowOriginX);
			waterComputeShader.SetInt(Constants.waterWindowOriginZID, windowOriginZ);
			waterComputeShader.SetInt(Constants.waterWindowResolutionID, 256);
			waterComputeShader.SetFloat(Constants.minCarveWaterAmountID, Mathf.Clamp01(minCarveWaterAmount));
			waterComputeShader.SetBuffer(carveTerrainKernel, Constants.carvedCellsID, carvedCellsBuffer);
			waterComputeShader.Dispatch(carveTerrainKernel, 32, 32, 1);
			ComputeBuffer.CopyCount(carvedCellsBuffer, carvedCellCountBuffer, 0);
			carveReadbackPending = true;
			AsyncGPUReadback.Request(carvedCellCountBuffer, (AsyncGPUReadbackRequest countRequest) =>
			{
				if (countRequest.hasError || World.isShuttingDown || this == null)
				{
					carveReadbackPending = false;
				}
				else
				{
					NativeArray<uint> data = countRequest.GetData<uint>();
					if (data.Length == 0)
					{
						carveReadbackPending = false;
					}
					else
					{
						int carvedCount = Mathf.Min((int)data[0], 65536);
						if (carvedCount <= 0)
						{
							carveReadbackPending = false;
						}
						else
						{
							AsyncGPUReadback.Request(carvedCellsBuffer, carvedCount * 8, 0, (AsyncGPUReadbackRequest dataRequest) =>
							{
								carveReadbackPending = false;
								if (!dataRequest.hasError && !World.isShuttingDown && !(this == null))
								{
									Heightfield heightfield2 = World.heightfield;
									if (!(heightfield2 == null))
									{
										NativeArray<int2> data2 = dataRequest.GetData<int2>();
										int num = Mathf.Min(carvedCount, data2.Length);
										for (int i = 0; i < num; i++)
										{
											heightfield2.NotifyEffectsTexturePixelChange(data2[i]);
										}
									}
								}
							});
						}
					}
				}
			});
		}

		private void ClearWaterTexture(RenderTexture texture)
		{
			if (!(texture == null) && clearWaterKernel >= 0)
			{
				waterComputeShader.SetTexture(clearWaterKernel, Constants.waterWindowWriteID, texture);
				waterComputeShader.SetInt(Constants.waterWindowResolutionID, texture.width);
				waterComputeShader.Dispatch(clearWaterKernel, (texture.width + 8 - 1) / 8, (texture.height + 8 - 1) / 8, 1);
			}
		}

		private void ClearFlowTexture(RenderTexture texture)
		{
			if (!(texture == null) && clearFlowKernel >= 0)
			{
				waterComputeShader.SetTexture(clearFlowKernel, Constants.waterFlowWindowWriteID, texture);
				waterComputeShader.SetInt(Constants.waterWindowResolutionID, texture.width);
				waterComputeShader.Dispatch(clearFlowKernel, (texture.width + 8 - 1) / 8, (texture.height + 8 - 1) / 8, 1);
			}
		}

		private void ShiftWindow(Vector2Int targetCameraChunk)
		{
			int windowOrigin = GetWindowOrigin(targetCameraChunk.x);
			int windowOrigin2 = GetWindowOrigin(targetCameraChunk.y);
			if (windowOrigin == windowOriginX && windowOrigin2 == windowOriginZ)
			{
				committedCameraChunk = targetCameraChunk;
				return;
			}
			int num = windowOriginX + 256;
			int num2 = windowOriginZ + 256;
			int num3 = windowOrigin + 256;
			int num4 = windowOrigin2 + 256;
			int num5 = Mathf.Max(windowOriginX, windowOrigin);
			int num6 = Mathf.Max(windowOriginZ, windowOrigin2);
			int num7 = Mathf.Min(num, num3);
			int num8 = Mathf.Min(num2, num4);
			int num9;
			if (num5 < num7)
			{
				num9 = ((num6 < num8) ? 1 : 0);
				if (num9 != 0)
				{
					CopyWindowDifferenceToLedger(ActiveWindow, windowOriginX, windowOriginZ, num, num2, num5, num6, num7, num8);
					goto IL_00ec;
				}
			}
			else
			{
				num9 = 0;
			}
			CopyWorldRectToLedger(ActiveWindow, windowOriginX, windowOriginZ, windowOriginX, windowOriginZ, num, num2);
			goto IL_00ec;
			IL_00ec:
			RenderTexture inactiveWindow = InactiveWindow;
			RenderTexture inactiveFlowWindow = InactiveFlowWindow;
			ClearWaterTexture(inactiveWindow);
			if (num9 != 0)
			{
				CopyWindowRegion(ActiveWindow, windowOriginX, windowOriginZ, inactiveWindow, windowOrigin, windowOrigin2, num5, num6, num7, num8);
				CopyWindowRegion(ActiveFlowWindow, windowOriginX, windowOriginZ, inactiveFlowWindow, windowOrigin, windowOrigin2, num5, num6, num7, num8);
				CopyWindowDifferenceFromLedger(inactiveWindow, windowOrigin, windowOrigin2, num3, num4, num5, num6, num7, num8);
			}
			else
			{
				CopyWorldRectToWindow(inactiveWindow, windowOrigin, windowOrigin2, windowOrigin, windowOrigin2, num3, num4);
			}
			activeWindowIndex = 1 - activeWindowIndex;
			windowOriginX = windowOrigin;
			windowOriginZ = windowOrigin2;
			committedCameraChunk = targetCameraChunk;
			simulationAccumulator = 0f;
			interpolationReady = false;
			waterInterpolation = 0f;
			SetGlobalWaterUniforms();
		}

		private void CopyWindowDifferenceToLedger(RenderTexture source, int sourceOriginX, int sourceOriginZ, int sourceMaxX, int sourceMaxZ, int overlapMinX, int overlapMinZ, int overlapMaxX, int overlapMaxZ)
		{
			CopyWorldRectToLedger(source, sourceOriginX, sourceOriginZ, sourceOriginX, sourceOriginZ, sourceMaxX, overlapMinZ);
			CopyWorldRectToLedger(source, sourceOriginX, sourceOriginZ, sourceOriginX, overlapMaxZ, sourceMaxX, sourceMaxZ);
			CopyWorldRectToLedger(source, sourceOriginX, sourceOriginZ, sourceOriginX, overlapMinZ, overlapMinX, overlapMaxZ);
			CopyWorldRectToLedger(source, sourceOriginX, sourceOriginZ, overlapMaxX, overlapMinZ, sourceMaxX, overlapMaxZ);
		}

		private void CopyWindowDifferenceFromLedger(RenderTexture destination, int destinationOriginX, int destinationOriginZ, int destinationMaxX, int destinationMaxZ, int overlapMinX, int overlapMinZ, int overlapMaxX, int overlapMaxZ)
		{
			CopyWorldRectToWindow(destination, destinationOriginX, destinationOriginZ, destinationOriginX, destinationOriginZ, destinationMaxX, overlapMinZ);
			CopyWorldRectToWindow(destination, destinationOriginX, destinationOriginZ, destinationOriginX, overlapMaxZ, destinationMaxX, destinationMaxZ);
			CopyWorldRectToWindow(destination, destinationOriginX, destinationOriginZ, destinationOriginX, overlapMinZ, overlapMinX, overlapMaxZ);
			CopyWorldRectToWindow(destination, destinationOriginX, destinationOriginZ, overlapMaxX, overlapMinZ, destinationMaxX, overlapMaxZ);
		}

		private void CopyWindowRegion(RenderTexture source, int sourceOriginX, int sourceOriginZ, RenderTexture destination, int destinationOriginX, int destinationOriginZ, int minX, int minZ, int maxX, int maxZ)
		{
			CopyTextureRegion(source, minX - sourceOriginX, minZ - sourceOriginZ, destination, minX - destinationOriginX, minZ - destinationOriginZ, maxX - minX, maxZ - minZ);
		}

		private void CopyWorldRectToLedger(RenderTexture source, int sourceOriginX, int sourceOriginZ, int minX, int minZ, int maxX, int maxZ)
		{
			minX = Mathf.Max(minX, -2048);
			minZ = Mathf.Max(minZ, -2048);
			maxX = Mathf.Min(maxX, 2048);
			maxZ = Mathf.Min(maxZ, 2048);
			if (minX < maxX && minZ < maxZ)
			{
				CopyTextureRegion(source, minX - sourceOriginX, minZ - sourceOriginZ, waterLedger, minX - -2048, minZ - -2048, maxX - minX, maxZ - minZ);
			}
		}

		private void CopyWorldRectToWindow(RenderTexture destination, int destinationOriginX, int destinationOriginZ, int minX, int minZ, int maxX, int maxZ)
		{
			minX = Mathf.Max(minX, -2048);
			minZ = Mathf.Max(minZ, -2048);
			maxX = Mathf.Min(maxX, 2048);
			maxZ = Mathf.Min(maxZ, 2048);
			if (minX < maxX && minZ < maxZ)
			{
				CopyTextureRegion(waterLedger, minX - -2048, minZ - -2048, destination, minX - destinationOriginX, minZ - destinationOriginZ, maxX - minX, maxZ - minZ);
			}
		}

		private static void CopyTextureRegion(Texture source, int sourceX, int sourceZ, Texture destination, int destinationX, int destinationZ, int width, int height)
		{
			if (width > 0 && height > 0)
			{
				Graphics.CopyTexture(source, 0, 0, sourceX, sourceZ, width, height, destination, 0, 0, destinationX, destinationZ);
			}
		}

		private void SetGlobalWaterUniforms()
		{
			RenderTexture renderTexture = (windowReady ? ActiveWindow : null);
			RenderTexture value = ((windowReady && interpolationReady) ? InactiveWindow : renderTexture);
			RenderTexture renderTexture2 = (windowReady ? ActiveFlowWindow : null);
			RenderTexture value2 = ((windowReady && interpolationReady) ? InactiveFlowWindow : renderTexture2);
			Shader.SetGlobalTexture(Constants.waterWindowPreviousID, value);
			Shader.SetGlobalTexture(Constants.waterWindowCurrentID, renderTexture);
			Shader.SetGlobalTexture(Constants.waterFlowWindowPreviousID, value2);
			Shader.SetGlobalTexture(Constants.waterFlowWindowCurrentID, renderTexture2);
			Shader.SetGlobalInteger(Constants.waterWindowOriginXID, windowOriginX);
			Shader.SetGlobalInteger(Constants.waterWindowOriginZID, windowOriginZ);
			Shader.SetGlobalInteger(Constants.waterWindowResolutionID, 256);
			Shader.SetGlobalFloat(Constants.waterMaxDepthID, WaterMaxDepth);
			Shader.SetGlobalFloat(Constants.waterWindowInterpolationID, waterInterpolation);
		}

		public bool PrepareLedgerForOvernight()
		{
			if (waterLedger == null || !waterLedger.IsCreated())
			{
				return false;
			}
			if (!windowReady && !TryInitializeWindow() && !ledgerReady)
			{
				return false;
			}
			if (windowReady)
			{
				CopyCurrentWindowToLedger();
			}
			return true;
		}

		public bool PrepareLedgerForGeneration()
		{
			if (waterLedger == null || !waterLedger.IsCreated())
			{
				return false;
			}
			if (!ledgerReady)
			{
				ClearWaterTexture(waterLedger);
				ledgerReady = true;
			}
			return true;
		}

		public void RefreshSimulationWindowFromLedger()
		{
			if (windowReady && !(waterLedger == null) && waterLedger.IsCreated())
			{
				CopyCurrentLedgerToWindow(ActiveWindow);
				simulationAccumulator = 0f;
				interpolationReady = false;
				waterInterpolation = 0f;
				SetGlobalWaterUniforms();
			}
		}

		private void CopyCurrentWindowToLedger()
		{
			CopyWorldRectToLedger(ActiveWindow, windowOriginX, windowOriginZ, windowOriginX, windowOriginZ, windowOriginX + 256, windowOriginZ + 256);
		}

		private void CopyCurrentLedgerToWindow(RenderTexture destination)
		{
			CopyWorldRectToWindow(destination, windowOriginX, windowOriginZ, windowOriginX, windowOriginZ, windowOriginX + 256, windowOriginZ + 256);
		}

		public bool TryGetWaterWindowBounds(out int minX, out int minZ, out int maxX, out int maxZ)
		{
			minX = 0;
			minZ = 0;
			maxX = 0;
			maxZ = 0;
			if (!TryInitializeWindow())
			{
				return false;
			}
			minX = Mathf.Max(windowOriginX, -2048);
			minZ = Mathf.Max(windowOriginZ, -2048);
			maxX = Mathf.Min(windowOriginX + 256, 2048);
			maxZ = Mathf.Min(windowOriginZ + 256, 2048);
			if (minX < maxX)
			{
				return minZ < maxZ;
			}
			return false;
		}

		public void RequestWaterSurfaceQuery(Vector3 cameraPosition, Vector3 cameraDirection)
		{
			Heightfield heightfield = World.heightfield;
			if (World.isShuttingDown || heightfield == null || queryWaterSurfaceKernel < 0 || waterQueryResultsBuffer == null)
			{
				ClearWaterSurfaceQuery();
			}
			else
			{
				if (waterQueryReadbackPending)
				{
					return;
				}
				if (!TryInitializeWindow())
				{
					ClearWaterSurfaceQuery();
					return;
				}
				int queryVersion = ++waterQueryReadbackVersion;
				Vector3 vector = ((cameraDirection.sqrMagnitude > 0.0001f) ? cameraDirection.normalized : Vector3.forward);
				int centerCellX = Mathf.FloorToInt(cameraPosition.x);
				int centerCellZ = Mathf.FloorToInt(cameraPosition.z);
				heightfield.BindToComputeShader(waterComputeShader, queryWaterSurfaceKernel);
				waterComputeShader.SetTexture(queryWaterSurfaceKernel, Constants.waterWindowCurrentID, ActiveWindow);
				waterComputeShader.SetBuffer(queryWaterSurfaceKernel, Constants.waterQueryResultsID, waterQueryResultsBuffer);
				waterComputeShader.SetInt(Constants.waterWindowOriginXID, windowOriginX);
				waterComputeShader.SetInt(Constants.waterWindowOriginZID, windowOriginZ);
				waterComputeShader.SetInt(Constants.waterWindowResolutionID, 256);
				waterComputeShader.SetVector(Constants.waterQueryCameraPositionID, cameraPosition);
				waterComputeShader.SetVector(Constants.waterQueryCameraDirectionID, vector);
				waterComputeShader.SetInts(Constants.waterQueryCenterCellID, centerCellX, centerCellZ);
				waterComputeShader.SetInt(Constants.waterQueryKernelSizeID, 7);
				waterComputeShader.SetFloat(Constants.waterMaxDepthID, WaterMaxDepth);
				waterQueryReadbackPending = true;
				waterComputeShader.Dispatch(queryWaterSurfaceKernel, 1, 1, 1);
				AsyncGPUReadback.Request(waterQueryResultsBuffer, (AsyncGPUReadbackRequest request) =>
				{
					waterQueryReadbackPending = false;
					if (!(this == null) && !request.hasError && queryVersion == waterQueryReadbackVersion && !World.isShuttingDown)
					{
						hasWaterQueryResult = false;
						Array.Clear(waterQueryCellAmounts, 0, waterQueryCellAmounts.Length);
						NativeArray<Vector4> data = request.GetData<Vector4>();
						int num = -1;
						float num2 = float.PositiveInfinity;
						for (int i = 0; i < data.Length; i++)
						{
							Vector4 vector2 = data[i];
							waterQueryCellAmounts[i] = Mathf.Abs(vector2.w);
							if (!(vector2.w <= 0f))
							{
								float sqrMagnitude = (new Vector3(vector2.x, vector2.y, vector2.z) - cameraPosition).sqrMagnitude;
								if (sqrMagnitude < num2)
								{
									num2 = sqrMagnitude;
									num = i;
								}
							}
						}
						if (num >= 0)
						{
							Vector4 vector3 = data[num];
							int x = num % 7 - 3;
							int y = num / 7 - 3;
							waterQueryCenterCell = new Vector2Int(centerCellX, centerCellZ);
							waterQueryCell = waterQueryCenterCell + new Vector2Int(x, y);
							waterQueryIntersection = new Vector3(vector3.x, vector3.y, vector3.z);
							waterQueryAmount = vector3.w;
							hasWaterQueryResult = true;
						}
					}
				});
			}
		}

		public void ClearWaterSurfaceQuery()
		{
			hasWaterQueryResult = false;
			Array.Clear(waterQueryCellAmounts, 0, waterQueryCellAmounts.Length);
			waterQueryReadbackVersion++;
		}

		public bool TryGetWaterSurfaceIntersection(out Vector3 position, out float waterAmount)
		{
			position = waterQueryIntersection;
			waterAmount = waterQueryAmount;
			return hasWaterQueryResult;
		}

		public bool TryGetWaterFillTarget(float minimumWaterAmount, out Vector3 position, out Vector2Int cell, out float waterAmount)
		{
			position = waterQueryIntersection;
			cell = waterQueryCell;
			waterAmount = waterQueryAmount;
			if (!hasWaterQueryResult)
			{
				return false;
			}
			if (waterAmount > minimumWaterAmount)
			{
				return true;
			}
			float num = minimumWaterAmount;
			Vector2Int vector2Int = default;
			bool flag = false;
			int num2 = 3;
			for (int i = 0; i < WaterQueryNeighborOffsets.Length; i++)
			{
				Vector2Int vector2Int2 = waterQueryCell + WaterQueryNeighborOffsets[i];
				int num3 = vector2Int2.x - waterQueryCenterCell.x;
				int num4 = vector2Int2.y - waterQueryCenterCell.y;
				if (Mathf.Abs(num3) <= num2 && Mathf.Abs(num4) <= num2)
				{
					int num5 = (num4 + num2) * 7 + num3 + num2;
					float num6 = waterQueryCellAmounts[num5];
					if (num6 > num)
					{
						num = num6;
						vector2Int = vector2Int2;
						flag = true;
					}
				}
			}
			if (!flag)
			{
				return false;
			}
			cell = vector2Int;
			waterAmount = num;
			return true;
		}

		public void ApplyWaterForces(GAT gat)
		{
			if (gat == null || !base.isActiveAndEnabled || !TryInitializeWindow() || World.heightfield == null)
			{
				return;
			}
			ComputeBuffer instanceMatricesBuffer = gat.GetInstanceMatricesBuffer();
			ComputeBuffer instanceVelocityBuffer = gat.GetInstanceVelocityBuffer();
			ComputeBuffer instanceInfoBuffer = gat.GetInstanceInfoBuffer();
			if (instanceMatricesBuffer != null && instanceVelocityBuffer != null && instanceInfoBuffer != null && gat.instanceCount > 0)
			{
				if (Time.time >= nextSwimmingStateCheckTime)
				{
					DispatchSwimmingStateUpdate(gat, instanceMatricesBuffer, instanceVelocityBuffer, instanceInfoBuffer);
				}
				if (!waterNavReadbackPending && Time.time >= nextWaterNavUpdateTime)
				{
					DispatchWaterNavigationUpdate();
				}
				if (applyGATWaterKernel >= 0)
				{
					World.heightfield.BindToComputeShader(waterComputeShader, applyGATWaterKernel);
					waterComputeShader.SetBuffer(applyGATWaterKernel, Constants.gatInstanceMatricesID, instanceMatricesBuffer);
					waterComputeShader.SetBuffer(applyGATWaterKernel, Constants.gatInstanceVelocitiesID, instanceVelocityBuffer);
					waterComputeShader.SetTexture(applyGATWaterKernel, Constants.waterWindowCurrentID, ActiveWindow);
					waterComputeShader.SetTexture(applyGATWaterKernel, Constants.waterFlowWindowCurrentID, ActiveFlowWindow);
					waterComputeShader.SetInt(Constants.instanceCountID, gat.instanceCount);
					waterComputeShader.SetInt(Constants.waterWindowOriginXID, windowOriginX);
					waterComputeShader.SetInt(Constants.waterWindowOriginZID, windowOriginZ);
					waterComputeShader.SetInt(Constants.waterWindowResolutionID, 256);
					waterComputeShader.SetFloat(Constants.waterMaxDepthID, WaterMaxDepth);
					waterComputeShader.SetFloat(Constants.minWaterSpeedForForceID, Mathf.Max(0f, minWaterSpeedForForce));
					waterComputeShader.SetFloat(Constants.maxWaterForceID, Mathf.Max(0f, maxWaterForce) * Mathf.Max(0f, Time.deltaTime));
					waterComputeShader.SetFloat(Constants.instanceBuoyancyID, Mathf.Max(0f, instanceBuoyancy) * Mathf.Max(0f, Time.deltaTime));
					float val = ((Time.deltaTime > 0f) ? Mathf.Pow(Mathf.Clamp01(waterVerticalDampening), Time.deltaTime * 60f) : 1f);
					float val2 = ((Time.deltaTime > 0f) ? Mathf.Pow(Mathf.Clamp01(waterHorizDampening), Time.deltaTime * 60f) : 1f);
					waterComputeShader.SetFloat(Constants.waterVerticalDampeningID, val);
					waterComputeShader.SetFloat(Constants.waterHorizDampeningID, val2);
					waterComputeShader.Dispatch(applyGATWaterKernel, (gat.instanceCount + 255) / 256, 1, 1);
				}
			}
		}

		private void DispatchSwimmingStateUpdate(GAT gat, ComputeBuffer matrices, ComputeBuffer velocities, ComputeBuffer info)
		{
			if (updateSwimmingStatesKernel < 0 || splashEventCountBuffer == null)
			{
				return;
			}
			GATHungerBehavior gatHungerBehavior = World.gatHungerBehavior;
			bool flag = (object)gatHungerBehavior != null && gatHungerBehavior.HungerType == HungerType.THIRST;
			bool flag2 = (HasSplashOutputs() || World.gatAnimationManager != null) | flag;
			if (flag2 && splashEventReadbackPending)
			{
				return;
			}
			if (flag2)
			{
				EnsureSplashEventBufferCapacity(gat.instanceCount);
			}
			if (splashEventsBuffer != null)
			{
				float time = Time.time;
				float num = 1f / Mathf.Max(0.001f, swimmingStateCheckFrequency);
				if (flag)
				{
					num = Mathf.Min(num, 1f);
				}
				nextSwimmingStateCheckTime = Time.time + num;
				bool flag3 = flag && Time.time >= nextDefaultDrinkCheckTime;
				if (flag3)
				{
					nextDefaultDrinkCheckTime = Time.time + 1f;
				}
				else if (!flag)
				{
					nextDefaultDrinkCheckTime = Time.time;
				}
				World.heightfield.BindToComputeShader(waterComputeShader, updateSwimmingStatesKernel);
				waterComputeShader.SetBuffer(updateSwimmingStatesKernel, Constants.gatInstanceMatricesID, matrices);
				waterComputeShader.SetBuffer(updateSwimmingStatesKernel, Constants.gatInstanceVelocitiesID, velocities);
				waterComputeShader.SetBuffer(updateSwimmingStatesKernel, Constants.gatInstanceInfoID, info);
				waterComputeShader.SetBuffer(updateSwimmingStatesKernel, Constants.waterSplashEventsID, splashEventsBuffer);
				waterComputeShader.SetTexture(updateSwimmingStatesKernel, Constants.waterWindowCurrentID, ActiveWindow);
				waterComputeShader.SetInt(Constants.instanceCountID, gat.instanceCount);
				waterComputeShader.SetInt(Constants.waterWindowOriginXID, windowOriginX);
				waterComputeShader.SetInt(Constants.waterWindowOriginZID, windowOriginZ);
				waterComputeShader.SetInt(Constants.waterWindowResolutionID, 256);
				waterComputeShader.SetFloat(Constants.waterMaxDepthID, WaterMaxDepth);
				waterComputeShader.SetFloat(Constants.submersionSwimStateThresholdID, submersionSwimStateThreshold);
				waterComputeShader.SetInt(Constants.emitSplashEventsID, flag2 ? 1 : 0);
				waterComputeShader.SetInt(Constants.sendDefaultDrinkCheckID, flag3 ? 1 : 0);
				waterComputeShader.SetFloat(Constants.minDrinkWaterID, flag ? gatHungerBehavior.MinDrinkWaterNormalized : 0f);
				waterComputeShader.SetVector(Constants.splashCameraPositionID, (Camera.main != null) ? Camera.main.transform.position : Vector3.zero);
				float num2 = Mathf.Max(0f, minSplashDistance);
				waterComputeShader.SetFloat(Constants.minSplashDistanceSqID, num2 * num2);
				waterComputeShader.SetFloat(Constants.splashSmallVelSqID, Mathf.Max(0f, splashSmallVelSq));
				waterComputeShader.SetFloat(Constants.splashMedVelSqID, Mathf.Max(0f, splashMedVelSq));
				waterComputeShader.SetFloat(Constants.splashBigVelSqID, Mathf.Max(0f, splashBigVelSq));
				if (flag2)
				{
					splashEventsBuffer.SetCounterValue(0u);
				}
				waterComputeShader.Dispatch(updateSwimmingStatesKernel, (gat.instanceCount + 255) / 256, 1, 1);
				if (flag2)
				{
					RequestSplashEventReadback(time);
				}
			}
		}

		private void DispatchWaterNavigationUpdate()
		{
			if (reduceWaterNavigationKernel < 0 || waterNavChunksBuffer == null)
			{
				return;
			}
			nextWaterNavUpdateTime = Time.time + Mathf.Max(0.1f, waterNavUpdateInterval);
			waterNavReadbackPending = true;
			int readbackVersion = ++waterNavReadbackVersion;
			int snapshotOriginChunkX = windowOriginX >> Cell.chunkShiftSize;
			int snapshotOriginChunkZ = windowOriginZ >> Cell.chunkShiftSize;
			World.heightfield.BindToComputeShader(waterComputeShader, reduceWaterNavigationKernel);
			waterComputeShader.SetTexture(reduceWaterNavigationKernel, Constants.waterWindowCurrentID, ActiveWindow);
			waterComputeShader.SetTexture(reduceWaterNavigationKernel, Constants.waterFlowWindowCurrentID, ActiveFlowWindow);
			waterComputeShader.SetBuffer(reduceWaterNavigationKernel, Constants.waterNavChunksID, waterNavChunksBuffer);
			waterComputeShader.SetInt(Constants.waterNavChunkResolutionID, 32);
			waterComputeShader.SetFloat(Constants.waterNavYOffsetID, waterNavYOffset);
			waterComputeShader.Dispatch(reduceWaterNavigationKernel, 32, 32, 1);
			AsyncGPUReadback.Request(waterNavChunksBuffer, (AsyncGPUReadbackRequest request) =>
			{
				waterNavReadbackPending = false;
				if (readbackVersion == waterNavReadbackVersion && !(this == null) && !request.hasError && !World.isShuttingDown)
				{
					NativeArray<WaterNavChunkData> data = request.GetData<WaterNavChunkData>();
					if (data.Length == 1024)
					{
						WaterNavChunkData[] array = data.ToArray();
						World.navManager?.UpdateWaterNavigation(snapshotOriginChunkX, snapshotOriginChunkZ, 32, Mathf.Max(0, waterNavFloodGroupVerticalTolerance), array);
						onWaterNavigationUpdated?.Invoke(snapshotOriginChunkX, snapshotOriginChunkZ, 32, array);
					}
				}
			});
		}

		private bool HasSplashOutputs()
		{
			if (!IsSplashOutputConfigured(smallSplash) && !IsSplashOutputConfigured(mediumSplash))
			{
				return IsSplashOutputConfigured(bigSplash);
			}
			return true;
		}

		private static bool IsSplashOutputConfigured(SplashSettings settings)
		{
			if (settings != null)
			{
				if (!(settings.mesh != null) || !(settings.material != null))
				{
					return settings.sound != null;
				}
				return true;
			}
			return false;
		}

		private SplashSettings GetSplashSettings(int splashType)
		{
			return splashType switch
			{
				0 => smallSplash, 
				1 => mediumSplash, 
				2 => bigSplash, 
				_ => null, 
			};
		}

		private void RequestSplashEventReadback(float batchStartTime)
		{
			ComputeBuffer eventBuffer = splashEventsBuffer;
			int readbackVersion = ++splashEventReadbackVersion;
			splashEventReadbackPending = true;
			ComputeBuffer.CopyCount(eventBuffer, splashEventCountBuffer, 0);
			AsyncGPUReadback.Request(splashEventCountBuffer, (AsyncGPUReadbackRequest countRequest) =>
			{
				if (readbackVersion != splashEventReadbackVersion || this == null || countRequest.hasError || World.isShuttingDown)
				{
					if (this != null)
					{
						splashEventReadbackPending = false;
					}
				}
				else
				{
					NativeArray<uint> data = countRequest.GetData<uint>();
					if (data.Length == 0)
					{
						splashEventReadbackPending = false;
					}
					else
					{
						int eventCount = Mathf.Min((int)data[0], eventBuffer.count);
						if (eventCount <= 0)
						{
							splashEventReadbackPending = false;
						}
						else
						{
							AsyncGPUReadback.Request(eventBuffer, eventCount * 16, 0, (AsyncGPUReadbackRequest dataRequest) =>
							{
								splashEventReadbackPending = false;
								if (!(this == null) && !dataRequest.hasError && !World.isShuttingDown)
								{
									NativeArray<WaterSplashEventData> data2 = dataRequest.GetData<WaterSplashEventData>();
									ProcessSplashEvents(data2, Mathf.Min(eventCount, data2.Length), batchStartTime);
								}
							});
						}
					}
				}
			});
		}

		private void EnsureSplashEventBufferCapacity(int instanceCount)
		{
			int num = Mathf.Max(64, instanceCount);
			if (splashEventsBuffer == null || splashEventsBuffer.count < num)
			{
				splashEventsBuffer?.Release();
				splashEventsBuffer = new ComputeBuffer(Mathf.NextPowerOfTwo(num), 16, ComputeBufferType.Append);
			}
		}

		private void OnWaterShakeAnimationEvent(TriggeredAnimationEventGPU animationEvent)
		{
			if (waterShakeSound != null)
			{
				World.soundManager?.PlayAudioGroup(animationEvent.instancePosition, waterShakeSound);
			}
		}

		private void ProcessSplashEvents(NativeArray<WaterSplashEventData> events, int eventCount, float batchStartTime)
		{
			bool[] array = new bool[3];
			GATHungerBehavior gatHungerBehavior = World.gatHungerBehavior;
			bool flag = (object)gatHungerBehavior != null && gatHungerBehavior.HungerType == HungerType.THIRST && World.gatUtilities != null;
			float time = Time.time;
			for (int i = 0; i < eventCount; i++)
			{
				WaterSplashEventData waterSplashEventData = events[i];
				int num = (int)(waterSplashEventData.splashType & 0xFFFF);
				if ((num < 3 || num == 4) & flag)
				{
					ushort num2 = (ushort)(waterSplashEventData.splashType >> 16);
					if (num2 != ushort.MaxValue)
					{
						World.gatHungerBehavior?.PerformDrink(new Handle
						{
							stableIndex = num2
						}, new Vector2Int(Mathf.FloorToInt(waterSplashEventData.position.x), Mathf.FloorToInt(waterSplashEventData.position.z)));
					}
				}
				if (num == 3)
				{
					ushort num3 = (ushort)(waterSplashEventData.splashType >> 16);
					if (num3 != ushort.MaxValue && UnityEngine.Random.value < waterShakeAnimationProbability)
					{
						waitingToShakeOffWater.Add(num3);
					}
				}
				else
				{
					if (num == 4 || num >= 3)
					{
						continue;
					}
					SplashSettings splashSettings = GetSplashSettings(num);
					if (splashSettings == null)
					{
						continue;
					}
					if (splashSettings.sound != null)
					{
						World.soundManager?.PlayAudioGroup(waterSplashEventData.position, splashSettings.sound);
					}
					if (!(splashSettings.mesh == null) && !(splashSettings.material == null))
					{
						List<WaterSplashInstanceData> list = activeSplashLists[num];
						float num4 = Mathf.Max(0.001f, splashSettings.animationScrollLength);
						if (list.Count < 64 && !(time >= batchStartTime + num4))
						{
							list.Add(new WaterSplashInstanceData(waterSplashEventData.position, batchStartTime));
							activeSplashCount++;
							splashInstanceBuffersDirty[num] = true;
							array[num] = true;
						}
					}
				}
			}
			for (int j = 0; j < 3; j++)
			{
				if (array[j])
				{
					UploadSplashInstances(j);
				}
			}
		}

		private void ProcessWaterShakeAnimations()
		{
			if (World.isShuttingDown)
			{
				return;
			}
			waterShakeAnimationBufferAccumulator += Time.deltaTime;
			float num = Mathf.Max(0.001f, clearWaterShakeAnimationBufferInterval);
			if (waterShakeAnimationBufferAccumulator < num || waitingToShakeOffWater.Count == 0)
			{
				return;
			}
			waterShakeAnimationBufferAccumulator %= num;
			GAT gat = World.gat;
			GATAnimationManager gatAnimationManager = World.gatAnimationManager;
			if (gat == null || gatAnimationManager == null)
			{
				return;
			}
			List<Handle> list = new List<Handle>(waitingToShakeOffWater.Count);
			foreach (ushort item in waitingToShakeOffWater)
			{
				Handle handle = new Handle
				{
					stableIndex = item
				};
				if (gat.IsHandleValid(handle))
				{
					list.Add(handle);
				}
			}
			waitingToShakeOffWater.Clear();
			if (list.Count > 0)
			{
				gatAnimationManager.PlayAnimations(list.ToArray(), AnimationEnum.WATER_SHAKE, 0, filterOnlyWhenIdling: true);
			}
		}

		private void UpdateActiveSplashLists()
		{
			if (activeSplashCount <= 0)
			{
				return;
			}
			float time = Time.time;
			for (int i = 0; i < 3; i++)
			{
				List<WaterSplashInstanceData> list = activeSplashLists[i];
				if (list.Count == 0)
				{
					continue;
				}
				SplashSettings splashSettings = GetSplashSettings(i);
				float num = ((splashSettings != null) ? Mathf.Max(0.001f, splashSettings.animationScrollLength) : 0f);
				bool flag = false;
				for (int num2 = list.Count - 1; num2 >= 0; num2--)
				{
					if (!(time < list[num2].startTime + num))
					{
						int index = list.Count - 1;
						list[num2] = list[index];
						list.RemoveAt(index);
						activeSplashCount--;
						splashInstanceBuffersDirty[i] = true;
						flag = true;
					}
				}
				if (flag)
				{
					UploadSplashInstances(i);
				}
			}
		}

		private void UploadSplashInstances(int splashType)
		{
			SplashSettings splashSettings = GetSplashSettings(splashType);
			if (splashSettings == null || splashSettings.material == null)
			{
				return;
			}
			ComputeBuffer computeBuffer = splashInstanceBuffers[splashType];
			if (splashInstanceBuffersDirty[splashType] || computeBuffer == null)
			{
				if (computeBuffer == null)
				{
					computeBuffer = new ComputeBuffer(64, 16, ComputeBufferType.Structured);
					splashInstanceBuffers[splashType] = computeBuffer;
				}
				List<WaterSplashInstanceData> list = activeSplashLists[splashType];
				if (list.Count > 0)
				{
					computeBuffer.SetData(list, 0, 0, list.Count);
				}
				splashSettings.material.SetBuffer(Constants.waterSplashInstancesID, computeBuffer);
				splashInstanceBuffersDirty[splashType] = false;
			}
		}

		public bool HasVisibleSplashInstances(Camera camera)
		{
			if (camera == null || activeSplashCount <= 0)
			{
				return false;
			}
			Plane[] planes = GeometryUtility.CalculateFrustumPlanes(camera);
			for (int i = 0; i < 3; i++)
			{
				SplashSettings splashSettings = GetSplashSettings(i);
				if (splashSettings == null || splashSettings.mesh == null || splashSettings.material == null)
				{
					continue;
				}
				float num = Mathf.Max(0f, splashSettings.boundsRadius);
				List<WaterSplashInstanceData> list = activeSplashLists[i];
				for (int j = 0; j < list.Count; j++)
				{
					if (GeometryUtility.TestPlanesAABB(planes, new Bounds(list[j].position, Vector3.one * (num * 2f))))
					{
						return true;
					}
				}
			}
			return false;
		}

		public void RenderSplashInstances(UnsafeCommandBuffer cmd)
		{
			if (cmd == null || activeSplashCount <= 0)
			{
				return;
			}
			float time = Time.time;
			for (int i = 0; i < 3; i++)
			{
				SplashSettings splashSettings = GetSplashSettings(i);
				List<WaterSplashInstanceData> list = activeSplashLists[i];
				if (splashSettings == null || splashSettings.mesh == null || splashSettings.material == null || list.Count == 0)
				{
					continue;
				}
				MaterialPropertyBlock materialPropertyBlock = new MaterialPropertyBlock();
				materialPropertyBlock.SetFloat(Constants.animationTimeID, time);
				materialPropertyBlock.SetFloat(Constants.animationScrollLengthID, Mathf.Max(0.001f, splashSettings.animationScrollLength));
				UploadSplashInstances(i);
				ComputeBuffer computeBuffer = splashInstanceBuffers[i];
				if (computeBuffer != null)
				{
					materialPropertyBlock.SetBuffer(Constants.waterSplashInstancesID, computeBuffer);
				}
				if (splashSettings.material.IsKeywordEnabled("WATER_SPLASH_INSTANCED"))
				{
					if (computeBuffer != null)
					{
						cmd.DrawMeshInstancedProcedural(splashSettings.mesh, 0, splashSettings.material, 0, list.Count, materialPropertyBlock);
					}
					continue;
				}
				for (int j = 0; j < list.Count; j++)
				{
					Matrix4x4 matrix = Matrix4x4.Translate(list[j].position);
					cmd.DrawMesh(splashSettings.mesh, matrix, splashSettings.material, 0, 0, materialPropertyBlock);
				}
			}
		}

		public void CreateMediumSplash(Vector3 position, bool playSound = true)
		{
			SplashSettings splashSettings = mediumSplash;
			if (splashSettings == null)
			{
				return;
			}
			if (playSound && splashSettings.sound != null)
			{
				World.soundManager?.PlayAudioGroup(position, splashSettings.sound);
			}
			if (!(splashSettings.mesh == null) && !(splashSettings.material == null))
			{
				List<WaterSplashInstanceData> list = activeSplashLists[1];
				if (list.Count < 64)
				{
					list.Add(new WaterSplashInstanceData(position, Time.time));
					activeSplashCount++;
					splashInstanceBuffersDirty[1] = true;
					UploadSplashInstances(1);
				}
			}
		}

		[ContextMenu("Spawn Water")]
		public bool SpawnWaterAtCameraCell()
		{
			return SpawnWaterAtCameraCell(spawnWaterLevel);
		}

		public bool SpawnWaterAtCameraCell(float waterLevel)
		{
			Camera main = Camera.main;
			if (main == null)
			{
				return false;
			}
			return SpawnWaterAtCell(new Vector2Int(Mathf.FloorToInt(main.transform.position.x), Mathf.FloorToInt(main.transform.position.z)), waterLevel);
		}

		public bool SpawnWaterAtCell(Vector2Int worldCell, float waterLevel)
		{
			return ModifyWaterAtCell(worldCell, Mathf.Clamp01(waterLevel));
		}

		public bool RemoveWaterAtCell(Vector2Int worldCell, float waterLevel)
		{
			return ModifyWaterAtCell(worldCell, 0f - Mathf.Clamp01(waterLevel));
		}

		private bool ModifyWaterAtCell(Vector2Int worldCell, float amount)
		{
			if (!TryInitializeWindow() || spawnWaterKernel < 0)
			{
				return false;
			}
			int num = worldCell.x - windowOriginX;
			int num2 = worldCell.y - windowOriginZ;
			if ((uint)num >= 256u || (uint)num2 >= 256u)
			{
				return false;
			}
			waterComputeShader.SetTexture(spawnWaterKernel, Constants.waterWindowWriteID, ActiveWindow);
			waterComputeShader.SetTexture(spawnWaterKernel, Constants.waterFlowWindowWriteID, ActiveFlowWindow);
			waterComputeShader.SetInt(Constants.waterWindowResolutionID, 256);
			waterComputeShader.SetInts(Constants.waterSpawnPixelID, num, num2);
			waterComputeShader.SetFloat(Constants.waterSpawnAmountID, amount);
			waterComputeShader.Dispatch(spawnWaterKernel, 1, 1, 1);
			interpolationReady = false;
			waterInterpolation = 0f;
			SetGlobalWaterUniforms();
			return true;
		}

		public void RegisterWorldSerialization(WorldSerializer serializer)
		{
			if (!(serializer == null))
			{
				serializer.Register("water", this, 60, SaveWorldSerialization, LoadWorldSerialization);
			}
		}

		private IEnumerator SaveWorldSerialization(MemoryStream stream)
		{
			if (stream == null || !stream.CanWrite)
			{
				throw new ArgumentException("A writable stream is required.", "stream");
			}
			if (!HasSimulationResources())
			{
				throw new InvalidOperationException("Water resources are not initialized.");
			}
			if (!TryInitializeWindow())
			{
				throw new InvalidOperationException("Water simulation window is not initialized.");
			}
			CopyWorldRectToLedger(ActiveWindow, windowOriginX, windowOriginZ, windowOriginX, windowOriginZ, windowOriginX + 256, windowOriginZ + 256);
			bool complete = false;
			byte[] ledgerData = null;
			Exception readbackError = null;
			AsyncGPUReadback.Request(waterLedger, 0, TextureFormat.R16, (AsyncGPUReadbackRequest request) =>
			{
				try
				{
					if (request.hasError)
					{
						throw new InvalidOperationException("Water ledger readback failed.");
					}
					NativeArray<byte> data = request.GetData<byte>();
					ledgerData = new byte[data.Length];
					data.CopyTo(ledgerData);
				}
				catch (Exception ex)
				{
					readbackError = ex;
				}
				finally
				{
					complete = true;
				}
			});
			while (!complete)
			{
				yield return null;
			}
			if (readbackError != null)
			{
				throw readbackError;
			}
			if (ledgerData == null || ledgerData.Length != 33554432)
			{
				throw new InvalidDataException("Water ledger readback returned an unexpected size.");
			}
			using BinaryWriter binaryWriter = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
			Tools.WriteSerializationMagic(binaryWriter, 87, 84, 82);
			binaryWriter.Write(4096);
			binaryWriter.Write(-2048);
			binaryWriter.Write(-2048);
			binaryWriter.Write(ledgerData.Length);
			binaryWriter.Write(ledgerData);
		}

		private IEnumerator LoadWorldSerialization(MemoryStream stream)
		{
			if (!HasSimulationResources())
			{
				throw new InvalidOperationException("Water resources are not initialized.");
			}
			WaterWorldSnapshot waterWorldSnapshot = ReadWorldSnapshot(stream);
			Texture2D texture2D = new Texture2D(4096, 4096, TextureFormat.R16, mipChain: false, linear: true);
			try
			{
				texture2D.LoadRawTextureData(waterWorldSnapshot.ledger);
				texture2D.Apply(updateMipmaps: false, makeNoLongerReadable: false);
				Graphics.CopyTexture(texture2D, waterLedger);
			}
			finally
			{
				UnityEngine.Object.Destroy(texture2D);
			}
			ledgerReady = true;
			windowReady = false;
			simulationAccumulator = 0f;
			interpolationReady = false;
			waterInterpolation = 0f;
			yield return null;
			TryInitializeWindow();
		}

		private WaterWorldSnapshot ReadWorldSnapshot(Stream stream)
		{
			if (stream == null || !stream.CanRead)
			{
				throw new ArgumentException("A readable stream is required.", "stream");
			}
			using BinaryReader binaryReader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
			Tools.ReadSerializationMagic(binaryReader, stream, 87, 84, 82, "water section");
			int num = binaryReader.ReadInt32();
			int num2 = binaryReader.ReadInt32();
			int num3 = binaryReader.ReadInt32();
			int num4 = binaryReader.ReadInt32();
			int num5 = 33554432;
			if (num != 4096 || num2 != -2048 || num3 != -2048 || num4 != num5)
			{
				throw new InvalidDataException("Water ledger dimensions or origin do not match this scene.");
			}
			byte[] array = binaryReader.ReadBytes(num4);
			if (array.Length != num4)
			{
				throw new InvalidDataException("Water section ended during ledger data.");
			}
			if (stream.Position != stream.Length)
			{
				throw new InvalidDataException("Water section contains trailing data.");
			}
			return new WaterWorldSnapshot
			{
				ledger = array
			};
		}

		public bool CanRenderWater(Camera camera)
		{
			if (camera != null && windowReady && centerMeshLowQuality != null)
			{
				return material != null;
			}
			return false;
		}

		public void RenderWater(UnsafeCommandBuffer cmd, Camera camera)
		{
			if (cmd == null || !CanRenderWater(camera))
			{
				return;
			}
			Vector3 position = camera.transform.position;
			Matrix4x4 matrix = Matrix4x4.TRS(new Vector3(Mathf.Round(position.x), 0f, Mathf.Round(position.z)), Quaternion.identity, Vector3.one);
			cmd.DrawMesh(centerMeshLowQuality, matrix, material, 0, 0, null);
			if (!(lodMesh == null))
			{
				for (int i = 0; i < lodCount; i++)
				{
					float num = 1 << i;
					float num2 = num * 2f;
					Matrix4x4 matrix2 = Matrix4x4.TRS(new Vector3(Mathf.Round(position.x / num2) * num2, 0f, Mathf.Round(position.z / num2) * num2), Quaternion.identity, new Vector3(num, num, num));
					cmd.DrawMesh(lodMesh, matrix2, material, 0, 0, null);
				}
			}
		}
	}
}
