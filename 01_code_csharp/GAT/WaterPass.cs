using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace GAT
{
	internal sealed class WaterPass : ScriptableRenderPass
	{
		private sealed class PassData
		{
			public WaterManager manager;

			public Camera camera;

			public TextureHandle colorTarget;

			public TextureHandle depthAttachment;
		}

		private const string PassName = "GAT Water";

		private WaterManager manager;

		private Camera camera;

		public WaterPass(WaterRenderFeature.Settings settings)
		{
			base.renderPassEvent = settings.waterRenderPassEvent;
		}

		public void Setup(WaterManager manager, Camera camera)
		{
			this.manager = manager;
			this.camera = camera;
		}

		public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
		{
			if (World.isShuttingDown || manager == null || !manager.isActiveAndEnabled || !manager.CanRenderWater(camera))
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
			using IUnsafeRenderGraphBuilder unsafeRenderGraphBuilder = renderGraph.AddUnsafePass<PassData>("GAT Water", out passData, "C:\\Users\\Master-Donut\\Project Family\\Assets\\Scripts\\GAT\\WaterRenderFeature.cs", 82);
			passData.manager = manager;
			passData.camera = camera;
			passData.colorTarget = activeColorTexture;
			passData.depthAttachment = activeDepthTexture;
			unsafeRenderGraphBuilder.UseTexture(in activeColorTexture, AccessFlags.ReadWrite);
			unsafeRenderGraphBuilder.UseTexture(in activeDepthTexture, AccessFlags.ReadWrite);
			unsafeRenderGraphBuilder.UseAllGlobalTextures(enable: true);
			unsafeRenderGraphBuilder.AllowGlobalStateModification(value: true);
			unsafeRenderGraphBuilder.AllowPassCulling(value: false);
			unsafeRenderGraphBuilder.SetRenderFunc((PassData data, UnsafeGraphContext context) =>
			{
				ExecutePass(data, context);
			});
		}

		private static void ExecutePass(PassData data, UnsafeGraphContext context)
		{
			if (!(data.manager == null) && data.manager.isActiveAndEnabled)
			{
				context.cmd.SetRenderTarget(data.colorTarget, data.depthAttachment);
				data.manager.RenderWater(context.cmd, data.camera);
			}
		}
	}
}
