using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace GAT
{
	internal sealed class WeatherRenderPass : ScriptableRenderPass
	{
		private sealed class PassData
		{
			public WeatherManager manager;

			public Camera camera;

			public TextureHandle colorTarget;

			public TextureHandle depthAttachment;
		}

		private const string PassName = "Rain";

		private WeatherManager manager;

		private Camera camera;

		public WeatherRenderPass(WeatherRenderFeature.Settings settings)
		{
			base.renderPassEvent = settings.renderPassEvent;
		}

		public void Setup(WeatherManager manager, Camera camera)
		{
			this.manager = manager;
			this.camera = camera;
		}

		public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
		{
			if (manager == null || !manager.isActiveAndEnabled || !manager.IsRaining || camera == null)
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
			using IUnsafeRenderGraphBuilder unsafeRenderGraphBuilder = renderGraph.AddUnsafePass<PassData>("Rain", out passData, "C:\\Users\\Master-Donut\\Project Family\\Assets\\Scripts\\GAT\\WeatherRenderFeature.cs", 67);
			passData.manager = manager;
			passData.camera = camera;
			passData.colorTarget = activeColorTexture;
			passData.depthAttachment = activeDepthTexture;
			unsafeRenderGraphBuilder.UseTexture(in activeColorTexture, AccessFlags.ReadWrite);
			unsafeRenderGraphBuilder.UseTexture(in activeDepthTexture, AccessFlags.ReadWrite);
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
