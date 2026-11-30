using System;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace GAT
{
	public class WaterRenderFeature : ScriptableRendererFeature
	{
		[Serializable]
		public class Settings
		{
			public RenderPassEvent waterRenderPassEvent = RenderPassEvent.BeforeRenderingTransparents;

			public RenderPassEvent renderPassEvent = RenderPassEvent.AfterRenderingTransparents;
		}

		public Settings settings = new Settings();

		private WaterPass waterPass;

		private WaterSplashPass splashPass;

		public override void Create()
		{
			waterPass = new WaterPass(settings);
			splashPass = new WaterSplashPass(settings);
		}

		public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
		{
			WaterManager waterManager = World.waterManager;
			Camera camera = renderingData.cameraData.camera;
			if (!(waterManager == null) && waterManager.isActiveAndEnabled && !(camera == null))
			{
				if (waterManager.CanRenderWater(camera))
				{
					waterPass.renderPassEvent = settings.waterRenderPassEvent;
					waterPass.ConfigureInput(ScriptableRenderPassInput.Depth);
					waterPass.Setup(waterManager, camera);
					renderer.EnqueuePass(waterPass);
				}
				if (waterManager.HasVisibleSplashInstances(camera))
				{
					splashPass.renderPassEvent = settings.renderPassEvent;
					splashPass.ConfigureInput(ScriptableRenderPassInput.Depth);
					splashPass.Setup(waterManager, camera);
					renderer.EnqueuePass(splashPass);
				}
			}
		}
	}
}
