using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;

namespace GAT
{
	public class FogRenderFeature : ScriptableRendererFeature
	{
		private class FogPass : ScriptableRenderPass
		{
			private class PassData
			{
				public Material material;

				public TextureHandle source;

				public TextureHandle depth;

				public TextureHandle foggedTarget;

				public int depthWidth;

				public int depthHeight;

				public Matrix4x4 invViewProj;

				public Vector3 cameraPosition;

				public Color fogColor;

				public float fogStart;

				public float fogEnd;

				public float fogHeight;
			}

			private const string PASS_NAME = "GAT Fog";

			private readonly Material m_material;

			private Color m_fogColor;

			private float m_fogStart;

			private float m_fogEnd;

			private float m_fogHeight;

			public FogPass(Material material)
			{
				m_material = material;
			}

			public void Setup(Color fogColor, float fogStart, float fogEnd, float fogHeight)
			{
				m_fogColor = fogColor;
				m_fogStart = fogStart;
				m_fogEnd = fogEnd;
				m_fogHeight = fogHeight;
			}

			public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
			{
				if (m_material == null)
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
				TextureHandle activeColorTexture = universalResourceData.activeColorTexture;
				TextureHandle activeDepthTexture = universalResourceData.activeDepthTexture;
				if (!activeColorTexture.IsValid() || !activeDepthTexture.IsValid())
				{
					return;
				}
				int width = universalCameraData.cameraTargetDescriptor.width;
				int height = universalCameraData.cameraTargetDescriptor.height;
				GraphicsFormat graphicsFormat = universalCameraData.cameraTargetDescriptor.graphicsFormat;
				if (graphicsFormat == GraphicsFormat.None)
				{
					graphicsFormat = GraphicsFormat.B10G11R11_UFloatPack32;
				}
				TextureHandle textureHandle = renderGraph.CreateTexture(new TextureDesc(width, height)
				{
					name = "_GAT_FoggedColor",
					colorFormat = graphicsFormat,
					filterMode = FilterMode.Bilinear,
					wrapMode = TextureWrapMode.Clamp,
					clearBuffer = false
				});
				Matrix4x4 viewMatrix = universalCameraData.GetViewMatrix();
				Matrix4x4 inverse = (GL.GetGPUProjectionMatrix(universalCameraData.GetProjectionMatrix(), renderIntoTexture: true) * viewMatrix).inverse;
				PassData passData;
				using (IRasterRenderGraphBuilder rasterRenderGraphBuilder = renderGraph.AddRasterRenderPass<PassData>("GAT Fog", out passData, "C:\\Users\\Master-Donut\\Project Family\\Assets\\Scripts\\GAT\\FogRenderFeature.cs", 105))
				{
					passData.material = m_material;
					passData.source = activeColorTexture;
					passData.depth = activeDepthTexture;
					passData.foggedTarget = textureHandle;
					passData.depthWidth = width;
					passData.depthHeight = height;
					passData.invViewProj = inverse;
					passData.cameraPosition = camera.transform.position;
					passData.fogColor = m_fogColor;
					passData.fogStart = m_fogStart;
					passData.fogEnd = m_fogEnd;
					passData.fogHeight = m_fogHeight;
					rasterRenderGraphBuilder.UseTexture(in activeColorTexture);
					rasterRenderGraphBuilder.UseTexture(in activeDepthTexture);
					rasterRenderGraphBuilder.SetRenderAttachment(textureHandle, 0);
					rasterRenderGraphBuilder.UseAllGlobalTextures(enable: true);
					rasterRenderGraphBuilder.AllowGlobalStateModification(value: true);
					rasterRenderGraphBuilder.AllowPassCulling(value: false);
					rasterRenderGraphBuilder.SetRenderFunc((PassData data, RasterGraphContext context) =>
					{
						ExecuteFog(data, context.cmd);
					});
				}
				RenderGraphUtils.BlitMaterialParameters blitParameters = new RenderGraphUtils.BlitMaterialParameters(textureHandle, activeColorTexture, m_material, 1);
				renderGraph.AddBlitPass(blitParameters, "GAT Fog Composite", "C:\\Users\\Master-Donut\\Project Family\\Assets\\Scripts\\GAT\\FogRenderFeature.cs", 131);
			}

			private static void ExecuteFog(PassData data, RasterCommandBuffer cmd)
			{
				cmd.SetGlobalTexture(Constants.sourceDepthTextureID, data.depth);
				cmd.SetGlobalVector(Constants.sourceDepthSizeID, new Vector4(data.depthWidth, data.depthHeight, 1f / (float)data.depthWidth, 1f / (float)data.depthHeight));
				cmd.SetGlobalMatrix(Constants.invViewProjID, data.invViewProj);
				cmd.SetGlobalVector(Constants.cameraPosWSID, data.cameraPosition);
				cmd.SetGlobalColor(Constants.fogColorID, data.fogColor);
				cmd.SetGlobalFloat(Constants.fogStartID, data.fogStart);
				cmd.SetGlobalFloat(Constants.fogEndID, data.fogEnd);
				cmd.SetGlobalFloat(Constants.fogHeightID, data.fogHeight);
				cmd.SetGlobalFloat(Constants.storageYFlipID, SystemInfo.graphicsUVStartsAtTop ? 1f : 0f);
				Blitter.BlitTexture(cmd, data.source, new Vector4(1f, 1f, 0f, 0f), data.material, 0);
			}
		}

		public RenderPassEvent renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing;

		public Shader fogShader;

		private FogPass m_pass;

		private Material m_material;

		public override void Create()
		{
			CoreUtils.Destroy(m_material);
			Shader shader = ((fogShader != null) ? fogShader : Shader.Find("Hidden/GAT/FogApply"));
			m_material = ((shader != null) ? CoreUtils.CreateEngineMaterial(shader) : null);
			m_pass = new FogPass(m_material);
		}

		public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
		{
			if (!(m_material == null) && !(SkyManager.fogColor.a <= 0f) && !(SkyManager.fogEnd <= SkyManager.fogStart))
			{
				m_pass.renderPassEvent = renderPassEvent;
				m_pass.Setup(SkyManager.fogColor, SkyManager.fogStart, SkyManager.fogEnd, SkyManager.fogHeight);
				m_pass.ConfigureInput(ScriptableRenderPassInput.Depth);
				renderer.EnqueuePass(m_pass);
			}
		}

		protected override void Dispose(bool disposing)
		{
			CoreUtils.Destroy(m_material);
		}
	}
}
