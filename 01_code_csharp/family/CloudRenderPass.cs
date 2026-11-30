using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace family
{
	internal sealed class CloudRenderPass : ScriptableRenderPass
	{
		private sealed class PassData
		{
			public CloudManager manager;

			public Camera camera;

			public TextureHandle colorTarget;

			public TextureHandle depthAttachment;
		}

		private const string PassName = "Clouds";

		private CloudManager manager;

		private Camera camera;

		public CloudRenderPass(CloudRenderer.Settings settings)
		{
			base.renderPassEvent = settings.renderPassEvent;
		}

		public void Setup(CloudManager manager, Camera camera)
		{
			this.manager = manager;
			this.camera = camera;
		}

		public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
		{
			if (manager == null || !manager.isActiveAndEnabled || camera == null)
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
			using IUnsafeRenderGraphBuilder unsafeRenderGraphBuilder = renderGraph.AddUnsafePass<PassData>("Clouds", out passData, "C:\\Users\\Master-Donut\\Project Family\\Assets\\Scripts\\CloudRenderer.cs", 68);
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
				data.manager.RenderForCamera(context.cmd, data.camera);
			}
		}
	}
}
