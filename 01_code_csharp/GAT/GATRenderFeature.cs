using System;
using UnityEngine.Rendering.Universal;

namespace GAT
{
	public class GATRenderFeature : ScriptableRendererFeature
	{
		[Serializable]
		public class Settings
		{
			public RenderPassEvent renderPassEvent = RenderPassEvent.AfterRenderingOpaques;
		}

		public Settings settings = new Settings();

		private GATPass pass;

		public override void Create()
		{
			pass = new GATPass(settings);
		}

		public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
		{
			GAT activeInstance = GAT.ActiveInstance;
			if (!(activeInstance == null) && activeInstance.isActiveAndEnabled && activeInstance.instanceCount > 0)
			{
				pass.renderPassEvent = settings.renderPassEvent;
				pass.ConfigureInput(ScriptableRenderPassInput.Depth);
				renderer.EnqueuePass(pass);
			}
		}
	}
}
