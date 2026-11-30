using System;
using UnityEngine.Rendering.Universal;

namespace GAT
{
	public class HeightfieldMeshesRenderFeature : ScriptableRendererFeature
	{
		[Serializable]
		public class Settings
		{
			public RenderPassEvent renderPassEvent = RenderPassEvent.AfterRenderingOpaques;
		}

		public Settings settings = new Settings();

		private HeightfieldMeshesPass pass;

		public override void Create()
		{
			pass = new HeightfieldMeshesPass(settings);
		}

		public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
		{
			HeightfieldMeshes heightfieldMeshes = World.heightfieldMeshes;
			if (!(heightfieldMeshes == null) && heightfieldMeshes.isActiveAndEnabled)
			{
				pass.renderPassEvent = settings.renderPassEvent;
				pass.ConfigureInput(ScriptableRenderPassInput.Depth);
				renderer.EnqueuePass(pass);
			}
		}
	}
}
