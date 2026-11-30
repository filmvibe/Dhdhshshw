using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace GAT
{
	public sealed class WaterWellLogicManager : LogicManagerBase, IWorldSerializationParticipant, IRunOvernight
	{
		private readonly struct WellKey : IEquatable<WellKey>
		{
			public readonly Vector3Int gridPosition;

			public readonly BuildPart.Rotation rotation;

			public WellKey(Vector3Int gridPosition, BuildPart.Rotation rotation)
			{
				this.gridPosition = gridPosition;
				this.rotation = rotation;
			}

			public bool Equals(WellKey other)
			{
				if (gridPosition == other.gridPosition)
				{
					return rotation == other.rotation;
				}
				return false;
			}

			public override bool Equals(object obj)
			{
				if (obj is WellKey other)
				{
					return Equals(other);
				}
				return false;
			}

			public override int GetHashCode()
			{
				return (gridPosition.GetHashCode() * 397) ^ (int)rotation;
			}
		}

		private const string WorldSerializationSectionId = "build.water-wells";

		private const int SerializedStateSize = 17;

		[SerializeField]
		private BuildPart fullWellState;

		[SerializeField]
		private BuildPart emptyWellState;

		[SerializeField]
		private RigidTransform emptyBucketPrefab;

		[SerializeField]
		private RigidTransform fullBucketPrefab;

		[Header("Audio")]
		[SerializeField]
		private AudioGroup fillBucketAudioGroup;

		[SerializeField]
		private AudioGroup dumpBucketAudioGroup;

		[SerializeField]
		[Min(1f)]
		private int maxExtractionsPerDay = 10;

		[SerializeField]
		[Range(0f, 65535f)]
		private ushort waterBucketCapacity = 250;

		[SerializeField]
		[Min(0f)]
		private float bucketReachDistance = 3.5f;

		private readonly Dictionary<WellKey, byte> wellStates = new Dictionary<WellKey, byte>();

		private static readonly Vector3Int[] waterCollectionRouteOffsets = new Vector3Int[8]
		{
			new Vector3Int(1, 0, 0),
			new Vector3Int(1, 0, -1),
			new Vector3Int(0, 0, -2),
			new Vector3Int(-1, 0, -2),
			new Vector3Int(-2, 0, -1),
			new Vector3Int(-2, 0, 0),
			new Vector3Int(-1, 0, 1),
			new Vector3Int(0, 0, 1)
		};

		private int MaxExtractionsPerDay => Mathf.Max(1, maxExtractionsPerDay);

		private float WaterBucketAmount => (float)(int)waterBucketCapacity / 65535f;

		private void Awake()
		{
			ValidateConfiguration();
		}

		private void OnEnable()
		{
			BuildPartManager buildPartManager = World.buildPartManager;
			if (!(buildPartManager == null))
			{
				buildPartManager.onBuildPartRemoved += OnBuildPartRemoved;
			}
		}

		private void OnDisable()
		{
			BuildPartManager buildPartManager = World.buildPartManager;
			if (!(buildPartManager == null))
			{
				buildPartManager.onBuildPartRemoved -= OnBuildPartRemoved;
			}
		}

		private void OnBuildPartRemoved(BuildPart buildPart, Vector3Int gridPosition, BuildPart.Rotation rotation)
		{
			wellStates.Remove(new WellKey(gridPosition, rotation));
		}

		public void RegisterWorldSerialization(WorldSerializer serializer)
		{
			if (!(serializer == null))
			{
				serializer.Register("build.water-wells", this, 95, SaveWorldSerialization, LoadWorldSerialization);
			}
		}

		public override void OnPrimary(LogicData data)
		{
			TryFillPlayerBucket(data);
		}

		public bool TryFillPlayerBucket(LogicData data)
		{
			return TryFillBucket(data, PlayerController.hand?.HandCarriedRigid, BindPlayerBucketReplacement);
		}

		public bool TryFillPlayerBucket()
		{
			RigidTransform rigidTransform = PlayerController.hand?.HandCarriedRigid;
			if (!IsEmptyBucket(rigidTransform) || World.waterManager == null || !World.waterManager.TryGetWaterFillTarget(WaterBucketAmount, out var position, out var cell, out var _))
			{
				return false;
			}
			if (!TryReplaceBucket(rigidTransform, fullBucketPrefab, BindPlayerBucketReplacement, out var replacement))
			{
				return false;
			}
			if (!World.waterManager.RemoveWaterAtCell(cell, WaterBucketAmount))
			{
				TryReplaceBucket(replacement, emptyBucketPrefab, BindPlayerBucketReplacement, out var _);
				return false;
			}
			World.waterManager.CreateMediumSplash(position);
			World.soundManager?.PlayGATSingle(position, fillBucketAudioGroup);
			return true;
		}

		public bool TryFillBucket(LogicData data, RigidTransform bucket, Func<RigidTransform, RigidTransform, bool> bindReplacement)
		{
			if (!IsEmptyBucket(bucket) || bindReplacement == null || !TryGetExtraction(data, out var key, out var extractionNumber, out var position))
			{
				return false;
			}
			if (!CommitExtraction(data, key, extractionNumber))
			{
				return false;
			}
			if (!TryReplaceBucket(bucket, fullBucketPrefab, bindReplacement, out var _))
			{
				return false;
			}
			World.waterManager.CreateMediumSplash(position + Vector3.up * 0.66f);
			World.soundManager?.PlayGATSingle(position, fillBucketAudioGroup);
			return true;
		}

		public bool TryDumpPlayerBucket()
		{
			RigidTransform rigidTransform = PlayerController.hand?.HandCarriedRigid;
			if (!IsFullBucket(rigidTransform) || !TryGetPlayerBucketDumpPosition(out var position))
			{
				return false;
			}
			return TryDumpBucket(rigidTransform, position, BindPlayerBucketReplacement);
		}

		public bool TryDumpBucket(RigidTransform bucket, Vector3 position, Func<RigidTransform, RigidTransform, bool> bindReplacement)
		{
			if (!IsFullBucket(bucket) || bindReplacement == null || World.waterManager == null)
			{
				return false;
			}
			if (!TryReplaceBucket(bucket, emptyBucketPrefab, bindReplacement, out var replacement))
			{
				return false;
			}
			Vector2Int worldCell = new Vector2Int(Mathf.FloorToInt(position.x), Mathf.FloorToInt(position.z));
			if (World.waterManager.SpawnWaterAtCell(worldCell, WaterBucketAmount))
			{
				World.waterManager.CreateMediumSplash(position, playSound: false);
				World.heightfield?.SetEffectsTexturePixel(worldCell.x, worldCell.y, 1f);
				World.soundManager?.PlayGATSingle(position, dumpBucketAudioGroup);
				return true;
			}
			TryReplaceBucket(replacement, fullBucketPrefab, bindReplacement, out var _);
			return false;
		}

		public bool CanDumpPlayerBucket()
		{
			Vector3 position;
			if (IsFullBucket(PlayerController.hand?.HandCarriedRigid))
			{
				return TryGetPlayerBucketDumpPosition(out position);
			}
			return false;
		}

		public bool CanFillWaterBucketAtWaterSurface()
		{
			Vector3 position;
			Vector2Int cell;
			float waterAmount;
			if (IsEmptyBucket(PlayerController.hand?.HandCarriedRigid) && World.waterManager != null)
			{
				return World.waterManager.TryGetWaterFillTarget(WaterBucketAmount, out position, out cell, out waterAmount);
			}
			return false;
		}

		public bool IsEmptyBucket(RigidTransform rigid)
		{
			if (rigid != null)
			{
				return rigid.SelfMaterial == ConstructionMaterial.EMPTY_BUCKET;
			}
			return false;
		}

		public bool IsFullBucket(RigidTransform rigid)
		{
			if (rigid != null)
			{
				return rigid.SelfMaterial == ConstructionMaterial.WATER_BUCKET;
			}
			return false;
		}

		private bool BindPlayerBucketReplacement(RigidTransform source, RigidTransform replacement)
		{
			return PlayerController.hand?.TryReplaceCarriedRigid(source, replacement) ?? false;
		}

		private bool TryGetPlayerBucketDumpPosition(out Vector3 position)
		{
			position = default;
			HandService hand = PlayerController.hand;
			if (!IsFullBucket(hand?.HandCarriedRigid) || hand?.Camera == null)
			{
				return false;
			}
			if (World.waterManager != null && World.waterManager.TryGetWaterSurfaceIntersection(out position, out var _))
			{
				return true;
			}
			Heightfield heightfield = World.heightfield;
			Vector3 position2 = hand.Camera.transform.position;
			Vector3 forward = hand.Camera.transform.forward;
			if (heightfield == null || !heightfield.RaycastRay(position2, forward, bucketReachDistance, out var tHit, out var _))
			{
				return false;
			}
			position = position2 + forward * tHit;
			return true;
		}

		public bool TryGetWaterWellFillPercentage(LogicData data, out int percentage)
		{
			percentage = 0;
			if (World.buildPartManager == null || !World.buildPartManager.TryGetBuildPart(data, out var buildPart, out var gridPos, out var rotation))
			{
				return false;
			}
			if (buildPart == emptyWellState)
			{
				return true;
			}
			if (buildPart != fullWellState)
			{
				return false;
			}
			WellKey key = new WellKey(gridPos, rotation);
			int num = (wellStates.TryGetValue(key, out var value) ? value : 0);
			float num2 = Mathf.Clamp01(1f - (float)num / (float)MaxExtractionsPerDay);
			percentage = Mathf.RoundToInt(num2 * 100f);
			return true;
		}

		public bool TryGetWaterCollectionTarget(LogicData data, out Vector3 position, out int remainingExtractions)
		{
			position = default;
			remainingExtractions = 0;
			if (!TryGetFullWell(data, out var buildPart, out var rotation, out var gridPosition))
			{
				return false;
			}
			WellKey key = new WellKey(gridPosition, rotation);
			int num = (wellStates.TryGetValue(key, out var value) ? value : 0);
			remainingExtractions = Mathf.Max(0, MaxExtractionsPerDay - num);
			if (remainingExtractions <= 0)
			{
				return false;
			}
			position = buildPart.GetPlacementMatrix(gridPosition, rotation).GetPosition();
			return true;
		}

		public bool TryGetWaterCollectionRouteTarget(LogicData data, out Vector3 position)
		{
			position = default;
			if (!TryGetWaterCollectionTarget(data, out var position2, out var _) || World.navManager == null)
			{
				return false;
			}
			Vector3Int vector3Int = Vector3Int.FloorToInt(position2);
			for (int i = 0; i < waterCollectionRouteOffsets.Length; i++)
			{
				Vector3Int vector3Int2 = vector3Int + waterCollectionRouteOffsets[i];
				if (Cell.IsCellCoordInBounds(vector3Int2) && World.navManager.GetFloodGroup(vector3Int2).HasValue)
				{
					Vector3 vector = vector3Int2 + new Vector3(0.5f, 0.5f, 0.5f);
					Debug.DrawLine(vector, vector + Vector3.up * 5f, Color.red, 30f, depthTest: false);
					position = vector3Int2;
					return true;
				}
			}
			return false;
		}

		private bool TryGetFullWell(LogicData data, out BuildPart buildPart, out BuildPart.Rotation rotation, out Vector3Int gridPosition)
		{
			buildPart = null;
			gridPosition = default;
			rotation = BuildPart.Rotation.R_0;
			if (World.buildPartManager == null || fullWellState == null || emptyWellState == null)
			{
				return false;
			}
			if (!World.buildPartManager.TryGetBuildPart(data, out buildPart, out gridPosition, out rotation) || buildPart != fullWellState)
			{
				return false;
			}
			return true;
		}

		private bool TryGetExtraction(LogicData data, out WellKey key, out int extractionNumber, out Vector3 position)
		{
			key = default;
			extractionNumber = 0;
			position = default;
			if (!TryGetFullWell(data, out var buildPart, out var rotation, out var gridPosition))
			{
				return false;
			}
			key = new WellKey(gridPosition, rotation);
			position = buildPart.GetPlacementMatrix(gridPosition, rotation).GetPosition();
			int num = (wellStates.TryGetValue(key, out var value) ? value : 0);
			extractionNumber = num + 1;
			return extractionNumber <= MaxExtractionsPerDay;
		}

		private bool CommitExtraction(LogicData data, WellKey key, int extractionNumber)
		{
			if (extractionNumber == MaxExtractionsPerDay && !World.buildPartManager.TryReplaceBuildPart(data, emptyWellState))
			{
				return false;
			}
			wellStates[key] = (byte)extractionNumber;
			return true;
		}

		private bool TryReplaceBucket(RigidTransform source, RigidTransform targetPrefab, Func<RigidTransform, RigidTransform, bool> bindReplacement, out RigidTransform replacement)
		{
			replacement = null;
			if (source == null || targetPrefab == null || World.rigidTransformManager == null)
			{
				return false;
			}
			return World.rigidTransformManager.TryReplace(source, targetPrefab.gameObject, (RigidTransform arg) => bindReplacement(source, arg), out replacement);
		}

		private void ResetDailyExtractions()
		{
			if (wellStates.Count == 0 || World.buildPartManager == null)
			{
				return;
			}
			List<WellKey> list = new List<WellKey>(wellStates.Keys);
			for (int i = 0; i < list.Count; i++)
			{
				WellKey key = list[i];
				if (!World.buildPartManager.TryGetBuildPart(key.gridPosition, key.rotation, out var buildPart))
				{
					wellStates.Remove(key);
					continue;
				}
				if (buildPart == emptyWellState)
				{
					if (!World.buildPartManager.TryReplaceBuildPart(buildPart, key.gridPosition, key.rotation, fullWellState))
					{
						continue;
					}
				}
				else if (buildPart != fullWellState)
				{
					wellStates.Remove(key);
					continue;
				}
				wellStates.Remove(key);
			}
		}

		private void ValidateConfiguration()
		{
			if (fullWellState == null || emptyWellState == null)
			{
				Debug.LogError("[WaterWellLogicManager] Full and empty well states must be assigned.", this);
			}
			else if (fullWellState == emptyWellState)
			{
				Debug.LogError("[WaterWellLogicManager] Full and empty well states must be different assets.", this);
			}
			if (emptyBucketPrefab == null || fullBucketPrefab == null)
			{
				Debug.LogError("[WaterWellLogicManager] Empty and full bucket prefabs must be assigned.", this);
			}
			else if (emptyBucketPrefab == fullBucketPrefab || emptyBucketPrefab.SelfMaterial != ConstructionMaterial.EMPTY_BUCKET || fullBucketPrefab.SelfMaterial != ConstructionMaterial.WATER_BUCKET)
			{
				Debug.LogError("[WaterWellLogicManager] Bucket prefabs must use distinct EMPTY_BUCKET and WATER_BUCKET materials.", this);
			}
		}

		private IEnumerator SaveWorldSerialization(MemoryStream stream)
		{
			if (stream == null || !stream.CanWrite)
			{
				throw new ArgumentException("A writable stream is required.", "stream");
			}
			using (BinaryWriter binaryWriter = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
			{
				Tools.WriteSerializationMagic(binaryWriter, 87, 87, 76);
				binaryWriter.Write(wellStates.Count);
				foreach (KeyValuePair<WellKey, byte> wellState in wellStates)
				{
					binaryWriter.Write(wellState.Key.gridPosition.x);
					binaryWriter.Write(wellState.Key.gridPosition.y);
					binaryWriter.Write(wellState.Key.gridPosition.z);
					binaryWriter.Write((int)wellState.Key.rotation);
					binaryWriter.Write(wellState.Value);
				}
			}
			yield break;
		}

		private IEnumerator LoadWorldSerialization(MemoryStream stream)
		{
			if (stream == null || !stream.CanRead)
			{
				throw new ArgumentException("A readable stream is required.", "stream");
			}
			using (BinaryReader binaryReader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true))
			{
				Tools.ReadSerializationMagic(binaryReader, stream, 87, 87, 76, "water well section");
				if (stream.Length - stream.Position < 4)
				{
					throw new InvalidDataException("Water well section is truncated.");
				}
				int num = binaryReader.ReadInt32();
				long num2 = stream.Length - stream.Position;
				if (num < 0 || num > num2 / 17)
				{
					throw new InvalidDataException("Water well state count is invalid.");
				}
				wellStates.Clear();
				for (int i = 0; i < num; i++)
				{
					Vector3Int vector3Int = new Vector3Int(binaryReader.ReadInt32(), binaryReader.ReadInt32(), binaryReader.ReadInt32());
					BuildPart.Rotation rotation = (BuildPart.Rotation)binaryReader.ReadInt32();
					byte b = binaryReader.ReadByte();
					if (!Cell.IsCellCoordInBounds(vector3Int) || !Enum.IsDefined(typeof(BuildPart.Rotation), rotation) || b == 0 || b > MaxExtractionsPerDay)
					{
						throw new InvalidDataException("Water well state contains invalid data.");
					}
					WellKey key = new WellKey(vector3Int, rotation);
					if (wellStates.ContainsKey(key))
					{
						throw new InvalidDataException("Water well section contains duplicate state.");
					}
					wellStates.Add(key, b);
				}
				if (stream.Position != stream.Length)
				{
					throw new InvalidDataException("Water well section contains trailing data.");
				}
				ReconcileLoadedStates();
			}
			yield break;
		}

		public void RunOvernight()
		{
			if (base.isActiveAndEnabled)
			{
				ResetDailyExtractions();
			}
		}

		private void ReconcileLoadedStates()
		{
			if (World.buildPartManager == null || fullWellState == null || emptyWellState == null)
			{
				return;
			}
			List<WellKey> list = new List<WellKey>(wellStates.Keys);
			for (int i = 0; i < list.Count; i++)
			{
				WellKey key = list[i];
				byte b = wellStates[key];
				if (!World.buildPartManager.TryGetBuildPart(key.gridPosition, key.rotation, out var buildPart))
				{
					wellStates.Remove(key);
				}
				else if (buildPart == fullWellState && b >= MaxExtractionsPerDay)
				{
					if (World.buildPartManager.TryReplaceBuildPart(buildPart, key.gridPosition, key.rotation, emptyWellState))
					{
						wellStates[key] = b;
					}
				}
				else if (buildPart == emptyWellState && b < MaxExtractionsPerDay)
				{
					if (World.buildPartManager.TryReplaceBuildPart(buildPart, key.gridPosition, key.rotation, fullWellState))
					{
						wellStates[key] = b;
					}
				}
				else if (buildPart != fullWellState && buildPart != emptyWellState)
				{
					wellStates.Remove(key);
				}
			}
		}
	}
}
