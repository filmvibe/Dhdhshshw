using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace GAT
{
	public class DepthOcclusionRenderFeature : ScriptableRendererFeature
	{
		[Serializable]
		public class Settings
		{
			public RenderPassEvent renderPassEvent = RenderPassEvent.AfterRenderingOpaques;

			[Header("Depth Occlusion")]
			public ComputeShader depthOcclusionCompute;

			[Range(1f, 100f)]
			public float depthDownscalePercent = 2f;

			public bool debugDepth;

			public Shader debugDepthShader;
		}

		private struct SharedDepthData
		{
			public int frame;

			public Camera camera;

			public TextureHandle texture;

			public int width;

			public int height;

			public bool renderTargetProjectionFlipped;
		}

		public Settings settings = new Settings();

		private static SharedDepthData sharedDepth;

		private static DepthOcclusionRenderFeature s_activeInstance;

		private DepthOcclusionPass pass;

		private Material debugDepthMaterial;

		internal static bool IsActive
		{
			get
			{
				if (s_activeInstance != null && s_activeInstance.isActive)
				{
					return s_activeInstance.settings.depthOcclusionCompute != null;
				}
				return false;
			}
		}

		public static bool TryGetOcclusionDepth(Camera camera, out TextureHandle texture, out int width, out int height, out bool renderTargetProjectionFlipped)
		{
			bool flag = sharedDepth.frame == Time.frameCount && sharedDepth.camera == camera && sharedDepth.texture.IsValid();
			texture = (flag ? sharedDepth.texture : default(TextureHandle));
			width = (flag ? sharedDepth.width : 0);
			height = (flag ? sharedDepth.height : 0);
			renderTargetProjectionFlipped = flag && sharedDepth.renderTargetProjectionFlipped;
			return flag;
		}

		internal static bool IsProjectionFlipped(Camera camera, UniversalResourceData resourceData)
		{
			if (!SystemInfo.graphicsUVStartsAtTop)
			{
				return false;
			}
			if (camera.cameraType == CameraType.SceneView || camera.cameraType == CameraType.Preview)
			{
				return true;
			}
			if (!(camera.targetTexture != null))
			{
				return !resourceData.isActiveTargetBackBuffer;
			}
			return true;
		}

		internal static void SetCurrent(Camera camera, TextureHandle texture, int width, int height, bool renderTargetProjectionFlipped)
		{
			sharedDepth = new SharedDepthData
			{
				frame = Time.frameCount,
				camera = camera,
				texture = texture,
				width = width,
				height = height,
				renderTargetProjectionFlipped = renderTargetProjectionFlipped
			};
		}

		public override void Create()
		{
			CoreUtils.Destroy(debugDepthMaterial);
			Shader shader = ((settings.debugDepthShader != null) ? settings.debugDepthShader : Shader.Find("Hidden/GAT/HeightfieldMeshesDepthDebug"));
			debugDepthMaterial = ((shader != null) ? CoreUtils.CreateEngineMaterial(shader) : null);
			pass = new DepthOcclusionPass(settings, debugDepthMaterial);
		}

		public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
		{
			if (!(settings.depthOcclusionCompute == null))
			{
				pass.renderPassEvent = settings.renderPassEvent;
				pass.ConfigureInput(ScriptableRenderPassInput.Depth);
				renderer.EnqueuePass(pass);
			}
		}

		private void OnEnable()
		{
			s_activeInstance = this;
		}

		private void OnDisable()
		{
			if (s_activeInstance == this)
			{
				s_activeInstance = null;
			}
		}

		protected override void Dispose(bool disposing)
		{
			CoreUtils.Destroy(debugDepthMaterial);
		}
	}
}
