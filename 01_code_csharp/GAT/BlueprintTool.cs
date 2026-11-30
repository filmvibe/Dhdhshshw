using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace GAT
{
	public class BlueprintTool : Tool
	{
		[SerializeField]
		private Camera camera;

		[SerializeField]
		private Material buildPlanStencilMaterial;

		[SerializeField]
		private Material buildPlanBehindMaterial;

		[SerializeField]
		private Material buildPlanPreviewMaterial;

		[SerializeField]
		private GridHelper gridHelper;

		[SerializeField]
		private LineRenderer errorPointerLines;

		[SerializeField]
		private Color validBuildColor = Color.green;

		[SerializeField]
		private Color invalidBuildColor = Color.red;

		[SerializeField]
		private Color tooFarBuildColor = Color.yellow;

		[SerializeField]
		[Min(0f)]
		private float buildShowDistance = 10f;

		[SerializeField]
		[Range(0f, 1f)]
		private float overlapVolumePercent = 0.5f;

		[SerializeField]
		private BuildPart.Rotation rotation;

		[SerializeField]
		private EnvironmentMesh[] collisionMeshes = Array.Empty<EnvironmentMesh>();

		[SerializeField]
		private AudioGroup buildPlanPlacedAudioGroup;

		[SerializeField]
		private AudioGroup buildPlanRemovedAudioGroup;

		[SerializeField]
		private BuildPartUI buildPartUI;

		private int _currentBuildPartIndex = -1;

		private Matrix4x4 lastSpawnMatrix;

		private Vector3Int lastPlaceableCell;

		private bool lastPlaceableValid;

		private bool lastPlaceableTooFar;

		private bool hasResolvedPlacement;

		private bool _isHoveringNonBuildPlanObject;

		private bool _isHandPrimaryActive;

		private bool _isHandSecondaryActive;

		private bool _secondaryPressed;

		private bool _buildPartPickerOpened;

		private bool _previewHiddenUntilLook;

		private Coroutine _secondaryHoldRoutine;

		private const float buildPartPickerHoldDuration = 0.2f;

		private Quaternion _buildPlanRotFrom = Quaternion.identity;

		private Quaternion _buildPlanRotTo = Quaternion.identity;

		private float _buildPlanRotElapsed = float.MaxValue;

		private const float buildPlanRotationDuration = 0.08f;

		private readonly List<uint> collisionQueryCells = new List<uint>(64);

		private bool collisionQueryPending;

		private int collisionQuerySequence;

		private int pendingCollisionQuerySequence;

		private Matrix4x4 pendingSpawnMatrix;

		private Vector3Int pendingPlaceableCell;

		private int pendingBuildPartIndex = -1;

		private BuildPart.Rotation pendingRotation;

		private int resolvedBuildPlanVersion = -1;

		public override ToolEnum toolEnum => ToolEnum.BLUEPRINT;

		private IReadOnlyList<BuildPart> buildParts
		{
			get
			{
				if (!(World.buildPartManager != null))
				{
					return null;
				}
				return World.buildPartManager.BuildPartTemplates;
			}
		}

		private BuildPart currentBuildPart
		{
			get
			{
				if (buildParts == null || buildParts.Count == 0)
				{
					return null;
				}
				if (_currentBuildPartIndex < 0 || _currentBuildPartIndex >= buildParts.Count)
				{
					return null;
				}
				BuildPart buildPart = buildParts[_currentBuildPartIndex];
				if (!(buildPart != null) || buildPart.hideFromBlueprintTool)
				{
					return null;
				}
				return buildPart;
			}
		}

		private float ReachDistance
		{
			get
			{
				if (!(World.playerController != null))
				{
					return 0f;
				}
				return World.playerController.ReachDistance * 2f;
			}
		}

		private int ActiveBuildPlanVersion
		{
			get
			{
				if (!(World.buildPlanManager != null))
				{
					return 0;
				}
				return World.buildPlanManager.ActiveBuildPlanVersion;
			}
		}

		public event Action onRotated;

		private void OnEnable()
		{
			hasResolvedPlacement = false;
			_isHoveringNonBuildPlanObject = false;
			_isHandPrimaryActive = false;
			_isHandSecondaryActive = false;
			_secondaryPressed = false;
			_buildPartPickerOpened = false;
			_previewHiddenUntilLook = false;
			collisionQueryPending = false;
			collisionQuerySequence = 0;
			pendingCollisionQuerySequence = 0;
			pendingBuildPartIndex = -1;
			resolvedBuildPlanVersion = -1;
			ClearErrorPointerLine();
			if (World.playerController != null)
			{
				World.playerController.onLookPerformed += OnLookPerformed;
			}
			if (gridHelper != null)
			{
				gridHelper.enabled = true;
				gridHelper.SetVisible(visible: true);
				gridHelper.SetEnableHeightLines(enable: false);
				gridHelper.SetCornerColor(validBuildColor);
			}
		}

		private void OnDisable()
		{
			if (World.playerController != null)
			{
				World.playerController.onLookPerformed -= OnLookPerformed;
			}
			if (_secondaryHoldRoutine != null)
			{
				StopCoroutine(_secondaryHoldRoutine);
				_secondaryHoldRoutine = null;
			}
			if (_isHandSecondaryActive)
			{
				PlayerController.hand?.UseHandSecondary(started: false);
			}
			_isHandSecondaryActive = false;
			_secondaryPressed = false;
			_buildPartPickerOpened = false;
			buildPartUI?.Close();
			if (_isHandPrimaryActive)
			{
				PlayerController.hand?.UseHandPrimary(started: false);
			}
			_isHandPrimaryActive = false;
			if (World.buildPartIcons != null)
			{
				World.buildPartIcons.DisplayConstructionRequirements(null);
			}
			if (gridHelper != null)
			{
				gridHelper.enabled = false;
				gridHelper.SetVisible(visible: false);
			}
			ClearErrorPointerLine();
		}

		private void LateUpdate()
		{
			if (BuildPartUI.IsOpen)
			{
				ClearResolvedPlacement();
				if (gridHelper != null)
				{
					gridHelper.enabled = false;
				}
				ClearErrorPointerLine();
				return;
			}
			if (PlayerController.hand != null && PlayerController.hand.HasCarriedGAT)
			{
				_isHoveringNonBuildPlanObject = true;
				ClearResolvedPlacement();
				World.buildPartIcons?.DisplayConstructionRequirements(null);
				if (gridHelper != null)
				{
					gridHelper.enabled = false;
				}
				ClearErrorPointerLine();
				return;
			}
			if (PlayerController.hand != null && PlayerController.hand.CurrentAvailableCandidate.IsValid)
			{
				_isHoveringNonBuildPlanObject = true;
				ClearResolvedPlacement();
				World.buildPartIcons?.DisplayConstructionRequirements(null);
				if (gridHelper != null)
				{
					gridHelper.enabled = false;
				}
				ClearErrorPointerLine();
				return;
			}
			if (_previewHiddenUntilLook)
			{
				if (gridHelper != null)
				{
					gridHelper.enabled = false;
				}
				ClearErrorPointerLine();
				return;
			}
			RequestNextPlaceable();
			if (World.buildPartIcons != null)
			{
				World.buildPartIcons.DisplayConstructionRequirements(currentBuildPart);
			}
			if (_isHoveringNonBuildPlanObject || currentBuildPart == null || !currentBuildPart.HasMesh || buildPlanPreviewMaterial == null || buildPlanBehindMaterial == null || buildPlanStencilMaterial == null)
			{
				if (gridHelper != null)
				{
					gridHelper.enabled = false;
				}
				ClearErrorPointerLine();
				return;
			}
			if (!hasResolvedPlacement)
			{
				if (gridHelper != null)
				{
					gridHelper.enabled = false;
				}
				ClearErrorPointerLine();
				return;
			}
			_buildPlanRotElapsed += Time.deltaTime;
			float t = Mathf.Clamp01(_buildPlanRotElapsed / 0.08f);
			Quaternion quaternion = Quaternion.Slerp(_buildPlanRotFrom, _buildPlanRotTo, t);
			Matrix4x4 placementMatrix = currentBuildPart.GetPlacementMatrix(lastPlaceableCell, quaternion);
			for (int i = 0; i < currentBuildPart.MeshMaterialCount; i++)
			{
				Mesh mesh = currentBuildPart.GetMesh(i);
				if (!(mesh == null))
				{
					Graphics.DrawMesh(mesh, placementMatrix, buildPlanStencilMaterial, 0, null, 0, null, ShadowCastingMode.Off, receiveShadows: true);
					Graphics.DrawMesh(mesh, placementMatrix, buildPlanBehindMaterial, 0, null, 0, null, ShadowCastingMode.Off, receiveShadows: true);
					Graphics.DrawMesh(mesh, placementMatrix, buildPlanPreviewMaterial, 0, null, 0, null, ShadowCastingMode.Off, receiveShadows: true);
				}
			}
			Vector3 position = placementMatrix.GetPosition();
			if (gridHelper != null)
			{
				gridHelper.transform.position = new Vector3(position.x, 0f, position.z);
				gridHelper.enabled = true;
			}
			buildPlanPreviewMaterial.color = ((!lastPlaceableValid) ? invalidBuildColor : (lastPlaceableTooFar ? tooFarBuildColor : validBuildColor));
		}

		private bool CanPlaceAt(Matrix4x4 matrix)
		{
			if (World.blockManager != null && currentBuildPart.collisionShapes != null)
			{
				foreach (Matrix4x4 collisionShape in currentBuildPart.collisionShapes)
				{
					Matrix4x4 matrix4x = matrix * collisionShape;
					if (World.blockManager.BoxEncapsulates(matrix4x.GetPosition(), matrix4x.rotation, matrix4x.lossyScale, overlapVolumePercent))
					{
						return false;
					}
				}
			}
			if (World.buildPlanManager != null && World.buildPlanManager.OverlapsActiveBuildPlans(currentBuildPart, matrix, overlapVolumePercent))
			{
				return false;
			}
			if (!(World.heightfield == null))
			{
				return World.heightfield.IsAboveSurface(currentBuildPart.GetCombinedMeshBounds(), matrix, 0.5f);
			}
			return true;
		}

		public override void OnAltToolKey()
		{
			float t = Mathf.Clamp01(_buildPlanRotElapsed / 0.08f);
			_buildPlanRotFrom = Quaternion.Slerp(_buildPlanRotFrom, _buildPlanRotTo, t);
			rotation = (BuildPart.Rotation)((int)(rotation + 1) % 4);
			_buildPlanRotTo = Quaternion.Euler(0f, 90f * (float)rotation, 0f);
			_buildPlanRotElapsed = 0f;
			onRotated?.Invoke();
		}

		public override void UseToolPrimary(bool started)
		{
			if (started)
			{
				if (!(currentBuildPart == null) && !_isHoveringNonBuildPlanObject)
				{
					HandService hand = PlayerController.hand;
					if ((object)hand == null || !hand.HasCarriedGAT)
					{
						goto IL_0044;
					}
				}
				_isHandPrimaryActive = true;
				PlayerController.hand?.UseHandPrimary(started: true);
				return;
			}
			goto IL_0044;
			IL_0044:
			if (!started)
			{
				if (_isHandPrimaryActive)
				{
					PlayerController.hand?.UseHandPrimary(started: false);
				}
				_isHandPrimaryActive = false;
			}
			else if (!collisionQueryPending && hasResolvedPlacement && lastPlaceableValid && !lastPlaceableTooFar && !(currentBuildPart == null) && !(World.buildPartManager == null) && !(World.buildPlanManager == null))
			{
				int templateIndex = World.buildPartManager.GetTemplateIndex(currentBuildPart);
				if (templateIndex < 0)
				{
					Debug.LogError("[BuildTool] BuildPart '" + currentBuildPart.name + "' is not registered with the BuildPartManager.");
				}
				else if (World.buildPlanManager.CreateBuildPlan(templateIndex, lastPlaceableCell, rotation, overlapVolumePercent))
				{
					_previewHiddenUntilLook = true;
					World.soundManager.PlayAudioGroup(buildPlanPlacedAudioGroup);
				}
			}
		}

		private void OnLookPerformed(Vector2 delta)
		{
			if (delta.sqrMagnitude > 0f)
			{
				_previewHiddenUntilLook = false;
			}
		}

		public override void UseToolSecondary(bool started)
		{
			if (started)
			{
				if (_secondaryPressed)
				{
					return;
				}
				_secondaryPressed = true;
				_buildPartPickerOpened = false;
				HandService hand = PlayerController.hand;
				if ((object)hand != null && hand.HasCarriedGAT)
				{
					_isHandSecondaryActive = true;
					PlayerController.hand.UseHandSecondary(started: true);
					return;
				}
				if (_isHoveringNonBuildPlanObject)
				{
					_isHandSecondaryActive = true;
					PlayerController.hand?.UseHandSecondary(started: true);
				}
				_secondaryHoldRoutine = StartCoroutine(OpenBuildPartPickerAfterHold());
				return;
			}
			_secondaryPressed = false;
			if (_secondaryHoldRoutine != null)
			{
				StopCoroutine(_secondaryHoldRoutine);
				_secondaryHoldRoutine = null;
			}
			BuildPlanManager.BuildPlan buildPlan;
			if (_buildPartPickerOpened)
			{
				_buildPartPickerOpened = false;
			}
			else if (_isHandSecondaryActive)
			{
				PlayerController.hand?.UseHandSecondary(started: false);
				_isHandSecondaryActive = false;
			}
			else if (!(camera == null) && !(World.buildPlanManager == null) && World.buildPlanManager.GetBuildPlan(camera.transform.position, camera.transform.forward, ReachDistance, out buildPlan))
			{
				World.buildPlanManager.RemoveBuildPlan(buildPlan);
				World.soundManager.PlayAudioGroup(buildPlanRemovedAudioGroup);
			}
		}

		private IEnumerator OpenBuildPartPickerAfterHold()
		{
			yield return new WaitForSecondsRealtime(0.2f);
			_secondaryHoldRoutine = null;
			if (_secondaryPressed && !(buildPartUI == null))
			{
				if (_isHandSecondaryActive)
				{
					PlayerController.hand?.UseHandSecondary(started: false);
					_isHandSecondaryActive = false;
				}
				_buildPartPickerOpened = true;
				buildPartUI.PickBuildPartFor(SelectBuildPart);
			}
		}

		private void SelectBuildPart(BuildPart selectedBuildPart)
		{
			if (selectedBuildPart == null || buildParts == null)
			{
				return;
			}
			for (int i = 0; i < buildParts.Count; i++)
			{
				if (buildParts[i] == selectedBuildPart)
				{
					_currentBuildPartIndex = i;
					break;
				}
			}
		}

		private void RequestNextPlaceable()
		{
			_isHoveringNonBuildPlanObject = false;
			if (currentBuildPart == null)
			{
				ClearResolvedPlacement();
				return;
			}
			if (camera == null)
			{
				ClearResolvedPlacement();
				return;
			}
			Vector3 origin;
			Vector3 direction;
			if (Cursor.lockState == CursorLockMode.Locked || Mouse.current == null)
			{
				Ray ray = camera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
				origin = ray.origin;
				direction = ray.direction;
			}
			else
			{
				Vector2 vector = Mouse.current.position.ReadValue();
				Ray ray2 = camera.ScreenPointToRay(new Vector3(vector.x, vector.y, 0f));
				origin = ray2.origin;
				direction = ray2.direction;
			}
			if (!World.Raycast(origin, direction, Mathf.Max(0f, buildShowDistance), out var hitInfo, CPUCollisionMask.DEFAULT | CPUCollisionMask.BUILD_PLAN | CPUCollisionMask.GAT_STATION))
			{
				ClearResolvedPlacement();
				return;
			}
			bool flag = World.buildPartManager != null && World.buildPartManager.TryGetBuildPart(hitInfo, out var _, out var _, out var _);
			if (hitInfo.interactivityData != null || (hitInfo.cpuCollisionType.HasValue && hitInfo.cpuCollisionType.Value != CPUCollisionType.BUILD_PLAN && !flag))
			{
				_isHoveringNonBuildPlanObject = true;
				ClearResolvedPlacement();
				return;
			}
			Vector3Int vector3Int = default;
			if ((hitInfo.blockId.HasValue || hitInfo.rigidId.HasValue || hitInfo.boxId.HasValue) && (bool)currentBuildPart && currentBuildPart.HasMesh)
			{
				Vector3 extents = currentBuildPart.GetCombinedMeshBounds().extents;
				float num = Mathf.Abs(Mathf.Cos(90f * (float)this.rotation * (MathF.PI / 180f)));
				float num2 = Mathf.Abs(Mathf.Sin(90f * (float)this.rotation * (MathF.PI / 180f)));
				float num3 = extents.x * num + extents.z * num2;
				float num4 = extents.x * num2 + extents.z * num;
				float y = extents.y;
				float num5 = Mathf.Abs(hitInfo.normal.x);
				float num6 = Mathf.Abs(hitInfo.normal.y);
				float num7 = Mathf.Abs(hitInfo.normal.z);
				float num8 = ((num6 >= num5 && num6 >= num7) ? y : ((num5 >= num7) ? num3 : num4));
				if (currentBuildPart.allowYOffsetPlacement)
				{
					hitInfo.point.y += hitInfo.normal.y * num8;
				}
				if (currentBuildPart.allowXZOffsetPlacement)
				{
					hitInfo.point.x += hitInfo.normal.x * num8;
					hitInfo.point.z += hitInfo.normal.z * num8;
				}
			}
			Vector3 point = hitInfo.point + hitInfo.normal * 0.005f;
			Vector3Int placementCell = currentBuildPart.GetPlacementCell(point, this.rotation);
			Matrix4x4 placementMatrix = currentBuildPart.GetPlacementMatrix(placementCell, this.rotation);
			vector3Int = placementCell;
			if (1 == 0)
			{
				hasResolvedPlacement = false;
			}
			else
			{
				if (collisionQueryPending || (hasResolvedPlacement && pendingBuildPartIndex == _currentBuildPartIndex && pendingRotation == this.rotation && pendingPlaceableCell == vector3Int && resolvedBuildPlanVersion == ActiveBuildPlanVersion))
				{
					return;
				}
				if (World.heightfield == null)
				{
					CommitResolvedPlacement(placementMatrix, vector3Int, CanPlaceAt(placementMatrix));
					return;
				}
				BuildFootprintQueryCells(placementMatrix, currentBuildPart.GetCombinedMeshBounds(), collisionQueryCells);
				if (collisionQueryCells.Count == 0)
				{
					CommitResolvedPlacement(placementMatrix, vector3Int, CanPlaceAt(placementMatrix));
					return;
				}
				collisionQueryPending = true;
				pendingCollisionQuerySequence = ++collisionQuerySequence;
				pendingSpawnMatrix = placementMatrix;
				pendingPlaceableCell = vector3Int;
				pendingBuildPartIndex = _currentBuildPartIndex;
				pendingRotation = this.rotation;
				PropChunkManager propChunkManager = World.propChunkManager;
				if (propChunkManager != null)
				{
					propChunkManager.GetPropCollisionInstances(collisionQueryCells, collisionMeshes, OnBuildCollisionInstancesReady);
				}
				else
				{
					OnBuildCollisionInstancesReady(Array.Empty<PropChunkManager.PropCollisionInstance>());
				}
			}
		}

		private void OnBuildCollisionInstancesReady(PropChunkManager.PropCollisionInstance[] instances)
		{
			int num = pendingCollisionQuerySequence;
			collisionQueryPending = false;
			if (base.isActiveAndEnabled && !World.isShuttingDown && num == collisionQuerySequence)
			{
				if (instances != null && instances.Length != 0)
				{
					CommitResolvedPlacement(pendingSpawnMatrix, pendingPlaceableCell, isValid: false);
					DrawErrorPointerLine(instances, pendingSpawnMatrix, (currentBuildPart != null) ? currentBuildPart.GetCombinedMeshBounds() : default(Bounds));
				}
				else
				{
					ClearErrorPointerLine();
					bool isValid = CanPlaceAt(pendingSpawnMatrix);
					CommitResolvedPlacement(pendingSpawnMatrix, pendingPlaceableCell, isValid);
				}
			}
		}

		private void ClearResolvedPlacement()
		{
			hasResolvedPlacement = false;
			collisionQueryPending = false;
			collisionQuerySequence++;
		}

		private void CommitResolvedPlacement(Matrix4x4 spawnMatrix, Vector3Int placeableCell, bool isValid)
		{
			lastSpawnMatrix = spawnMatrix;
			lastPlaceableCell = placeableCell;
			lastPlaceableValid = isValid;
			lastPlaceableTooFar = Vector3.Distance(camera.transform.position, spawnMatrix.GetPosition()) > ReachDistance;
			resolvedBuildPlanVersion = ActiveBuildPlanVersion;
			hasResolvedPlacement = true;
		}

		private static void BuildFootprintQueryCells(Matrix4x4 matrix, Bounds bounds, List<uint> result)
		{
			result.Clear();
			Vector3 min = bounds.min;
			Vector3 max = bounds.max;
			Vector3[] array = new Vector3[4]
			{
				new Vector3(min.x, min.y, min.z),
				new Vector3(min.x, min.y, max.z),
				new Vector3(max.x, min.y, min.z),
				new Vector3(max.x, min.y, max.z)
			};
			float num = float.MaxValue;
			float num2 = float.MinValue;
			float num3 = float.MaxValue;
			float num4 = float.MinValue;
			for (int i = 0; i < array.Length; i++)
			{
				Vector3 vector = matrix.MultiplyPoint3x4(array[i]);
				if (vector.x < num)
				{
					num = vector.x;
				}
				if (vector.x > num2)
				{
					num2 = vector.x;
				}
				if (vector.z < num3)
				{
					num3 = vector.z;
				}
				if (vector.z > num4)
				{
					num4 = vector.z;
				}
			}
			int num5 = Mathf.FloorToInt(num + 0.0001f);
			int num6 = Mathf.CeilToInt(num2 - 0.0001f) - 1;
			int num7 = Mathf.FloorToInt(num3 + 0.0001f);
			int num8 = Mathf.CeilToInt(num4 - 0.0001f) - 1;
			for (int j = num5; j <= num6; j++)
			{
				for (int k = num7; k <= num8; k++)
				{
					result.Add(Cell.Pack(new Vector3Int(j, 0, k)));
				}
			}
		}

		private void DrawErrorPointerLine(PropChunkManager.PropCollisionInstance[] instances, Matrix4x4 spawnMatrix, Bounds bounds)
		{
			if (instances == null || instances.Length == 0 || errorPointerLines == null)
			{
				ClearErrorPointerLine();
				return;
			}
			Vector3 placementCenter = GetPlacementCenter(spawnMatrix, bounds);
			int num = 0;
			float num2 = float.MaxValue;
			for (int i = 0; i < instances.Length; i++)
			{
				float sqrMagnitude = (instances[i].rootPos - placementCenter).sqrMagnitude;
				if (sqrMagnitude < num2)
				{
					num2 = sqrMagnitude;
					num = i;
				}
			}
			errorPointerLines.positionCount = 2;
			errorPointerLines.enabled = true;
			errorPointerLines.SetPosition(0, instances[num].rootPos + Vector3.up);
			errorPointerLines.SetPosition(1, placementCenter);
		}

		private static Vector3 GetPlacementCenter(Matrix4x4 spawnMatrix, Bounds bounds)
		{
			Vector3 point = new Vector3((bounds.min.x + bounds.max.x) * 0.5f, bounds.min.y, (bounds.min.z + bounds.max.z) * 0.5f);
			return spawnMatrix.MultiplyPoint3x4(point);
		}

		private void ClearErrorPointerLine()
		{
			if (!(errorPointerLines == null))
			{
				errorPointerLines.positionCount = 0;
				errorPointerLines.enabled = false;
			}
		}
	}
}
