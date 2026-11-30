using System;
using UnityEngine.Rendering.Universal;

namespace GAT
{
	public class PropRenderFeature : ScriptableRendererFeature
	{
		[Serializable]
		public class Settings
		{
			public RenderPassEvent renderPassEvent = RenderPassEvent.AfterRenderingOpaques;
		}

		public Settings settings = new Settings();

		private PropRenderPass pass;

		public override void Create()
		{
			pass = new PropRenderPass(settings);
		}

		public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
		{
			PropChunkManager propChunkManager = World.propChunkManager;
			if (!(propChunkManager == null) && propChunkManager.isActiveAndEnabled)
			{
				pass.renderPassEvent = settings.renderPassEvent;
				pass.ConfigureInput(ScriptableRenderPassInput.Depth);
				renderer.EnqueuePass(pass);
			}
		}
	}
}
