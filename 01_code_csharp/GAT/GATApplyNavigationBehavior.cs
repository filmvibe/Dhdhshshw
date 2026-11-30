using System;
using UnityEngine;

namespace GAT
{
	public class GATApplyNavigationBehavior : MonoBehaviour
	{
		[SerializeField]
		private ComputeShader navigationComputeShader;

		[Header("Flow Field")]
		[Range(0f, 1f)]
		[SerializeField]
		private float flowFieldLerping = 0.03f;

		[Range(0f, 1f)]
		[SerializeField]
		private float flowFieldAlignment = 0.05f;

		[SerializeField]
		private float randomLookStraggleInterval = 0.5f;

		[Range(1f, 60f)]
		[SerializeField]
		private float sampleFlowFieldFrequency = 20f;

		private int applyNavigationKernel = -1;

		private int sampleFlowFieldKernel = -1;

		private float nextSampleFlowFieldTime;

		public static event Action<GAT> onPostSampleFlowFields;

		private void Awake()
		{
			if (navigationComputeShader != null)
			{
				applyNavigationKernel = navigationComputeShader.FindKernel("ApplyNavigation");
				sampleFlowFieldKernel = navigationComputeShader.FindKernel("SampleFlowField");
			}
		}

		public void ApplyNavigation(GAT gat)
		{
			if (gat.instanceCount == 0 || !base.isActiveAndEnabled || navigationComputeShader == null || applyNavigationKernel < 0 || sampleFlowFieldKernel < 0)
			{
				return;
			}
			float frameLerp = ToolUtil.GetFrameLerp(flowFieldLerping);
			float frameLerp2 = ToolUtil.GetFrameLerp(flowFieldAlignment);
			navigationComputeShader.SetFloat(Constants.flowLerpingID, frameLerp);
			navigationComputeShader.SetFloat(Constants.flowAlignmentID, frameLerp2);
			navigationComputeShader.SetInt(Constants.instanceCountID, gat.instanceCount);
			navigationComputeShader.SetFloat(Constants.currentTimeID, Time.time);
			navigationComputeShader.SetVector(Constants.sampleJitterID, World.gat.sampleJitter);
			Vector2 vector = ((World.playerController != null) ? World.playerController.MovementDirectionXZ : Vector2.zero);
			navigationComputeShader.SetVector(Constants.possessedMovementDirectionXZID, new Vector4(vector.x, vector.y, 0f, 0f));
			float val = ((World.playerController != null) ? World.playerController.PossessedMovementSpeed : 0f);
			navigationComputeShader.SetFloat(Constants.possessedMovementSpeedID, val);
			navigationComputeShader.SetFloat(Constants.maxAirNavTimeID, GAT.maxAirNavTime);
			navigationComputeShader.SetFloat(Constants.maxGraceSteepTimeID, GAT.maxGraceSteepTime);
			navigationComputeShader.SetInt(Constants.randomLookStraggleIntervalID, (int)(Time.time / randomLookStraggleInterval));
			navigationComputeShader.SetInt(Constants.largeObjectPhysIndexID, gat.largeObjectPhysIndex);
			ComputeBuffer instanceMatricesBuffer = gat.GetInstanceMatricesBuffer();
			ComputeBuffer instanceVelocityBuffer = gat.GetInstanceVelocityBuffer();
			ComputeBuffer instanceInfoBuffer = gat.GetInstanceInfoBuffer();
			ComputeBuffer computeBuffer = ((World.gatAnimationManager != null) ? World.gatAnimationManager.GetSubAnimationInfosBuffer() : null);
			bool num = Time.time >= nextSampleFlowFieldTime;
			if (num)
			{
				nextSampleFlowFieldTime = Time.time + 1f / sampleFlowFieldFrequency;
			}
			if (num && World.navManager != null)
			{
				ComputeBuffer flowBucketCountsBuffer = World.navManager.GetFlowBucketCountsBuffer();
				ComputeBuffer flowKeysBuffer = World.navManager.GetFlowKeysBuffer();
				ComputeBuffer flowValuesBuffer = World.navManager.GetFlowValuesBuffer();
				ComputeBuffer gridCellCountsBuffer = gat.GetGridCellCountsBuffer();
				if (flowBucketCountsBuffer != null)
				{
					navigationComputeShader.SetBuffer(sampleFlowFieldKernel, Constants.flowBucketCountsID, flowBucketCountsBuffer);
					navigationComputeShader.SetBuffer(sampleFlowFieldKernel, Constants.flowKeysID, flowKeysBuffer);
					navigationComputeShader.SetBuffer(sampleFlowFieldKernel, Constants.flowValuesID, flowValuesBuffer);
				}
				if (gridCellCountsBuffer != null)
				{
					navigationComputeShader.SetBuffer(sampleFlowFieldKernel, Constants.gridCellCountsID, gridCellCountsBuffer);
				}
			}
			if (num)
			{
				navigationComputeShader.SetBuffer(sampleFlowFieldKernel, Constants.gatInstanceMatricesID, instanceMatricesBuffer);
				navigationComputeShader.SetBuffer(sampleFlowFieldKernel, Constants.gatInstanceVelocitiesID, instanceVelocityBuffer);
				navigationComputeShader.SetBuffer(sampleFlowFieldKernel, Constants.gatInstanceInfoID, instanceInfoBuffer);
				if (computeBuffer != null)
				{
					navigationComputeShader.SetBuffer(sampleFlowFieldKernel, Constants.gatSubAnimationInfosID, computeBuffer);
				}
			}
			navigationComputeShader.SetBuffer(applyNavigationKernel, Constants.gatInstanceMatricesID, instanceMatricesBuffer);
			navigationComputeShader.SetBuffer(applyNavigationKernel, Constants.gatInstanceVelocitiesID, instanceVelocityBuffer);
			navigationComputeShader.SetBuffer(applyNavigationKernel, Constants.gatInstanceInfoID, instanceInfoBuffer);
			navigationComputeShader.SetBuffer(applyNavigationKernel, Constants.gatLastTimeOnGroundID, gat.GetLastTimeOnGroundBuffer());
			if (computeBuffer != null)
			{
				navigationComputeShader.SetBuffer(applyNavigationKernel, Constants.gatSubAnimationInfosID, computeBuffer);
			}
			int threadGroupsX = Mathf.CeilToInt((float)gat.instanceCount / 256f);
			if (num)
			{
				navigationComputeShader.Dispatch(sampleFlowFieldKernel, threadGroupsX, 1, 1);
				onPostSampleFlowFields?.Invoke(gat);
			}
			navigationComputeShader.Dispatch(applyNavigationKernel, threadGroupsX, 1, 1);
		}
	}
}
