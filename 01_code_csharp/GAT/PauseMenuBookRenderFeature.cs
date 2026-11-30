using System;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace GAT
{
	public sealed class PauseMenuBookRenderFeature : ScriptableRendererFeature
	{
		[Serializable]
		public sealed class Settings
		{
			public RenderPassEvent renderPassEvent = RenderPassEvent.AfterRendering;
		}

		public Settings settings = new Settings();

		private PauseMenuBookRenderPass _pass;

		public override void Create()
		{
			_pass = new PauseMenuBookRenderPass(settings.renderPassEvent);
		}

		public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
		{
			PauseMenuBook activeInstance = PauseMenuBook.ActiveInstance;
			Camera main = Camera.main;
			if (!(activeInstance == null) && activeInstance.isActiveAndEnabled && !(main == null) && !(renderingData.cameraData.camera != main) && !(activeInstance.BookSkinnedMeshRenderer == null))
			{
				_pass.renderPassEvent = settings.renderPassEvent;
				_pass.ConfigureInput(ScriptableRenderPassInput.Depth);
				renderer.EnqueuePass(_pass);
			}
		}

		protected override void Dispose(bool disposing)
		{
			_pass = null;
		}
	}
}
