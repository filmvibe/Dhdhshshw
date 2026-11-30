using System;
using UnityEngine;

namespace GAT
{
	[DisallowMultipleComponent]
	public sealed class TerrainLifecycle : MonoBehaviour, IRunOvernight
	{
		private const int ThreadsPerGroup = 8;

		[SerializeField]
		private ComputeShader lifecycleComputeShader;

		[Range(0f, 1f)]
		[SerializeField]
		private float dryChance = 0.5f;

		[Range(0f, 1f)]
		[SerializeField]
		private float grassSpreadChance = 0.25f;

		[Min(0f)]
		[SerializeField]
		private float grassSpreadVertTolerance = 2f;

		[Range(0f, 1f)]
		[SerializeField]
		private float minWaterEvaporation = 0.05f;

		private int dryWetKernel = -1;

		private int spreadGrassKernel = -1;

		private int evaporateWaterKernel = -1;

		private uint overnightSeed;

		private void Awake()
		{
			dryWetKernel = FindKernel("DryWetCells");
			spreadGrassKernel = FindKernel("SpreadGrass");
			evaporateWaterKernel = FindKernel("EvaporateWater");
		}

		public void RunOvernight()
		{
			if (base.isActiveAndEnabled && !(lifecycleComputeShader == null) && dryWetKernel >= 0 && spreadGrassKernel >= 0 && evaporateWaterKernel >= 0)
			{
				Heightfield heightfield = World.heightfield;
				WaterManager waterManager = World.waterManager;
				RenderTexture renderTexture = ((heightfield != null) ? heightfield.EffectsTexture : null);
				RenderTexture renderTexture2 = ((waterManager != null) ? waterManager.WaterLedgerTexture : null);
				if (!(heightfield == null) && !(renderTexture == null) && renderTexture.IsCreated() && !(renderTexture2 == null) && renderTexture2.IsCreated() && renderTexture.width == renderTexture2.width && renderTexture.height == renderTexture2.height && waterManager.PrepareLedgerForOvernight())
				{
					uint seed = ++overnightSeed;
					DispatchGrassSpread(heightfield, renderTexture, seed);
					DispatchDryWet(heightfield, renderTexture, seed);
					DispatchWaterEvaporation(renderTexture2);
					waterManager.RefreshSimulationWindowFromLedger();
					World.heightfieldMeshes?.RegenerateAllMeshes();
					World.propChunkManager?.FlushPendingChanges();
				}
			}
		}

		private int FindKernel(string kernelName)
		{
			if (lifecycleComputeShader == null)
			{
				return -1;
			}
			try
			{
				return lifecycleComputeShader.FindKernel(kernelName);
			}
			catch (Exception)
			{
				return -1;
			}
		}

		private void DispatchDryWet(Heightfield heightfield, RenderTexture effectsTexture, uint seed)
		{
			int width = effectsTexture.width;
			int height = effectsTexture.height;
			heightfield.BindToComputeShader(lifecycleComputeShader, dryWetKernel);
			lifecycleComputeShader.SetTexture(dryWetKernel, Constants.effectsModifyTexID, effectsTexture);
			lifecycleComputeShader.SetFloat(Constants.terrainLifecycleDryChanceID, Mathf.Clamp01(dryChance));
			lifecycleComputeShader.SetInt(Constants.terrainLifecycleSeedID, (int)seed);
			DispatchMap(dryWetKernel, width, height);
		}

		private void DispatchGrassSpread(Heightfield heightfield, RenderTexture effectsTexture, uint seed)
		{
			int width = effectsTexture.width;
			int height = effectsTexture.height;
			heightfield.BindToComputeShader(lifecycleComputeShader, spreadGrassKernel);
			lifecycleComputeShader.SetTexture(spreadGrassKernel, Constants.effectsModifyTexID, effectsTexture);
			lifecycleComputeShader.SetFloat(Constants.terrainLifecycleGrassSpreadChanceID, Mathf.Clamp01(grassSpreadChance));
			lifecycleComputeShader.SetFloat(Constants.terrainLifecycleGrassSpreadVertToleranceID, Mathf.Max(0f, grassSpreadVertTolerance));
			lifecycleComputeShader.SetInt(Constants.terrainLifecycleSeedID, (int)seed);
			DispatchMap(spreadGrassKernel, width, height);
		}

		private void DispatchWaterEvaporation(RenderTexture waterLedger)
		{
			int width = waterLedger.width;
			int height = waterLedger.height;
			lifecycleComputeShader.SetTexture(evaporateWaterKernel, Constants.terrainLifecycleWaterLedgerID, waterLedger);
			lifecycleComputeShader.SetFloat(Constants.terrainLifecycleMinWaterEvaporationID, Mathf.Clamp01(minWaterEvaporation));
			DispatchMap(evaporateWaterKernel, width, height);
		}

		private void DispatchMap(int kernel, int width, int height)
		{
			lifecycleComputeShader.SetInt(Constants.effectsTextureWidthID, width);
			lifecycleComputeShader.SetInt(Constants.effectsTextureDepthID, height);
			lifecycleComputeShader.Dispatch(kernel, (width + 8 - 1) / 8, (height + 8 - 1) / 8, 1);
		}
	}
}
