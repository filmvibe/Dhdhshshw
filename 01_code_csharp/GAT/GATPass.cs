using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace GAT
{
	internal class GATPass : ScriptableRenderPass
	{
		private class PassData
		{
			public GAT gat;

			public Camera camera;

			public TextureHandle colorTarget;

			public TextureHandle depthAttachment;

			public TextureHandle depthTexture;

			public int depthWidth;

			public int depthHeight;

			public bool renderTargetProjectionFlipped;
		}

		private const string PASS_NAME = "GAT Instances";

		private static bool s_orderErrorLogged;

		public GATPass(GATRenderFeature.Settings settings)
		{
			base.renderPassEvent = settings.renderPassEvent;
		}

		public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
		{
			GAT activeInstance = GAT.ActiveInstance;
			if (World.isShuttingDown || activeInstance == null || !activeInstance.isActiveAndEnabled || activeInstance.instanceCount <= 0)
			{
				return;
			}
			UniversalResourceData universalResourceData = frameData.Get<UniversalResourceData>();
			Camera camera = frameData.Get<UniversalCameraData>().camera;
			if (camera == null)
			{
				return;
			}
			TextureHandle activeColorTexture = universalResourceData.activeColorTexture;
			TextureHandle activeDepthTexture = universalResourceData.activeDepthTexture;
			if (!activeColorTexture.IsValid() || !activeDepthTexture.IsValid())
			{
				return;
			}
			bool flag = DepthOcclusionRenderFeature.TryGetOcclusionDepth(camera, out var texture, out var width, out var height, out var renderTargetProjectionFlipped);
			if (!flag)
			{
				renderTargetProjectionFlipped = DepthOcclusionRenderFeature.IsProjectionFlipped(camera, universalResourceData);
				if (!s_orderErrorLogged && DepthOcclusionRenderFeature.IsActive)
				{
					s_orderErrorLogged = true;
					Debug.LogError("[GATRenderFeature] DepthOcclusionRenderFeature must be ordered BEFORE GATRenderFeature in the URP Renderer feature list.");
				}
			}
			PassData passData;
			using IUnsafeRenderGraphBuilder unsafeRenderGraphBuilder = renderGraph.AddUnsafePass<PassData>("GAT Instances", out passData, "C:\\Users\\Master-Donut\\Project Family\\Assets\\Scripts\\GAT\\GATRenderFeature.cs", 72);
			passData.gat = activeInstance;
			passData.camera = camera;
			passData.colorTarget = activeColorTexture;
			passData.depthAttachment = activeDepthTexture;
			passData.depthTexture = texture;
			passData.depthWidth = width;
			passData.depthHeight = height;
			passData.renderTargetProjectionFlipped = renderTargetProjectionFlipped;
			unsafeRenderGraphBuilder.UseTexture(in activeColorTexture, AccessFlags.ReadWrite);
			unsafeRenderGraphBuilder.UseTexture(in activeDepthTexture, AccessFlags.ReadWrite);
			if (flag)
			{
				unsafeRenderGraphBuilder.UseTexture(in texture);
			}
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
			if (!(data.gat == null) && data.gat.isActiveAndEnabled)
			{
				context.cmd.SetRenderTarget(data.colorTarget, data.depthAttachment);
				data.gat.RenderForCamera(context.cmd, data.camera, data.depthTexture, data.depthWidth, data.depthHeight, data.renderTargetProjectionFlipped);
			}
		}
	}
}
