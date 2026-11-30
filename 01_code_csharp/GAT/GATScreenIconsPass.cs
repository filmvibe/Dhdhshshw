using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace GAT
{
	internal class GATScreenIconsPass : ScriptableRenderPass
	{
		private class PassData
		{
			public GAT gat;

			public Mesh quadMesh;

			public Material material;

			public MaterialPropertyBlock materialProperties;

			public int instanceCount;

			public TextureHandle colorTarget;

			public TextureHandle depthAttachment;
		}

		private const string PASS_NAME = "GAT Screen Icons";

		private readonly GATScreenIconsRenderFeature.Settings settings;

		public GATScreenIconsPass(GATScreenIconsRenderFeature.Settings settings)
		{
			this.settings = settings;
			base.renderPassEvent = settings.renderPassEvent;
		}

		public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
		{
			GAT activeInstance = GAT.ActiveInstance;
			if (World.isShuttingDown || !GATScreenIconsRenderFeature.IconsVisible || activeInstance == null || !activeInstance.isActiveAndEnabled || activeInstance.instanceCount <= 0)
			{
				return;
			}
			UniversalResourceData universalResourceData = frameData.Get<UniversalResourceData>();
			if (frameData.Get<UniversalCameraData>().camera == null || settings.quadMesh == null || settings.material == null)
			{
				return;
			}
			TextureHandle activeColorTexture = universalResourceData.activeColorTexture;
			TextureHandle activeDepthTexture = universalResourceData.activeDepthTexture;
			if (!activeColorTexture.IsValid() || !activeDepthTexture.IsValid())
			{
				return;
			}
			ComputeBuffer instanceMatricesBuffer = activeInstance.GetInstanceMatricesBuffer();
			ComputeBuffer instanceInfoBuffer = activeInstance.GetInstanceInfoBuffer();
			if (instanceMatricesBuffer == null || instanceInfoBuffer == null)
			{
				return;
			}
			Template template = World.commandService?.CommandTemplate;
			int templateIndex = activeInstance.GetTemplateIndex(template);
			IReadOnlyList<GATTemplateEntry> templateEntries = activeInstance.GetTemplateEntries();
			if (templateIndex < 0 || templateIndex >= templateEntries.Count)
			{
				return;
			}
			GATTemplateEntry gATTemplateEntry = templateEntries[templateIndex];
			if (gATTemplateEntry == null || gATTemplateEntry.count <= 0)
			{
				return;
			}
			MaterialPropertyBlock materialPropertyBlock = new MaterialPropertyBlock();
			materialPropertyBlock.SetBuffer(Constants.gatInstanceMatricesID, instanceMatricesBuffer);
			materialPropertyBlock.SetBuffer(Constants.gatInstanceInfoID, instanceInfoBuffer);
			materialPropertyBlock.SetInt(Constants.instanceOffsetID, gATTemplateEntry.startIndex);
			materialPropertyBlock.SetVector(Constants.worldSpaceOffsetID, settings.worldSpaceOffset);
			materialPropertyBlock.SetFloat(Constants.screenEdgeOffsetID, settings.screenEdgeOffset);
			materialPropertyBlock.SetInt(Constants.factionIndexID, 4);
			PassData passData;
			using IUnsafeRenderGraphBuilder unsafeRenderGraphBuilder = renderGraph.AddUnsafePass<PassData>("GAT Screen Icons", out passData, "C:\\Users\\Master-Donut\\Project Family\\Assets\\Scripts\\GAT\\GATScreenIconsRenderFeature.cs", 116);
			passData.gat = activeInstance;
			passData.quadMesh = settings.quadMesh;
			passData.material = settings.material;
			passData.materialProperties = materialPropertyBlock;
			passData.instanceCount = gATTemplateEntry.count;
			passData.colorTarget = activeColorTexture;
			passData.depthAttachment = activeDepthTexture;
			unsafeRenderGraphBuilder.UseTexture(in activeColorTexture, AccessFlags.ReadWrite);
			unsafeRenderGraphBuilder.UseTexture(in activeDepthTexture, AccessFlags.ReadWrite);
			unsafeRenderGraphBuilder.AllowPassCulling(value: false);
			unsafeRenderGraphBuilder.SetRenderFunc((PassData data, UnsafeGraphContext context) =>
			{
				ExecutePass(data, context);
			});
		}

		private static void ExecutePass(PassData data, UnsafeGraphContext context)
		{
			if (GATScreenIconsRenderFeature.IconsVisible && !(data.gat == null) && data.gat.isActiveAndEnabled && data.instanceCount > 0)
			{
				context.cmd.SetRenderTarget(data.colorTarget, data.depthAttachment);
				context.cmd.DrawMeshInstancedProcedural(data.quadMesh, 0, data.material, 0, data.instanceCount, data.materialProperties);
			}
		}
	}
}
