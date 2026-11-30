using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace GAT
{
	public class OutlineFeature : ScriptableRendererFeature
	{
		[Serializable]
		public class Settings
		{
			[Min(0.5f)]
			public float outlineWidth = 2f;

			public RenderPassEvent renderPassEvent = RenderPassEvent.AfterRenderingOpaques;
		}

		public Settings settings = new Settings();

		private OutlinePass _pass;

		private Material _material;

		public override void Create()
		{
			_material = CoreUtils.CreateEngineMaterial("Hidden/GAT/Outline");
			_pass = new OutlinePass(_material, settings);
		}

		public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
		{
			if (!(OutlineManager.Instance == null) && OutlineManager.Instance.Count != 0)
			{
				_pass.renderPassEvent = settings.renderPassEvent;
				_pass.UpdateSettings(settings);
				_pass.ConfigureInput(ScriptableRenderPassInput.Depth);
				renderer.EnqueuePass(_pass);
			}
		}

		protected override void Dispose(bool disposing)
		{
			CoreUtils.Destroy(_material);
		}
	}
}
