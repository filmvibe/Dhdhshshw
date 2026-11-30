using System;
using System.Collections;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace GAT
{
	public class AxeTool : Tool
	{
		[Serializable]
		public struct TreeTargetData
		{
			public Vector3 treeRootPos;

			public Vector3 closestChopPos;

			public int treeTemplateIndex;

			public RigidTransform rigidTransform;

			public bool IsValid
			{
				get
				{
					if (treeTemplateIndex < 0)
					{
						return rigidTransform != null;
					}
					return true;
				}
			}

			public static TreeTargetData Invalid => new TreeTargetData
			{
				treeTemplateIndex = -1
			};
		}

		[Header("References")]
		[SerializeField]
		private Camera camera;

		[Header("Axe Query")]
		[SerializeField]
		private EnvironmentMesh[] choppableTrees = Array.Empty<EnvironmentMesh>();

		[SerializeField]
		private float maxAxeQueryDistance = 2f;

		[SerializeField]
		private float maxCutDistance = 1f;

		[SerializeField]
		private bool debugTreeCutCandidates;

		[Header("Axe Chop")]
		[SerializeField]
		private float chopWindUpDuration = 0.4f;

		[SerializeField]
		private int chopsToComplete = 3;

		[SerializeField]
		private AudioGroup chopAudioGroup;

		[SerializeField]
		private AudioGroup treeFellAudioGroup;

		[Header("Crosshair Animation")]
		[SerializeField]
		private float chopAnimStartRot;

		[SerializeField]
		private float chopAnimEndRot = -30f;

		[SerializeField]
		private float chopAnimDuration = 0.2f;

		private readonly List<Box3DManager.Hit> _rigidRayHits = new List<Box3DManager.Hit>();

		private TreeTargetData _currentTreeTarget = TreeTargetData.Invalid;

		private bool _isPrimaryHeld;

		private bool _isHandPrimaryActive;

		private bool _isChopAnimating;

		private bool _holdChopEndPose;

		private Coroutine _chopRoutine;

		private Coroutine _releaseCrosshairRoutine;

		private const float ReleaseCrosshairDuration = 0.4f;

		public override ToolEnum toolEnum => ToolEnum.AXE;

		public event Action<TreeTargetData> onTreeAvailableChange;

		public event Action onTreeChopped;

		private void OnEnable()
		{
			onTreeAvailableChange += UpdateAxeCrosshair;
			UpdateAxeCrosshair(_currentTreeTarget);
		}

		private void OnDisable()
		{
			onTreeAvailableChange -= UpdateAxeCrosshair;
			StopChopRoutine();
			StopReleaseCrosshairRoutine();
			_isPrimaryHeld = false;
			_isHandPrimaryActive = false;
			_holdChopEndPose = false;
			ClearTreeTarget();
			PlayerController.hand?.SetToolCrosshair(CrosshairStyle.AXE, null);
		}

		public override void UseToolPrimary(bool started)
		{
			_isPrimaryHeld = started;
			if (started)
			{
				StopReleaseCrosshairRoutine();
				_isHandPrimaryActive = !HasChopTarget();
				if (_isHandPrimaryActive)
				{
					PlayerController.hand?.UseHandPrimary(started: true);
				}
				else
				{
					TryStartChopRoutine();
				}
				return;
			}
			StopChopRoutine();
			if (_holdChopEndPose)
			{
				_isHandPrimaryActive = false;
				StartReleaseCrosshairRoutine();
				return;
			}
			if (_isHandPrimaryActive)
			{
				PlayerController.hand?.UseHandPrimary(started: false);
			}
			_isHandPrimaryActive = false;
			UpdateAxeCrosshair();
		}

		public override void UseToolSecondary(bool started)
		{
			PlayerController.hand?.UseHandSecondary(started);
		}

		private void LateUpdate()
		{
			if (!(camera == null))
			{
				UpdateAxeTarget();
			}
		}

		private void UpdateAxeTarget()
		{
			float num = float.MaxValue;
			float num2 = float.MaxValue;
			Vector3 position = camera.transform.position;
			Vector3 vector = camera.transform.forward * maxAxeQueryDistance;
			float num3 = ((World.playerController != null) ? Mathf.Max(0f, World.playerController.ReachDistance) : 0f);
			TreeTargetData treeTarget = TreeTargetData.Invalid;
			if (TryFindClosestRigidTarget(position, camera.transform.forward * num3, out var target, out var distance))
			{
				treeTarget = target;
				num = distance;
				num2 = 0f;
			}
			HandService hand = PlayerController.hand;
			if (hand != null && hand.TryGetHoveredProp(maxAxeQueryDistance, choppableTrees, maxCutDistance, out var prop, out var rayT, out var distanceSq))
			{
				int num4 = Array.IndexOf(choppableTrees, prop.prop);
				if (num4 >= 0)
				{
					float num5 = rayT * vector.magnitude;
					if (num5 < num || (Mathf.Approximately(num5, num) && distanceSq < num2))
					{
						treeTarget = new TreeTargetData
						{
							treeRootPos = prop.rootPos,
							closestChopPos = position + vector * rayT,
							treeTemplateIndex = num4,
							rigidTransform = null
						};
					}
					if (debugTreeCutCandidates)
					{
						Vector3 end = prop.rootPos + Vector3.up * prop.collisionHeight;
						Debug.DrawLine(prop.rootPos, end, Color.red, Time.deltaTime * 3f);
						Debug.DrawLine(position + Vector3.up * 0.01f, position + vector * rayT + Vector3.up * 0.01f, Color.green, Time.deltaTime * 3f);
					}
				}
			}
			if (!treeTarget.IsValid)
			{
				ClearTreeTarget();
			}
			else
			{
				SetTreeTarget(treeTarget);
			}
		}

		private bool TryFindClosestRigidTarget(Vector3 rayStart, Vector3 rayDelta, out TreeTargetData target, out float distance)
		{
			target = TreeTargetData.Invalid;
			distance = float.MaxValue;
			if (World.box3DManager == null || rayDelta.sqrMagnitude < 1E-06f)
			{
				return false;
			}
			World.box3DManager.RaycastAll(rayStart, rayDelta, CPUCollisionMask.DEFAULT, _rigidRayHits);
			for (int i = 0; i < _rigidRayHits.Count; i++)
			{
				Box3DManager.Hit hit = _rigidRayHits[i];
				RigidTransform rigidTransform = hit.entity as RigidTransform;
				if (!(rigidTransform == null) && rigidTransform.axeSpawnGroups != null && rigidTransform.axeSpawnGroups.Length != 0)
				{
					float num = Mathf.Clamp01(hit.fraction) * rayDelta.magnitude;
					if (!(num >= distance))
					{
						distance = num;
						target = new TreeTargetData
						{
							treeRootPos = rigidTransform.position,
							closestChopPos = hit.point,
							treeTemplateIndex = -1,
							rigidTransform = rigidTransform
						};
					}
				}
			}
			return target.IsValid;
		}

		private void SetTreeTarget(TreeTargetData target)
		{
			bool num = !_currentTreeTarget.IsValid || _currentTreeTarget.treeTemplateIndex != target.treeTemplateIndex || _currentTreeTarget.treeRootPos != target.treeRootPos || _currentTreeTarget.rigidTransform != target.rigidTransform;
			_currentTreeTarget = target;
			if (num)
			{
				onTreeAvailableChange?.Invoke(target);
			}
		}

		private void ClearTreeTarget()
		{
			if (_currentTreeTarget.IsValid)
			{
				_currentTreeTarget = TreeTargetData.Invalid;
				onTreeAvailableChange?.Invoke(_currentTreeTarget);
			}
		}

		private void TryStartChopRoutine()
		{
			if (_isPrimaryHeld && !_isHandPrimaryActive && HasChopTarget() && _chopRoutine == null)
			{
				_chopRoutine = StartCoroutine(AnimateChopCrosshair());
			}
		}

		private void StopChopRoutine()
		{
			_isChopAnimating = false;
			if (_chopRoutine != null)
			{
				StopCoroutine(_chopRoutine);
				_chopRoutine = null;
			}
		}

		private bool HasChopTarget()
		{
			if (_currentTreeTarget.IsValid)
			{
				if (!(_currentTreeTarget.rigidTransform == null))
				{
					if (_currentTreeTarget.rigidTransform.isActiveAndEnabled && _currentTreeTarget.rigidTransform.axeSpawnGroups != null)
					{
						return _currentTreeTarget.rigidTransform.axeSpawnGroups.Length != 0;
					}
					return false;
				}
				return true;
			}
			return false;
		}

		private IEnumerator AnimateChopCrosshair()
		{
			_isChopAnimating = true;
			int totalChops = Mathf.Max(1, chopsToComplete);
			for (int chop = 0; chop < totalChops; chop++)
			{
				if (!TryContinueChop())
				{
					yield break;
				}
				World.soundManager?.PlayAudioGroup(_currentTreeTarget.closestChopPos, chopAudioGroup);
				yield return AnimateChopCrosshairPhase(chopAnimStartRot, chopAnimEndRot, chopAnimDuration);
				if (!TryContinueChop())
				{
					yield break;
				}
				if (chop + 1 < totalChops)
				{
					yield return WaitForChopPhase(chopWindUpDuration);
				}
				if (!TryContinueChop())
				{
					yield break;
				}
			}
			_isChopAnimating = false;
			_chopRoutine = null;
			ChopCurrentTree();
			_holdChopEndPose = true;
			PlayerController.hand?.SetToolCrosshair(CrosshairStyle.AXE, chopAnimEndRot);
		}

		private bool TryContinueChop()
		{
			if (_isPrimaryHeld && HasChopTarget())
			{
				return true;
			}
			CancelChopAndClearCrosshair();
			return false;
		}

		private void ChopCurrentTree()
		{
			if (!HasChopTarget())
			{
				return;
			}
			TreeTargetData currentTreeTarget = _currentTreeTarget;
			Vector3 vector = ((currentTreeTarget.rigidTransform != null) ? currentTreeTarget.rigidTransform.position : currentTreeTarget.treeRootPos);
			if (currentTreeTarget.rigidTransform != null)
			{
				SpawnRigidItems(currentTreeTarget.rigidTransform.axeSpawnGroups, vector, currentTreeTarget.rigidTransform.rotation);
			}
			else
			{
				int num = Mathf.FloorToInt(currentTreeTarget.treeRootPos.x);
				int num2 = Mathf.FloorToInt(currentTreeTarget.treeRootPos.z);
				World.propChunkManager?.RemoveProp(new uint2((uint)num, (uint)num2));
				SpawnTreeItems(currentTreeTarget.treeTemplateIndex, currentTreeTarget.treeRootPos);
				Heightfield heightfield = World.heightfield;
				if (heightfield != null)
				{
					heightfield.SetEffectsTexturePixel(num, num2, 1f);
				}
			}
			if (treeFellAudioGroup != null)
			{
				World.soundManager?.PlayAudioGroup(vector, treeFellAudioGroup);
			}
			if (currentTreeTarget.rigidTransform != null)
			{
				DestroyRigidTarget(currentTreeTarget.rigidTransform);
			}
			ClearTreeTarget();
			onTreeChopped?.Invoke();
		}

		private static void DestroyRigidTarget(RigidTransform rigid)
		{
			if (!(rigid == null))
			{
				if (World.rigidTransformManager != null && World.rigidTransformManager.TryGetManagedIndex(rigid, out var _))
				{
					World.rigidTransformManager.Delete(rigid);
				}
				else
				{
					UnityEngine.Object.Destroy(rigid.gameObject);
				}
			}
		}

		private void SpawnTreeItems(int treeIndex, Vector3 pos)
		{
			if (treeIndex >= 0 && choppableTrees != null && treeIndex < choppableTrees.Length)
			{
				EnvironmentMesh environmentMesh = choppableTrees[treeIndex];
				if (!(environmentMesh == null) && environmentMesh.onChopped != null)
				{
					SpawnRigidItems(environmentMesh.onChopped, pos, Quaternion.identity);
				}
			}
		}

		private void SpawnRigidItems(RigidItemSpawn[] spawns, Vector3 pos, Quaternion parentRotation)
		{
			if (spawns == null)
			{
				return;
			}
			foreach (RigidItemSpawn rigidItemSpawn in spawns)
			{
				if (rigidItemSpawn != null && !(rigidItemSpawn.prefab == null))
				{
					Vector3 position = pos + rigidItemSpawn.posOffset;
					Quaternion rotation = parentRotation * Quaternion.Euler(rigidItemSpawn.eulerOffset);
					World.rigidTransformManager?.Spawn(rigidItemSpawn.prefab, position, rotation);
				}
			}
		}

		private IEnumerator WaitForChopPhase(float duration)
		{
			float elapsed = 0f;
			float clampedDuration = Mathf.Max(0f, duration);
			while (elapsed < clampedDuration && _isPrimaryHeld && HasChopTarget())
			{
				elapsed += Time.deltaTime;
				yield return null;
			}
		}

		private IEnumerator AnimateChopCrosshairPhase(float startRotation, float endRotation, float duration)
		{
			float clampedDuration = Mathf.Max(0f, duration);
			if (clampedDuration <= 0f)
			{
				PlayerController.hand?.SetToolCrosshair(CrosshairStyle.AXE, endRotation);
				yield break;
			}
			float elapsed = 0f;
			while (elapsed < clampedDuration)
			{
				if (!_isPrimaryHeld || !HasChopTarget())
				{
					yield break;
				}
				float t = elapsed / clampedDuration;
				t = Tools.EaseInQuad(t);
				float value = Mathf.Lerp(startRotation, endRotation, t);
				PlayerController.hand?.SetToolCrosshair(CrosshairStyle.AXE, value);
				elapsed += Time.deltaTime;
				yield return null;
			}
			PlayerController.hand?.SetToolCrosshair(CrosshairStyle.AXE, endRotation);
		}

		private void CancelChopAndClearCrosshair()
		{
			_isChopAnimating = false;
			_chopRoutine = null;
			_holdChopEndPose = false;
			PlayerController.hand?.SetToolCrosshair(CrosshairStyle.AXE, null);
		}

		private void UpdateAxeCrosshair(TreeTargetData _)
		{
			UpdateAxeCrosshair();
		}

		private void UpdateAxeCrosshair()
		{
			if (_holdChopEndPose && _isPrimaryHeld)
			{
				PlayerController.hand?.SetToolCrosshair(CrosshairStyle.AXE, chopAnimEndRot);
			}
			else if (!HasChopTarget())
			{
				if (_isChopAnimating)
				{
					StopChopRoutine();
				}
				PlayerController.hand?.SetToolCrosshair(CrosshairStyle.AXE, null);
			}
			else
			{
				if (!_isChopAnimating)
				{
					PlayerController.hand?.SetToolCrosshair(CrosshairStyle.AXE, 0f);
				}
				TryStartChopRoutine();
			}
		}

		private void StartReleaseCrosshairRoutine()
		{
			StopReleaseCrosshairRoutine();
			_releaseCrosshairRoutine = StartCoroutine(AnimateCrosshairRelease(chopAnimEndRot, chopAnimStartRot, 0.4f));
		}

		private void StopReleaseCrosshairRoutine()
		{
			if (_releaseCrosshairRoutine != null)
			{
				StopCoroutine(_releaseCrosshairRoutine);
				_releaseCrosshairRoutine = null;
			}
		}

		private IEnumerator AnimateCrosshairRelease(float startRotation, float endRotation, float duration)
		{
			_holdChopEndPose = false;
			float clampedDuration = Mathf.Max(0f, duration);
			if (clampedDuration <= 0f)
			{
				PlayerController.hand?.SetToolCrosshair(CrosshairStyle.AXE, null);
				_releaseCrosshairRoutine = null;
				yield break;
			}
			float elapsed = 0f;
			while (elapsed < clampedDuration)
			{
				float t = elapsed / clampedDuration;
				t = Tools.EaseOutQuad(t);
				float value = Mathf.Lerp(startRotation, endRotation, t);
				PlayerController.hand?.SetToolCrosshair(CrosshairStyle.AXE, value);
				elapsed += Time.deltaTime;
				yield return null;
			}
			PlayerController.hand?.SetToolCrosshair(CrosshairStyle.AXE, null);
			_releaseCrosshairRoutine = null;
		}
	}
}
