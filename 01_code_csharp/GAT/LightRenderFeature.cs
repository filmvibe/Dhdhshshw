using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;

namespace GAT
{
	public class LightRenderFeature : ScriptableRendererFeature
	{
		private class LightingPass : ScriptableRenderPass
		{
			private class PassData
			{
				public ComputeShader compute;

				public int kClearTiles;

				public int kBuildTileDepth;

				public int kCullLights;

				public int kApply;

				public ComputeBuffer lightsBuffer;

				public int lightCount;

				public float maxLightRadius;

				public BufferHandle tileCounts;

				public BufferHandle tileIndices;

				public int tilesX;

				public int tilesY;

				public int width;

				public int height;

				public int depthWidth;

				public int depthHeight;

				public TextureHandle depthTex;

				public TextureHandle lightingTex;

				public TextureHandle tileDepthBounds;

				public Matrix4x4 invViewProj;

				public Matrix4x4 viewProj;

				public Vector3 cameraPos;

				public Color ambient;

				public BlockManager blockManager;

				public ComputeBuffer blocksBuffer;

				public ComputeBuffer gridCounts;

				public ComputeBuffer gridIndices;

				public Heightfield heightfield;

				public LightManager lightManager;
			}

			private class UpscalePassData
			{
				public Material material;

				public TextureHandle lightingTex;

				public TextureHandle depthTex;

				public int lightingWidth;

				public int lightingHeight;

				public int depthWidth;

				public int depthHeight;
			}

			private class EditorPassData
			{
				public ComputeShader compute;

				public int kernel;

				public TextureHandle lightingTex;

				public int width;

				public int height;

				public Color ambient;
			}

			private const string PASS_NAME = "GAT Lighting";

			private ComputeShader m_compute;

			private Material m_applyMaterial;

			private float m_downsample;

			private bool m_upscaleResult;

			private Color m_ambient;

			private bool m_debugTiles;

			private int m_kClearTiles;

			private int m_kBuildTileDepth;

			private int m_kCullLights;

			private int m_kApply;

			private int m_kEditorApply;

			private int m_kDebug;

			public void Setup(ComputeShader cs, Material applyMat, float downsample, bool upscaleResult, Color ambient, bool debugTiles)
			{
				if (m_compute != cs)
				{
					m_compute = cs;
					m_kClearTiles = cs.FindKernel("ClearTiles");
					m_kBuildTileDepth = cs.FindKernel("BuildTileDepth");
					m_kCullLights = cs.FindKernel("CullLights");
					m_kApply = cs.FindKernel("ApplyLighting");
					m_kEditorApply = cs.FindKernel("ApplyEditorLighting");
					m_kDebug = cs.FindKernel("DebugTiles");
				}
				m_applyMaterial = applyMat;
				m_downsample = downsample;
				m_upscaleResult = upscaleResult;
				m_ambient = ambient;
				m_debugTiles = debugTiles;
			}

			public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
			{
				if ((Application.isPlaying && World.isShuttingDown) || m_compute == null)
				{
					return;
				}
				bool flag = !Application.isPlaying;
				LightManager instance = LightManager.Instance;
				if (!flag && instance == null)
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
				if (!activeColorTexture.IsValid() || (!flag && !activeDepthTexture.IsValid()))
				{
					return;
				}
				int width = universalCameraData.cameraTargetDescriptor.width;
				int height = universalCameraData.cameraTargetDescriptor.height;
				int num = Mathf.Max(1, Mathf.CeilToInt((float)width * m_downsample));
				int num2 = Mathf.Max(1, Mathf.CeilToInt((float)height * m_downsample));
				int num3 = Mathf.Max(1, (num + 16 - 1) / 16);
				int num4 = Mathf.Max(1, (num2 + 16 - 1) / 16);
				int num5 = num3 * num4;
				GraphicsFormatUsage usage = GraphicsFormatUsage.Sample | GraphicsFormatUsage.LoadStore;
				GraphicsFormat graphicsFormat = TextureFormatSupport.SelectFormat("LightRenderFeature", "lighting textures", GraphicsFormat.B10G11R11_UFloatPack32, GraphicsFormat.R16G16B16A16_SFloat, usage);
				if (graphicsFormat == GraphicsFormat.None)
				{
					return;
				}
				TextureDesc desc;
				if (flag)
				{
					desc = new TextureDesc(num, num2)
					{
						name = "_GAT_EditorLightingTex",
						colorFormat = graphicsFormat,
						enableRandomWrite = true,
						filterMode = FilterMode.Bilinear,
						wrapMode = TextureWrapMode.Clamp,
						clearBuffer = false
					};
					TextureHandle textureHandle = renderGraph.CreateTexture(in desc);
					EditorPassData passData;
					using (IUnsafeRenderGraphBuilder unsafeRenderGraphBuilder = renderGraph.AddUnsafePass<EditorPassData>("GAT Editor Lighting", out passData, "C:\\Users\\Master-Donut\\Project Family\\Assets\\Scripts\\GAT\\LightRenderFeature.cs", 163))
					{
						passData.compute = m_compute;
						passData.kernel = m_kEditorApply;
						passData.lightingTex = textureHandle;
						passData.width = num;
						passData.height = num2;
						passData.ambient = m_ambient;
						unsafeRenderGraphBuilder.UseTexture(in textureHandle, AccessFlags.Write);
						unsafeRenderGraphBuilder.AllowPassCulling(value: false);
						unsafeRenderGraphBuilder.SetRenderFunc((EditorPassData data, UnsafeGraphContext ctx) =>
						{
							ExecuteEditor(data, ctx);
						});
					}
					RenderGraphUtils.BlitMaterialParameters blitParameters = new RenderGraphUtils.BlitMaterialParameters(textureHandle, activeColorTexture, m_applyMaterial, 0);
					renderGraph.AddBlitPass(blitParameters, "GAT Editor Lighting Composite", "C:\\Users\\Master-Donut\\Project Family\\Assets\\Scripts\\GAT\\LightRenderFeature.cs", 179);
					return;
				}
				ComputeBuffer lightsBuffer = instance.LightsBuffer;
				if (lightsBuffer == null)
				{
					return;
				}
				BufferDesc desc2 = new BufferDesc(num5, 4, GraphicsBuffer.Target.Structured)
				{
					name = "_TileLightCounts"
				};
				BufferHandle tileCounts = renderGraph.CreateBuffer(in desc2);
				desc2 = new BufferDesc(num5 * 64, 4, GraphicsBuffer.Target.Structured)
				{
					name = "_TileLightIndices"
				};
				BufferHandle tileIndices = renderGraph.CreateBuffer(in desc2);
				GraphicsFormat graphicsFormat2 = TextureFormatSupport.SelectFormat("LightRenderFeature", "tile depth bounds", GraphicsFormat.R32G32_SFloat, GraphicsFormat.R16G16_SFloat, usage);
				if (graphicsFormat2 == GraphicsFormat.None)
				{
					return;
				}
				desc = new TextureDesc(num3, num4)
				{
					name = "_GAT_TileDepthBounds",
					colorFormat = graphicsFormat2,
					enableRandomWrite = true,
					filterMode = FilterMode.Point,
					wrapMode = TextureWrapMode.Clamp,
					clearBuffer = false
				};
				TextureHandle tileDepthBounds = renderGraph.CreateTexture(in desc);
				BlockManager blockManager = instance.BlockManager;
				desc = new TextureDesc(num, num2)
				{
					name = "_GAT_LightingTex",
					colorFormat = graphicsFormat,
					enableRandomWrite = true,
					filterMode = FilterMode.Bilinear,
					wrapMode = TextureWrapMode.Clamp,
					clearBuffer = false
				};
				TextureHandle textureHandle2 = renderGraph.CreateTexture(in desc);
				Matrix4x4 viewMatrix = universalCameraData.GetViewMatrix();
				Matrix4x4 viewProj = GL.GetGPUProjectionMatrix(universalCameraData.GetProjectionMatrix(), renderIntoTexture: true) * viewMatrix;
				Matrix4x4 inverse = viewProj.inverse;
				PassData passData2;
				using (IUnsafeRenderGraphBuilder unsafeRenderGraphBuilder2 = renderGraph.AddUnsafePass<PassData>("GAT Lighting", out passData2, "C:\\Users\\Master-Donut\\Project Family\\Assets\\Scripts\\GAT\\LightRenderFeature.cs", 230))
				{
					passData2.compute = m_compute;
					passData2.kClearTiles = m_kClearTiles;
					passData2.kBuildTileDepth = m_kBuildTileDepth;
					passData2.kCullLights = m_kCullLights;
					passData2.kApply = (m_debugTiles ? m_kDebug : m_kApply);
					passData2.lightsBuffer = lightsBuffer;
					passData2.lightCount = instance.LightCount;
					passData2.maxLightRadius = 7f;
					passData2.tileCounts = tileCounts;
					passData2.tileIndices = tileIndices;
					passData2.tilesX = num3;
					passData2.tilesY = num4;
					passData2.width = num;
					passData2.height = num2;
					passData2.depthWidth = width;
					passData2.depthHeight = height;
					passData2.depthTex = activeDepthTexture;
					passData2.lightingTex = textureHandle2;
					passData2.tileDepthBounds = tileDepthBounds;
					passData2.invViewProj = inverse;
					passData2.viewProj = viewProj;
					passData2.cameraPos = camera.transform.position;
					passData2.ambient = m_ambient;
					passData2.blockManager = blockManager;
					passData2.blocksBuffer = ((blockManager != null) ? blockManager.GpuAllBlocksBuffer : null);
					passData2.gridCounts = ((blockManager != null) ? blockManager.GpuGridCellCounts : null);
					passData2.gridIndices = ((blockManager != null) ? blockManager.GpuGridBlockIndices : null);
					passData2.heightfield = instance.Heightfield;
					passData2.lightManager = instance;
					unsafeRenderGraphBuilder2.UseBuffer(in tileCounts, AccessFlags.ReadWrite);
					unsafeRenderGraphBuilder2.UseBuffer(in tileIndices, AccessFlags.ReadWrite);
					unsafeRenderGraphBuilder2.UseTexture(in activeDepthTexture);
					unsafeRenderGraphBuilder2.UseTexture(in textureHandle2, AccessFlags.Write);
					unsafeRenderGraphBuilder2.UseTexture(in tileDepthBounds, AccessFlags.ReadWrite);
					unsafeRenderGraphBuilder2.AllowPassCulling(value: false);
					unsafeRenderGraphBuilder2.SetRenderFunc((PassData data, UnsafeGraphContext ctx) =>
					{
						Execute(data, ctx);
					});
				}
				TextureHandle source = textureHandle2;
				if (m_upscaleResult && !m_debugTiles && (num != width || num2 != height))
				{
					desc = new TextureDesc(width, height)
					{
						name = "_GAT_LightingUpscaledTex",
						colorFormat = graphicsFormat,
						filterMode = FilterMode.Bilinear,
						wrapMode = TextureWrapMode.Clamp,
						clearBuffer = false
					};
					TextureHandle textureHandle3 = renderGraph.CreateTexture(in desc);
					UpscalePassData passData3;
					using (IRasterRenderGraphBuilder rasterRenderGraphBuilder = renderGraph.AddRasterRenderPass<UpscalePassData>("GAT Lighting Depth-Aware Upscale", out passData3, "C:\\Users\\Master-Donut\\Project Family\\Assets\\Scripts\\GAT\\LightRenderFeature.cs", 287))
					{
						passData3.material = m_applyMaterial;
						passData3.lightingTex = textureHandle2;
						passData3.depthTex = activeDepthTexture;
						passData3.lightingWidth = num;
						passData3.lightingHeight = num2;
						passData3.depthWidth = width;
						passData3.depthHeight = height;
						rasterRenderGraphBuilder.UseTexture(in textureHandle2);
						rasterRenderGraphBuilder.UseTexture(in activeDepthTexture);
						rasterRenderGraphBuilder.SetRenderAttachment(textureHandle3, 0);
						rasterRenderGraphBuilder.UseAllGlobalTextures(enable: true);
						rasterRenderGraphBuilder.AllowGlobalStateModification(value: true);
						rasterRenderGraphBuilder.AllowPassCulling(value: false);
						rasterRenderGraphBuilder.SetRenderFunc((UpscalePassData data, RasterGraphContext ctx) =>
						{
							ExecuteUpscale(data, ctx.cmd);
						});
					}
					source = textureHandle3;
				}
				int shaderPass = (m_debugTiles ? 1 : 0);
				RenderGraphUtils.BlitMaterialParameters blitParameters2 = new RenderGraphUtils.BlitMaterialParameters(source, activeColorTexture, m_applyMaterial, shaderPass);
				renderGraph.AddBlitPass(blitParameters2, "GAT Lighting Composite", "C:\\Users\\Master-Donut\\Project Family\\Assets\\Scripts\\GAT\\LightRenderFeature.cs", 314);
			}

			private static void ExecuteUpscale(UpscalePassData d, RasterCommandBuffer cmd)
			{
				cmd.SetGlobalTexture(Constants.sourceDepthTextureID, d.depthTex);
				cmd.SetGlobalVector(Constants.sourceDepthSizeID, new Vector4(d.depthWidth, d.depthHeight, 1f / (float)d.depthWidth, 1f / (float)d.depthHeight));
				cmd.SetGlobalVector(Constants.lightingTexSizeID, new Vector4(d.lightingWidth, d.lightingHeight, 1f / (float)d.lightingWidth, 1f / (float)d.lightingHeight));
				Blitter.BlitTexture(cmd, d.lightingTex, new Vector4(1f, 1f, 0f, 0f), d.material, 2);
			}

			private static void Execute(PassData d, UnsafeGraphContext ctx)
			{
				UnsafeCommandBuffer cmd = ctx.cmd;
				ComputeShader compute = d.compute;
				int[] array = new int[3] { d.kClearTiles, d.kCullLights, d.kApply };
				foreach (int kernelIndex in array)
				{
					cmd.SetComputeBufferParam(compute, kernelIndex, Constants.tileLightCountsID, d.tileCounts);
					cmd.SetComputeBufferParam(compute, kernelIndex, Constants.tileLightIndicesID, d.tileIndices);
				}
				cmd.SetComputeIntParams(compute, Constants.tileCountID, d.tilesX, d.tilesY);
				cmd.SetComputeTextureParam(compute, d.kBuildTileDepth, Constants.sourceDepthTextureID, d.depthTex);
				cmd.SetComputeTextureParam(compute, d.kBuildTileDepth, Constants.tileDepthBoundsID, d.tileDepthBounds);
				cmd.SetComputeTextureParam(compute, d.kCullLights, Constants.tileDepthBoundsROID, d.tileDepthBounds);
				cmd.SetComputeBufferParam(compute, d.kCullLights, Constants._LightsBuffer, d.lightsBuffer);
				cmd.SetComputeBufferParam(compute, d.kApply, Constants._LightsBuffer, d.lightsBuffer);
				compute.SetInt(Constants._LightCount, d.lightCount);
				compute.SetFloat(Constants._MaxLightRadius, d.maxLightRadius);
				compute.SetMatrix(Constants.invViewProjID, d.invViewProj);
				compute.SetMatrix(Constants.viewProjID, d.viewProj);
				compute.SetVector(Constants.cameraPosWSID, d.cameraPos);
				compute.SetVector(Constants.outputSizeID, new Vector4(d.width, d.height, 1f / (float)d.width, 1f / (float)d.height));
				compute.SetVector(Constants.sourceDepthSizeID, new Vector4(d.depthWidth, d.depthHeight, 1f / (float)d.depthWidth, 1f / (float)d.depthHeight));
				compute.SetVector(Constants.ambientColorID, d.ambient);
				compute.SetFloat(Constants.storageYFlipID, SystemInfo.graphicsUVStartsAtTop ? 1f : 0f);
				if (d.heightfield != null)
				{
					d.heightfield.BindToComputeShader(compute, d.kApply);
				}
				if (d.blockManager != null && d.blocksBuffer != null && d.gridCounts != null && d.gridIndices != null)
				{
					cmd.SetComputeBufferParam(compute, d.kApply, Constants.allBlocksID, d.blocksBuffer);
					cmd.SetComputeBufferParam(compute, d.kApply, Constants.gridCellCountsID, d.gridCounts);
					cmd.SetComputeBufferParam(compute, d.kApply, Constants.gridBlockIndicesID, d.gridIndices);
					compute.SetFloat(Constants.cellSizeID, d.blockManager.GpuCellSize);
					compute.SetInt(Constants._BlockCount, d.blockManager.GpuBlockCount);
				}
				else
				{
					compute.SetInt(Constants._BlockCount, 0);
				}
				cmd.SetComputeTextureParam(compute, d.kApply, Constants.sourceDepthTextureID, d.depthTex);
				cmd.SetComputeTextureParam(compute, d.kApply, Constants.outputLightingID, d.lightingTex);
				int num = d.tilesX * d.tilesY;
				cmd.DispatchCompute(compute, d.kClearTiles, (num + 63) / 64, 1, 1);
				cmd.DispatchCompute(compute, d.kBuildTileDepth, d.tilesX, d.tilesY, 1);
				if (d.lightCount > 0)
				{
					cmd.DispatchCompute(compute, d.kCullLights, (d.lightCount + 63) / 64, 1, 1);
				}
				int threadGroupsX = (d.width + 7) / 8;
				int threadGroupsY = (d.height + 7) / 8;
				cmd.DispatchCompute(compute, d.kApply, threadGroupsX, threadGroupsY, 1);
			}

			private static void ExecuteEditor(EditorPassData d, UnsafeGraphContext ctx)
			{
				ComputeShader compute = d.compute;
				ctx.cmd.SetComputeTextureParam(compute, d.kernel, Constants.outputLightingID, d.lightingTex);
				compute.SetVector(Constants.outputSizeID, new Vector4(d.width, d.height, 1f / (float)d.width, 1f / (float)d.height));
				compute.SetVector(Constants.ambientColorID, d.ambient);
				ctx.cmd.DispatchCompute(compute, d.kernel, (d.width + 7) / 8, (d.height + 7) / 8, 1);
			}
		}

		public const int TILE_SIZE = 16;

		public const int MAX_LIGHTS_PER_TILE = 64;

		[Header("Render Pass")]
		public RenderPassEvent renderPassEvent = RenderPassEvent.AfterRenderingOpaques;

		[Header("Resources")]
		public ComputeShader lightingCompute;

		public Shader applyShader;

		[Header("Settings")]
		[Range(0.05f, 1f)]
		[SerializeField]
		private float downsample = 0.5f;

		[SerializeField]
		private bool upscaleResult;

		[Header("Debug")]
		public bool debugTiles;

		private LightingPass m_pass;

		private Material m_applyMaterial;

		public override void Create()
		{
			CoreUtils.Destroy(m_applyMaterial);
			Shader shader = ((applyShader != null) ? applyShader : Shader.Find("Hidden/GAT/LightingApply"));
			m_applyMaterial = ((shader != null) ? CoreUtils.CreateEngineMaterial(shader) : null);
			m_pass = new LightingPass();
		}

		public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
		{
			if (!(lightingCompute == null) && !(m_applyMaterial == null) && (!Application.isPlaying || !(LightManager.Instance == null)))
			{
				m_pass.renderPassEvent = renderPassEvent;
				m_pass.Setup(lightingCompute, m_applyMaterial, Mathf.Clamp(downsample, 0.05f, 1f), upscaleResult, SkyManager.ambientColor, debugTiles);
				m_pass.ConfigureInput(ScriptableRenderPassInput.Depth);
				renderer.EnqueuePass(m_pass);
			}
		}

		protected override void Dispose(bool disposing)
		{
			CoreUtils.Destroy(m_applyMaterial);
		}
	}
}
