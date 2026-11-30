using System;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace GAT
{
	public class GATScreenIconsRenderFeature : ScriptableRendererFeature
	{
		[Serializable]
		public class Settings
		{
			[Header("Render Pass")]
			public RenderPassEvent renderPassEvent = RenderPassEvent.AfterRenderingPostProcessing;

			[Header("Resources")]
			public Mesh quadMesh;

			public Material material;

			[Header("Placement")]
			public Vector3 worldSpaceOffset = Vector3.zero;

			public float screenEdgeOffset = 16f;
		}

		public Settings settings = new Settings();

		private static bool s_iconsVisible = true;

		private GATScreenIconsPass pass;

		public static bool IconsVisible => s_iconsVisible;

		public static void ToggleVisibility()
		{
			s_iconsVisible = !s_iconsVisible;
		}

		public override void Create()
		{
			pass = new GATScreenIconsPass(settings);
		}

		public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
		{
			GAT activeInstance = GAT.ActiveInstance;
			if (s_iconsVisible && !(activeInstance == null) && activeInstance.isActiveAndEnabled && activeInstance.instanceCount > 0 && !(settings.quadMesh == null) && !(settings.material == null))
			{
				pass.renderPassEvent = settings.renderPassEvent;
				renderer.EnqueuePass(pass);
			}
		}
	}
}
