using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace GAT
{
	public class MalletTool : Tool
	{
		private const float BuildPartRemovalDuration = 0.6f;

		[Header("Construction Crosshair Animation")]
		[SerializeField]
		private float constructionAnimStartRot;

		[SerializeField]
		private float constructionAnimEndRot = -30f;

		[SerializeField]
		private float constructionAnimDuration = 0.2f;

		[SerializeField]
		private float constructionReleaseDuration = 0.4f;

		[Header("Build Part Removal")]
		[SerializeField]
		private AudioGroup removeBuildPartSound;

		private Coroutine _constructionCrosshairRoutine;

		private bool _isConstructionCrosshairAnimating;

		private bool _isBuildPartRemovalCharging;

		private float _buildPartRemovalHoldElapsed;

		private int _buildPartRemovalTemplateIndex = -1;

		private Vector3Int _buildPartRemovalGridPosition;

		private BuildPart.Rotation _buildPartRemovalRotation;

		public override ToolEnum toolEnum => ToolEnum.MALLET;

		private void LateUpdate()
		{
			if (!(PlayerController.hand == null))
			{
				UpdateBuildPartRemoval();
				UpdateMalletCrosshair();
			}
		}

		private void OnDisable()
		{
			ResetBuildPartRemoval();
			StopConstructionCrosshairAnimation();
			PlayerController.hand?.SetCrosshairAnchorSuppressed(suppressed: false);
			PlayerController.hand?.SetToolCrosshair(CrosshairStyle.MALLET, null);
			if (World.buildPartIcons != null)
			{
				World.buildPartIcons.DisplayConstructionRequirements(null);
			}
		}

		public override void UseToolPrimary(bool started)
		{
			HandService hand = PlayerController.hand;
			if (hand == null)
			{
				return;
			}
			if (started && TryConstructBuildPlan(hand, out var constructed))
			{
				if (constructed)
				{
					StartConstructionCrosshairAnimation(hand);
				}
			}
			else
			{
				hand.UseHandPrimary(started);
			}
		}

		public override void UseToolSecondary(bool started)
		{
			HandService hand = PlayerController.hand;
			if (!(hand == null))
			{
				int templateIndex;
				Vector3Int gridPosition;
				BuildPart.Rotation rotation;
				if (!started)
				{
					ResetBuildPartRemoval();
					hand.RefreshCrosshair();
				}
				else if (TryGetHoveredBuildPart(hand, out templateIndex, out gridPosition, out rotation))
				{
					StartBuildPartRemoval(hand, templateIndex, gridPosition, rotation);
				}
				else
				{
					hand.UseHandSecondary(started: true);
				}
			}
		}

		private void UpdateMalletCrosshair()
		{
			HandService hand = PlayerController.hand;
			if (hand == null)
			{
				return;
			}
			bool flag = TryGetBuildPlan(out var buildPlan);
			if (!flag)
			{
				World.buildPartIcons?.DisplayConstructionRequirements(null);
			}
			hand.SetCrosshairAnchorSuppressed(_isConstructionCrosshairAnimating | flag);
			if (flag)
			{
				hand.ResetCrosshairAnchor();
			}
			if (!_isConstructionCrosshairAnimating)
			{
				if (_isBuildPartRemovalCharging)
				{
					float t = Mathf.Clamp01(_buildPartRemovalHoldElapsed / 0.6f);
					hand.SetToolCrosshair(CrosshairStyle.MALLET, Mathf.Lerp(constructionAnimEndRot, constructionAnimStartRot, Tools.EaseOutQuad(t)));
				}
				else if (flag && IsConstructibleBuildPlan(buildPlan))
				{
					hand.SetToolCrosshair(CrosshairStyle.MALLET, 0f);
				}
				else
				{
					hand.SetToolCrosshair(CrosshairStyle.MALLET, null);
				}
			}
		}

		private bool TryConstructBuildPlan(HandService hand, out bool constructed)
		{
			constructed = false;
			if (!TryGetBuildPlan(out var buildPlan))
			{
				return false;
			}
			List<RigidTransform> list = new List<RigidTransform>();
			if (!World.buildPlanManager.TryGetConstructionMaterials(buildPlan, hand.CollectAllCarriedRigids(), list))
			{
				return true;
			}
			for (int i = 0; i < list.Count; i++)
			{
				hand.ReleaseCarriedRigid(list[i]);
			}
			constructed = World.buildPlanManager.TryConstructBuildPlan(buildPlan, list, hand.Camera.transform.position);
			return constructed;
		}

		private bool TryGetBuildPlan(out BuildPlanManager.BuildPlan buildPlan)
		{
			buildPlan = null;
			HandService hand = PlayerController.hand;
			Camera camera = hand?.Camera;
			if (hand != null && camera != null && World.buildPlanManager != null)
			{
				return World.buildPlanManager.GetBuildPlan(camera.transform.position, camera.transform.forward, hand.ReachDistance, out buildPlan);
			}
			return false;
		}

		private bool IsConstructibleBuildPlan(BuildPlanManager.BuildPlan buildPlan)
		{
			BuildPart buildPart = null;
			IReadOnlyList<BuildPart> readOnlyList = World.buildPartManager?.BuildPartTemplates;
			if (readOnlyList != null && buildPlan.templateIndex >= 0 && buildPlan.templateIndex < readOnlyList.Count)
			{
				buildPart = readOnlyList[buildPlan.templateIndex];
			}
			World.buildPartIcons?.DisplayConstructionRequirements(buildPart);
			if (buildPart != null)
			{
				return World.buildPlanManager.TryGetConstructionMaterials(buildPlan, PlayerController.hand?.CollectAllCarriedRigids(), new List<RigidTransform>());
			}
			return false;
		}

		private bool TryGetHoveredBuildPart(HandService hand, out int templateIndex, out Vector3Int gridPosition, out BuildPart.Rotation rotation)
		{
			templateIndex = -1;
			gridPosition = default;
			rotation = BuildPart.Rotation.R_0;
			if (World.buildPartManager == null || TryGetBuildPlan(out var _))
			{
				return false;
			}
			if (!hand.TryGetLastWorldHit(hand.ReachDistance, out var hit))
			{
				return false;
			}
			return World.buildPartManager.TryGetBuildPart(hit, out templateIndex, out gridPosition, out rotation);
		}

		private void StartBuildPartRemoval(HandService hand, int templateIndex, Vector3Int gridPosition, BuildPart.Rotation rotation)
		{
			_isBuildPartRemovalCharging = true;
			_buildPartRemovalHoldElapsed = 0f;
			_buildPartRemovalTemplateIndex = templateIndex;
			_buildPartRemovalGridPosition = gridPosition;
			_buildPartRemovalRotation = rotation;
			hand.SetToolCrosshair(CrosshairStyle.MALLET, constructionAnimEndRot);
		}

		private void UpdateBuildPartRemoval()
		{
			HandService hand = PlayerController.hand;
			if (!_isBuildPartRemovalCharging || hand == null)
			{
				return;
			}
			if (!TryGetHoveredBuildPart(hand, out var templateIndex, out var gridPosition, out var rotation) || templateIndex != _buildPartRemovalTemplateIndex || gridPosition != _buildPartRemovalGridPosition || rotation != _buildPartRemovalRotation)
			{
				ResetBuildPartRemoval();
				return;
			}
			_buildPartRemovalHoldElapsed += Time.deltaTime;
			float num = Mathf.Clamp01(_buildPartRemovalHoldElapsed / 0.6f);
			hand.SetToolCrosshair(CrosshairStyle.MALLET, Mathf.Lerp(constructionAnimEndRot, constructionAnimStartRot, Tools.EaseOutQuad(num)));
			if (!(num < 1f))
			{
				World.buildPartManager.RemoveBuildPart(_buildPartRemovalTemplateIndex, _buildPartRemovalGridPosition, _buildPartRemovalRotation);
				World.soundManager.PlayAudioGroup(gridPosition, removeBuildPartSound);
				ResetBuildPartRemoval();
				StartConstructionCrosshairAnimation(hand);
			}
		}

		private void ResetBuildPartRemoval()
		{
			_isBuildPartRemovalCharging = false;
			_buildPartRemovalHoldElapsed = 0f;
			_buildPartRemovalTemplateIndex = -1;
			_buildPartRemovalGridPosition = default;
			_buildPartRemovalRotation = BuildPart.Rotation.R_0;
		}

		private void StartConstructionCrosshairAnimation(HandService hand)
		{
			StopConstructionCrosshairAnimation();
			_isConstructionCrosshairAnimating = true;
			hand.SetCrosshairAnchorSuppressed(suppressed: true);
			hand.ResetCrosshairAnchor();
			_constructionCrosshairRoutine = StartCoroutine(AnimateConstructionCrosshair(hand));
		}

		private void StopConstructionCrosshairAnimation()
		{
			_isConstructionCrosshairAnimating = false;
			if (_constructionCrosshairRoutine != null)
			{
				StopCoroutine(_constructionCrosshairRoutine);
				_constructionCrosshairRoutine = null;
			}
		}

		private IEnumerator AnimateConstructionCrosshair(HandService hand)
		{
			yield return AnimateConstructionCrosshairPhase(hand, constructionAnimStartRot, constructionAnimEndRot, constructionAnimDuration, Tools.EaseInQuad);
			yield return AnimateConstructionCrosshairPhase(hand, constructionAnimEndRot, constructionAnimStartRot, constructionReleaseDuration, Tools.EaseOutQuad);
			_isConstructionCrosshairAnimating = false;
			_constructionCrosshairRoutine = null;
			hand.SetToolCrosshair(CrosshairStyle.MALLET, null);
		}

		private IEnumerator AnimateConstructionCrosshairPhase(HandService hand, float startRotation, float endRotation, float duration, Func<float, float> easing)
		{
			float clampedDuration = Mathf.Max(0f, duration);
			if (clampedDuration <= 0f)
			{
				hand.SetToolCrosshair(CrosshairStyle.MALLET, endRotation);
				yield break;
			}
			float elapsed = 0f;
			while (elapsed < clampedDuration)
			{
				hand.SetToolCrosshair(CrosshairStyle.MALLET, Mathf.Lerp(startRotation, endRotation, easing(elapsed / clampedDuration)));
				elapsed += Time.deltaTime;
				yield return null;
			}
			hand.SetToolCrosshair(CrosshairStyle.MALLET, endRotation);
		}
	}
}
