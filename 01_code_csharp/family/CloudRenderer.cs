using System;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace family
{
	public sealed class CloudRenderer : ScriptableRendererFeature
	{
		[Serializable]
		public sealed class Settings
		{
			public RenderPassEvent renderPassEvent = RenderPassEvent.AfterRenderingSkybox;
		}

		public Settings settings = new Settings();

		private CloudRenderPass pass;

		public override void Create()
		{
			pass = new CloudRenderPass(settings);
		}

		public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
		{
			CloudManager activeInstance = CloudManager.ActiveInstance;
			Camera camera = renderingData.cameraData.camera;
			if (!(activeInstance == null) && activeInstance.isActiveAndEnabled && !(camera == null) && camera.cameraType != CameraType.Preview && camera.cameraType != CameraType.Reflection)
			{
				pass.renderPassEvent = settings.renderPassEvent;
				pass.Setup(activeInstance, camera);
				renderer.EnqueuePass(pass);
			}
		}
	}
}
