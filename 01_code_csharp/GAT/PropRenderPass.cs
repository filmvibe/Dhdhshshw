using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace GAT
{
	internal class PropRenderPass : ScriptableRenderPass
	{
		private class PassData
		{
			public PropChunkManager system;

			public Camera camera;

			public TextureHandle colorTarget;

			public TextureHandle depthAttachment;

			public TextureHandle propLedgerTexture;

			public TextureHandle depthTexture;

			public TextureHandle heightfieldTexture;

			public int depthWidth;

			public int depthHeight;

			public bool renderTargetProjectionFlipped;
		}

		private const string PASS_NAME = "GAT Explicit Props";

		private static bool s_orderErrorLogged;

		public PropRenderPass(PropRenderFeature.Settings settings)
		{
			base.renderPassEvent = settings.renderPassEvent;
		}

		public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
		{
			PropChunkManager propChunkManager = World.propChunkManager;
			if (World.isShuttingDown || propChunkManager == null || !propChunkManager.isActiveAndEnabled)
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
			RTHandle propLedgerRenderHandle = propChunkManager.PropLedgerRenderHandle;
			if (propLedgerRenderHandle == null)
			{
				return;
			}
			TextureHandle propLedgerTexture = renderGraph.ImportTexture(propLedgerRenderHandle);
			RTHandle heightfieldRenderHandle = propChunkManager.HeightfieldRenderHandle;
			TextureHandle heightfieldTexture = ((heightfieldRenderHandle != null) ? renderGraph.ImportTexture(heightfieldRenderHandle) : TextureHandle.nullHandle);
			bool flag = DepthOcclusionRenderFeature.TryGetOcclusionDepth(camera, out var texture, out var width, out var height, out var renderTargetProjectionFlipped);
			if (!flag)
			{
				renderTargetProjectionFlipped = DepthOcclusionRenderFeature.IsProjectionFlipped(camera, universalResourceData);
				if (!s_orderErrorLogged && DepthOcclusionRenderFeature.IsActive)
				{
					s_orderErrorLogged = true;
					Debug.LogError("[PropRenderFeature] DepthOcclusionRenderFeature must be ordered BEFORE PropRenderFeature in the URP Renderer feature list.");
				}
			}
			PassData passData;
			using IUnsafeRenderGraphBuilder unsafeRenderGraphBuilder = renderGraph.AddUnsafePass<PassData>("GAT Explicit Props", out passData, "C:\\Users\\Master-Donut\\Project Family\\Assets\\Scripts\\GAT\\PropRenderFeature.cs", 86);
			passData.system = propChunkManager;
			passData.camera = camera;
			passData.colorTarget = activeColorTexture;
			passData.depthAttachment = activeDepthTexture;
			passData.propLedgerTexture = propLedgerTexture;
			passData.depthTexture = texture;
			passData.heightfieldTexture = heightfieldTexture;
			passData.depthWidth = width;
			passData.depthHeight = height;
			passData.renderTargetProjectionFlipped = renderTargetProjectionFlipped;
			unsafeRenderGraphBuilder.UseTexture(in activeColorTexture, AccessFlags.ReadWrite);
			unsafeRenderGraphBuilder.UseTexture(in activeDepthTexture, AccessFlags.ReadWrite);
			unsafeRenderGraphBuilder.UseTexture(in propLedgerTexture);
			if (flag)
			{
				unsafeRenderGraphBuilder.UseTexture(in texture);
			}
			if (heightfieldTexture.IsValid())
			{
				unsafeRenderGraphBuilder.UseTexture(in heightfieldTexture);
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
			if (!(data.system == null) && data.system.isActiveAndEnabled)
			{
				context.cmd.SetRenderTarget(data.colorTarget, data.depthAttachment);
				data.system.RenderForCamera(context.cmd, data.camera, data.propLedgerTexture, data.depthTexture, data.heightfieldTexture, data.depthWidth, data.depthHeight, data.renderTargetProjectionFlipped);
			}
		}
	}
}
