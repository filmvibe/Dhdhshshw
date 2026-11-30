using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace GAT
{
	internal class OutlinePass : ScriptableRenderPass
	{
		private class PassData
		{
			public Material material;

			public IReadOnlyList<OutlineManager.OutlineRendererEntry> renderers;

			public float outlineWidth;
		}

		private const int PASS_STENCIL = 0;

		private const int PASS_OUTLINE = 1;

		private const string PASS_NAME = "GAT Outline";

		private readonly Material _mat;

		private OutlineFeature.Settings _settings;

		public OutlinePass(Material mat, OutlineFeature.Settings settings)
		{
			_mat = mat;
			_settings = settings;
		}

		public void UpdateSettings(OutlineFeature.Settings settings)
		{
			_settings = settings;
		}

		public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
		{
			if (_mat == null)
			{
				return;
			}
			OutlineManager instance = OutlineManager.Instance;
			if (instance == null || instance.Count == 0)
			{
				return;
			}
			UniversalResourceData universalResourceData = frameData.Get<UniversalResourceData>();
			TextureHandle activeColorTexture = universalResourceData.activeColorTexture;
			TextureHandle activeDepthTexture = universalResourceData.activeDepthTexture;
			if (!activeColorTexture.IsValid() || !activeDepthTexture.IsValid())
			{
				return;
			}
			PassData passData;
			using IRasterRenderGraphBuilder rasterRenderGraphBuilder = renderGraph.AddRasterRenderPass<PassData>("GAT Outline", out passData, "C:\\Users\\Master-Donut\\Project Family\\Assets\\Scripts\\GAT\\OutlineFeature.cs", 88);
			passData.material = _mat;
			passData.renderers = instance.Entries;
			passData.outlineWidth = _settings.outlineWidth;
			rasterRenderGraphBuilder.SetRenderAttachment(activeColorTexture, 0, AccessFlags.ReadWrite);
			rasterRenderGraphBuilder.SetRenderAttachmentDepth(activeDepthTexture, AccessFlags.ReadWrite);
			rasterRenderGraphBuilder.UseAllGlobalTextures(enable: true);
			rasterRenderGraphBuilder.AllowGlobalStateModification(value: true);
			rasterRenderGraphBuilder.AllowPassCulling(value: false);
			rasterRenderGraphBuilder.SetRenderFunc((PassData data, RasterGraphContext context) =>
			{
				ExecutePass(data, context.cmd);
			});
		}

		private static void ExecutePass(PassData data, RasterCommandBuffer cmd)
		{
			Material material = data.material;
			IReadOnlyList<OutlineManager.OutlineRendererEntry> renderers = data.renderers;
			if (material == null || renderers == null)
			{
				return;
			}
			material.SetFloat(Constants.outlineWidthID, data.outlineWidth);
			for (int i = 0; i < renderers.Count; i++)
			{
				OutlineManager.OutlineRendererEntry outlineRendererEntry = renderers[i];
				Renderer renderer = outlineRendererEntry.renderer;
				if (!(renderer == null) && renderer.enabled && renderer.gameObject.activeInHierarchy)
				{
					for (int j = 0; j < renderer.sharedMaterials.Length; j++)
					{
						cmd.SetGlobalColor(Constants.outlineColorID, outlineRendererEntry.color);
						cmd.SetGlobalFloat(Constants.outlineWidthID, data.outlineWidth * Mathf.Max(0f, outlineRendererEntry.thicknessMultiplier));
						cmd.DrawRenderer(renderer, material, j, 0);
						cmd.DrawRenderer(renderer, material, j, 1);
					}
				}
			}
		}
	}
}
