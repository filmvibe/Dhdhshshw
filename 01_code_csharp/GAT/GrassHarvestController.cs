using Unity.Mathematics;
using UnityEngine;

namespace GAT
{
	[DisallowMultipleComponent]
	public sealed class GrassHarvestController : MonoBehaviour
	{
		[Header("Grass Rip")]
		[SerializeField]
		private GameObject meadowGrassPrefab;

		[SerializeField]
		private AudioGroup grassRipAudioGroup;

		[SerializeField]
		private float grassRipHoldDuration = 0.3f;

		[SerializeField]
		private float maxShakeRadius = 8f;

		[SerializeField]
		private float grassShakeFrequency = 18f;

		private HandService _handService;

		private bool _isGrassRipCharging;

		private bool _grassRipEffectReadbackPending;

		private bool _grassRipCompletionReadback;

		private int _grassRipReadbackVersion;

		private float _grassRipHoldElapsed;

		private int _grassRipCellX;

		private int _grassRipCellZ;

		private bool _hasGrassAvailable;

		private bool _grassAvailabilityReadbackPending;

		private bool _grassAvailabilityCellValid;

		private int _grassAvailabilityCellX;

		private int _grassAvailabilityCellZ;

		private int _grassAvailabilityReadbackVersion;

		public bool IsRipActive
		{
			get
			{
				if (!_isGrassRipCharging)
				{
					return _grassRipEffectReadbackPending;
				}
				return true;
			}
		}

		public bool HasGrassAvailable => _hasGrassAvailable;

		private void Awake()
		{
			_handService = GetComponent<HandService>();
		}

		private void OnEnable()
		{
			if (World.heightfield != null)
			{
				World.heightfield.OnEffectsTexturePixelChange += OnEffectsTexturePixelChange;
			}
		}

		private void OnDisable()
		{
			if (World.heightfield != null)
			{
				World.heightfield.OnEffectsTexturePixelChange -= OnEffectsTexturePixelChange;
			}
			ClearForWorldLoad();
		}

		public bool TryBeginGrassRip()
		{
			if (HasHandCarry() || meadowGrassPrefab == null || World.heightfield == null)
			{
				return false;
			}
			if (!TryGetAimedHeightfieldCell(out var _, out var cellX, out var cellZ))
			{
				return false;
			}
			if (!_grassAvailabilityCellValid || _grassAvailabilityReadbackPending || !_hasGrassAvailable || cellX != _grassAvailabilityCellX || cellZ != _grassAvailabilityCellZ)
			{
				return false;
			}
			ClearGrassAvailability();
			_grassRipEffectReadbackPending = true;
			_grassRipCompletionReadback = false;
			int readbackVersion = ++_grassRipReadbackVersion;
			_grassRipHoldElapsed = 0f;
			_grassRipCellX = cellX;
			_grassRipCellZ = cellZ;
			World.crosshair?.SetCrosshair(CrosshairStyle.GRASS_HOLD, 0f, Vector2Int.zero);
			World.heightfield.GetEffectsTexturePixel(cellX, cellZ, (bool success, float cullValue, float maskValue) =>
			{
				OnGrassRipEffectsReadback(readbackVersion, completing: false, success, cullValue, maskValue);
			});
			return true;
		}

		public void UpdateGrassRip()
		{
			if (!IsRipActive)
			{
				return;
			}
			if (HasHandCarry() || !TryGetAimedHeightfieldCell(out var _, out var cellX, out var cellZ) || cellX != _grassRipCellX || cellZ != _grassRipCellZ)
			{
				CancelGrassRip();
			}
			else
			{
				if (_grassRipEffectReadbackPending)
				{
					return;
				}
				_grassRipHoldElapsed += Time.deltaTime;
				UpdateGrassHoldCrosshair();
				if (_grassRipHoldElapsed >= Mathf.Max(0f, grassRipHoldDuration))
				{
					_grassRipEffectReadbackPending = true;
					_grassRipCompletionReadback = true;
					int readbackVersion = ++_grassRipReadbackVersion;
					World.heightfield.GetEffectsTexturePixel(_grassRipCellX, _grassRipCellZ, (bool success, float cullValue, float maskValue) =>
					{
						OnGrassRipEffectsReadback(readbackVersion, completing: true, success, cullValue, maskValue);
					});
				}
			}
		}

		public void UpdateGrassAvailability()
		{
			if (IsRipActive || HasHandCarry() || meadowGrassPrefab == null || World.heightfield == null)
			{
				ClearGrassAvailability();
				return;
			}
			if (!TryGetAimedHeightfieldCell(out var _, out var cellX, out var cellZ))
			{
				ClearGrassAvailability();
				return;
			}
			bool flag = !_grassAvailabilityCellValid || cellX != _grassAvailabilityCellX || cellZ != _grassAvailabilityCellZ;
			if (_grassAvailabilityReadbackPending)
			{
				if (_grassAvailabilityCellX == cellX && _grassAvailabilityCellZ == cellZ)
				{
					return;
				}
				_grassAvailabilityReadbackVersion++;
				_grassAvailabilityReadbackPending = false;
				_grassAvailabilityCellValid = false;
			}
			if (_grassAvailabilityCellValid && _grassAvailabilityCellX == cellX && _grassAvailabilityCellZ == cellZ)
			{
				return;
			}
			if (flag)
			{
				bool hasGrassAvailable = _hasGrassAvailable;
				_hasGrassAvailable = false;
				if (hasGrassAvailable)
				{
					RefreshCrosshair();
				}
			}
			_grassAvailabilityCellX = cellX;
			_grassAvailabilityCellZ = cellZ;
			_grassAvailabilityCellValid = true;
			_grassAvailabilityReadbackPending = true;
			int readbackVersion = ++_grassAvailabilityReadbackVersion;
			World.heightfield.GetEffectsTexturePixel(cellX, cellZ, (bool success, float cullValue, float _) =>
			{
				OnGrassAvailabilityReadback(readbackVersion, cellX, cellZ, success, cullValue);
			});
		}

		public void OnEffectsTexturePixelChange(int2 cell)
		{
			if (_grassAvailabilityCellValid && cell.x == _grassAvailabilityCellX && cell.y == _grassAvailabilityCellZ)
			{
				ClearGrassAvailability();
			}
		}

		public void ClearForWorldLoad()
		{
			CancelGrassRip();
			ClearGrassAvailability();
		}

		private void OnGrassAvailabilityReadback(int readbackVersion, int cellX, int cellZ, bool success, float cullValue)
		{
			if (readbackVersion == _grassAvailabilityReadbackVersion && _grassAvailabilityReadbackPending && _grassAvailabilityCellValid && cellX == _grassAvailabilityCellX && cellZ == _grassAvailabilityCellZ && base.isActiveAndEnabled)
			{
				_grassAvailabilityReadbackPending = false;
				if (!success || HasHandCarry() || !TryGetAimedHeightfieldCell(out var _, out var cellX2, out var cellZ2) || cellX2 != cellX || cellZ2 != cellZ)
				{
					_hasGrassAvailable = false;
					RefreshCrosshair();
				}
				else
				{
					_hasGrassAvailable = cullValue <= 0f;
					RefreshCrosshair();
				}
			}
		}

		private void ClearGrassAvailability()
		{
			bool num = _hasGrassAvailable || _grassAvailabilityReadbackPending || _grassAvailabilityCellValid;
			_grassAvailabilityReadbackVersion++;
			_hasGrassAvailable = false;
			_grassAvailabilityReadbackPending = false;
			_grassAvailabilityCellValid = false;
			if (num)
			{
				RefreshCrosshair();
			}
		}

		private void OnGrassRipEffectsReadback(int readbackVersion, bool completing, bool success, float cullValue, float maskValue)
		{
			if (readbackVersion != _grassRipReadbackVersion || !_grassRipEffectReadbackPending || completing != _grassRipCompletionReadback || !base.isActiveAndEnabled)
			{
				return;
			}
			if (!success || HasHandCarry() || !TryGetAimedHeightfieldCell(out var hit, out var cellX, out var cellZ) || cellX != _grassRipCellX || cellZ != _grassRipCellZ || cullValue > 0f)
			{
				CancelGrassRip();
				return;
			}
			_grassRipEffectReadbackPending = false;
			_grassRipCompletionReadback = false;
			if (!completing)
			{
				_isGrassRipCharging = true;
				_grassRipHoldElapsed = 0f;
			}
			else
			{
				CompleteGrassRip(hit, cullValue, maskValue);
			}
		}

		private void CompleteGrassRip(World.HitInfo hit, float cullValue, float maskValue)
		{
			if (!_isGrassRipCharging || HasHandCarry() || World.heightfield == null)
			{
				CancelGrassRip();
				return;
			}
			Heightfield heightfield = World.heightfield;
			heightfield.SetEffectsTexturePixel(_grassRipCellX, _grassRipCellZ, 1f, maskValue);
			Vector3 position = new Vector3((float)_grassRipCellX + 0.5f, heightfield.GetWorldHeightAtQuadCenter(_grassRipCellX, _grassRipCellZ), (float)_grassRipCellZ + 0.5f);
			RigidTransform rigidTransform = World.rigidTransformManager?.Spawn(meadowGrassPrefab, position, Quaternion.identity);
			if (rigidTransform == null)
			{
				heightfield.SetEffectsTexturePixel(_grassRipCellX, _grassRipCellZ, cullValue, maskValue);
				CancelGrassRip();
				return;
			}
			_isGrassRipCharging = false;
			_grassRipHoldElapsed = 0f;
			World.soundManager?.PlayAudioGroup(hit.point, grassRipAudioGroup);
			_handService?.GrabRigidImmediately(rigidTransform);
		}

		private bool TryGetAimedHeightfieldCell(out World.HitInfo hit, out int cellX, out int cellZ)
		{
			hit = default;
			cellX = 0;
			cellZ = 0;
			if (_handService == null || _handService.Camera == null || World.heightfield == null || !_handService.TryGetLastWorldHit(_handService.ReachDistance, out hit))
			{
				return false;
			}
			if (hit.blockId.HasValue || hit.rigidId.HasValue || hit.boxId.HasValue || hit.cpuCollisionType.HasValue || hit.interactivityData != null)
			{
				return false;
			}
			cellX = Mathf.FloorToInt(hit.point.x);
			cellZ = Mathf.FloorToInt(hit.point.z);
			return true;
		}

		private void UpdateGrassHoldCrosshair()
		{
			if (_isGrassRipCharging && !(World.crosshair == null))
			{
				float num = Time.unscaledTime * Mathf.Max(0f, grassShakeFrequency);
				Vector2 vector = new Vector2(Mathf.Sin(num * 1.37f), Mathf.Sin(num * 1.91f + 1.2f));
				if (vector.sqrMagnitude > 1f)
				{
					vector.Normalize();
				}
				World.crosshair.SetCrosshair(CrosshairStyle.GRASS_HOLD, 0f, Vector2Int.RoundToInt(vector * Mathf.Max(0f, maxShakeRadius)));
			}
		}

		public void CancelGrassRip()
		{
			bool isRipActive = IsRipActive;
			_grassRipReadbackVersion++;
			_grassRipEffectReadbackPending = false;
			_grassRipCompletionReadback = false;
			_isGrassRipCharging = false;
			_grassRipHoldElapsed = 0f;
			if (isRipActive)
			{
				RefreshCrosshair();
			}
		}

		private bool HasHandCarry()
		{
			if (_handService != null)
			{
				return _handService.IsHandCarrying;
			}
			return false;
		}

		private void RefreshCrosshair()
		{
			_handService?.RefreshCrosshair();
		}
	}
}
