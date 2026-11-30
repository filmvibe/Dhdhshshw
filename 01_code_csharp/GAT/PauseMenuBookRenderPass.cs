using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace GAT
{
	public sealed class PauseMenuBookRenderPass : ScriptableRenderPass
	{
		private sealed class PassData
		{
			public SkinnedMeshRenderer bookRenderer;
		}

		private const string PassName = "PauseMenuBookRenderPass";

		public PauseMenuBookRenderPass(RenderPassEvent renderPassEvent)
		{
			base.renderPassEvent = renderPassEvent;
		}

		public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
		{
			PauseMenuBook activeInstance = PauseMenuBook.ActiveInstance;
			if (activeInstance == null || !activeInstance.isActiveAndEnabled)
			{
				return;
			}
			SkinnedMeshRenderer bookSkinnedMeshRenderer = activeInstance.BookSkinnedMeshRenderer;
			if (bookSkinnedMeshRenderer == null || !bookSkinnedMeshRenderer.gameObject.activeInHierarchy)
			{
				return;
			}
			UniversalResourceData universalResourceData = frameData.Get<UniversalResourceData>();
			TextureHandle activeColorTexture = universalResourceData.activeColorTexture;
			TextureHandle activeDepthTexture = universalResourceData.activeDepthTexture;
			if (!activeColorTexture.IsValid())
			{
				return;
			}
			PassData passData;
			using IRasterRenderGraphBuilder rasterRenderGraphBuilder = renderGraph.AddRasterRenderPass<PassData>("PauseMenuBookRenderPass", out passData, "C:\\Users\\Master-Donut\\Project Family\\Assets\\Scripts\\GAT\\PauseMenuBookRenderFeature.cs", 71);
			passData.bookRenderer = bookSkinnedMeshRenderer;
			rasterRenderGraphBuilder.SetRenderAttachment(activeColorTexture, 0, AccessFlags.ReadWrite);
			if (activeDepthTexture.IsValid())
			{
				rasterRenderGraphBuilder.SetRenderAttachmentDepth(activeDepthTexture, AccessFlags.ReadWrite);
			}
			rasterRenderGraphBuilder.UseAllGlobalTextures(enable: true);
			rasterRenderGraphBuilder.AllowGlobalStateModification(value: true);
			rasterRenderGraphBuilder.AllowPassCulling(value: false);
			rasterRenderGraphBuilder.SetRenderFunc((PassData data, RasterGraphContext context) =>
			{
				ExecutePass(data, context.cmd);
			});
		}

		private static void ExecutePass(PassData data, RasterCommandBuffer command)
		{
			SkinnedMeshRenderer bookRenderer = data.bookRenderer;
			if (bookRenderer == null || !bookRenderer.gameObject.activeInHierarchy)
			{
				return;
			}
			Material[] sharedMaterials = bookRenderer.sharedMaterials;
			if (sharedMaterials == null)
			{
				return;
			}
			for (int i = 0; i < sharedMaterials.Length; i++)
			{
				Material material = sharedMaterials[i];
				if (material != null)
				{
					command.DrawRenderer(bookRenderer, material, i, -1);
				}
			}
		}
	}
}
