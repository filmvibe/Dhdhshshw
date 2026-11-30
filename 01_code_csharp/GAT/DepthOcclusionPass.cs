using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace GAT
{
	internal class DepthOcclusionPass : ScriptableRenderPass
	{
		private class PassData
		{
			public Camera camera;

			public TextureHandle colorTarget;

			public TextureHandle depthAttachment;

			public TextureHandle depthTexture;

			public int depthWidth;

			public int depthHeight;

			public ComputeShader depthOcclusionCompute;

			public int depthKernel;

			public float emptyDepthValue;

			public Material debugDepthMaterial;

			public float debugDepthMax;
		}

		private const string PASS_NAME = "GAT Depth Occlusion";

		private const string DEPTH_KERNEL = "DownsampleDilateDepth";

		private readonly DepthOcclusionRenderFeature.Settings settings;

		private readonly Material debugDepthMaterial;

		public DepthOcclusionPass(DepthOcclusionRenderFeature.Settings settings, Material debugDepthMaterial)
		{
			this.settings = settings;
			this.debugDepthMaterial = debugDepthMaterial;
			base.renderPassEvent = settings.renderPassEvent;
		}

		public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
		{
			if (World.isShuttingDown || settings.depthOcclusionCompute == null)
			{
				return;
			}
			UniversalResourceData universalResourceData = frameData.Get<UniversalResourceData>();
			UniversalCameraData universalCameraData = frameData.Get<UniversalCameraData>();
			Camera camera = universalCameraData.camera;
			if (camera == null)
			{
				return;
			}
			RenderTextureDescriptor cameraTargetDescriptor = universalCameraData.cameraTargetDescriptor;
			TextureHandle activeColorTexture = universalResourceData.activeColorTexture;
			TextureHandle activeDepthTexture = universalResourceData.activeDepthTexture;
			if (!activeDepthTexture.IsValid())
			{
				return;
			}
			float num = Mathf.Clamp(settings.depthDownscalePercent, 1f, 100f) * 0.01f;
			int num2 = Mathf.Max(1, Mathf.CeilToInt((float)cameraTargetDescriptor.width * num));
			int num3 = Mathf.Max(1, Mathf.CeilToInt((float)cameraTargetDescriptor.height * num));
			bool renderTargetProjectionFlipped = DepthOcclusionRenderFeature.IsProjectionFlipped(camera, universalResourceData);
			GraphicsFormat graphicsFormat = TextureFormatSupport.SelectFormat("DepthOcclusionRenderFeature", "occlusion depth texture", GraphicsFormat.R32_SFloat, GraphicsFormat.R16_SFloat, GraphicsFormatUsage.Sample | GraphicsFormatUsage.LoadStore);
			if (graphicsFormat == GraphicsFormat.None)
			{
				return;
			}
			TextureHandle textureHandle = renderGraph.CreateTexture(new TextureDesc(num2, num3)
			{
				name = "_GAT_DepthOcclusionTexture",
				colorFormat = graphicsFormat,
				enableRandomWrite = true,
				filterMode = FilterMode.Bilinear,
				wrapMode = TextureWrapMode.Clamp,
				clearBuffer = false
			});
			DepthOcclusionRenderFeature.SetCurrent(camera, textureHandle, num2, num3, renderTargetProjectionFlipped);
			PassData passData;
			using IUnsafeRenderGraphBuilder unsafeRenderGraphBuilder = renderGraph.AddUnsafePass<PassData>("GAT Depth Occlusion", out passData, "C:\\Users\\Master-Donut\\Project Family\\Assets\\Scripts\\GAT\\DepthOcclusionRenderFeature.cs", 159);
			passData.camera = camera;
			passData.colorTarget = activeColorTexture;
			passData.depthAttachment = activeDepthTexture;
			passData.depthTexture = textureHandle;
			passData.depthWidth = num2;
			passData.depthHeight = num3;
			passData.depthOcclusionCompute = settings.depthOcclusionCompute;
			passData.depthKernel = settings.depthOcclusionCompute.FindKernel("DownsampleDilateDepth");
			passData.emptyDepthValue = camera.farClipPlane;
			passData.debugDepthMaterial = (settings.debugDepth ? debugDepthMaterial : null);
			passData.debugDepthMax = Mathf.Max(camera.farClipPlane, 0.0001f);
			unsafeRenderGraphBuilder.UseTexture(in activeDepthTexture, AccessFlags.ReadWrite);
			unsafeRenderGraphBuilder.UseTexture(in textureHandle, AccessFlags.ReadWrite);
			if (settings.debugDepth && activeColorTexture.IsValid())
			{
				unsafeRenderGraphBuilder.UseTexture(in activeColorTexture, AccessFlags.ReadWrite);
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
			BuildOcclusionDepth(data, context.cmd);
			if (data.debugDepthMaterial != null && data.colorTarget.IsValid())
			{
				context.cmd.SetRenderTarget(data.colorTarget, data.depthAttachment);
				DrawDebugDepth(data, context.cmd);
			}
		}

		private static void BuildOcclusionDepth(PassData data, UnsafeCommandBuffer cmd)
		{
			ComputeShader depthOcclusionCompute = data.depthOcclusionCompute;
			int depthKernel = data.depthKernel;
			cmd.SetComputeTextureParam(depthOcclusionCompute, depthKernel, Constants.sourceDepthTextureID, data.depthAttachment);
			cmd.SetComputeTextureParam(depthOcclusionCompute, depthKernel, Constants.dilatedDepthTextureID, data.depthTexture);
			cmd.SetComputeVectorParam(depthOcclusionCompute, Constants.dilatedDepthSizeID, new Vector4(data.depthWidth, data.depthHeight, (data.depthWidth > 0) ? (1f / (float)data.depthWidth) : 0f, (data.depthHeight > 0) ? (1f / (float)data.depthHeight) : 0f));
			cmd.SetComputeFloatParam(depthOcclusionCompute, Constants.emptyDepthValueID, data.emptyDepthValue);
			cmd.DispatchCompute(depthOcclusionCompute, depthKernel, Mathf.CeilToInt((float)data.depthWidth / 8f), Mathf.CeilToInt((float)data.depthHeight / 8f), 1);
		}

		private static void DrawDebugDepth(PassData data, UnsafeCommandBuffer cmd)
		{
			data.debugDepthMaterial.SetFloat(Constants.debugDepthMaxID, data.debugDepthMax);
			RTHandle source = data.depthTexture;
			Blitter.BlitTexture(cmd, source, new Vector4(1f, 1f, 0f, 0f), data.debugDepthMaterial, 0);
		}
	}
}
