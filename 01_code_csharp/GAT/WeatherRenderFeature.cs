using System;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace GAT
{
	public sealed class WeatherRenderFeature : ScriptableRendererFeature
	{
		[Serializable]
		public sealed class Settings
		{
			public RenderPassEvent renderPassEvent = RenderPassEvent.AfterRenderingSkybox;
		}

		public Settings settings = new Settings();

		private WeatherRenderPass pass;

		public override void Create()
		{
			pass = new WeatherRenderPass(settings);
		}

		public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
		{
			WeatherManager weatherManager = World.weatherManager;
			Camera camera = renderingData.cameraData.camera;
			if (!(weatherManager == null) && weatherManager.isActiveAndEnabled && weatherManager.IsRaining && !(camera == null) && camera.cameraType != CameraType.Preview && camera.cameraType != CameraType.Reflection)
			{
				pass.renderPassEvent = settings.renderPassEvent;
				pass.Setup(weatherManager, camera);
				renderer.EnqueuePass(pass);
			}
		}
	}
}
