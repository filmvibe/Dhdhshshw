using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace GAT
{
	[DefaultExecutionOrder(-100)]
	public class ShovelTool : Tool
	{
		private enum CornerModificationState
		{
			Stay = 0,
			Dig = 1,
			Dump = 2,
			BlockedByTree = 3
		}

		[Header("References")]
		[SerializeField]
		private Camera camera;

		[SerializeField]
		private GridHelper gridHelper;

		[Header("Shovel")]
		[SerializeField]
		private float maxShovelRadius = 2f;

		[SerializeField]
		private EnvironmentMesh[] collisionMeshes = Array.Empty<EnvironmentMesh>();

		[Header("Preview Colors")]
		[SerializeField]
		private Color blockedColor = new Color(1f, 0f, 0f, 0.7f);

		[SerializeField]
		private Color defaultColor = new Color(0f, 1f, 0f, 0.7f);

		[Header("Audio")]
		[SerializeField]
		private AudioGroup digStartAudioGroup;

		[SerializeField]
		private AudioGroup digDumpAudioGroup;

		[Header("Crosshair Animation")]
		[SerializeField]
		private float digAnimStartRot;

		[SerializeField]
		private float digAnimEndRot = -30f;

		[SerializeField]
		private float digAnimDuration = 0.2f;

		[SerializeField]
		private float dumpAnimStartRot;

		[SerializeField]
		private float dumpAnimEndRot = -30f;

		[SerializeField]
		private float dumpAnimDuration = 0.2f;

		private bool operationPending;

		private int pendingCellX;

		private int pendingCellZ;

		private int pendingClosestCornerIndex;

		private Vector3 pendingActionPos;

		private int pendingDelta;

		private readonly List<uint> queryCells = new List<uint>(16);

		private static readonly Vector2Int[] cornerOffsets = new Vector2Int[4]
		{
			new Vector2Int(0, 0),
			new Vector2Int(1, 0),
			new Vector2Int(1, 1),
			new Vector2Int(0, 1)
		};

		private readonly byte[] actionCurrentHeights = new byte[cornerOffsets.Length];

		private readonly int[] actionCornerStates = new int[cornerOffsets.Length];

		private bool previewCollisionQueryPending;

		private int previewCollisionQueryCellX;

		private int previewCollisionQueryCellZ;

		private int latestPreviewCellX = int.MinValue;

		private int latestPreviewCellZ = int.MinValue;

		private PropChunkManager.PropCollisionInstance[] latestPreviewInstances = Array.Empty<PropChunkManager.PropCollisionInstance>();

		private Coroutine crosshairAnimationCoroutine;

		private bool handPrimaryActive;

		private bool handSecondaryActive;

		public override ToolEnum toolEnum => ToolEnum.SHOVEL;

		private void OnEnable()
		{
			if (gridHelper != null)
			{
				gridHelper.SetVisible(visible: true);
				gridHelper.SetEnableHeightLines(enable: true);
			}
		}

		private void OnDisable()
		{
			if (gridHelper != null)
			{
				gridHelper.SetVisible(visible: false);
			}
			if (crosshairAnimationCoroutine != null)
			{
				StopCoroutine(crosshairAnimationCoroutine);
				crosshairAnimationCoroutine = null;
			}
			handPrimaryActive = false;
			handSecondaryActive = false;
			operationPending = false;
			previewCollisionQueryPending = false;
			latestPreviewInstances = Array.Empty<PropChunkManager.PropCollisionInstance>();
			latestPreviewCellX = int.MinValue;
			latestPreviewCellZ = int.MinValue;
			PlayerController.hand?.SetToolCrosshair(CrosshairStyle.SHOVEL, null);
		}

		private void LateUpdate()
		{
			if (!TryGetTargetTerrainCell(out var cellX, out var cellZ, out var actionPos))
			{
				ApplyNeutralGridPreview(visible: false);
			}
			else if (!(gridHelper == null))
			{
				Heightfield heightfield = World.heightfield;
				if (heightfield == null)
				{
					ApplyNeutralGridPreview(visible: false);
					return;
				}
				int closestCornerIndex = GetClosestCornerIndex(cellX, cellZ, actionPos);
				gridHelper.transform.position = new Vector3(cellX, 0f, cellZ);
				gridHelper.SetVisible(visible: true);
				gridHelper.SetTargetCornerPos(GetCornerWorldPosition(heightfield, cellX, cellZ, closestCornerIndex));
				GenerateCornerModificationState(heightfield, cellX, cellZ, closestCornerIndex, out var cornerColor);
				gridHelper.SetCornerColor(cornerColor);
			}
		}

		private void ApplyNeutralGridPreview(bool visible)
		{
			if (!(gridHelper == null))
			{
				gridHelper.SetCornerColor(Color.clear);
				gridHelper.SetTargetCornerPos(Vector3.zero);
				gridHelper.SetVisible(visible);
			}
		}

		public override void UseToolPrimary(bool started)
		{
			HandService hand = PlayerController.hand;
			int cellX;
			int cellZ;
			Vector3 actionPos;
			if (!started)
			{
				if (handPrimaryActive)
				{
					hand?.UseHandPrimary(started: false);
				}
				handPrimaryActive = false;
			}
			else if (!TryGetTargetTerrainCell(out cellX, out cellZ, out actionPos))
			{
				handPrimaryActive = hand != null;
				hand?.UseHandPrimary(started: true);
			}
			else if (!operationPending && !previewCollisionQueryPending)
			{
				TryQueueShovelAction(-1);
			}
		}

		public override void UseToolSecondary(bool started)
		{
			if (started)
			{
				HandService hand = PlayerController.hand;
				if (!TryGetTargetTerrainCell(out var _, out var _, out var _))
				{
					handSecondaryActive = hand != null;
					hand?.UseHandSecondary(started: true);
				}
			}
			else if (handSecondaryActive)
			{
				PlayerController.hand?.UseHandSecondary(started: false);
				handSecondaryActive = false;
			}
			else if (!operationPending && !previewCollisionQueryPending)
			{
				TryQueueShovelAction(1);
			}
		}

		private void TryQueueShovelAction(int delta)
		{
			if (TryGetTargetTerrainCell(out var cellX, out var cellZ, out var actionPos) && !(World.heightfield == null))
			{
				pendingCellX = cellX;
				pendingCellZ = cellZ;
				pendingClosestCornerIndex = GetClosestCornerIndex(cellX, cellZ, actionPos);
				pendingActionPos = actionPos;
				pendingDelta = delta;
				operationPending = true;
				queryCells.Clear();
				BuildQueryCells(cellX, cellZ, queryCells);
				PropChunkManager propChunkManager = World.propChunkManager;
				if (propChunkManager != null)
				{
					propChunkManager.GetPropCollisionInstances(queryCells, collisionMeshes, OnCollisionInstancesReady);
				}
				else
				{
					OnCollisionInstancesReady(Array.Empty<PropChunkManager.PropCollisionInstance>());
				}
			}
		}

		private static void BuildQueryCells(int cellX, int cellZ, List<uint> result)
		{
			BuildQueryCells(cellX - 1, cellX + 1, cellZ - 1, cellZ + 1, result);
		}

		private static void BuildQueryCells(int minCellX, int maxCellX, int minCellZ, int maxCellZ, List<uint> result)
		{
			result.Clear();
			for (int i = minCellZ; i <= maxCellZ; i++)
			{
				for (int j = minCellX; j <= maxCellX; j++)
				{
					result.Add(Cell.Pack(new Vector3Int(j, 0, i)));
				}
			}
		}

		private bool TryGetTargetTerrainCell(out int cellX, out int cellZ, out Vector3 actionPos)
		{
			cellX = 0;
			cellZ = 0;
			actionPos = Vector3.zero;
			Camera camera = this.camera;
			if (camera == null)
			{
				return false;
			}
			if (Cursor.lockState == CursorLockMode.Locked || Mouse.current == null)
			{
				HandService hand = PlayerController.hand;
				if (hand == null || !hand.TryGetLastWorldHit(maxShovelRadius, out var hit))
				{
					return false;
				}
				return TryGetTerrainCell(hit, out cellX, out cellZ, out actionPos);
			}
			Vector2 vector = Mouse.current.position.ReadValue();
			Ray ray = camera.ScreenPointToRay(new Vector3(vector.x, vector.y, 0f));
			if (!World.Raycast(ray.origin, ray.direction, maxShovelRadius, out var hitInfo, CPUCollisionMask.DEFAULT))
			{
				return false;
			}
			return TryGetTerrainCell(hitInfo, out cellX, out cellZ, out actionPos);
		}

		private bool TryGetTerrainCell(World.HitInfo hit, out int cellX, out int cellZ, out Vector3 actionPos)
		{
			cellX = 0;
			cellZ = 0;
			actionPos = Vector3.zero;
			if (hit.blockId.HasValue || hit.rigidId.HasValue || hit.boxId.HasValue || hit.interactivityData != null)
			{
				return false;
			}
			cellX = Mathf.FloorToInt(hit.point.x);
			cellZ = Mathf.FloorToInt(hit.point.z);
			actionPos = hit.point;
			return true;
		}

		private void OnCollisionInstancesReady(PropChunkManager.PropCollisionInstance[] instances)
		{
			operationPending = false;
			if (base.isActiveAndEnabled && !World.isShuttingDown)
			{
				AudioGroup audioGroup = ((pendingDelta < 0) ? digStartAudioGroup : digDumpAudioGroup);
				TryApplyShovelAction(pendingDelta, pendingCellX, pendingCellZ, pendingClosestCornerIndex, instances, audioGroup);
			}
		}

		private bool IsCornerBlockedByTree(PropChunkManager.PropCollisionInstance[] instances, int cornerX, int cornerZ)
		{
			if (instances == null || instances.Length == 0 || collisionMeshes == null)
			{
				return false;
			}
			for (int i = 0; i < instances.Length; i++)
			{
				PropChunkManager.PropCollisionInstance propCollisionInstance = instances[i];
				EnvironmentMesh prop = propCollisionInstance.prop;
				if (Array.IndexOf(collisionMeshes, prop) >= 0 && !(prop == null) && !(propCollisionInstance.collisionHeight <= 0f))
				{
					int num = Mathf.FloorToInt(propCollisionInstance.rootPos.x);
					int num2 = Mathf.FloorToInt(propCollisionInstance.rootPos.z);
					if (cornerX >= num && cornerX <= num + 1 && cornerZ >= num2 && cornerZ <= num2 + 1)
					{
						return true;
					}
				}
			}
			return false;
		}

		private bool IsCellBlockedByTree(PropChunkManager.PropCollisionInstance[] instances, int cellX, int cellZ)
		{
			for (int i = 0; i < cornerOffsets.Length; i++)
			{
				int cornerX = cellX + cornerOffsets[i].x;
				int cornerZ = cellZ + cornerOffsets[i].y;
				if (IsCornerBlockedByTree(instances, cornerX, cornerZ))
				{
					return true;
				}
			}
			return false;
		}

		private static bool IsValidHeightPoint(int x, int z)
		{
			if (x >= -2048 && x <= 2047 && z >= -2048)
			{
				return z <= 2047;
			}
			return false;
		}

		private static int GetClosestCornerIndex(int cellX, int cellZ, Vector3 point)
		{
			float num = Mathf.Clamp01(point.x - (float)cellX);
			float num2 = Mathf.Clamp01(point.z - (float)cellZ);
			float num3 = num * num + num2 * num2;
			float num4 = (1f - num) * (1f - num) + num2 * num2;
			float num5 = (1f - num) * (1f - num) + (1f - num2) * (1f - num2);
			float num6 = num * num + (1f - num2) * (1f - num2);
			int result = 0;
			float num7 = num3;
			if (num4 < num7)
			{
				result = 1;
				num7 = num4;
			}
			if (num5 < num7)
			{
				result = 2;
				num7 = num5;
			}
			if (num6 < num7)
			{
				result = 3;
			}
			return result;
		}

		private static Vector3 GetCornerWorldPosition(Heightfield heightfield, int cellX, int cellZ, int cornerIndex)
		{
			if (heightfield == null || cornerIndex < 0 || cornerIndex >= cornerOffsets.Length)
			{
				return new Vector3(cellX, 0f, cellZ);
			}
			int num = cellX + cornerOffsets[cornerIndex].x;
			int num2 = cellZ + cornerOffsets[cornerIndex].y;
			float scaledHeight = heightfield.GetScaledHeight(num, num2);
			return new Vector3(num, scaledHeight, num2);
		}

		private void GenerateCornerModificationState(Heightfield heightfield, int cellX, int cellZ, int closestCornerIndex, out Color cornerColor)
		{
			cornerColor = defaultColor;
			if (!operationPending)
			{
				TryRequestPreviewCollisionInstances(heightfield, cellX, cellZ);
			}
			bool flag = false;
			if (closestCornerIndex >= 0 && closestCornerIndex < cornerOffsets.Length)
			{
				int num = cellX + cornerOffsets[closestCornerIndex].x;
				int num2 = cellZ + cornerOffsets[closestCornerIndex].y;
				if (IsValidHeightPoint(num, num2) && TryGetPreviewInstancesForCell(cellX, cellZ, out var instances))
				{
					flag = IsCornerBlockedByTree(instances, num, num2);
				}
			}
			if (flag)
			{
				cornerColor = blockedColor;
			}
		}

		private void TryRequestPreviewCollisionInstances(Heightfield heightfield, int cellX, int cellZ)
		{
			if (!previewCollisionQueryPending && collisionMeshes != null && collisionMeshes.Length != 0 && (latestPreviewCellX != cellX || latestPreviewCellZ != cellZ))
			{
				previewCollisionQueryPending = true;
				previewCollisionQueryCellX = cellX;
				previewCollisionQueryCellZ = cellZ;
				BuildQueryCells(cellX, cellZ, queryCells);
				PropChunkManager propChunkManager = World.propChunkManager;
				if (propChunkManager != null)
				{
					propChunkManager.GetPropCollisionInstances(queryCells, collisionMeshes, OnPreviewCollisionInstancesReady);
				}
				else
				{
					OnPreviewCollisionInstancesReady(Array.Empty<PropChunkManager.PropCollisionInstance>());
				}
			}
		}

		private void OnPreviewCollisionInstancesReady(PropChunkManager.PropCollisionInstance[] instances)
		{
			previewCollisionQueryPending = false;
			if (base.isActiveAndEnabled && !World.isShuttingDown)
			{
				latestPreviewCellX = previewCollisionQueryCellX;
				latestPreviewCellZ = previewCollisionQueryCellZ;
				latestPreviewInstances = instances ?? Array.Empty<PropChunkManager.PropCollisionInstance>();
			}
		}

		private bool TryGetPreviewInstancesForCell(int cellX, int cellZ, out PropChunkManager.PropCollisionInstance[] instances)
		{
			if (latestPreviewCellX == cellX && latestPreviewCellZ == cellZ)
			{
				instances = latestPreviewInstances;
				return true;
			}
			instances = null;
			return false;
		}

		private void EvaluateCornerModificationStates(Heightfield heightfield, int cellX, int cellZ, int delta, int closestCornerIndex, PropChunkManager.PropCollisionInstance[] instances, byte[] currentHeights, int[] cornerStates)
		{
			int num = ((delta < 0) ? 1 : 2);
			for (int i = 0; i < cornerOffsets.Length; i++)
			{
				cornerStates[i] = 0;
			}
			if (closestCornerIndex < 0 || closestCornerIndex >= cornerOffsets.Length)
			{
				return;
			}
			int num2 = cellX + cornerOffsets[closestCornerIndex].x;
			int num3 = cellZ + cornerOffsets[closestCornerIndex].y;
			if (!IsValidHeightPoint(num2, num3))
			{
				return;
			}
			if (IsCornerBlockedByTree(instances, num2, num3))
			{
				cornerStates[closestCornerIndex] = 3;
				return;
			}
			byte b = (currentHeights[closestCornerIndex] = heightfield.GetRawHeight(num2, num3));
			if (!((delta < 0) ? (b == 0) : (b == byte.MaxValue)))
			{
				cornerStates[closestCornerIndex] = num;
			}
		}

		private bool TryModifyCellCorners(Heightfield heightfield, int cellX, int cellZ, int delta, int closestCornerIndex, PropChunkManager.PropCollisionInstance[] instances)
		{
			EvaluateCornerModificationStates(heightfield, cellX, cellZ, delta, closestCornerIndex, instances, actionCurrentHeights, actionCornerStates);
			int num = ((delta < 0) ? 1 : 2);
			bool flag = false;
			for (int i = 0; i < cornerOffsets.Length; i++)
			{
				if (actionCornerStates[i] == num)
				{
					int worldX = cellX + cornerOffsets[i].x;
					int worldZ = cellZ + cornerOffsets[i].y;
					byte height = (byte)(actionCurrentHeights[i] + delta);
					heightfield.SetRawHeight(worldX, worldZ, height);
					flag = true;
				}
			}
			if (flag)
			{
				MarkEffectsPixelsForModifiedCorners(heightfield, cellX, cellZ, actionCornerStates, num, instances);
			}
			return flag;
		}

		private void MarkEffectsPixelsForCorner(Heightfield heightfield, int cornerX, int cornerZ, PropChunkManager.PropCollisionInstance[] instances)
		{
			for (int i = cornerX - 1; i <= cornerX; i++)
			{
				for (int j = cornerZ - 1; j <= cornerZ; j++)
				{
					if (!IsCellBlockedByTree(instances, i, j))
					{
						heightfield.SetEffectsTexturePixel(i, j, 1f, 1f);
					}
				}
			}
		}

		private void MarkEffectsPixelsForModifiedCorners(Heightfield heightfield, int cellX, int cellZ, int[] cornerStates, int modifyState, PropChunkManager.PropCollisionInstance[] instances)
		{
			for (int i = 0; i < cornerOffsets.Length; i++)
			{
				if (cornerStates[i] == modifyState)
				{
					int cornerX = cellX + cornerOffsets[i].x;
					int cornerZ = cellZ + cornerOffsets[i].y;
					MarkEffectsPixelsForCorner(heightfield, cornerX, cornerZ, instances);
				}
			}
		}

		private void TryApplyShovelAction(int delta, int cellX, int cellZ, int closestCornerIndex, PropChunkManager.PropCollisionInstance[] instances, AudioGroup audioGroup)
		{
			Heightfield heightfield = World.heightfield;
			if (!(heightfield == null) && TryModifyCellCorners(heightfield, cellX, cellZ, delta, closestCornerIndex, instances))
			{
				PlayShovelCrosshairAnimation(delta < 0);
				if (audioGroup != null)
				{
					World.soundManager?.PlayAudioGroup(pendingActionPos, audioGroup);
				}
			}
		}

		private void PlayShovelCrosshairAnimation(bool isDig)
		{
			if (base.isActiveAndEnabled)
			{
				if (crosshairAnimationCoroutine != null)
				{
					StopCoroutine(crosshairAnimationCoroutine);
					crosshairAnimationCoroutine = null;
				}
				float startRotation = (isDig ? digAnimStartRot : dumpAnimStartRot);
				float endRotation = (isDig ? digAnimEndRot : dumpAnimEndRot);
				float duration = Mathf.Max(0f, isDig ? digAnimDuration : dumpAnimDuration);
				crosshairAnimationCoroutine = StartCoroutine(AnimateCrosshairRotation(startRotation, endRotation, duration));
			}
		}

		private IEnumerator AnimateCrosshairRotation(float startRotation, float endRotation, float duration)
		{
			if (PlayerController.hand == null)
			{
				crosshairAnimationCoroutine = null;
				yield break;
			}
			if (duration <= 0f)
			{
				PlayerController.hand.SetToolCrosshair(CrosshairStyle.SHOVEL, null);
				crosshairAnimationCoroutine = null;
				yield break;
			}
			float elapsed = 0f;
			while (elapsed < duration)
			{
				float t = elapsed / duration;
				t = Tools.EaseOutQuad(t);
				float value = Mathf.Lerp(startRotation, endRotation, t);
				PlayerController.hand?.SetToolCrosshair(CrosshairStyle.SHOVEL, value);
				elapsed += Time.deltaTime;
				yield return null;
			}
			PlayerController.hand?.SetToolCrosshair(CrosshairStyle.SHOVEL, null);
			crosshairAnimationCoroutine = null;
		}
	}
}
