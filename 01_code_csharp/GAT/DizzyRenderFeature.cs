using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;

namespace GAT
{
	public class DizzyRenderFeature : ScriptableRendererFeature
	{
		private sealed class DizzyPass : ScriptableRenderPass
		{
			private sealed class PassData
			{
				public Material material;

				public TextureHandle source;

				public TextureHandle target;

				public float strength;

				public float radius;

				public float speed;

				public float time;

				public float blinkTransition;
			}

			private const string PassName = "Dizzy";

			private readonly Material material;

			private float strength;

			private float radius;

			private float speed;

			private float time;

			private float blinkTransition;

			public DizzyPass(Material material)
			{
				this.material = material;
			}

			public void Setup(float strength, float radius, float speed, float time, float blinkTransition)
			{
				this.strength = strength;
				this.radius = radius;
				this.speed = speed;
				this.time = time;
				this.blinkTransition = blinkTransition;
			}

			public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
			{
				if (!effectEnabled || material == null)
				{
					return;
				}
				UniversalResourceData universalResourceData = frameData.Get<UniversalResourceData>();
				UniversalCameraData universalCameraData = frameData.Get<UniversalCameraData>();
				TextureHandle activeColorTexture = universalResourceData.activeColorTexture;
				if (!activeColorTexture.IsValid())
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
					name = "_GAT_DizzyColor",
					colorFormat = graphicsFormat,
					filterMode = FilterMode.Bilinear,
					wrapMode = TextureWrapMode.Clamp,
					clearBuffer = false
				});
				PassData passData;
				using (IRasterRenderGraphBuilder rasterRenderGraphBuilder = renderGraph.AddRasterRenderPass<PassData>("Dizzy", out passData, "C:\\Users\\Master-Donut\\Project Family\\Assets\\Scripts\\GAT\\DizzyRenderFeature.cs", 113))
				{
					passData.material = material;
					passData.source = activeColorTexture;
					passData.target = textureHandle;
					passData.strength = strength;
					passData.radius = radius;
					passData.speed = speed;
					passData.time = time;
					passData.blinkTransition = blinkTransition;
					rasterRenderGraphBuilder.UseTexture(in activeColorTexture);
					rasterRenderGraphBuilder.SetRenderAttachment(textureHandle, 0);
					rasterRenderGraphBuilder.UseAllGlobalTextures(enable: true);
					rasterRenderGraphBuilder.AllowGlobalStateModification(value: true);
					rasterRenderGraphBuilder.AllowPassCulling(value: false);
					rasterRenderGraphBuilder.SetRenderFunc((PassData data, RasterGraphContext context) =>
					{
						Execute(data, context.cmd);
					});
				}
				RenderGraphUtils.BlitMaterialParameters blitParameters = new RenderGraphUtils.BlitMaterialParameters(textureHandle, activeColorTexture, material, 1);
				renderGraph.AddBlitPass(blitParameters, "GAT Dizzy Composite", "C:\\Users\\Master-Donut\\Project Family\\Assets\\Scripts\\GAT\\DizzyRenderFeature.cs", 134);
			}

			private static void Execute(PassData data, RasterCommandBuffer cmd)
			{
				cmd.SetGlobalFloat(Constants.dizzyStrengthID, data.strength);
				cmd.SetGlobalFloat(Constants.dizzyRadiusID, data.radius);
				cmd.SetGlobalFloat(Constants.dizzySpeedID, data.speed);
				cmd.SetGlobalFloat(Constants.dizzyTimeID, data.time);
				cmd.SetGlobalFloat(Constants.dizzyBlinkTransitionID, data.blinkTransition);
				Blitter.BlitTexture(cmd, data.source, new Vector4(1f, 1f, 0f, 0f), data.material, 0);
			}
		}

		[SerializeField]
		private Shader dizzyShader;

		private DizzyPass pass;

		private Material material;

		private static bool effectEnabled;

		private static float strength;

		private static float radius;

		private static float speed;

		private static float time;

		private static float blinkTransition;

		public static void Enable(float effectStrength, float effectRadius, float effectSpeed, float effectTime, float effectBlinkTransition)
		{
			effectEnabled = true;
			strength = effectStrength;
			radius = effectRadius;
			speed = effectSpeed;
			time = effectTime;
			blinkTransition = effectBlinkTransition;
		}

		public static void Disable()
		{
			effectEnabled = false;
		}

		public override void Create()
		{
			CoreUtils.Destroy(material);
			Shader shader = ((dizzyShader != null) ? dizzyShader : Shader.Find("Hidden/GAT/DizzyApply"));
			material = ((shader != null) ? CoreUtils.CreateEngineMaterial(shader) : null);
			pass = new DizzyPass(material);
		}

		public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
		{
			if (effectEnabled && base.isActive && !(material == null) && renderingData.cameraData.cameraType == CameraType.Game)
			{
				pass.renderPassEvent = RenderPassEvent.AfterRenderingPostProcessing;
				pass.Setup(strength, radius, speed, time, blinkTransition);
				renderer.EnqueuePass(pass);
			}
		}

		protected override void Dispose(bool disposing)
		{
			CoreUtils.Destroy(material);
		}
	}
}
