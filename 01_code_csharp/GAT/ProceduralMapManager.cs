using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace GAT
{
	[DefaultExecutionOrder(-10500)]
	public class ProceduralMapManager : MonoBehaviour
	{
		private const int Threads = 8;

		private const int WorldSideCells = 4096;

		private const int LedgerSidePixels = 2048;

		[SerializeField]
		private ProceduralMapSettings settings;

		[SerializeField]
		private ComputeShader heightfieldComputeShader;

		[SerializeField]
		private ComputeShader generateComputeShader;

		[SerializeField]
		private ushort waterAmount;

		[Min(0f)]
		[SerializeField]
		private int waterSettleIterations = 100;

		[SerializeField]
		private ushort waterSettlePrune;

		private RenderTexture generatedMap;

		private int clearHeightfieldKernel = -1;

		private int generateHeightfieldKernel = -1;

		private int clearLedgerKernel = -1;

		private int generateTreesKernel = -1;

		private int setWaterKernel = -1;

		private int settleWaterKernel = -1;

		private int pruneWaterKernel = -1;

		private Coroutine generationCoroutine;

		public ProceduralMapSettings Settings => settings;

		public RenderTexture GeneratedMap => generatedMap;

		private void Awake()
		{
			World.fadeUI?.SetBlackImmediately();
			if (heightfieldComputeShader != null)
			{
				clearHeightfieldKernel = FindKernel(heightfieldComputeShader, "ClearHeightfield");
				generateHeightfieldKernel = FindKernel(heightfieldComputeShader, "GenerateHeightfield");
			}
			if (generateComputeShader != null)
			{
				clearLedgerKernel = FindKernel(generateComputeShader, "ClearLedger");
				generateTreesKernel = FindKernel(generateComputeShader, "GenerateTrees");
				setWaterKernel = FindKernel(generateComputeShader, "SetWater");
				settleWaterKernel = FindKernel(generateComputeShader, "SettleWater");
				pruneWaterKernel = FindKernel(generateComputeShader, "PruneWater");
			}
		}

		private void Start()
		{
			generationCoroutine = StartCoroutine(GenerateStartupRoutine());
		}

		public void Generate()
		{
			if (generationCoroutine == null)
			{
				generationCoroutine = StartCoroutine(GenerateOnDemandRoutine());
			}
		}

		private IEnumerator GenerateOnDemandRoutine()
		{
			try
			{
				yield return GenerateRoutine();
			}
			finally
			{
				generationCoroutine = null;
			}
		}

		private IEnumerator GenerateStartupRoutine()
		{
			FadeUI fadeUI = World.fadeUI;
			fadeUI?.SetBlackImmediately();
			WorldSerializer.WorldPauseScope pauseScope = null;
			try
			{
				pauseScope = World.worldSerializer?.BeginWorldPause("Generating Map...");
				yield return null;
				yield return GenerateRoutine();
			}
			finally
			{
				ProceduralMapManager proceduralMapManager = this;
				pauseScope?.Dispose();
				proceduralMapManager.generationCoroutine = null;
				fadeUI?.FadeFromBlack(null);
			}
		}

		private IEnumerator GenerateRoutine()
		{
			if (settings == null)
			{
				Debug.LogError("[ProceduralMapManager] ProceduralMapSettings is required.", this);
				yield break;
			}
			int generationSeed = settings.seed;
			if (settings.randomizeSeedOnGenerate)
			{
				generationSeed = UnityEngine.Random.Range(-10000, 10000);
				settings.seed = generationSeed;
			}
			if (GenerateHeightfield(generationSeed))
			{
				bool waterGenerated = false;
				yield return GenerateWater((bool result) =>
				{
					waterGenerated = result;
				});
				if (waterGenerated && GenerateTrees(generationSeed))
				{
					int num = ((settings.foliage != null) ? settings.foliage.Length : 0);
					Debug.Log($"[ProceduralMapManager] Generated terrain and {num} foliage layers with seed {generationSeed}.", this);
				}
			}
		}

		private bool GenerateHeightfield(int generationSeed)
		{
			if (World.heightfield == null)
			{
				Debug.LogError("[ProceduralMapManager] A Heightfield is required.", this);
				return false;
			}
			if (heightfieldComputeShader == null || clearHeightfieldKernel < 0 || generateHeightfieldKernel < 0)
			{
				Debug.LogError("[ProceduralMapManager] The heightfield erosion compute shader is missing or invalid.", this);
				return false;
			}
			RenderTexture heightfieldTexture = World.heightfield.HeightfieldTexture;
			if (heightfieldTexture == null || !heightfieldTexture.IsCreated())
			{
				Debug.LogError("[ProceduralMapManager] The Heightfield texture is not initialized.", this);
				return false;
			}
			ProceduralMapSettings.HeightfieldSettings heightfield = settings.heightfield;
			if (heightfield == null)
			{
				Debug.LogError("[ProceduralMapManager] Heightfield settings are missing.", this);
				return false;
			}
			if (!World.heightfield.ClearEffectsTexture())
			{
				return false;
			}
			heightfieldComputeShader.SetInt(Constants.heightfieldMapWidthID, World.heightfield.MapWidth);
			heightfieldComputeShader.SetInt(Constants.heightfieldMapDepthID, World.heightfield.MapDepth);
			heightfieldComputeShader.SetInt(Constants.proceduralHeightfieldSeedID, generationSeed);
			heightfieldComputeShader.SetFloat(Constants.proceduralHeightfieldBaseHeightID, Mathf.Clamp01(heightfield.baseHeight));
			heightfieldComputeShader.SetFloat(Constants.proceduralHeightfieldBaseAmplitudeID, Mathf.Clamp01(heightfield.baseAmplitude));
			heightfieldComputeShader.SetFloat(Constants.proceduralHeightfieldFrequencyID, Mathf.Max(0.001f, heightfield.frequency));
			heightfieldComputeShader.SetInt(Constants.proceduralHeightfieldOctavesID, Mathf.Clamp(heightfield.octaves, 1, 8));
			heightfieldComputeShader.SetFloat(Constants.proceduralHeightfieldGainID, Mathf.Clamp01(heightfield.gain));
			heightfieldComputeShader.SetFloat(Constants.proceduralHeightfieldLacunarityID, Mathf.Max(1f, heightfield.lacunarity));
			heightfieldComputeShader.SetFloat(Constants.proceduralHeightfieldScaleID, Mathf.Max(0.001f, heightfield.scale));
			heightfieldComputeShader.SetFloat(Constants.proceduralHeightfieldStrengthID, Mathf.Clamp01(heightfield.strength));
			heightfieldComputeShader.SetFloat(Constants.proceduralHeightfieldGullyWeightID, Mathf.Clamp01(heightfield.gullyWeight));
			heightfieldComputeShader.SetFloat(Constants.proceduralHeightfieldGullyDirtCarveoutID, Mathf.Clamp01(heightfield.gullyDirtCarveout));
			heightfieldComputeShader.SetFloat(Constants.proceduralHeightfieldDetailID, Mathf.Max(0f, heightfield.detail));
			heightfieldComputeShader.SetVector(Constants.proceduralHeightfieldRoundingID, heightfield.rounding);
			heightfieldComputeShader.SetVector(Constants.proceduralHeightfieldOnsetID, heightfield.onset);
			heightfieldComputeShader.SetVector(Constants.proceduralHeightfieldAssumedSlopeID, new Vector4(heightfield.assumedSlope.x, heightfield.assumedSlope.y, 0f, 0f));
			heightfieldComputeShader.SetFloat(Constants.proceduralHeightfieldCellScaleID, Mathf.Max(0.001f, heightfield.cellScale));
			heightfieldComputeShader.SetFloat(Constants.proceduralHeightfieldNormalizationID, Mathf.Clamp01(heightfield.normalization));
			heightfieldComputeShader.SetInt(Constants.proceduralHeightfieldErosionOctavesID, Mathf.Clamp(heightfield.erosionOctaves, 1, 8));
			heightfieldComputeShader.SetFloat(Constants.proceduralHeightfieldErosionGainID, Mathf.Clamp01(heightfield.erosionGain));
			heightfieldComputeShader.SetFloat(Constants.proceduralHeightfieldErosionLacunarityID, Mathf.Max(1f, heightfield.erosionLacunarity));
			heightfieldComputeShader.SetVector(Constants.proceduralHeightfieldOffsetID, new Vector4(heightfield.terrainHeightOffset.x, heightfield.terrainHeightOffset.y, 0f, 0f));
			heightfieldComputeShader.SetTexture(clearHeightfieldKernel, Constants.heightfieldTexID, heightfieldTexture);
			heightfieldComputeShader.Dispatch(clearHeightfieldKernel, (World.heightfield.MapWidth + 8 - 1) / 8, (World.heightfield.MapDepth + 8 - 1) / 8, 1);
			heightfieldComputeShader.SetTexture(generateHeightfieldKernel, Constants.heightfieldTexID, heightfieldTexture);
			heightfieldComputeShader.SetTexture(generateHeightfieldKernel, Constants.heightfieldEffectsTexID, World.heightfield.EffectsTexture);
			heightfieldComputeShader.Dispatch(generateHeightfieldKernel, (World.heightfield.MapWidth + 8 - 1) / 8, (World.heightfield.MapDepth + 8 - 1) / 8, 1);
			World.heightfield.CommitGeneratedHeightfield();
			return true;
		}

		private IEnumerator GenerateWater(Action<bool> onComplete)
		{
			WaterManager waterManager = World.waterManager;
			if (waterManager == null)
			{
				Debug.LogError("[ProceduralMapManager] A WaterManager is required.", this);
				onComplete(obj: false);
				yield break;
			}
			RenderTexture waterLedger = waterManager.WaterLedgerTexture;
			if (waterLedger == null || !waterLedger.IsCreated())
			{
				Debug.LogError("[ProceduralMapManager] The WaterManager ledger is not initialized.", this);
				onComplete(obj: false);
				yield break;
			}
			if (!waterManager.PrepareLedgerForGeneration())
			{
				Debug.LogError("[ProceduralMapManager] The WaterManager ledger could not be prepared for generation.", this);
				onComplete(obj: false);
				yield break;
			}
			if (generateComputeShader == null || setWaterKernel < 0 || settleWaterKernel < 0 || pruneWaterKernel < 0)
			{
				Debug.LogError("[ProceduralMapManager] The procedural water compute kernels are missing or invalid.", this);
				onComplete(obj: false);
				yield break;
			}
			int sidePixels = waterLedger.width;
			generateComputeShader.SetTexture(setWaterKernel, Constants.proceduralWaterLedgerID, waterLedger);
			generateComputeShader.SetInt(Constants.proceduralWaterLedgerSidePixelsID, sidePixels);
			generateComputeShader.SetFloat(Constants.proceduralWaterAmountID, (float)(int)waterAmount / 65535f);
			generateComputeShader.Dispatch(setWaterKernel, (sidePixels + 8 - 1) / 8, (waterLedger.height + 8 - 1) / 8, 1);
			yield return null;
			World.heightfield.BindToComputeShader(generateComputeShader, settleWaterKernel);
			generateComputeShader.SetInt(Constants.proceduralWaterLedgerSidePixelsID, sidePixels);
			for (int iteration = 0; iteration < Mathf.Max(0, waterSettleIterations); iteration++)
			{
				generateComputeShader.SetTexture(settleWaterKernel, Constants.proceduralWaterLedgerID, waterLedger);
				generateComputeShader.SetInt(Constants.proceduralWaterSettlePhaseID, iteration & 3);
				generateComputeShader.Dispatch(settleWaterKernel, (sidePixels + 8 - 1) / 8, (waterLedger.height + 8 - 1) / 8, 1);
				yield return null;
			}
			generateComputeShader.SetTexture(pruneWaterKernel, Constants.proceduralWaterLedgerID, waterLedger);
			generateComputeShader.SetInt(Constants.proceduralWaterLedgerSidePixelsID, sidePixels);
			generateComputeShader.SetFloat(Constants.proceduralWaterSettlePruneID, (float)(int)waterSettlePrune / 65535f);
			generateComputeShader.Dispatch(pruneWaterKernel, (sidePixels + 8 - 1) / 8, (waterLedger.height + 8 - 1) / 8, 1);
			waterManager.RefreshSimulationWindowFromLedger();
			onComplete(obj: true);
		}

		private bool GenerateTrees(int generationSeed)
		{
			if (generateComputeShader == null || clearLedgerKernel < 0 || generateTreesKernel < 0)
			{
				Debug.LogError("[ProceduralMapManager] The tree map generation compute shader is missing or invalid.", this);
				return false;
			}
			if (!EnsureGeneratedMap())
			{
				return false;
			}
			generateComputeShader.SetTexture(clearLedgerKernel, Constants.proceduralMapID, generatedMap);
			generateComputeShader.SetInt(Constants.proceduralMapSidePixelsID, 2048);
			generateComputeShader.Dispatch(clearLedgerKernel, 256, 256, 1);
			World.heightfield.BindToComputeShader(generateComputeShader, generateTreesKernel);
			ProceduralMapSettings.FoliageSetting[] array = settings.foliage ?? Array.Empty<ProceduralMapSettings.FoliageSetting>();
			for (int i = 0; i < array.Length; i++)
			{
				ProceduralMapSettings.FoliageSetting foliageSetting = array[i];
				if (foliageSetting != null && !(foliageSetting.tree == null))
				{
					uint proceduralPropLane = World.propChunkManager.GetProceduralPropLane(foliageSetting.tree);
					if (proceduralPropLane == 0)
					{
						Debug.LogWarning($"[ProceduralMapManager] Foliage layer {i} is not registered by PropChunkManager.", this);
						continue;
					}
					generateComputeShader.SetTexture(generateTreesKernel, Constants.proceduralMapID, generatedMap);
					generateComputeShader.SetInt(Constants.proceduralMapSidePixelsID, 2048);
					generateComputeShader.SetInt(Constants.proceduralMapMinXID, -2048);
					generateComputeShader.SetInt(Constants.proceduralMapMinZID, -2048);
					generateComputeShader.SetInt(Constants.proceduralMapSeedID, generationSeed);
					generateComputeShader.SetFloat(Constants.proceduralMapDensityID, Mathf.Clamp01(foliageSetting.density));
					generateComputeShader.SetInt(Constants.proceduralMapSparsityID, Mathf.Clamp(foliageSetting.sparsity, 1, 16));
					generateComputeShader.SetInt(Constants.proceduralMapPerlinSizeID, Mathf.Clamp(foliageSetting.perlinSize, 1, 256));
					generateComputeShader.SetFloat(Constants.proceduralMapMaxSlopeID, Mathf.Clamp01(foliageSetting.maxSlope));
					generateComputeShader.SetInt(Constants.proceduralMapPropLaneID, (int)proceduralPropLane);
					generateComputeShader.Dispatch(generateTreesKernel, 256, 256, 1);
				}
			}
			return World.propChunkManager.LoadProceduralMap(generatedMap);
		}

		private bool EnsureGeneratedMap()
		{
			if (generatedMap != null && generatedMap.IsCreated() && generatedMap.width == 2048 && generatedMap.height == 2048 && generatedMap.graphicsFormat == GraphicsFormat.R8G8B8A8_UNorm)
			{
				return true;
			}
			ReleaseGeneratedMap();
			GraphicsFormat graphicsFormat = TextureFormatSupport.SelectFormat("ProceduralMapManager", "ProceduralPropMap", GraphicsFormat.R8G8B8A8_UNorm, GraphicsFormat.None, GraphicsFormatUsage.Sample | GraphicsFormatUsage.LoadStore, this);
			if (graphicsFormat == GraphicsFormat.None)
			{
				return false;
			}
			RenderTextureDescriptor renderTextureDescriptor = new RenderTextureDescriptor(2048, 2048, graphicsFormat, 0);
			renderTextureDescriptor.enableRandomWrite = true;
			renderTextureDescriptor.msaaSamples = 1;
			renderTextureDescriptor.sRGB = false;
			renderTextureDescriptor.useMipMap = false;
			renderTextureDescriptor.autoGenerateMips = false;
			RenderTextureDescriptor desc = renderTextureDescriptor;
			try
			{
				generatedMap = new RenderTexture(desc)
				{
					name = "ProceduralPropMap",
					filterMode = FilterMode.Point,
					wrapMode = TextureWrapMode.Clamp
				};
				generatedMap.Create();
				if (generatedMap.IsCreated())
				{
					return true;
				}
			}
			catch (Exception ex)
			{
				Debug.LogError("[ProceduralMapManager] Could not create the procedural map: " + ex.Message, this);
			}
			ReleaseGeneratedMap();
			return false;
		}

		private void OnDestroy()
		{
			ReleaseGeneratedMap();
		}

		private void ReleaseGeneratedMap()
		{
			if (!(generatedMap == null))
			{
				generatedMap.Release();
				UnityEngine.Object.Destroy(generatedMap);
				generatedMap = null;
			}
		}

		private static int FindKernel(ComputeShader shader, string name)
		{
			try
			{
				return shader.FindKernel(name);
			}
			catch (Exception)
			{
				return -1;
			}
		}
	}
}
